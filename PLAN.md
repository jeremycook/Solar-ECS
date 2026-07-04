# Conversion Plan: Solar ECS EF6 → Sqlil

## Current Architecture (Solar ECS + EF6)

| Component | Role |
|---|---|
| `ComponentDbContext` | EF6 `DbContext` + `IComponentCatalog`. Manages model building, component registration, table/column mapping. |
| `DbSetStore<TPersisted, TComponent>` | `IStore<T>` backed by `IDbSet<TPersisted>`. Maps between component and persisted wrapper types. |
| `DbSetTransaction<TPersisted, TComponent>` | `ITransaction<T>` using DbSet operations. |
| `SqlBulkTransaction<T>` | `ITransaction<T>` using `SqlBulkCopy` + raw SQL deletes. |
| `PersistenceTypeLibrary` | `Reflection.Emit` to generate `EntityWith<TComponent>` wrappers dynamically. |
| `PersistedTypeColumnNameMapper` | Flattens `Component_` prefix from complex type column names. |
| `IComponentTableMapper` | Table naming strategy (prefix- or schema-based). |
| `ISolarSqlSettings` | Timeout, bulk upload toggle, DB mode. |
| `IQueryPlan<T>` / `ImmaterialQuery` | Composed `IQueryable` chain → translated to SQL by EF6's LINQ-to-Entities. |

## Sqlil Architecture (current state)

| Component | Role |
|---|---|
| `Sqlil.Core/Syntax/` | SQL AST types (`SelectStmt`, `InsertStmt`, `UpdateStmt`, `DeleteStmt`, expressions) |
| `Sqlil.Core/Syntax/SqliteComposer.cs` | SQLite-specific SQL string generation from AST |
| `Sqlil.Core/ExpressionTranslation/` | .NET expression tree → SQL AST (`SelectStmtTranslator`, `InsertTranslator`, `UpdateTranslator`, `DeleteTranslator`) |
| `Sqlil.Core/Db/DbConnectionExtensions.cs` | `DbConnection.List<T>()`, `.Nullable<T>()`, `.Execute<T>()` — materialize query results via constructor matching |
| `Sqlil.Core/QueryableExtensions.cs` | Stub `.Insert()`, `.Update()`, `.Delete()` on `IQueryable<T>` (return `source`, no-op) |
| `Sqlil.Sqlite/` | SQLite-specific extension methods wrapping `DbConnectionExtensions` |

## Key Differences / Challenges

1. **No EF6 `DbContext`** — Sqlil works directly on `DbConnection`. No auto-migrations, no `OnModelCreating`, no complex type registration.
2. **No dynamic wrapper types** — Sqlil works with flat structs/records, not `EntityWith<TComponent>`. The `IEntityWith<T>` pattern (Id + Component) must map to a flat record.
3. **No `IQueryable` translation by EF6** — Sqlil translates expression trees itself. `IQueryPlan<T>` composition must generate Sqlil-compatible expressions.
4. **Only `SqliteComposer` exists** — Need a SQL Server composer (`SqlServerComposer`) for production use.
5. **Stub write extensions** — `.Insert()`, `.Update()`, `.Delete()` on `IQueryable<T>` are no-ops.
6. **Constructor-based materialization** — Requires constructor parameters matching column names/types.

## Recommended Modifications to Sqlil

Before or during the conversion, Sqlil needs the following changes:

### 1. SQL Server Composer

Add `SqlServerComposer` alongside `SqliteComposer`, handling:
- `[bracketed]` identifier quoting instead of `"quoted"`
- No `RETURNING` clause (use `OUTPUT INSERTED.*` or `SCOPE_IDENTITY()`)
- SQL Server type mappings (e.g., `NVARCHAR(MAX)` vs `TEXT`)
- `TOP` / `OFFSET...FETCH NEXT` syntax differences
- Table-valued parameter support (for bulk operations, same as existing `SqlBulkTransaction`)

### 2. Complete Write Support

Implement the `InsertTranslator`, `UpdateTranslator`, `DeleteTranslator` output path end-to-end:
- `IQueryable<T>.Insert(value)` should produce an `InsertStmt` AST → SQL
- `IQueryable<T>.Update(map)` should produce an `UpdateStmt`
- `IQueryable<T>.Delete()` should produce a `DeleteStmt`
- These should work through `DbConnection.Execute<T>()`

### 3. Table Name Resolution

