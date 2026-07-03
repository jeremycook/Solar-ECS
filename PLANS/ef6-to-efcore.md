# Replace EF6 with EF Core

## Overview

| | Current (EF6) | Target (EF Core) |
|---|---|---|
| **Entity type** | Dynamic proxy per component via `PersistenceTypeLibrary` | `EntityWith<TComponent>` directly (closed generic) |
| **Bulk upload** | Custom `SqlBulkCopy` in `SqlBulkTransaction` | EF Core native batching (`AddRange` + `SaveChanges`) |
| **Model builder** | `DbModelBuilder` + `ComplexType<T>()` | `ModelBuilder` + `ComplexProperty()` |
| **Store generics** | `DbSetStore<TPersisted, TComponent>` (two type params) | `DbSetStore<TComponent>` (single type param) |
| **Test DB init** | `Database.SetInitializer(new DropCreateDatabaseAlways<...>())` | `EnsureDeleted()` + `EnsureCreated()` |

## Files to delete (10)

| File | Reason |
|---|---|
| `src/SolarEcs.Data.EntityFramework/IPersistenceTypeLibrary.cs` | `EntityWith<TComponent>` replaces dynamic proxies |
| `src/SolarEcs.Data.EntityFramework/PersistenceTypeLibrary.cs` | Same |
| `src/SolarEcs.Data.EntityFramework/Sql/ISolarSqlSettings.cs` | Timeout/batch config via `OnConfiguring` instead |
| `src/SolarEcs.Data.EntityFramework/Sql/StandardSolarSqlSettings.cs` | Same |
| `src/SolarEcs.Data.EntityFramework/Sql/SqlDatabaseMode.cs` | Only used by `ISolarSqlSettings`, `SqlBulkTransaction`, and `DomainTestsBase` — all removed |
| `src/SolarEcs.Data.EntityFramework/Sql/SqlBulkTransaction.cs` | Bulk upload removed (use EF Core native batching) |
| `src/SolarEcs.Data.EntityFramework/Sql/SharedSqlContext.cs` | Same |
| `src/SolarEcs.Data.EntityFramework/Sql/SqlTransactionCommitable.cs` | Same |
| `src/SolarEcs.Data.EntityFramework/Sql/SqlColumn.cs` | Same |
| `src/SolarEcs.Data.EntityFramework/PersistedTypeColumnNameMapper.cs` | Column renaming inlined in `OnModelCreating` |

## Implementation order

Execute in this sequence to minimize broken intermediate states:

| Step | Action | Rationale |
|------|--------|-----------|
| **1** | Delete all 10 files listed above | Remove stale code before any other changes to avoid compile errors from types whose signatures are about to change |
| **2** | Swap package references in `SolarEcs.Data.EntityFramework.csproj` (section 1) and `SolarEcs.Tests.NetCore.csproj` (section 2) | EF Core packages must be available before referencing EF Core types |
| **3** | Rewrite `ComponentDbContext.cs` (section 3) | Core file — everything else depends on it. Includes constructors, `OnModelCreating` with recursive `ComplexProperty`, `Store()` with table name dictionary, `OnConfiguring`, using directives |
| **4** | Update `IComponentTableMapper.cs` (section 7) and implementations `PrefixComponentTableMapper.cs` / `SchemaComponentTableMapper.cs` (section 8) | Interface change needed before `DbSetStore` is updated (table name dictionary depends on matching mapper logic) |
| **5** | Rewrite `DbSetTransaction.cs` (section 5) | Must compile before `DbSetStore` references it |
| **6** | Rewrite `DbSetStore.cs` (section 4) | References `DbSetTransaction`, so do after step 5 |
| **7** | Update `SandboxComponentDbContext.cs` (section 6) | Depends on `ComponentDbContext` changes from step 3 |
| **8** | Update `DomainTestsBase.cs` (section 9) | Test infrastructure — depends on `SandboxComponentDbContext` and `ComponentDbContext` |
| **9** | Update `SolarTestsBase.cs` (section 10) | Test base — depends on `DomainTestsBase` |
| **10** | Create `ComplexTypeTests.cs` (section 12) | New test — validate nested complex type round-trip after all infrastructure is in place |
| **11** | Build the solution | `dotnet build src/SolarCore.sln`. Fix any compilation errors. |
| **12** | Run tests | `dotnet test src/SolarEcs.Tests.NetCore/SolarEcs.Tests.NetCore.csproj --no-build`. All existing tests should pass against in-memory persistence. `ComplexTypeTests` validates the EF Core persistence path. |
| **13** | Uncomment `UseEntityFrameworkPersistence()` in existing test classes (`EntityManagementTests`, `UnitOfMeasureTests`, `ListTests`) | Enable EF-backed test coverage once everything works |

