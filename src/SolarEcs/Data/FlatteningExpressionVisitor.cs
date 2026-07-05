using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace SolarEcs.Data
{
    /// <summary>
    /// Walks an expression tree (typically a predicate on IEntityWith&lt;T&gt; or
    /// IKeyWith&lt;Guid,T&gt;) and resolves complex-type property chains (e.g.
    /// e.Component.Min.Value) to their flattened column names (e.g. "Min_Value").
    /// The caller then uses those column names to build SQL WHERE clauses.
    /// </summary>
    public class FlatteningExpressionVisitor : ExpressionVisitor
    {
        private readonly Type ComponentType;
        private readonly List<FlatProperty> Flattened;
        private readonly Dictionary<MemberExpression, string> ResolvedColumns;

        /// <summary>
        /// Mapping from each recognised member-access chain to its flattened column name.
        /// Populated after Visit() completes.
        /// </summary>
        public IReadOnlyDictionary<MemberExpression, string> ColumnMap => ResolvedColumns;

        /// <summary>
        /// The type argument of the IEntityWith&lt;T&gt; or IKeyWith&lt;Guid,T&gt; parameter.
        /// </summary>
        public Type ResolvedComponentType => ComponentType;

        public FlatteningExpressionVisitor(Type componentType)
        {
            ComponentType = componentType;
            Flattened = ComponentPropertyModel.GetFlattenedProperties(componentType);
            ResolvedColumns = new Dictionary<MemberExpression, string>();
        }

        /// <summary>
        /// The skip-away properties that indicate the start of a component property chain.
        /// </summary>
        private static readonly HashSet<string> ComponentAccessors = new()
        {
            "Component",  // IEntityWith<T>.Component
            "Model",      // IKeyWith<Guid,T>.Model
        };

        protected override Expression VisitMember(MemberExpression node)
        {
            // Look for chains ending in Component.Something or Model.Something
            // e.g. e.Component.Min.Value, m.Model.Min.UnitOfMeasure
            if (ComponentAccessors.Contains(node.Member.Name))
            {
                // This is the Component/Model accessor itself — just visit it
                return base.VisitMember(node);
            }

            // Walk up to find the root chain
            var chain = CollectChain(node);

            if (chain.Count >= 2 && ComponentAccessors.Contains(chain[^1].Member.Name))
            {
                // chain[^1] is Component/Model
                // chain[^2] down to chain[0] is the component property path
                // Reverse: chain[0] is leaf, chain[^1] is root (Component)
                // So the property path from component is: chain[^2], chain[^3], ..., chain[0]
                var propPath = new List<PropertyInfo>();
                for (int i = chain.Count - 2; i >= 0; i--)
                {
                    if (chain[i].Member is PropertyInfo pi)
                        propPath.Add(pi);
                }

                if (propPath.Count > 0)
                {
                    var columnName = ResolveColumnName(propPath);
                    if (columnName != null)
                    {
                        ResolvedColumns[node] = columnName;
                    }
                }
            }

            return base.VisitMember(node);
        }

        private List<MemberExpression> CollectChain(MemberExpression node)
        {
            var chain = new List<MemberExpression>();
            var current = node;
            while (current != null)
            {
                chain.Add(current);
                current = current.Expression as MemberExpression;
            }
            return chain;
        }

        private string ResolveColumnName(List<PropertyInfo> propertyPath)
        {
            // Build a candidate column name: e.g. [Min, Value] -> "Min_Value"
            // Then check it exists in the flattened properties

            var candidate = string.Join("_", propertyPath.Select(p => p.Name));

            // Check exact match first
            if (Flattened.Any(f => f.ColumnName == candidate))
                return candidate;

            // Try progressively shorter paths (in case some intermediate is complex)
            // e.g. [Min, Value] -> check "Min_Value", then just "Min" if Value isn't a real column
            var parts = propertyPath.Select(p => p.Name).ToArray();
            while (parts.Length > 0)
            {
                var name = string.Join("_", parts);
                if (Flattened.Any(f => f.ColumnName == name))
                    return name;
                parts = parts.Take(parts.Length - 1).ToArray();
            }

            return null;
        }
    }

    /// <summary>
    /// Translates predicates on IEntityWith&lt;T&gt; or IKeyWith&lt;Guid,T&gt;
    /// to parameterised SQL WHERE clauses, flattening complex-type property chains.
    /// </summary>
    public static class PredicateSqlTranslator
    {
        /// <summary>
        /// Translates a predicate to a SQL WHERE clause fragment plus parameters.
        /// The predicate can reference component properties via .Component or .Model,
        /// including nested complex-type properties.
        /// </summary>
        public static (string WhereClause, Dictionary<string, object> Parameters) Translate<T>(
            Expression<Func<IKeyWith<Guid, T>, bool>> predicate)
            where T : class
        {
            var visitor = new FlatteningExpressionVisitor(typeof(T));
            visitor.Visit(predicate);

            var parameters = new Dictionary<string, object>();
            var paramIndex = 0;

            var sql = TranslateNode(predicate.Body, visitor, parameters, ref paramIndex);
            return (sql ?? "1=1", parameters);
        }

        private static string TranslateNode(Expression expr, FlatteningExpressionVisitor visitor,
            Dictionary<string, object> parameters, ref int idx)
        {
            if (expr == null) return null;

            switch (expr.NodeType)
            {
                case ExpressionType.Constant:
                    var val = ((ConstantExpression)expr).Value;
                    if (val is bool b) return b ? "1=1" : "1=0";
                    return Param(val, parameters, ref idx);

                case ExpressionType.Equal:
                    return BinOp((BinaryExpression)expr, "=", visitor, parameters, ref idx);

                case ExpressionType.NotEqual:
                    return BinOp((BinaryExpression)expr, "<>", visitor, parameters, ref idx);

                case ExpressionType.GreaterThan:
                    return BinOp((BinaryExpression)expr, ">", visitor, parameters, ref idx);

                case ExpressionType.GreaterThanOrEqual:
                    return BinOp((BinaryExpression)expr, ">=", visitor, parameters, ref idx);

                case ExpressionType.LessThan:
                    return BinOp((BinaryExpression)expr, "<", visitor, parameters, ref idx);

                case ExpressionType.LessThanOrEqual:
                    return BinOp((BinaryExpression)expr, "<=", visitor, parameters, ref idx);

                case ExpressionType.AndAlso:
                    return LogicOp((BinaryExpression)expr, "AND", visitor, parameters, ref idx);

                case ExpressionType.OrElse:
                    return LogicOp((BinaryExpression)expr, "OR", visitor, parameters, ref idx);

                case ExpressionType.Not:
                    var inner = TranslateNode(((UnaryExpression)expr).Operand, visitor, parameters, ref idx);
                    if (inner == "1=1") return "1=0";
                    if (inner == "1=0") return "1=1";
                    return inner != null ? $"NOT ({inner})" : null;

                case ExpressionType.Call:
                    return TranslateCall((MethodCallExpression)expr, visitor, parameters, ref idx);

                case ExpressionType.MemberAccess:
                    return TranslateMember((MemberExpression)expr, visitor, parameters, ref idx);

                case ExpressionType.Convert:
                case ExpressionType.ConvertChecked:
                    return TranslateNode(((UnaryExpression)expr).Operand, visitor, parameters, ref idx);

                default:
                    return null;
            }
        }

        private static string BinOp(BinaryExpression expr, string op, FlatteningExpressionVisitor visitor,
            Dictionary<string, object> parameters, ref int idx)
        {
            var left = TranslateNode(expr.Left, visitor, parameters, ref idx);
            var right = TranslateNode(expr.Right, visitor, parameters, ref idx);
            if (left == null && right == null) return null;
            if (left == null) return right;
            if (right == null) return left;
            return $"{left} {op} {right}";
        }

        private static string LogicOp(BinaryExpression expr, string op, FlatteningExpressionVisitor visitor,
            Dictionary<string, object> parameters, ref int idx)
        {
            var left = TranslateNode(expr.Left, visitor, parameters, ref idx);
            var right = TranslateNode(expr.Right, visitor, parameters, ref idx);
            if (left == null) return right;
            if (right == null) return left;
            return $"({left} {op} {right})";
        }

        private static string TranslateCall(MethodCallExpression expr, FlatteningExpressionVisitor visitor,
            Dictionary<string, object> parameters, ref int idx)
        {
            if (expr.Method.Name == "Contains" && expr.Arguments.Count == 2
                && expr.Arguments[1] is ParameterExpression)
            {
                var values = EvalCollection(expr.Arguments[0]);
                if (values is System.Collections.IEnumerable e)
                {
                    var items = new List<string>();
                    foreach (var v in e) items.Add(Param(v, parameters, ref idx));

                    if (expr.Arguments[1] is MemberExpression me
                        && visitor.ColumnMap.TryGetValue(me, out var col))
                    {
                        return $"{col} IN ({string.Join(", ", items)})";
                    }
                    return $"Id IN ({string.Join(", ", items)})";
                }
            }

            if (expr.Method.Name == "Contains" && expr.Arguments.Count == 1
                && expr.Arguments[0] is ParameterExpression)
            {
                var values = EvalCollection(expr.Object);
                if (values is System.Collections.IEnumerable e)
                {
                    var items = new List<string>();
                    foreach (var v in e) items.Add(Param(v, parameters, ref idx));
                    return $"Id IN ({string.Join(", ", items)})";
                }
            }

            return null;
        }

        private static string TranslateMember(MemberExpression expr, FlatteningExpressionVisitor visitor,
            Dictionary<string, object> parameters, ref int idx)
        {
            // Check if this expression was resolved to a flattened column
            if (visitor.ColumnMap.TryGetValue(expr, out var column))
            {
                return column;
            }

            // If it's the parameter access itself (e.Component or m.Model), return null
            if (expr.Expression is ParameterExpression)
                return null;

            // Evaluate constant/closure captured values
            try
            {
                var value = Expression.Lambda(expr).Compile().DynamicInvoke();
                return Param(value, parameters, ref idx);
            }
            catch
            {
                return null;
            }
        }

        private static object EvalCollection(Expression expr)
        {
            if (expr is ConstantExpression c) return c.Value;
            try { return Expression.Lambda(expr).Compile().DynamicInvoke(); }
            catch { return null; }
        }

        private static string Param(object value, Dictionary<string, object> parameters, ref int idx)
        {
            var name = $"@p{idx++}";
            parameters[name] = value ?? DBNull.Value;
            return name;
        }
    }
}
