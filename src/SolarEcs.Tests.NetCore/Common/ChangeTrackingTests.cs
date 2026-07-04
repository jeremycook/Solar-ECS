using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SolarEcs.Common.ChangeTracking;
using SolarEcs.Common.Identification;
using Fusic;

namespace SolarEcs.Tests.NetCore
{
    [TestClass]
    public class ChangeTrackingTests : SolarTestsBase
    {
        protected override void RegisterDependencies(IRegisterImplementations register)
        {
            register.RegisterInstance<IDataAgent>(new CurrentAgentMan());
        }

        [TestMethod]
        public void CanOperateNormallyWithoutTrackChanges()
        {
            Assert.IsFalse(Store<EntityCreationEvent>().All.Any());
            Assert.IsFalse(Store<EntityModificationEvent>().All.Any());

            var colorado = Guid.NewGuid();

            Assign(colorado, new StaticName("Colorado"));
            Assign(colorado, new StaticText("Obviously the best state"));

            Assert.IsFalse(Store<EntityCreationEvent>().All.Any());
            Assert.IsFalse(Store<EntityModificationEvent>().All.Any());

            Assert.AreEqual("Colorado", Store<StaticName>().For(colorado).Name);
        }


        [TestMethod]
        public void CanTrackChanges()
        {
            Assert.IsFalse(Store<EntityChangeEvent>().All.Any());

            var colorado = Guid.NewGuid();

            var trackingSystem = Build<IChangeTrackingSystem>();
            var trackedRecipe = trackingSystem.AttachTo(Store<StaticName>().ToRecipe());

            trackedRecipe.AssignCommit(colorado, new StaticName("Colorado"));
            Store<StaticText>().AssignCommit(colorado, new StaticText("Obviously the best state"));

            Assert.AreEqual(1, Store<EntityChangeEvent>().Components().Count());

            var changeEvent = Store<EntityChangeEvent>().Components().First();

            Assert.AreEqual(colorado, changeEvent.Entity);
            Assert.AreEqual(CurrentAgentMan.CurrentAgent, changeEvent.ModifyingAgent);
            Assert.AreEqual(DateTime.Now.Date, changeEvent.ModificationDate.Date);

            Assert.AreEqual("Colorado", Store<StaticName>().For(colorado).Name);
        }

        internal class CurrentAgentMan : IDataAgent
        {
            public static readonly Guid CurrentAgent = Guid.NewGuid();

            public Guid Id
            {
                get
                {
                    return CurrentAgent;
                }
            }
        }
    }
}
