using System;
using System.Data.Common;

namespace SolarEcs.Data.Sqlil
{
    public class SandboxSqlilCatalog : SqlilCatalog, IPurgeableComponentCatalog
    {
        public SandboxSqlilCatalog(DbConnection connection, ISqlDialect dialect = null, Func<string, string> tableNameMapper = null)
            : base(connection, dialect, tableNameMapper)
        {
        }

        public SandboxSqlilCatalog(string connectionString, ISqlDialect dialect = null, Func<string, string> tableNameMapper = null)
            : base(connectionString, dialect, tableNameMapper)
        {
        }

        public SandboxSqlilCatalog(Func<DbConnection> connectionFactory, ISqlDialect dialect = null, Func<string, string> tableNameMapper = null)
            : base(connectionFactory, dialect, tableNameMapper)
        {
        }

        public void PermanentlyDestroyAllData()
        {
            Open();
            var dialect = SqlDialect;
            foreach (var componentType in AvailableComponentTypes)
            {
                var tableName = GetTableName(componentType);

                try
                {
                    using var cmd = GetConnection().CreateCommand();
                    cmd.CommandText = $"DROP TABLE IF EXISTS {dialect.QuoteIdentifier(tableName)}";
                    cmd.ExecuteNonQuery();
                }
                catch
                {
                }
            }

            ClearTableCreationCache();
        }
    }
}