Add a mechanism to resolve table names from types. Options:
- Convention-based (namespace-to-table, like `PrefixComponentTableMapper`)
- Attribute-based (`[TableName("...")]`)
- A mapping dictionary

### 4. Complex Type Flattening

Support nested property access like `x.Component.MyProp` in expression translation — currently Sqlil may not flatten complex types into `Parent_Child` column naming.

### 5. Schema/Namespace Support

Add schema support to `TableOrSubqueryTable` for multi-schema databases.

## Conversion Phases

### Phase 1: `SolarEcs.Data.Sqlil` Project Scaffolding

1. Create `src/SolarEcs.Data.Sqlil/` project (net10.0, reference `SolarEcs` core + `Sqlil.Core` + `Sqlil.Sqlite`)
2. Add to `SolarCore.sln`
3. Define target: replace `SolarEcs.Data.EntityFramework` while maintaining `IStore<T>`, `IQueryPlan<T>`, `ITransaction<T>`, `IWritePlan<T>` contracts

### Phase 2: `SqlilCatalog` (replaces `ComponentDbContext`)

```
SqlilCatalog : IComponentCatalog, ICommitable, IDisposable
```

Responsibilities:
- Holds a `DbConnection` (injectable)
- Registers component types via `IComponentPackage` (simplified — no `OnModelCreating`)
- Creates `SqlilStore<T>` for each registered component
- Creates tables via `CREATE TABLE IF NOT EXISTS` on first use (schema management)
- `Commit()` → `DbTransaction.Commit()`

### Phase 3: `SqlilStore<T>` (replaces `DbSetStore<TPersisted, TComponent>`)

```
SqlilStore<TComponent> : IStore<TComponent>
```

- `All → IQueryable<KeyWith<Guid, TComponent>>` — builds Sqlil expression `from e in source select new KeyWith<Guid, T> { Key = e.Id, Model = e.Component }`
- `Contains(Guid id)` → `connection.Nullable(() => from e in source where e.Id == id select 1)` or direct SQL
- `CreateTransaction()` → returns `SqlilTransaction<TComponent>`

Key insight: Since Sqlil works with flat records (no `EntityWith<T>` wrapper), we define:

```csharp
// For each component type T, we generate a record:
record ComponentRecord<T>(Guid Id, T Component);
```

Or require components to include an `Id` field directly. The `ComponentRecord<T>` wrapper parallels `EntityWith<T>` but as a simple struct/record, not a dynamic type.

### Phase 4: `SqlilTransaction<T>` (replaces `DbSetTransaction` / `SqlBulkTransaction`)

```
SqlilTransaction<TComponent> : ITransaction<TComponent>
```

Implements `Assign`, `Unassign` using SQL DML:
- `Assign(id, component)` → `connection.Execute(() => source.Insert(new ComponentRecord<T>(id, component)))`
- `Unassign(id)` → `connection.Execute(() => source.Where(e => e.Id == id).Delete())`
- `ApplyChanges()` → generates appropriate INSERT/UPDATE/DELETE statements
- Returns itself as `ICommitable`

If `IQueryable<T>.Insert()` / `.Update()` / `.Delete()` are properly implemented in Sqlil, this is straightforward. Otherwise, use raw `DbCommand` execution.

### Phase 5: Query Plan Integration

```
SqlilQueryPlan<TResult> : IQueryPlan<TResult>
```

- Wraps a `SqlilStore<TComponent>.All` (which is the Sqlil expression `from e in source select ...`)
- `.Where(predicate)` → adds `Where` to the underlying expression
- `.Select(transform)` → replaces projection
- `.Join(...)` → translates to Sqlil JoinClause
- `.Execute()` → calls `connection.List(query)` or `connection.Nullable(query)`

This is the most complex part. Solar's query composition pipeline uses `IQueryable` expression composition, which EF6 translates via its LINQ-to-Entities provider. Sqlil already has its own expression translator, so we need to ensure the composed expression trees are compatible.

Two strategies:
1. **Lightweight**: Route all queries through `SqlilStore<T>.All` → `connection.List<T>()` at execute time. Simple but less composable.
2. **Composable**: Build the expression tree such that it can be translated by Sqlil's `SelectStmtTranslator`. Requires ensuring all LINQ operators Sqlil supports are used (Where, Select, Join, OrderBy, etc.)

### Phase 6: Write Plan Support

```
SqlilWritePlan<T> : IWritePlan<T>
```

