using System;
using System.Data.Common;

namespace SolarEcs.Data.Sqlil
{
    public class SandboxSqlilCatalog : SqlilCatalog, IPurgeableComponentCatalog
    {
        public SandboxSqlilCatalog(DbConnection connection, Func<string, string> tableNameMapper = null)
            : base(connection, tableNameMapper)
        {
        }

        public SandboxSqlilCatalog(string connectionString, Func<string, string> tableNameMapper = null)
            : base(connectionString, tableNameMapper)
        {
        }

        public void PermanentlyDestroyAllData()
        {
            Open();
            foreach (var componentType in AvailableComponentTypes)
            {
                var tableName = GetTableName(componentType);
                using var cmd = GetConnection().CreateCommand();
                cmd.CommandText = $"DELETE FROM [{tableName}]";
                cmd.ExecuteNonQuery();
            }
        }
    }
}
