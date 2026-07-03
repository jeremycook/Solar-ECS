using Microsoft.EntityFrameworkCore;
using SolarEcs.Transactions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading.Tasks;

namespace SolarEcs.Data.EntityFramework
{
    public class DbSetStore<TComponent> : IStore<TComponent>
        where TComponent : class
    {
        private DbSet<EntityWith<TComponent>> DbSet;
        private ICommitable Commitable;

        public DbSetStore(DbSet<EntityWith<TComponent>> dbSet, ICommitable commitable)
        {
            this.DbSet = dbSet;
            this.Commitable = commitable;
        }

        public bool Contains(Guid id)
        {
            return DbSet.Find(id) != null;
        }

        public IQueryable<IEntityWith<TComponent>> All
        {
            get
            {
                return DbSet.AsNoTracking();
            }
        }

        public ITransaction<TComponent> CreateTransaction()
        {
            return new DbSetTransaction<TComponent>(DbSet, this.ToQueryPlan(), Commitable);
        }
    }
}
