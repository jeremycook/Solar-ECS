using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Reflection;

namespace SolarEcs.Data.Sqlil
{
    public class SqlilStore<TComponent> : IStore<TComponent>
        where TComponent : class
    {
        private SqlilCatalog Catalog;
        private string TableName;
        private bool Initialized;
        private static ConcurrentDictionary<Type, PropertyInfo[]> PropertyCache = new();

        public SqlilStore(SqlilCatalog catalog)
        {
            this.Catalog = catalog;
            this.TableName = catalog.GetTableName(typeof(TComponent));
        }

        private void EnsureInitialized()
        {
            if (!Initialized)
            {
                Catalog.EnsureTable<TComponent>();
                Initialized = true;
            }
        }

        private string Q(string name) => Catalog.SqlDialect.QuoteIdentifier(name);
        private string QuotedTable => Q(TableName);

        public bool Contains(Guid id)
        {
            EnsureInitialized();
            var connection = Catalog.GetConnection();
            Catalog.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(1) FROM {QuotedTable} WHERE {Q("Id")} = @id";

            var param = cmd.CreateParameter();
            param.ParameterName = "id";
            param.Value = id;
            cmd.Parameters.Add(param);

            var count = Convert.ToInt64(cmd.ExecuteScalar());
            return count > 0;
        }

        public IQueryable<IEntityWith<TComponent>> All
        {
            get
            {
                EnsureInitialized();
                return QueryAll().AsQueryable();
            }
        }

        private List<EntityWith<TComponent>> QueryAll()
        {
            var connection = Catalog.GetConnection();
            Catalog.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT * FROM {QuotedTable}";

            using var reader = cmd.ExecuteReader();
            var results = new List<EntityWith<TComponent>>();

            var properties = GetCachedProperties();

            while (reader.Read())
            {
                var id = reader.GetGuid(reader.GetOrdinal("Id"));
                var component = ReadCachedComponent(reader, properties);
                results.Add(new EntityWith<TComponent>(id, component));
            }

            return results;
        }

        public ITransaction<TComponent> CreateTransaction()
        {
            EnsureInitialized();
            return new SqlilTransaction<TComponent>(this);
        }

        internal string InternalTableName => TableName;
        internal SqlilCatalog InternalCatalog => Catalog;

        internal static PropertyInfo[] GetCachedProperties()
        {
            return PropertyCache.GetOrAdd(typeof(TComponent), t =>
                t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .Where(p => p.CanWrite && p.CanRead)
                    .ToArray());
        }

        internal static TComponent ReadCachedComponent(DbDataReader reader, PropertyInfo[] properties)
        {
            var component = (TComponent)Activator.CreateInstance(typeof(TComponent), nonPublic: true);

            foreach (var prop in properties)
            {
                var ordinal = reader.GetOrdinal(prop.Name);
                if (reader.IsDBNull(ordinal)) continue;

                var raw = reader.GetValue(ordinal);
                if (raw == null || raw == DBNull.Value) continue;

                var converted = ConvertCachedValue(raw, prop.PropertyType);
                prop.SetValue(component, converted);
            }

            return component;
        }

        internal static object ConvertCachedValue(object value, Type targetType)
        {
            if (value == null || value == DBNull.Value)
                return null;

            var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;

            if (value.GetType() == underlyingType)
                return value;

            if (underlyingType == typeof(Guid))
                return Guid.Parse(value.ToString());

            if (underlyingType == typeof(DateOnly))
                return DateOnly.Parse(value.ToString());

            if (underlyingType == typeof(DateTime))
            {
                var dt = Convert.ToDateTime(value);
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            }

            return Convert.ChangeType(value, underlyingType);
        }

        internal void ResetInitialized()
        {
            Initialized = false;
        }

        public override string ToString()
        {
            return $"SqlilStore<{typeof(TComponent).Name}> (table: {TableName})";
        }
    }
}
