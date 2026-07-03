using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace SolarEcs.Data.EntityFramework
{
    public class SandboxComponentDbContext : ComponentDbContext, IPurgeableComponentCatalog
    {
        private static readonly MethodInfo SetMethod = typeof(DbContext).GetMethod("Set", Type.EmptyTypes);

        public SandboxComponentDbContext(DbContextOptions options, IComponentTableMapper componentTableMapper = null)
            : base(options, componentTableMapper)
        { }

        public SandboxComponentDbContext(string nameOrConnectionString, IComponentTableMapper componentTableMapper = null)
            : base(nameOrConnectionString, componentTableMapper)
        { }

        public SandboxComponentDbContext(DbConnection connection, IComponentTableMapper componentTableMapper = null)
            : base(connection, componentTableMapper)
        { }

        public SandboxComponentDbContext(IComponentTableMapper componentTableMapper = null)
            : base(componentTableMapper)
        { }

        public void PermanentlyDestroyAllData()
        {
            foreach (var componentType in RegisteredComponentTypes)
            {
                var persistedType = typeof(EntityWith<>).MakeGenericType(componentType);
                var set = (System.Collections.IEnumerable)SetMethod.MakeGenericMethod(persistedType).Invoke(this, null);
                RemoveRange(set.Cast<object>());
            }

            SaveChanges();
        }
    }
}
