using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SolarEcs.Data.EntityFramework
{
    public interface IComponentTableMapper
    {
        void MapComponentToTable(string componentName, IEnumerable<string> componentNamespace, ModelBuilder modelBuilder, Type entityType);
    }
}
