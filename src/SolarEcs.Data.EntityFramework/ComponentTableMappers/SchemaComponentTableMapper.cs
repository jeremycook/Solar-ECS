using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SolarEcs.Data.EntityFramework.ComponentTableMappers
{
    public class SchemaComponentTableMapper : IComponentTableMapper
    {
        public string NamespaceSeparator { get; private set; }

        public SchemaComponentTableMapper()
        {
            this.NamespaceSeparator = "_";
        }

        public SchemaComponentTableMapper(string namespaceSeparator)
        {
            this.NamespaceSeparator = namespaceSeparator;
        }

        public void MapComponentToTable(string componentName, IEnumerable<string> componentNamespace, ModelBuilder modelBuilder, Type entityType)
        {
            string schema = PascalToCamelCase(componentNamespace.First());
            string fullName = string.Join(NamespaceSeparator, componentNamespace.Skip(1).Concat(Enumerable.Repeat(componentName, 1)));
            modelBuilder.Entity(entityType).ToTable(fullName, schema);
        }

        private string PascalToCamelCase(string pascalCased)
        {
            if (string.IsNullOrEmpty(pascalCased))
            {
                return pascalCased;
            }
            else
            {
                return string.Format("{0}{1}", pascalCased.ToLower()[0], pascalCased.Substring(1));
            }
        }
    }
}