## Files to modify

### 1. `SolarEcs.Data.EntityFramework.csproj`

Swap package references:

```xml
<!-- Remove -->
<PackageReference Include="EntityFramework" Version="6.4.4" />

<!-- Add -->
<PackageReference Include="Microsoft.EntityFrameworkCore" Version="10.0.0" />
<PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="10.0.0" />
```

### 2. `SolarEcs.Tests.NetCore.csproj`

Remove direct EF6 package ref (comes transitively now):

```xml
<!-- Remove -->
<PackageReference Include="EntityFramework" Version="6.4.4" />
```

### 3. `ComponentDbContext.cs`

The core rewrite. This class is currently `DbContext + IComponentCatalog + ICommitable`.

**Constructor changes:**
- Remove `IPersistenceTypeLibrary` parameter (all 5 constructors)
- Remove `ISolarSqlSettings` parameter (all 5 constructors)
- Accept `IComponentTableMapper` (keep, defaults to `PrefixComponentTableMapper` when null)
- EF Core constructors reduced to these variants:

```csharp
// EF Core connection — connection string + mapper
public ComponentDbContext(string nameOrConnectionString, IComponentTableMapper componentTableMapper = null)

// EF Core connection — DbConnection + mapper
public ComponentDbContext(DbConnection connection, IComponentTableMapper componentTableMapper = null)

// Parameterless (relies on OnConfiguring for connection string/provider)
public ComponentDbContext(IComponentTableMapper componentTableMapper = null)
```

- `CommandTimeout` is set in `OnConfiguring` via `optionsBuilder.UseSqlServer(connectionString, o => o.CommandTimeout(600))`.
- Provider selection and connection string must be configured in `OnConfiguring` — the constructor no longer passes them to `base()` as EF6 did. Each derived type specifies its own connection string and provider via `OnConfiguring` or receives `DbContextOptions`.

**`OnModelCreating` changes (EF6 → EF Core):**

| EF6 | EF Core |
|---|---|
| `DbModelBuilder` | `ModelBuilder` |
| `DbModelBuilder.ComplexType<TComponent>()` (registers `TComponent` as a reusable complex type) | `entity.ComplexProperty("Component", componentType, cb => { ... })` (declares the `Component` property on the entity as a complex type — EF Core automatically recognizes the CLR type as a complex type from this declaration) |
| `DbModelBuilder.Entity<TPersisted>()` | `modelBuilder.Entity(typeof(EntityWith<>).MakeGenericType(componentType))` |
| Table mapping via `IComponentTableMapper.MapComponentToTable<TPersisted>(...)` | Same but pass `Type entityType` instead of generic param. Table name must also be captured into a `Dictionary<Type, string>` (componentType → tableName) for use by `Store()`. See `IComponentTableMapper` section below for the interface change needed. |
| Column mapping via `PersistedTypeColumnNameMapper<TPersisted>` (130 lines, recursively walks properties, handles `string`, `byte[]`, `DbGeography`, `DbGeometry` as special cases) | Inlined via **recursive** `ComplexProperty` calls in `OnModelCreating`. Track value types in a `HashSet<Type> ValueTypes` (populated from `register.ValueType<T>()` calls). In the `Component` complex property callback, iterate the component's properties: **leaf types** → `cb.Property(prop.Name).HasColumnName(prop.Name)`; **complex/value types** → recursively call `ConfigureComplexProperties(prop.PropertyType, cb.ComplexProperty(prop.Name, prop.PropertyType))`. See "Nested complex type handling" below for the recursive helper. This preserves EF6 column naming (`Length_Value`, not `Component_Length_Value`). |
| `System.Data.Entity.Spatial.DbGeography` / `DbGeometry` special-casing | **Removed.** If any component uses spatial types, they must migrate to `NetTopologySuite.Geometries` + `optionsBuilder.UseSqlServer(o => o.UseNetTopologySuite())`. The plan assumes no components use spatial types (the spatial entries in `PersistedTypeColumnNameMapper` were forward-looking). |

