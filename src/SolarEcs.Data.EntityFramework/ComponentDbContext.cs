using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SolarEcs.Construction;
using SolarEcs.Data.EntityFramework.ComponentTableMappers;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace SolarEcs.Data.EntityFramework
{
    public class ComponentDbContext : DbContext, IComponentCatalog, ICommitable
    {
        private static readonly MethodInfo StoreMethod = typeof(ComponentDbContext).GetMethod(nameof(CreateDbSetStoreGeneric), BindingFlags.NonPublic | BindingFlags.Instance);

        protected ISet<Type> RegisteredComponentTypes { get; private set; }
        protected HashSet<Type> ValueTypes { get; private set; }

        protected List<Tuple<IComponentPackage, IEnumerable<string>>> RegisteredPackages { get; private set; }
        private IComponentTableMapper ComponentTableMapper;
        protected string ConnectionString;
        protected bool UseConnectionString;
        protected DbConnection Connection;

        public ComponentDbContext(DbContextOptions options, IComponentTableMapper componentTableMapper = null)
            : base(options)
        {
            Initialize(componentTableMapper);
        }

        public ComponentDbContext(DbConnection connection, IComponentTableMapper componentTableMapper = null)
            : base()
        {
            this.Connection = connection;
            this.UseConnectionString = false;
            Initialize(componentTableMapper);
        }

        public ComponentDbContext(string nameOrConnectionString, IComponentTableMapper componentTableMapper = null)
            : base()
        {
            this.ConnectionString = nameOrConnectionString;
            this.UseConnectionString = true;
            Initialize(componentTableMapper);
        }

        public ComponentDbContext(IComponentTableMapper componentTableMapper = null)
            : base()
        {
            System.Console.Error.WriteLine("DEBUG ComponentDbContext() parameterless constructor");
            this.ConnectionString = null;
            this.UseConnectionString = true;
            Initialize(componentTableMapper);
        }

        private void Initialize(IComponentTableMapper componentTableMapper)
        {
            this.ComponentTableMapper = componentTableMapper ?? new PrefixComponentTableMapper();
            this.RegisteredComponentTypes = new HashSet<Type>();
            this.ValueTypes = new HashSet<Type>();
            this.RegisteredPackages = new List<Tuple<IComponentPackage, IEnumerable<string>>>();
        }

        public void RegisterComponentPackage(IComponentPackage package, params string[] componentNamespace)
        {
            var registration = new ComponentRegistration(RegisteredComponentTypes, ValueTypes);
            package.Register(registration);
            RegisteredPackages.Add(new Tuple<IComponentPackage, IEnumerable<string>>(package, componentNamespace));
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            if (!optionsBuilder.IsConfigured)
            {
                if (!UseConnectionString && Connection != null)
                {
                    optionsBuilder.UseSqlServer(Connection, o => o.CommandTimeout(600));
                }
                else if (ConnectionString != null)
                {
                    optionsBuilder.UseSqlServer(ConnectionString, o => o.CommandTimeout(600));
                }
            }
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            foreach (var packageNamespace in RegisteredPackages)
            {
                var package = packageNamespace.Item1;
                var componentNamespace = packageNamespace.Item2;

                package.Register(new ComponentModelBuilderRegistration(modelBuilder, ComponentTableMapper, componentNamespace, ValueTypes));
            }

            RegisteredPackages.Clear();
        }

        public IStore Store(Type componentType)
        {
            return (IStore)CreateDbSetStore(componentType);
        }

        private object CreateDbSetStore(Type componentType)
        {
            var method = StoreMethod.MakeGenericMethod(componentType);
            return method.Invoke(this, new object[] { });
        }

        private DbSetStore<TComponent> CreateDbSetStoreGeneric<TComponent>()
            where TComponent : class
        {
            return new DbSetStore<TComponent>(
                Set<EntityWith<TComponent>>(),
                this
            );
        }

        public bool Contains(Type componentType)
        {
            return RegisteredComponentTypes.Contains(componentType);
        }

        public IEnumerable<Type> AvailableComponentTypes
        {
            get { return RegisteredComponentTypes; }
        }

        void ICommitable.Commit()
        {
            SaveChanges();
        }

        private class ComponentRegistration : IComponentRegistration
        {
            private ISet<Type> RegisteredComponentTypes { get; set; }
            private HashSet<Type> ValueTypes { get; set; }

            public ComponentRegistration(ISet<Type> registeredComponentTypes, HashSet<Type> valueTypes)
            {
                this.RegisteredComponentTypes = registeredComponentTypes;
                this.ValueTypes = valueTypes;
            }

            public void Component<TComponent>() where TComponent : class
            {
                RegisteredComponentTypes.Add(typeof(TComponent));
            }

            public void ValueType<TValueType>() where TValueType : class
            {
                ValueTypes.Add(typeof(TValueType));
            }

            public void Package(IComponentPackage package, params string[] childNamespace)
            {
                package.Register(this);
            }
        }

        private class ComponentModelBuilderRegistration : IComponentRegistration
        {
            private ModelBuilder ModelBuilder;
            private IComponentTableMapper ComponentTableMapper;
            private IEnumerable<string> ComponentNamespace;
            private HashSet<Type> ValueTypes;

            public ComponentModelBuilderRegistration(ModelBuilder modelBuilder, IComponentTableMapper componentTableMapper,
                IEnumerable<string> componentNamespace, HashSet<Type> valueTypes)
            {
                this.ModelBuilder = modelBuilder;
                this.ComponentTableMapper = componentTableMapper;
                this.ComponentNamespace = componentNamespace;
                this.ValueTypes = valueTypes;
            }

            public void Component<TComponent>()
                where TComponent : class
            {
                var componentType = typeof(TComponent);
                var entityType = typeof(EntityWith<>).MakeGenericType(componentType);

                var entity = ModelBuilder.Entity(entityType);

                entity.ComplexProperty(componentType, "Component", cb =>
                {
                    cb.HasDiscriminator();
                    ConfigureProperties(componentType, cb);
                });

                ComponentTableMapper.MapComponentToTable(componentType.Name, ComponentNamespace, ModelBuilder, entityType);
            }

            public void ValueType<TValueType>()
                where TValueType : class
            {
            }

            public void Package(IComponentPackage package, params string[] childNamespace)
            {
                var fullChildNamespace = ComponentNamespace.Concat(childNamespace);
                var childRegistration = new ComponentModelBuilderRegistration(ModelBuilder, ComponentTableMapper, fullChildNamespace, ValueTypes);
                package.Register(childRegistration);
            }

            private void ConfigureProperties(Type type, ComplexPropertyBuilder builder)
            {
                foreach (var prop in type.GetProperties())
                {
                    if (prop.PropertyType.IsValueType || prop.PropertyType == typeof(string) || prop.PropertyType == typeof(byte[]))
                    {
                        builder.Property(prop.Name);
                    }
                    else if (ValueTypes.Contains(prop.PropertyType))
                    {
                        var nested = builder.ComplexProperty(prop.PropertyType, prop.Name);
                        nested.HasDiscriminator();
                        ConfigureProperties(prop.PropertyType, nested);
                    }
                }
            }
        }
    }
}
