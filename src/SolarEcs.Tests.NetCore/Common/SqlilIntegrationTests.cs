using Microsoft.VisualStudio.TestTools.UnitTesting;
using SolarEcs.Common.Engineering.Measurements;
using SolarEcs.Common.Identification;
using SolarEcs.Construction;
using SolarEcs.Data.Sqlil;
using System;
using System.Linq;

namespace SolarEcs.Tests.NetCore
{
    [TestClass]
    public class SqlilIntegrationTests : SolarTestsBase
    {
        private static Lazy<bool> _sqlServerAvailable = new Lazy<bool>(() =>
        {
            try
            {
                using var conn = new Microsoft.Data.SqlClient.SqlConnection(SqlServerConnectionString);
                conn.Open();
                return true;
            }
            catch
            {
                return false;
            }
        });

        private static string SqlServerConnectionString =>
            "Server=localhost,1433;Database=SolarTests;User Id=sa;Password=SolarTest1!;TrustServerCertificate=True;";

        private static bool SqlServerAvailable => _sqlServerAvailable.Value;

        public SqlilIntegrationTests()
        {
        }

        [TestMethod]
        public void SqlilSqlite_CanCreateStore()
        {
            UseSqlilPersistence();

            var colorado = Guid.NewGuid();
            Assign(colorado, new StaticName("Colorado"));

            Assert.IsTrue(Store<StaticName>().Contains(colorado));
            Assert.AreEqual("Colorado", Store<StaticName>().For(colorado).Name);
        }

        [TestMethod]
        public void SqlilSqlite_CanAssignAndQueryMultiple()
        {
            UseSqlilPersistence();

            var id1 = Add(new StaticName("Alice"));
            var id2 = Add(new StaticName("Bob"));

            var allNames = Store<StaticName>().All.ToList();
            Assert.AreEqual(2, allNames.Count);
            Assert.IsTrue(allNames.Any(n => n.Component.Name == "Alice"));
            Assert.IsTrue(allNames.Any(n => n.Component.Name == "Bob"));
        }

        [TestMethod]
        public void SqlilSqlite_CanUnassign()
        {
            UseSqlilPersistence();

            var id = Add(new StaticName("Temp"));
            Assert.IsTrue(Store<StaticName>().Contains(id));

            Store<StaticName>().UnassignCommit(id);
            Assert.IsFalse(Store<StaticName>().Contains(id));
        }

        [TestMethod]
        public void SqlilSqlite_CanUpdateComponent()
        {
            UseSqlilPersistence();

            var id = Add(new StaticName("Original"));
            Assert.AreEqual("Original", Store<StaticName>().For(id).Name);

            Store<StaticName>().AssignCommit(id, new StaticName("Updated"));
            Assert.AreEqual("Updated", Store<StaticName>().For(id).Name);
        }

        [TestMethod]
        public void SqlilSqlite_QueryPlanExecutes()
        {
            UseSqlilPersistence();

            Add(new StaticName("Apple"));
            Add(new StaticName("Banana"));
            Add(new StaticName("Cherry"));

            var result = Query<StaticName>().Execute(id => true).ToList();
            Assert.AreEqual(3, result.Count);
        }

        [TestMethod]
        public void SqlilSqlite_RecipeTransactionCommits()
        {
            UseSqlilPersistence();

            var id = Guid.NewGuid();
            var recipe = Store<StaticName>().ToRecipe();

            var tx = recipe.CreateTransaction();
            tx.Assign(id, new StaticName("TransactionTest"));
            tx.Commit();

            Assert.IsTrue(Store<StaticName>().Contains(id));
            Assert.AreEqual("TransactionTest", Store<StaticName>().For(id).Name);
        }

        [TestMethod]
        public void SqlilSqlite_PermanentlyDestroyAllData()
        {
            UseSqlilPersistence();

            Add(new StaticName("Data1"));
            Add(new StaticName("Data2"));

            Assert.AreEqual(2, Store<StaticName>().All.Count());

            ((IPurgeableComponentCatalog)Catalog).PermanentlyDestroyAllData();

            Assert.AreEqual(0, Store<StaticName>().All.Count());
        }

        [TestMethod]
        public void SqlilSqlite_CompositeNameWithText()
        {
            UseSqlilPersistence();

            var id = Guid.NewGuid();
            Assign(id, new StaticName("Composite"));
            Assign(id, new StaticText("Composite text"));

            Assert.AreEqual("Composite", Store<StaticName>().For(id).Name);
            Assert.AreEqual("Composite text", Store<StaticText>().For(id).Text);
        }

        [TestMethod]
        public void SqlilSqlServer_CanCreateStore()
        {
            if (!SqlServerAvailable) Assert.Inconclusive("SQL Server not available");

            UseSqlilPersistence(SqlServerConnectionString, new SqlServerDialect());

            var colorado = Guid.NewGuid();
            Assign(colorado, new StaticName("Colorado"));

            Assert.IsTrue(Store<StaticName>().Contains(colorado));
            Assert.AreEqual("Colorado", Store<StaticName>().For(colorado).Name);
        }

