# Solar ECS

.NET Entity Component System framework for data access layers.

## Solution structure

| Project | TFM | Description |
|---|---|---|
| `src/SolarEcs/` | netstandard2.0 | Core ECS framework (IStore, IQueryPlan, IRecipe, IWritePlan, ITransaction) |
| `src/SolarEcs.Common/` | netstandard2.0 | Shared components: change tracking, hierarchy, identification, lists, versioning |
| `src/SolarEcs.Common.Engineering/` | netstandard2.0 | Units of measure components |
| `src/SolarEcs.Common.Globalization/` | netstandard2.0 | Translation/i18n components |
| `src/SolarEcs.Data.EntityFramework/` | netstandard2.1 | EF6 persistence backend |
| `src/SolarEcs.Fusic/` | netstandard2.0 | Fusic DI build strategies for Solar |
| `src/SolarEcs.TestHelpers/` | netstandard2.1 | `DomainTestsBase` for test suites (MSTest) |
| `src/SolarEcs.Tests.NetCore/` | net8.0 | MSTest test project |

## Build & test

```bash
dotnet build src/SolarCore.sln
dotnet test src/SolarEcs.Tests.NetCore/SolarEcs.Tests.NetCore.csproj --no-build
```

- Test project targets **net8.0**. If only .NET 10 is available, tests will not run (build succeeds).
- All warnings about `EntityCreationEvent` / `EntityModificationEvent` — those types are obsolete; use `EntityChangeEvent`.

## Framework invariants

- **Entity IDs** are always `System.Guid`.
- **Persistence** uses Entity Framework 6 (not EF Core).
- **DI** uses Fusic (`IFusicContainer`, `IRegisterImplementations`), not Microsoft.Extensions.DependencyInjection.
- **Tests** use MSTest (`[TestClass]`, `[TestMethod]`), not xUnit or NUnit.
- **Language version**: C# 9.0 (no nullable reference types, no records).
- **NuGet packages** are generated on build (`GeneratePackageOnBuild=true`). Each `.csproj` pins its own versions — no central package management.

## Key types

- `IStore<TComponent>` — read/write access to a single component type. Extensions: `AddCommit`, `AssignCommit`, `UnassignCommit`.
- `IQueryPlan<TResult>` — composable query (`.Where()`, `.Select()`, `.Join()`, etc.). Executed via `.Execute()`.
- `IRecipe<TModel>` — read + write over a composed model.  `CreateTransaction()` returns `ITransaction<TModel>`.
- `IWritePlan<T>` — batch update alternative to recipes. `Apply(ChangeScript<T>)` returns `IEnumerable<ICommitable>`.
- `IComponentCatalog` — central registry of all component stores.
- `IComponentPackage` — registration strategy. Call `register.Component<T>()` for each component type, `register.ValueType<T>()` for value types (no dedicated store), `register.Package(...)` for nested packages.

## Architecture

Components are plain classes registered via `IComponentPackage`. Each gets an `IStore<TComponent>` backed by either `MemoryStore<T>` (in-memory) or EF6 `DbSetStore<TPersisted, TComponent>`. Queries are composed as `IQueryPlan` chains and materialized via `ImmaterialQuery` (IQueryable) or `Execute(predicate)`.

## Common gotchas

- `MemoryComponentCatalog` throws if you register the same type twice.
- `ITransaction.Commit()` wraps in `TransactionScope` — beware in nested/scoped contexts.
- Tests extend `DomainTestsBase` which defaults to in-memory persistence. Override with `UseEntityFrameworkPersistence()`.
- All `IStore<TComponent>` operations go through `ITransaction<TComponent>` — there is no direct `Add` on a store.
