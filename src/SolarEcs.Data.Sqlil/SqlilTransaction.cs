using SolarEcs.Transactions;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;

namespace SolarEcs.Data.Sqlil
{
    public class SqlilTransaction<TComponent> : CachingComponentTransactionBase<TComponent>
        where TComponent : class
    {
        private SqlilStore<TComponent> Store;

        public SqlilTransaction(SqlilStore<TComponent> store)
            : base(new SqlilQueryPlan<TComponent>(store))
        {
            this.Store = store;
        }

        protected override IEnumerable<ICommitable> Apply(IEnumerable<IKeyWith<Guid, TComponent>> assignments, IEnumerable<Guid> unassignments)
        {
            var connection = Store.InternalCatalog.GetConnection();
            Store.InternalCatalog.Open();
            var tableName = Store.InternalTableName;
            var dialect = Store.InternalCatalog.SqlDialect;
            var qt = dialect.QuoteIdentifier(tableName);
            var qid = dialect.QuoteIdentifier("Id");

            DbTransaction tx = null;

            try
            {
                tx = connection.BeginTransaction();

                foreach (var id in unassignments)
                {
                    ExecuteDelete(connection, tx, qt, qid, id);
                }

                foreach (var assignment in assignments)
                {
                    ExecuteDelete(connection, tx, qt, qid, assignment.Key);
                    ExecuteInsert(connection, tx, qt, qid, tableName, assignment.Key, assignment.Model, dialect);
                }

                tx.Commit();
            }
            catch
            {
                tx?.Rollback();
                throw;
            }

            yield return new SqlilCommitable();
        }

        private static void ExecuteDelete(DbConnection connection, DbTransaction tx, string qt, string qid, Guid id)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM {qt} WHERE {qid} = @id";

            var param = cmd.CreateParameter();
            param.ParameterName = "id";
            param.Value = id;
            cmd.Parameters.Add(param);

            cmd.ExecuteNonQuery();
        }

        private static void ExecuteInsert(DbConnection connection, DbTransaction tx, string qt, string qid, string tableName, Guid id, TComponent component, ISqlDialect dialect)
        {
            var properties = typeof(TComponent)
                .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Where(p => p.CanWrite && p.CanRead)
                .ToArray();

            var quotedColumns = string.Join(", ", new[] { qid }.Concat(properties.Select(p => dialect.QuoteIdentifier(p.Name))));
            var paramNames = string.Join(", ", new[] { "@id" }.Concat(properties.Select(p => "@" + p.Name)));

            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"INSERT INTO {qt} ({quotedColumns}) VALUES ({paramNames})";

            var idParam = cmd.CreateParameter();
            idParam.ParameterName = "id";
            idParam.Value = id;
            cmd.Parameters.Add(idParam);

            foreach (var prop in properties)
            {
                var param = cmd.CreateParameter();
                param.ParameterName = prop.Name;
                param.Value = prop.GetValue(component) ?? DBNull.Value;
                cmd.Parameters.Add(param);
            }

            cmd.ExecuteNonQuery();
        }
    }

    internal class SqlilCommitable : ICommitable
    {
        public void Commit()
        {
        }
    }
}
