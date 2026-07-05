using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace SolarEcs.Data.Sqlil
{
    public class SqlilStore<TComponent> : IStore<TComponent>
        where TComponent : class
    {
        private SqlilCatalog Catalog;
        private string TableName;
        private bool Initialized;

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

            while (reader.Read())
            {
                var entity = ReadEntity(reader);
                results.Add(entity);
            }

            return results;
        }

        /// <summary>
        /// Executes a predicate on component properties at the SQL level.
        /// Supports nested complex-type properties (e.g. m.Min.Value > 5.0).
        /// </summary>
        public List<EntityWith<TComponent>> FilteredQuery(Expression<Func<IKeyWith<Guid, TComponent>, bool>> predicate)
        {
            EnsureInitialized();
            var (whereClause, parameters) = SolarEcs.Data.PredicateSqlTranslator.Translate(predicate);
            var connection = Catalog.GetConnection();
            Catalog.Open();
            var qt = Catalog.SqlDialect.QuoteIdentifier(TableName);

            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT * FROM {qt} WHERE {whereClause}";

            foreach (var kvp in parameters)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = kvp.Key;
                p.Value = kvp.Value;
                cmd.Parameters.Add(p);
            }

            return MaterializeResults(cmd);
        }

        private static List<EntityWith<TComponent>> MaterializeResults(DbCommand cmd)
        {
            using var reader = cmd.ExecuteReader();
            var results = new List<EntityWith<TComponent>>();
            while (reader.Read())
            {
                results.Add(ReadEntity(reader));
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

        internal static TComponent ReadCachedComponent(DbDataReader reader)
        {
            var flat = SolarEcs.Data.ComponentPropertyModel.GetFlattenedProperties(typeof(TComponent));
            return SolarEcs.Data.ComponentPropertyModel.CreateFromFlat<TComponent>(name =>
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
        }

        internal static EntityWith<TComponent> ReadEntity(DbDataReader reader)
        {
            var id = reader.GetGuid(reader.GetOrdinal("Id"));
            var component = ReadCachedComponent(reader);
            return new EntityWith<TComponent>(id, component);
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
