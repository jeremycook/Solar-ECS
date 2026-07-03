using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SolarEcs.Common.Engineering.Measurements;
using SolarEcs.Construction;
using SolarEcs.Data.EntityFramework;
using SolarEcs.Data.EntityFramework.ComponentTableMappers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SolarEcs.Tests.NetCore
{
    public class DimensionsComponent
    {
        public Measurement Length { get; set; }
        public Measurement Weight { get; set; }
    }

    public class DimensionsComponentPackage : IComponentPackage
    {
        public void Register(IComponentRegistration register)
        {
            register.Component<DimensionsComponent>();
        }
    }

    [TestClass]
    public class ComplexTypeTests : SolarTestsBase
    {
        public ComplexTypeTests()
        {
            AddComponentPackage(new DimensionsComponentPackage());
            UseEntityFrameworkPersistence();
        }

        [TestMethod]
        public void NestedComplexTypeRoundTrips()
        {
            var unitId = Guid.NewGuid();
            var entityId = Add(new DimensionsComponent
            {
                Length = new Measurement(10.5, unitId),
                Weight = new Measurement(200.0, unitId)
            });

            var stored = Store<DimensionsComponent>().For(entityId);
            Assert.AreEqual(10.5, stored.Length.Value);
            Assert.AreEqual(unitId, stored.Length.UnitOfMeasure);
            Assert.AreEqual(200.0, stored.Weight.Value);
            Assert.AreEqual(unitId, stored.Weight.UnitOfMeasure);
        }
    }
}