**`OnConfiguring` changes:**
- EF6: config set in `Initialize()` (`Configuration.AutoDetectChangesEnabled = false`, `Configuration.ProxyCreationEnabled = false`, `Database.CommandTimeout = SqlSettings.CommandTimeout`)
- EF Core mapping:
  - `Configuration.AutoDetectChangesEnabled = false` → `ChangeTracker.AutoDetectChangesEnabled = false` (set in constructor)
  - `Configuration.ProxyCreationEnabled = false` → **no equivalent needed** — EF Core does not create change-tracking proxies by default; lazy loading is opt-in via `UseLazyLoadingProxies()`, which is not used here
  - `Database.CommandTimeout` → `optionsBuilder.UseSqlServer(connectionString, o => o.CommandTimeout(timeoutInSeconds))`
- Since the provider AND connection string must both be configured in EF Core (unlike EF6), `OnConfiguring` is the critical path for setting up the database connection. If using the `string nameOrConnectionString` constructor, `OnConfiguring` calls `optionsBuilder.UseSqlServer(nameOrConnectionString, o => o.CommandTimeout(600))`.

**`Store(Type)` changes:**
- Remove `PersistenceTypeLibrary.GetPersistedType(componentType)` — entity type is always `typeof(EntityWith<>).MakeGenericType(componentType)`
- Remove `GetTableName<T>()` metadata parsing (`ObjectContext` + `CreateObjectSet<T>().ToTraceString()` — EF6-only API)
- Compute table name from `IComponentTableMapper` during model building and store in a `Dictionary<Type, string>` (componentType → tableName). This dictionary is populated during `OnModelCreating` and read by `Store()`.
- **Ordering requirement:** `Store()` must not be called before the model is built. `OnModelCreating` runs lazily on the first EF operation (`SaveChanges`, `EnsureCreated`, or any query). In tests, `EnsureCreated()` in `UseEntityFrameworkPersistence()` forces model building before any store/query use. Production consumers using `ComponentDbContext` directly must ensure the model is built (e.g., via `EnsureCreated()`, a warmup query, or migrations) before calling `Store()`.
- Create `DbSetStore<TComponent>` (single type param) instead of `DbSetStore<TPersisted, TComponent>`

**`ComponentModelBuilderRegistration` inner class:**
- Remove entirely. Its responsibilities are replaced by:
  - `ModelBuilder.ComplexType<TComponent>()` → `entity.ComplexProperty(...)` in `OnModelCreating` loop
  - `PersistedTypeColumnNameMapper<TPersisted>.Map()` → inlined `.HasColumnName()` calls in `ComplexProperty` callback
  - `ComponentTableMapper.MapComponentToTable<TPersisted>()` → non-generic `MapComponentToTable(...)` with `Type entityType`
  - `PersistenceTypeLibrary.GetPersistedType<TComponent>()` → `typeof(EntityWith<>).MakeGenericType(componentType)`

**`ComponentRegistration` inner class:**
- Keep as-is (no EF6 dependencies; only tracks registered component types)

**Nested complex type handling (`ComplexProperty` recursion):**

EF Core requires explicit `ComplexProperty` at every nesting level — calling `cb.Property()` on a complex-typed property fails at model building time. The `ComponentModelBuilderRegistration` (or its replacement) needs:
- A `HashSet<Type> ValueTypes` populated from `register.ValueType<T>()` calls during the first registration pass (or during model building)
- A recursive helper method:

