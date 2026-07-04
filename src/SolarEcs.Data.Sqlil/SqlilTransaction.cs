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
            : base(store.ToQueryPlan())
        {
            this.Store = store;
        }

        protected override IEnumerable<ICommitable> Apply(IEnumerable<IKeyWith<Guid, TComponent>> assignments, IEnumerable<Guid> unassignments)
        {
            var connection = Store.InternalCatalog.GetConnection();
            Store.InternalCatalog.Open();
            var tableName = Store.InternalTableName;

            DbTransaction tx = null;

            try
            {
                tx = connection.BeginTransaction();

                foreach (var id in unassignments)
                {
                    ExecuteDelete(connection, tx, tableName, id);
                }

                foreach (var assignment in assignments)
                {
                    ExecuteDelete(connection, tx, tableName, assignment.Key);
                    ExecuteInsert(connection, tx, tableName, assignment.Key, assignment.Model);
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

        private static void ExecuteDelete(DbConnection connection, DbTransaction tx, string tableName, Guid id)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM [{tableName}] WHERE Id = @id";

            var param = cmd.CreateParameter();
            param.ParameterName = "id";
            param.Value = id;
            cmd.Parameters.Add(param);

            cmd.ExecuteNonQuery();
        }

        private static void ExecuteInsert(DbConnection connection, DbTransaction tx, string tableName, Guid id, TComponent component)
        {
            var properties = typeof(TComponent)
                .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Where(p => p.CanWrite && p.CanRead)
                .ToArray();

            var columnNames = string.Join(", ", new[] { "Id" }.Concat(properties.Select(p => $"[{p.Name}]")));
            var paramNames = string.Join(", ", new[] { "@id" }.Concat(properties.Select(p => "@" + p.Name)));

            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"INSERT INTO [{tableName}] ({columnNames}) VALUES ({paramNames})";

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
