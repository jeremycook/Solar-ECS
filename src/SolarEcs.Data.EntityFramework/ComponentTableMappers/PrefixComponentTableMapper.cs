using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SolarEcs.Data.EntityFramework.ComponentTableMappers
{
    public class PrefixComponentTableMapper : IComponentTableMapper
    {
        public string NamespaceSeparator { get; private set; }

        public PrefixComponentTableMapper()
        {
            this.NamespaceSeparator = "_";
        }

        public PrefixComponentTableMapper(string namespaceSeparator)
        {
            this.NamespaceSeparator = namespaceSeparator;
        }

        public void MapComponentToTable(string componentName, IEnumerable<string> componentNamespace, ModelBuilder modelBuilder, Type entityType)
        {
            string fullName = string.Join(NamespaceSeparator, componentNamespace.Concat(Enumerable.Repeat(componentName, 1)));
            modelBuilder.Entity(entityType).ToTable(fullName);
        }
    }
}