```csharp
private void ConfigureComplexProperties(Type type, ComplexPropertyBuilder builder)
{
    foreach (var prop in type.GetProperties())
    {
        if (prop.PropertyType.IsValueType || prop.PropertyType == typeof(string) || prop.PropertyType == typeof(byte[]))
        {
            builder.Property(prop.Name).HasColumnName(prop.Name);
        }
        else if (ValueTypes.Contains(prop.PropertyType))
        {
            ConfigureComplexProperties(prop.PropertyType, builder.ComplexProperty(prop.Name, prop.PropertyType));
        }
    }
}
```

This mirrors the recursive walk of the deleted `PersistedTypeColumnNameMapperMapComplexType()` method and produces the same column names as EF6 (e.g., `Length_Value` instead of `Component_Length_Value` for a property `Length : Measurement`, where `Measurement` is registered as a value type).

**`using` directives to remove:**
- Remove `using System.Data.Entity.Core.Objects;` (only used by `GetTableName<T>()`)
- Remove `using System.Data.Entity.Infrastructure;` (only used by `GetTableName<T>()` for `IObjectContextAdapter`)

**`OnConfiguring` override declaration:**
```csharp
protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
{
    optionsBuilder.UseSqlServer(_connectionString, o => o.CommandTimeout(600));
}
```
Where `_connectionString` is a private field set in the constructor (or `OnConfiguring` is overridden in a derived class with a fixed connection string).

**`ICommitable.Commit()` behavior:**
- EF6: `SaveChanges()` — same in EF Core

### 4. `DbSetStore.cs`

**Before:**
```csharp
public class DbSetStore<TPersisted, TComponent> : IStore<TComponent>
    where TPersisted : EntityWith<TComponent>
    where TComponent : class
{
    private IDbSet<TPersisted> DbSet;
    private SharedSqlContext SqlContext;  // for bulk upload
    private Lazy<Func<TPersisted, TComponent>> PersistedToComponent;
    private Lazy<Func<TComponent, TPersisted>> ComponentToPersisted;
}
```

**After:**
```csharp
public class DbSetStore<TComponent> : IStore<TComponent>
    where TComponent : class
{
    private DbSet<EntityWith<TComponent>> DbSet;  // EF Core's DbSet, not IDbSet
    private ICommitable Commitable;

    public DbSetStore(DbSet<EntityWith<TComponent>> dbSet, ICommitable commitable)
    {
        this.DbSet = dbSet;
        this.Commitable = commitable;
    }

    // Contains(), All, CreateTransaction() — same pattern, simplified
}
```

Simplifications:
- Single type parameter `TComponent` — `EntityWith<TComponent>` is always the entity
- No `SharedSqlContext` (bulk upload removed)
- No component conversion lambdas (entity is already `EntityWith<TComponent>`)
- `TransactionContext` no longer needed
- `CreateTransaction()` always returns `DbSetTransaction<TComponent>` (no branching on `UseBulkUploading`)

### 5. `DbSetTransaction.cs`

**Before:** `DbSetTransaction<TPersisted, TComponent> : CachingComponentTransactionBase<TComponent>`

**After:** `DbSetTransaction<TComponent> : CachingComponentTransactionBase<TComponent>`

- `IDbSet<TPersisted>` → `DbSet<EntityWith<TComponent>>`
- `ComponentToPersisted` factory not needed — construct `EntityWith<TComponent>` directly
- `DbContext.Entry()` API is same in EF Core
- Namespace: `System.Data.Entity` → `Microsoft.EntityFrameworkCore`

### 6. `SandboxComponentDbContext.cs`

**Constructor changes:**
- Remove `IPersistenceTypeLibrary` parameter from all constructors
- Reduced to constructors matching the new base `ComponentDbContext` signatures:

