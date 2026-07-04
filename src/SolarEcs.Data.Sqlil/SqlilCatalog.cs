using SolarEcs.Construction;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;

namespace SolarEcs.Data.Sqlil
{
    public interface ISqlDialect
    {
        string QuoteIdentifier(string name);
        string GetSqlType(Type type);
        string CreateTableSuffix { get; }
        string GetLastInsertIdExpression { get; }
    }

    public class SqliteDialect : ISqlDialect
    {
        public string QuoteIdentifier(string name) => name;
        public string GetSqlType(Type type)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
                return GetSqlType(type.GetGenericArguments()[0]);

            if (type == typeof(string)) return "TEXT";
            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte))
                return "INTEGER";
            if (type == typeof(double) || type == typeof(float) || type == typeof(decimal))
                return "REAL";
            if (type == typeof(bool)) return "INTEGER";
            if (type == typeof(Guid)) return "TEXT";
            if (type == typeof(DateTime) || type == typeof(DateOnly))
                return "TEXT";
            if (type == typeof(byte[])) return "BLOB";
            return "TEXT";
        }
        public string CreateTableSuffix => "";
        public string GetLastInsertIdExpression => "last_insert_rowid()";
    }

    public class SqlServerDialect : ISqlDialect
    {
        public string QuoteIdentifier(string name) => $"[{name}]";
        public string GetSqlType(Type type)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
                return GetSqlType(type.GetGenericArguments()[0]);

            if (type == typeof(string)) return "NVARCHAR(MAX)";
            if (type == typeof(int)) return "INT";
            if (type == typeof(long)) return "BIGINT";
            if (type == typeof(short)) return "SMALLINT";
            if (type == typeof(byte)) return "TINYINT";
            if (type == typeof(double) || type == typeof(float))
                return "FLOAT";
            if (type == typeof(decimal)) return "DECIMAL(18,6)";
            if (type == typeof(bool)) return "BIT";
            if (type == typeof(Guid)) return "UNIQUEIDENTIFIER";
            if (type == typeof(DateTime)) return "DATETIME2";
            if (type == typeof(DateOnly)) return "DATE";
            if (type == typeof(byte[])) return "VARBINARY(MAX)";
            return "NVARCHAR(MAX)";
        }
        public string CreateTableSuffix => "";
        public string GetLastInsertIdExpression => "SCOPE_IDENTITY()";
    }

    public class SqlilCatalog : IComponentCatalog, ICommitable, IDisposable
    {
        private DbConnection Connection;
        private Func<DbConnection> ConnectionFactory;
        private ConcurrentDictionary<Type, object> Stores;
        private HashSet<Type> RegisteredComponentTypes;
        private HashSet<Type> TablesCreated;
        private Func<string, string> TableNameMapper;
        private ISqlDialect Dialect;
        private bool OwnsConnection;
        private bool Disposed;

        public SqlilCatalog(DbConnection connection, ISqlDialect dialect = null, Func<string, string> tableNameMapper = null)
        {
            this.Connection = connection;
            this.ConnectionFactory = null;
            this.Stores = new ConcurrentDictionary<Type, object>();
            this.RegisteredComponentTypes = new HashSet<Type>();
            this.TablesCreated = new HashSet<Type>();
            this.Dialect = dialect ?? new SqliteDialect();
            this.TableNameMapper = tableNameMapper ?? (name => name);
            this.OwnsConnection = false;
        }

        public SqlilCatalog(Func<DbConnection> connectionFactory, ISqlDialect dialect = null, Func<string, string> tableNameMapper = null)
        {
            this.Connection = null;
            this.ConnectionFactory = connectionFactory;
            this.Stores = new ConcurrentDictionary<Type, object>();
            this.RegisteredComponentTypes = new HashSet<Type>();
            this.TablesCreated = new HashSet<Type>();
            this.Dialect = dialect ?? new SqliteDialect();
            this.TableNameMapper = tableNameMapper ?? (name => name);
            this.OwnsConnection = true;
        }

        public SqlilCatalog(string connectionString, ISqlDialect dialect = null, Func<string, string> tableNameMapper = null)
            : this(() =>
            {
                if (dialect is SqlServerDialect)
                {
                    return new Microsoft.Data.SqlClient.SqlConnection(connectionString);
                }
                return new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
            }, dialect, tableNameMapper)
        {
        }

        public DbConnection GetConnection()
        {
            if (Connection == null && ConnectionFactory != null)
            {
                Connection = ConnectionFactory();
            }
            return Connection;
        }

        public ISqlDialect SqlDialect => Dialect;

        public void Open()
        {
            var conn = GetConnection();
            if (conn != null && conn.State != ConnectionState.Open)
            {
                conn.Open();
            }
        }

        public void RegisterComponentPackage(IComponentPackage package, params string[] componentNamespace)
        {
            var registration = new ComponentTypeCollector(RegisteredComponentTypes);
            package.Register(registration);
        }

        public bool Contains(Type componentType)
        {
            return RegisteredComponentTypes.Contains(componentType);
        }

        public IEnumerable<Type> AvailableComponentTypes
        {
            get { return RegisteredComponentTypes; }
        }

        public IStore Store(Type componentType)
        {
            if (!RegisteredComponentTypes.Contains(componentType))
            {
                throw new InvalidOperationException($"Component type '{componentType}' is not registered.");
            }

            return (IStore)Stores.GetOrAdd(componentType, CreateStore);
        }

        private object CreateStore(Type componentType)
        {
            var storeType = typeof(SqlilStore<>).MakeGenericType(componentType);
            return Activator.CreateInstance(storeType, this);
        }

        internal string GetTableName(Type componentType)
        {
            return TableNameMapper(componentType.Name);
        }

        internal void EnsureTable<TComponent>()
        {
            if (TablesCreated.Contains(typeof(TComponent)))
            {
                return;
            }

            lock (TablesCreated)
            {
                if (TablesCreated.Contains(typeof(TComponent)))
                {
                    return;
                }

                var tableName = GetTableName(typeof(TComponent));
                var columns = GetColumnDefinitions(typeof(TComponent));
                var quotedTable = Dialect.QuoteIdentifier(tableName);
                var idType = Dialect.GetSqlType(typeof(Guid));

                Open();
                using var cmd = GetConnection().CreateCommand();

                if (Dialect is SqlServerDialect)
                {
                    cmd.CommandText =
                        $"IF OBJECT_ID(N'{tableName}', N'U') IS NOT NULL DROP TABLE {quotedTable}; " +
                        $"CREATE TABLE {quotedTable} ({Dialect.QuoteIdentifier("Id")} {idType} NOT NULL PRIMARY KEY, {columns})";
                }
                else
                {
                    cmd.CommandText = $"CREATE TABLE IF NOT EXISTS {quotedTable} ({Dialect.QuoteIdentifier("Id")} {idType} NOT NULL PRIMARY KEY, {columns})";
                }

                cmd.ExecuteNonQuery();

                TablesCreated.Add(typeof(TComponent));
            }
        }

        private string GetColumnDefinitions(Type componentType)
        {
            var properties = componentType.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Where(p => p.CanWrite && p.CanRead);

            var columns = new List<string>();
            foreach (var prop in properties)
            {
                columns.Add($"{Dialect.QuoteIdentifier(prop.Name)} {Dialect.GetSqlType(prop.PropertyType)} NULL");
            }

            return string.Join(", ", columns);
        }

        void ICommitable.Commit()
        {
        }

        internal void ClearTableCreationCache()
        {
            TablesCreated.Clear();
            foreach (var entry in Stores)
            {
                var store = entry.Value;
                var resetMethod = store.GetType().GetMethod("ResetInitialized",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                resetMethod?.Invoke(store, null);
            }
        }

        public void Dispose()
        {
            if (!Disposed)
            {
                if (OwnsConnection && Connection != null)
                {
                    Connection.Dispose();
                }
                Disposed = true;
            }
        }

        private class ComponentTypeCollector : IComponentRegistration
        {
            private HashSet<Type> RegisteredTypes;

            public ComponentTypeCollector(HashSet<Type> registeredTypes)
            {
                this.RegisteredTypes = registeredTypes;
            }

            public void Component<TComponent>() where TComponent : class
            {
                RegisteredTypes.Add(typeof(TComponent));
            }

            public void ValueType<TValueType>() where TValueType : class
            {
            }

            public void Package(IComponentPackage package, params string[] childNamespace)
            {
                package.Register(this);
            }
        }
    }
}
