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

        public bool Contains(Guid id)
        {
            EnsureInitialized();
            var connection = Catalog.GetConnection();
            Catalog.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(1) FROM [{TableName}] WHERE Id = @id";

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
            cmd.CommandText = $"SELECT * FROM [{TableName}]";

            using var reader = cmd.ExecuteReader();
            var results = new List<EntityWith<TComponent>>();

            var properties = GetCachedProperties();

            while (reader.Read())
            {
                var id = reader.GetGuid(reader.GetOrdinal("Id"));
                var component = ReadComponent(reader, properties);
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

        private static PropertyInfo[] GetCachedProperties()
        {
            return PropertyCache.GetOrAdd(typeof(TComponent), t =>
                t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.CanWrite && p.CanRead)
                    .ToArray());
        }

        private static TComponent ReadComponent(DbDataReader reader, PropertyInfo[] properties)
        {
            var component = Activator.CreateInstance<TComponent>();

            foreach (var prop in properties)
            {
                var ordinal = reader.GetOrdinal(prop.Name);
                var value = reader.IsDBNull(ordinal) ? null : reader.GetValue(ordinal);

                if (value != null && value != DBNull.Value)
                {
                    var converted = ConvertValue(value, prop.PropertyType);
                    prop.SetValue(component, converted);
                }
            }

            return component;
        }

        private static object ConvertValue(object value, Type targetType)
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

        public override string ToString()
        {
            return $"SqlilStore<{typeof(TComponent).Name}> (table: {TableName})";
        }
    }

    internal readonly struct ComponentRecord<T>
    {
        public Guid Id { get; }
        public T Component { get; }

        public ComponentRecord(Guid id, T component)
        {
            Id = id;
            Component = component;
        }
    }
}
