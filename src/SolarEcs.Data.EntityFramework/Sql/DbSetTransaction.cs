using Microsoft.EntityFrameworkCore;
using SolarEcs.Transactions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SolarEcs.Data.EntityFramework
{
    public class DbSetTransaction<TComponent> : CachingComponentTransactionBase<TComponent>
        where TComponent : class
    {
        private DbSet<EntityWith<TComponent>> DbSet;
        private ICommitable Commitable;

        public DbSetTransaction(DbSet<EntityWith<TComponent>> dbSet, IQueryPlan<TComponent> existingModels, ICommitable commitable)
            : base(existingModels)
        {
            DbSet = dbSet;
            Commitable = commitable;
        }

        protected override IEnumerable<ICommitable> Apply(IEnumerable<IKeyWith<Guid, TComponent>> assignments, IEnumerable<Guid> unassignments)
        {
            foreach (var assignment in assignments)
            {
                var existing = DbSet.Find(assignment.Key);
                if (existing != null)
                {
                    DbSet.Remove(existing);
                }

                var persisted = new EntityWith<TComponent>
                {
                    Id = assignment.Key,
                    Component = assignment.Model
                };

                DbSet.Add(persisted);
            }

            foreach (var id in unassignments)
            {
                var existing = DbSet.Find(id);

                if (existing != null)
                {
                    DbSet.Remove(existing);
                }
            }

            yield return Commitable;
        }
    }
}