- `.Apply(ChangeScript<T>)` → generates batch INSERT/UPDATE/DELETE using Sqlil or raw SQL
- Returns `IEnumerable<ICommitable>` (the connection or transaction)

### Phase 7: Schema Management

- Auto-create tables on first use via `CREATE TABLE IF NOT EXISTS`
- Column types derived from component properties via C# type → SQL type mapping (like `SqliteComposer.GetSqlTypeName`)
- `IComponentTableMapper` preserved for naming conventions
- `PersistedTypeColumnNameMapper` replaced by direct property-to-column mapping (no `Component_` prefix since there's no wrapper)

### Phase 8: Testing (complete)

1. `SandboxComponentDbContext` → `SandboxSqlilCatalog` with `PermanentlyDestroyAllData()` (DELETE FROM)
2. `DomainTestsBase` → added `UseSqlilPersistence()` option alongside `UseEntityFrameworkPersistence()` and `UseMemoryPersistence()`
3. Calling `UseSqlilPersistence()` in a test constructor creates an in-memory SQLite database backed by Sqlil stores
4. Test both SQLite (dev/test) and SQL Server (production) composers — future work

## Implementation Status

| File | Status | Replace |
|---|---|---|
| `src/SolarEcs.Data.Sqlil/SolarEcs.Data.Sqlil.csproj` | ✅ | — |
| `SqlilCatalog.cs` | ✅ | `ComponentDbContext` — manages `DbConnection`, component registration, table creation |
| `SandboxSqlilCatalog.cs` | ✅ | `SandboxComponentDbContext` — adds `PermanentlyDestroyAllData()` |
| `SqlilStore.cs` | ✅ | `DbSetStore<TPersisted, T>` — direct ADO.NET reads/writes |
| `SqlilTransaction.cs` | ✅ | `DbSetTransaction` / `SqlBulkTransaction` — `CachingComponentTransactionBase` with direct SQL INSERT/DELETE in a `DbTransaction` |
| `src/SolarEcs.TestHelpers/DomainTestsBase.cs` | ✅ | Added `UseSqlilPersistence()` alongside existing persistence options |

## Key Design Decisions

1. **Reads**: `SqlilStore<T>.All` loads all rows into memory via direct SQL → returns `AsQueryable()`. LINQ composition works client-side. Future optimization: use Sqlil expression translation for SQL-side filtering.
2. **Writes**: `SqlilTransaction<T>` uses direct `DbCommand` with parameters inside a `DbTransaction`. The existing `CachingComponentTransactionBase` buffers assigns/unassigns and flushes in `Apply()`.
3. **Schema**: `SqlilCatalog.EnsureTable<T>()` runs `CREATE TABLE IF NOT EXISTS` on first access, deriving column types from component properties via C#-to-SQL type mapping.
4. **Dependencies**: Sqlil.Core (expression → SQL AST), Sqlil.Sqlite (SQLite connection helpers), SolarEcs (core interfaces).
5. **No EF6 dependency**: Zero Entity Framework references. No `Reflection.Emit`, no `DbContext`, no `DbModelBuilder`.

## Remaining Work

1. **SqlServerComposer for Sqlil** (`Sqlil.Core/Syntax/SqlServerComposer.cs`): identifier quoting (`[brackets]`), no `RETURNING`, `OUTPUT INSERTED.*`, `OFFSET...FETCH NEXT`.
2. **Optimize All**: Use Sqlil's `SelectStmtTranslator` to translate `IQueryPlan.Where` predicates to SQL, avoiding full table scans.
3. **Complex type flattening**: For nested component properties, flatten to `Parent_Child` column names (as the existing `SqlBulkTransaction` does).
4. **Bulk operations**: Support batched inserts for large transactions.
5. **Async**: Add async overloads for `ITransaction`.
6. **`IComponentTableMapper`**: Lift the naming strategy from EF6 project to shared location so both backends can use it.

## Open Questions

1. **Nullable reference types**: Sqlil.Core has `<Nullable>enable</Nullable>`. Solar ECS has it disabled. The new project follows Solar's pattern (no Nullable setting).
2. **Bulk operations**: Should `SqlilTransaction` support a bulk insert path (like `SqlBulkCopy`) for large batch operations?
3. **Async support**: Sqlil has async `List`/`Execute`. Solar ECS `ITransaction` is currently synchronous.
4. **Transaction scoping**: Currently using `DbTransaction` directly (not `TransactionScope`).
