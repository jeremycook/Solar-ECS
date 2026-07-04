using SolarEcs.Construction;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;

namespace SolarEcs.Data.Sqlil
{
    public class SqlilCatalog : IComponentCatalog, ICommitable, IDisposable
    {
        private DbConnection Connection;
        private ConcurrentDictionary<Type, object> Stores;
        private HashSet<Type> RegisteredComponentTypes;
        private HashSet<Type> TablesCreated;
        private Func<string, string> TableNameMapper;
        private bool OwnsConnection;
        private bool Disposed;

        public SqlilCatalog(DbConnection connection, Func<string, string> tableNameMapper = null)
        {
            this.Connection = connection;
            this.Stores = new ConcurrentDictionary<Type, object>();
            this.RegisteredComponentTypes = new HashSet<Type>();
            this.TablesCreated = new HashSet<Type>();
            this.TableNameMapper = tableNameMapper ?? (name => name);
            this.OwnsConnection = false;
        }

        public SqlilCatalog(string connectionString, Func<string, string> tableNameMapper = null)
        {
            this.Connection = CreateConnection(connectionString);
            this.Stores = new ConcurrentDictionary<Type, object>();
            this.RegisteredComponentTypes = new HashSet<Type>();
            this.TablesCreated = new HashSet<Type>();
            this.TableNameMapper = tableNameMapper ?? (name => name);
            this.OwnsConnection = true;
        }

        private static DbConnection CreateConnection(string connectionString)
        {
            return new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
        }

        public DbConnection GetConnection()
        {
            return Connection;
        }

        public void Open()
        {
            if (Connection.State != ConnectionState.Open)
            {
                Connection.Open();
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

                var sql = $"CREATE TABLE IF NOT EXISTS [{tableName}] (Id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY, {columns})";

                Open();
                using var cmd = Connection.CreateCommand();
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();

                TablesCreated.Add(typeof(TComponent));
            }
        }

        private static string GetColumnDefinitions(Type componentType)
        {
            var properties = componentType.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Where(p => p.CanWrite && p.CanRead);

            var columns = new List<string>();
            foreach (var prop in properties)
            {
                columns.Add($"[{prop.Name}] {GetSqlType(prop.PropertyType)} NULL");
            }

            return string.Join(", ", columns);
        }

        internal static string GetSqlType(Type type)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
            {
                return GetSqlType(type.GetGenericArguments()[0]);
            }

            if (type == typeof(string))
                return "NVARCHAR(MAX)";
            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte))
                return "INTEGER";
            if (type == typeof(double) || type == typeof(float) || type == typeof(decimal))
                return "REAL";
            if (type == typeof(bool))
                return "BIT";
            if (type == typeof(Guid))
                return "UNIQUEIDENTIFIER";
            if (type == typeof(DateTime) || type == typeof(DateOnly))
                return "DATETIME2";
            if (type == typeof(byte[]))
                return "VARBINARY(MAX)";

            return "NVARCHAR(MAX)";
        }

        void ICommitable.Commit()
        {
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