        [TestMethod]
        public void SqlilSqlServer_CanAssignAndQueryMultiple()
        {
            if (!SqlServerAvailable) Assert.Inconclusive("SQL Server not available");

            UseSqlilPersistence(SqlServerConnectionString, new SqlServerDialect());

            ((IPurgeableComponentCatalog)Catalog).PermanentlyDestroyAllData();

            var id1 = Add(new StaticName("Alice"));
            var id2 = Add(new StaticName("Bob"));

            var allNames = Store<StaticName>().All.ToList();
            Assert.AreEqual(2, allNames.Count);
            Assert.IsTrue(allNames.Any(n => n.Component.Name == "Alice"));
            Assert.IsTrue(allNames.Any(n => n.Component.Name == "Bob"));
        }

        [TestMethod]
        public void SqlilSqlServer_CanUnassign()
        {
            if (!SqlServerAvailable) Assert.Inconclusive("SQL Server not available");

            UseSqlilPersistence(SqlServerConnectionString, new SqlServerDialect());

            ((IPurgeableComponentCatalog)Catalog).PermanentlyDestroyAllData();

            var id = Add(new StaticName("Temp"));
            Assert.IsTrue(Store<StaticName>().Contains(id));

            Store<StaticName>().UnassignCommit(id);
            Assert.IsFalse(Store<StaticName>().Contains(id));
        }

        [TestMethod]
        public void SqlilSqlServer_CanUpdateComponent()
        {
            if (!SqlServerAvailable) Assert.Inconclusive("SQL Server not available");

            UseSqlilPersistence(SqlServerConnectionString, new SqlServerDialect());

            ((IPurgeableComponentCatalog)Catalog).PermanentlyDestroyAllData();

            var id = Add(new StaticName("Original"));
            Assert.AreEqual("Original", Store<StaticName>().For(id).Name);

            Store<StaticName>().AssignCommit(id, new StaticName("Updated"));
            Assert.AreEqual("Updated", Store<StaticName>().For(id).Name);
        }

        [TestMethod]
        public void SqlilSqlite_ComplexTypeFlattening()
        {
            UseSqlilPersistence();

            RegisterTestComponent<RangeMeasurement>();

            var minUom = Guid.NewGuid();
            var maxUom = Guid.NewGuid();
            var id = Guid.NewGuid();

            Assign(id, new RangeMeasurement(
                min: new Measurement(10.5, minUom),
                max: new Measurement(20.3, maxUom)
            ));

            var stored = Store<RangeMeasurement>().For(id);
            Assert.IsNotNull(stored);
            Assert.AreEqual(10.5, stored.Min.Value);
            Assert.AreEqual(minUom, stored.Min.UnitOfMeasure);
            Assert.AreEqual(20.3, stored.Max.Value);
            Assert.AreEqual(maxUom, stored.Max.UnitOfMeasure);
        }

        [TestMethod]
        public void SqlilSqlite_ComplexTypeNullNested()
        {
            UseSqlilPersistence();

            RegisterTestComponent<RangeMeasurement>();

            var id = Guid.NewGuid();

            Assign(id, new RangeMeasurement(
                min: new Measurement(null, null),
                max: new Measurement(42.0, null)
            ));

            var stored = Store<RangeMeasurement>().For(id);
            Assert.IsNotNull(stored);
            Assert.IsNull(stored.Min, "Min should be null when all its sub-properties are null");
            Assert.IsNotNull(stored.Max, "Max should be non-null because Max.Value = 42.0");
            Assert.AreEqual(42.0, stored.Max.Value);
            Assert.IsNull(stored.Max.UnitOfMeasure);
        }

        [TestMethod]
        public void SqlilSqlServer_ComplexTypeFlattening()
        {
            if (!SqlServerAvailable) Assert.Inconclusive("SQL Server not available");

            UseSqlilPersistence(SqlServerConnectionString, new SqlServerDialect());

            ((IPurgeableComponentCatalog)Catalog).PermanentlyDestroyAllData();

            RegisterTestComponent<RangeMeasurement>();

            var minUom = Guid.NewGuid();
            var maxUom = Guid.NewGuid();
            var id = Guid.NewGuid();

            Assign(id, new RangeMeasurement(
                min: new Measurement(7.5, minUom),
                max: new Measurement(14.9, maxUom)
            ));

            var stored = Store<RangeMeasurement>().For(id);
            Assert.IsNotNull(stored);
            Assert.AreEqual(7.5, stored.Min.Value);
            Assert.AreEqual(minUom, stored.Min.UnitOfMeasure);
            Assert.AreEqual(14.9, stored.Max.Value);
            Assert.AreEqual(maxUom, stored.Max.UnitOfMeasure);
        }

        private void RegisterTestComponent<TComponent>() where TComponent : class
        {
            AddComponentPackage(new ComponentPackage<TComponent>());
        }

        private class ComponentPackage<TComponent> : IComponentPackage where TComponent : class
        {
            public void Register(IComponentRegistration register)
            {
                register.Component<TComponent>();
            }
        }
    }

    public class RangeMeasurement
    {
        public Measurement Min { get; private set; }
        public Measurement Max { get; private set; }

        public RangeMeasurement(Measurement min, Measurement max)
        {
            Min = min;
            Max = max;
        }

        private RangeMeasurement() { }
    }
}