```csharp
public SandboxComponentDbContext(string nameOrConnectionString, IComponentTableMapper componentTableMapper = null)
    : base(nameOrConnectionString, componentTableMapper) { }

public SandboxComponentDbContext(DbConnection connection, IComponentTableMapper componentTableMapper = null)
    : base(connection, componentTableMapper) { }

public SandboxComponentDbContext(IComponentTableMapper componentTableMapper = null)
    : base(componentTableMapper) { }
```

**`PermanentlyDestroyAllData()`:**
- `PersistenceTypeLibrary.GetPersistedType(componentType)` → `typeof(EntityWith<>).MakeGenericType(componentType)` — entity type no longer requires dynamic proxy resolution
- `RegisteredComponentTypes` is already a field on the base `ComponentDbContext` (not being moved — it's already there)
- The rest of the method is unchanged (`Set(entityType).RemoveRange(...)` + `SaveChanges()`)

### 7. `IComponentTableMapper.cs`

**Before:**
```csharp
void MapComponentToTable<TPersistedComponent>(string componentName,
    IEnumerable<string> componentNamespace, DbModelBuilder modelBuilder)
    where TPersistedComponent : class;
```

**After:**
```csharp
void MapComponentToTable(string componentName,
    IEnumerable<string> componentNamespace, ModelBuilder modelBuilder, Type entityType);
```

- Remove generic type parameter, pass `Type entityType` explicitly
- `DbModelBuilder` → `ModelBuilder`
- Same for both implementations: `PrefixComponentTableMapper` and `SchemaComponentTableMapper`

**Table name retrieval for `Store()`:** The `MapComponentToTable` method only calls `modelBuilder.Entity().ToTable(name)` (returns void) — it does not return the table name. To populate the `Dictionary<Type, string>` needed by `Store()`, compute the table name in `OnModelCreating` using the **same logic** as the existing mapper implementations (prefix concatenation or schema extraction), then:

1. Call `MapComponentToTable(...)` to configure the model builder
2. Store the computed table name in the dictionary: `_tableNames[componentType] = computedTableName`

No interface change is required for the mapper — the table name computation logic is duplicated in `OnModelCreating` (or extracted into a private helper) and must stay in sync with the mapper implementations.

### 8. `PrefixComponentTableMapper.cs` & `SchemaComponentTableMapper.cs`

- Update to match new interface signature
- Internal logic stays the same (same `ToTable()` call)

### 9. `DomainTestsBase.cs` (test helpers)

**Changes:**

1. **Remove `IPersistenceTypeLibrary` field:**
   ```csharp
   // Remove
   private static IPersistenceTypeLibrary PersistenceTypeLibrary = new PersistenceTypeLibrary();
   ```

2. **`UseEntityFrameworkPersistence()` rewrite:**
   ```csharp
   // Before (EF6)
   protected void UseEntityFrameworkPersistence(SqlDatabaseMode mode = SqlDatabaseMode.SqlServer)
   {
       System.Data.Entity.Database.SetInitializer(new System.Data.Entity.DropCreateDatabaseAlways<SandboxComponentDbContext>());
       Db = CreateDbContext(PersistenceTypeLibrary);
       if (mode == SqlDatabaseMode.SqlServer)
       {
           Db.Database.ExecuteSqlCommand(@"CREATE TYPE [dbo].[EntityListType] ...");
       }
       ...
   }

   // After (EF Core)
   protected void UseEntityFrameworkPersistence()
   {
       Db = CreateDbContext();
       Db.Database.EnsureDeleted();
       Db.Database.EnsureCreated();
       ...
   }
   ```
   - Remove `SqlDatabaseMode` parameter (provider switching handled by `UseSqlServer()`)
   - Remove `Database.ExecuteSqlCommand` block (creates `EntityListType` for `SqlBulkCopy` — no longer needed)
   - Replace `SetInitializer` with `EnsureDeleted()` + `EnsureCreated()`

3. **`CreateDbContext` abstract method signature:**
   ```csharp
   // Before
   protected abstract SandboxComponentDbContext CreateDbContext(IPersistenceTypeLibrary persistenceTypeLibrary);

   // After
   protected abstract SandboxComponentDbContext CreateDbContext();
   ```

4. **Query counter replacement (`Database.Log` → `Database.CommandExecuted`):**
   ```csharp
   // Before (EF6)
   protected void StartQueryCounter()
   {
       ExecutedQueryCount = 0;
       if (Db != null) { Db.Database.Log = QueryExecuted; }
   }
   protected void StopQueryCounter()
   {
       if (Db != null) { Db.Database.Log = null; }
   }
   private void QueryExecuted(string sql)
   {
       if (sql.StartsWith("-- Executing at ")) { ExecutedQueryCount++; }
   }

   // After (EF Core)
   protected void StartQueryCounter()
   {
       ExecutedQueryCount = 0;
       if (Db != null) { Db.Database.CommandExecuted += OnCommandExecuted; }
   }
   protected void StopQueryCounter()
   {
       if (Db != null) { Db.Database.CommandExecuted -= OnCommandExecuted; }
   }
    private void OnCommandExecuted(object sender, CommandExecutedEventArgs e)
    {
        ExecutedQueryCount++;
    }
    ```
    - `Database.Log` is EF6-specific; EF Core equivalent is `Database.CommandExecuted` event (available since EF Core 8.0)
    - **Filter note:** The old handler filtered on `sql.StartsWith("-- Executing at ")` to only count explicit entity SQL queries. The new handler counts ALL commands including schema DDL from `EnsureCreated()`/`EnsureDeleted()`. Tests that assert exact query counts will need adjustment — either raise the expected count or add filtering to `OnCommandExecuted` (e.g., `if (e.Command.CommandText.StartsWith("-- Executing at "))` for parity with the old behavior).

5. **`using` statement changes:**
    - Remove `using SolarEcs.Data.EntityFramework.Sql;`
    - Remove `using System.Data.Entity;` (for `Database.SetInitializer`, `DropCreateDatabaseAlways`)
    - Add `using Microsoft.EntityFrameworkCore;` (for `Database.EnsureDeleted`, `Database.EnsureCreated`)
    - Add `using Microsoft.EntityFrameworkCore.Diagnostics;` (for `CommandExecutedEventArgs`)

### 10. `SolarTestsBase.cs` (test project)

- Adjust `CreateDbContext` override to match new signature (no `IPersistenceTypeLibrary` parameter):

```csharp
// Before
protected override SandboxComponentDbContext CreateDbContext(IPersistenceTypeLibrary persistenceTypeLibrary)
{
    var componentTableMapper = new PrefixComponentTableMapper();
    return new SandboxComponentDbContext("Solar.Tests.TestDataContext", persistenceTypeLibrary, componentTableMapper);
}

// After
protected override SandboxComponentDbContext CreateDbContext()
{
    var componentTableMapper = new PrefixComponentTableMapper();
    return new SandboxComponentDbContext("Solar.Tests.TestDataContext", componentTableMapper);
}
```

- The `SandboxComponentDbContext(string, IComponentTableMapper)` constructor delegates to `ComponentDbContext(string, IComponentTableMapper)`, which calls `base(string)` on the EF Core `DbContext`. Connection string + provider are configured in `OnConfiguring`.

### 11. `StoreBuildStrategy.cs` (likely no change)

- Already resolves `IStore<TComponent>` from `IComponentCatalog` generically
- Should work with new `DbSetStore<TComponent>` without changes

### 12. New test: complex type nesting (`ComplexTypeTests.cs`)

Create a test component with two value-type (`Measurement`) properties to validate nested complex type round-trip persistence. This ensures the recursive `ComplexProperty` handling produces correct column names.

**Test file:** `src/SolarEcs.Tests.NetCore/Common/ComplexTypeTests.cs`

**Test component** (defined in the same file):
```csharp
public class DimensionsComponent
{
    public Measurement Length { get; set; }
    public Measurement Weight { get; set; }
}
```

**Registration:** Add to `SolarTestsBase` constructor (or the test class itself via `AddComponentPackage`):
```csharp
register.Component<DimensionsComponent>();
```

**Test method:**
```csharp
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
```

**Expected column names in DB:** `Length_Value`, `Length_UnitOfMeasure`, `Weight_Value`, `Weight_UnitOfMeasure` — matching current EF6 naming via `PersistedTypeColumnNameMapper`.

**Note on `Measurement` private setters:** `Measurement.Value` and `Measurement.UnitOfMeasure` have `private set`. EF Core complex types (8+) handle private setters via reflection or constructor binding — no changes to `Measurement` are needed.

## Summary of namespace changes

| EF6 | EF Core |
|---|---|
| `System.Data.Entity.DbContext` | `Microsoft.EntityFrameworkCore.DbContext` |
| `System.Data.Entity.IDbSet<T>` | `Microsoft.EntityFrameworkCore.DbSet<T>` |
| `System.Data.Entity.DbModelBuilder` | `Microsoft.EntityFrameworkCore.ModelBuilder` |
| `System.Data.Entity.Database` | `Microsoft.EntityFrameworkCore.DatabaseFacade` |
| `System.Data.Entity.DbSet<T>` | `Microsoft.EntityFrameworkCore.DbSet<T>` |
| `System.Data.Entity.EntityState` | `Microsoft.EntityFrameworkCore.EntityState` |
| `System.Data.SqlClient.SqlConnection` | `Microsoft.Data.SqlClient.SqlConnection` |
| `System.Data.SqlClient.SqlBulkCopy` | Removed (no longer used) |
| `System.Data.Entity.Database.Log` | `Microsoft.EntityFrameworkCore.Diagnostics.CommandExecuted` event on `DatabaseFacade` |

## Potential issues

| Issue | Mitigation |
|---|---|
| `ComplexProperty` with dynamically-resolved `Type` object may have different behavior than static generics | Test with a representative component type first; the untyped `ModelBuilder.Entity(Type).ComplexProperty(string, Type)` API is the same API used internally |
| EF Core model caching may behave differently when entity types are registered dynamically | EF Core caches models per `DbContext` type; since all registrations happen in `OnModelCreating`, this should work the same as EF6 |
| Owned entity query restrictions | Not an issue — we query the owner entity (`EntityWith<TComponent>`), not the owned component directly |
| Table name retrieval at store creation time | Compute from `IComponentTableMapper` during `OnModelCreating` and store in a `Dictionary<Type, string>`; avoids EF metadata parsing |
| `RemoveRange` on `DbSet` with dynamic entity type | `Set(entityType)` returns `DbSet` (non-generic), which has `RemoveRange(IEnumerable)` — will work |
| Bulk insert performance | EF Core native batching (`AddRange` + `SaveChanges`) replaces `SqlBulkCopy`; functionally correct with acceptable performance for typical workloads |
| `TransactionScope` wrapping and EF Core internal transactions | `ITransactionExtensions.Commit()` wraps all `ICommitable.Commit()` calls in a `TransactionScope`. EF Core 7+ supports `TransactionScope` natively; EF Core 10 (this target) will handle it transparently. No code change needed. |
| `ProxyCreationEnabled = false` removal | No equivalent in EF Core — EF Core does not create change-tracking proxies by default; lazy loading is opt-in. This is a no-op removal. |
| `Store()` called before model is built → empty table name dictionary | `OnModelCreating` runs lazily on the first EF operation. Test path calls `EnsureCreated()` first (safe). Production consumers using `ComponentDbContext` directly must call `EnsureCreated()`, run migrations, or execute a warmup query before calling `Store()`. |
| `IComponentTableMapper.MapComponentToTable()` does not return the table name | Compute the table name in `OnModelCreating` using the same logic as the mapper (prefix concatenation or schema extraction), store in a `Dictionary<Type, string>`. See section 7 for details. |
| Nested complex type column naming | Requires explicit `ComplexProperty` recursion in `OnModelCreating` — using `cb.Property()` on a complex-typed property fails at model building. Track value types in a `HashSet<Type>` and use the recursive `ConfigureComplexProperties` helper (see ComponentDbContext section) to produce correct column names. The test in section 12 validates this with a component using two `Measurement` properties. |
