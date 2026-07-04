using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Linq.Expressions;

namespace SolarEcs.Data.Sqlil
{
    public class SqlilQueryPlan<TComponent> : IQueryPlan<TComponent>
        where TComponent : class
    {
        private SqlilStore<TComponent> Store;

        public SqlilQueryPlan(SqlilStore<TComponent> store)
        {
            this.Store = store;
        }

        public IQueryable<IKeyWith<Guid, TComponent>> ImmaterialQuery
        {
            get
            {
                return Store.All.Select(o => new KeyWith<Guid, TComponent>() { Key = o.Id, Model = o.Component });
            }
        }

        public QueryPlanState State
        {
            get { return QueryPlanState.Immaterial; }
        }

        public IEnumerable<IKeyWith<Guid, TComponent>> Execute(Expression<Func<Guid, bool>> predicate)
        {
            var connection = Store.InternalCatalog.GetConnection();
            Store.InternalCatalog.Open();
            var tableName = Store.InternalTableName;
            var dialect = Store.InternalCatalog.SqlDialect;
            var qt = dialect.QuoteIdentifier(tableName);
            var qid = dialect.QuoteIdentifier("Id");

            var cmd = connection.CreateCommand();

            if (IsConstantTrue(predicate))
            {
                cmd.CommandText = $"SELECT * FROM {qt}";
            }
            else
            {
                BuildCommand(cmd, predicate, qt, qid);
            }

            return Materialize(cmd);
        }

        private static bool IsConstantTrue(Expression<Func<Guid, bool>> predicate)
        {
            return predicate.Body is ConstantExpression c && c.Value is bool b && b;
        }

        private static void BuildCommand(DbCommand cmd, Expression<Func<Guid, bool>> predicate, string qt, string qid)
        {
            var parameters = new Dictionary<string, object>();
            var paramIndex = 0;
            var whereClause = Translate(predicate.Body, parameters, ref paramIndex);

            if (string.IsNullOrWhiteSpace(whereClause))
            {
                cmd.CommandText = $"SELECT * FROM {qt}";
                return;
            }

            cmd.CommandText = $"SELECT * FROM {qt} WHERE {qid} {whereClause}";

            foreach (var kvp in parameters)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = kvp.Key;
                p.Value = kvp.Value ?? DBNull.Value;
                cmd.Parameters.Add(p);
            }
        }

        private static string Translate(Expression expr, Dictionary<string, object> parameters, ref int idx)
        {
            if (expr == null) return null;

            switch (expr.NodeType)
            {
                case ExpressionType.Constant:
                    var val = ((ConstantExpression)expr).Value;
                    if (val is bool b) return b ? "= 1" : "= 0";
                    return Param(val, parameters, ref idx);

                case ExpressionType.Equal:
                case ExpressionType.NotEqual:
                    return BinOp((BinaryExpression)expr, expr.NodeType == ExpressionType.Equal ? "=" : "<>", parameters, ref idx);

                case ExpressionType.AndAlso:
                    return LogicOp((BinaryExpression)expr, "AND", parameters, ref idx);

                case ExpressionType.OrElse:
                    return LogicOp((BinaryExpression)expr, "OR", parameters, ref idx);

                case ExpressionType.Not:
                    var inner = Translate(((UnaryExpression)expr).Operand, parameters, ref idx);
                    if (inner == "= 1") return "= 0";
                    if (inner == "= 0") return "= 1";
                    return inner != null ? $"NOT ({inner})" : null;

                case ExpressionType.Call:
                    return MethodCall((MethodCallExpression)expr, parameters, ref idx);

                case ExpressionType.MemberAccess:
                    var me = (MemberExpression)expr;
                    if (me.Expression is ParameterExpression) return null;
                    return Param(Eval(expr), parameters, ref idx);

                default:
                    return null;
            }
        }

        private static string BinOp(BinaryExpression expr, string op, Dictionary<string, object> parameters, ref int idx)
        {
            var l = Translate(expr.Left, parameters, ref idx);
            var r = Translate(expr.Right, parameters, ref idx);
            if (l == null && r == null) return null;
            if (l == null) return r;
            if (r == null) return l;
            return $"{l} {op} {r}";
        }

        private static string LogicOp(BinaryExpression expr, string op, Dictionary<string, object> parameters, ref int idx)
        {
            var l = Translate(expr.Left, parameters, ref idx);
            var r = Translate(expr.Right, parameters, ref idx);
            if (l == null) return r;
            if (r == null) return l;
            return $"({l} {op} {r})";
        }

        private static string MethodCall(MethodCallExpression expr, Dictionary<string, object> parameters, ref int idx)
        {
            if (expr.Method.Name == "Contains" && expr.Arguments.Count == 2)
            {
                if (expr.Arguments[1] is ParameterExpression)
                {
                    var values = AsGuidList(Eval(expr.Arguments[0]));
                    if (values != null)
                        return InClause(values, parameters, ref idx);
                }
            }

            if (expr.Method.Name == "Contains" && expr.Arguments.Count == 1)
            {
                if (expr.Arguments[0] is ParameterExpression)
                {
                    var values = AsGuidList(Eval(expr.Object));
                    if (values != null)
                        return InClause(values, parameters, ref idx);
                }
            }

            return null;
        }

        private static string InClause(List<Guid> values, Dictionary<string, object> parameters, ref int idx)
        {
            var names = new List<string>();
            foreach (var v in values)
            {
                names.Add(Param(v, parameters, ref idx));
            }
            return $"IN ({string.Join(", ", names)})";
        }

        private static List<Guid> AsGuidList(object value)
        {
            if (value is System.Collections.IEnumerable e)
                return e.Cast<Guid>().ToList();
            return null;
        }

        private static string Param(object value, Dictionary<string, object> parameters, ref int idx)
        {
            var name = $"@p{idx++}";
            parameters[name] = value;
            return name;
        }

        private static object Eval(Expression expr)
        {
            if (expr is ConstantExpression c) return c.Value;
            try { return Expression.Lambda(expr).Compile().DynamicInvoke(); }
            catch { return null; }
        }

        private static List<IKeyWith<Guid, TComponent>> Materialize(DbCommand cmd)
        {
            using var reader = cmd.ExecuteReader();
            var results = new List<IKeyWith<Guid, TComponent>>();

            while (reader.Read())
            {
                var id = reader.GetGuid(reader.GetOrdinal("Id"));
                var component = SolarEcs.Data.ComponentPropertyModel.CreateFromFlat<TComponent>(name =>
                {
                    try
                    {
                        var ordinal = reader.GetOrdinal(name);
                        return reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal);
                    }
                    catch (IndexOutOfRangeException)
                    {
                        return null;
                    }
                });
                results.Add(new KeyWith<Guid, TComponent>(id, component));
            }

            return results;
        }
    }
}
