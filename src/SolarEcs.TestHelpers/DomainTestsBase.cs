using Fusic;
using Fusic.BuildStrategies;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SolarEcs.Construction;
using SolarEcs.Data.EntityFramework;
using SolarEcs.Data.Memory;
using SolarEcs.Fusic;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SolarEcs.TestHelpers
{
    public abstract class DomainTestsBase : IRegisterImplementations
    {
        protected IPurgeableComponentCatalog Catalog { get; private set; }
        protected ITypeService TypeService { get; private set; }
        protected IFusicContainer Container { get; private set; }
        protected SolarBuildStrategies BuildStrategies { get; private set; }

        private SandboxComponentDbContext Db;

        private Action<IComponentPackage> RegisterComponentPackage;
        private List<IComponentPackage> ComponentPackages;

        protected DomainTestsBase()
        {
            this.TypeService = new TypeService();
            this.ComponentPackages = new List<IComponentPackage>();

            InitializeContainer();
            UseMemoryPersistence();
        }

        protected void UseMemoryPersistence()
        {
            var catalog = new MemoryComponentCatalog();

            this.Catalog = catalog;
            this.RegisterComponentPackage = catalog.RegisterComponentPackage;

            RegisterPackages();
        }

        protected void UseEntityFrameworkPersistence()
        {
            Db = CreateDbContext();

            this.Catalog = Db;
            this.RegisterComponentPackage = pkg => Db.RegisterComponentPackage(pkg);

            RegisterPackages();
            Db.Database.EnsureCreated();
            Db.ChangeTracker.AutoDetectChangesEnabled = false;
        }

        private void RegisterPackages()
        {
            ComponentPackages.ForEach(package => RegisterComponentPackage(package));
        }

        protected abstract SandboxComponentDbContext CreateDbContext();

        private void InitializeContainer()
        {
            this.BuildStrategies = new SolarBuildStrategies(() => Catalog, TypeService);

            BuildStrategies.AddInstance(new AllImplementationsBuildStrategy(o => o.IsAbstract));

            RegisterDependencies(BuildStrategies);

            this.Container = BuildStrategies.ToContainer();
        }

        protected virtual void RegisterDependencies(IRegisterImplementations register)
        {
        }

        protected IStore<TComponent> Store<TComponent>()
        {
            VerifyComponentTypeIsRegistered<TComponent>();
            return Build<IStore<TComponent>>();
        }

        protected void Assign<TComponent>(Guid entity, TComponent component)
        {
            VerifyComponentTypeIsRegistered<TComponent>();
            Store<TComponent>().AssignCommit(entity, component);
        }

        protected Guid Add<TComponent>(TComponent newComponent)
        {
            VerifyComponentTypeIsRegistered<TComponent>();
            return Store<TComponent>().AddCommit(newComponent);
        }

        private void VerifyComponentTypeIsRegistered<TComponent>()
        {
            if (!Catalog.Contains<TComponent>())
            {
                throw new InvalidOperationException(
                    string.Format("Type '{0}' is not registered as a component within this test class.", typeof(TComponent)));
            }
        }

        protected Lazy<T> Lazy<T>(Func<T> factory)
        {
            return new Lazy<T>(factory);
        }

        protected T Build<T>()
        {
            T result = Container.Build<T>();
            if (result == null)
            {
                throw new BuildException(string.Format("Could not build type '{0}' or one of its dependencies.", typeof(T)));
            }

            return result;
        }

        protected IQueryPlan<T> Query<T>()
        {
            return Build<IQueryPlan<T>>();
        }

        protected void AddComponentPackage(IComponentPackage package)
        {
            ComponentPackages.Add(package);
            RegisterPackages();
        }

        public void RegisterFactoryMethod(Type requestedType, Func<IBuildSession, object> factoryMethod)
        {
            BuildStrategies.RegisterFactoryMethod(requestedType, factoryMethod);
        }

        protected void AssertThrows<TException>(Action action)
            where TException : Exception
        {
            bool thrown = false;
            try
            {
                action();
            }
            catch (TException)
            {
                thrown = true;
            }

            if (!thrown)
            {
                throw new AssertFailedException($"An exception of type {typeof(TException)} was expected, but not thrown.");
            }
        }
    }
}
