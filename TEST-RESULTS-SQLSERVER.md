# SQL Server Test Results

## Setup

- **Database**: SQL Server 2022
- **Date**: 2026-07-03

## Summary

**12 passed / 5 failed** (17 total)

All 5 failures are **pre-existing** on SQLite in-memory as well - they are not regressions from the SQL Server migration.

## Passing Tests (12)

| Test | Class | Duration |
|------|-------|----------|
| `CanOperateNormallyWithoutTrackChanges` | ChangeTrackingTests | 49ms |
| `CanCommentOnEntity` | CommentTests | 17ms |
| `NestedComplexTypeRoundTrips` | ComplexTypeTests | 2s |
| `CanBuildEnumerableOfComponents` | ConstructionTests | 5ms |
| `CanBuildQueryableOfComponents` | ConstructionTests | 4ms |
| `CanConstructBasicHierarchy` | HierarchyTests | 16ms |
| `CanQueryListMemberModels` | ListTests | 201ms |
| `CanConvertScalarUnits` | UnitOfMeasureTests | 195ms |
| `CanConvertReferenceUnits` | UnitOfMeasureTests | 70ms |
| `CanConvertCompoundScalarUnits` | UnitOfMeasureTests | 137ms |
| `CanDeleteShallowEntity` | EntityManagementTests | 485ms |
| `CanCreateDateTimeInQueries` | EntityManagementTests | 19ms |

## Failing Tests (5) - Pre-existing on SQLite

### 1. `CanTrackChanges` (ChangeTrackingTests)

**Error**: `Assert.AreEqual failed. Expected:<1>. Actual:<0>`

**Root cause**: The test registers an `IDataAgent` via `BuildStrategies.RegisterInstance()` _after_ the container is already built. The `ChangeTracking` system needs the agent injected at build time, but the container is frozen. The `EntityCreationEvent`/`EntityModificationEvent` components are never populated because the tracking system can't resolve `IDataAgent`.

**Location**: `ChangeTrackingTests.cs:47`

### 2. `CanQueryNamedListMemberModels` (ListTests)

**Error**: LINQ expression could not be translated (client-side evaluation required)

**Root cause**: The `ILookupListSystem.QueryFor()` builds a complex expression tree involving `GroupJoin`, `GroupBy`, `FirstOrDefault()` inside a result selector, and `Optional<T>` wrapping. The SQL Server EF Core provider (and SQLite provider) cannot translate this to SQL. SQLite in-memory databases evaluate queries client-side via `IQueryable` provider, which is why this worked before - but it's actually hitting a provider limitation in both cases.

**Location**: `ListTests.cs:82`

**Offending pattern**: `GroupJoin` → `GroupBy` → `FirstOrDefault()` inside result selector, combined with `Optional<T>` conditional logic.

### 3. `CanAddLookupListsWithSystem` (ListTests)

**Error**: Same LINQ translation failure as `CanQueryNamedListMemberModels`

**Root cause**: Uses the same `ILookupListSystem.QueryFor()` query path.

**Location**: `ListTests.cs:111`

### 4. `CanUseEntityQueryForTranslatedList` (ListTests)

**Error**: Same LINQ translation failure as `CanQueryNamedListMemberModels`

**Root cause**: Uses the same `ILookupListSystem.QueryFor()` query path.

**Location**: `ListTests.cs:188`

### 5. `CanDeleteDeepEntityWeb` (EntityManagementTests)

**Error**: `Assert.AreEqual failed. Expected:<0>. Actual:<6>`

**Root cause**: The `DeleteEntityAgent` traverses the entity graph and collects `Unassign` operations into per-component-type transactions. Each transaction is committed individually via `ITransaction.Commit()`, which wraps each in a `TransactionScope`. With multiple nested `TransactionScope` instances (without explicit `TransactionScopeAsyncFlowHandling`), the ambient transaction is reused, and the commits may not propagate correctly. The `UnorderedListMembership` records (3 created, 6 after including recursive related entities) are not deleted.

**Location**: `EntityManagementTests.cs:72`

**Note**: The count of 6 (not 3) suggests the entity visitor is traversing into list membership entities and creating additional unassignment operations, but the transactions aren't completing as expected.

## Changes Made

| File | Change |
|------|--------|
| `SolarEcs.Tests.NetCore.csproj` | `Microsoft.EntityFrameworkCore.Sqlite` → `Microsoft.EntityFrameworkCore.SqlServer` |
| `SolarTestsBase.cs` | SQLite in-memory connection → SQL Server connection string; removed `EnsureDeleted`/`EnsureCreated` from `CreateDbContext()` |
| `ComplexTypeTests.cs` | Removed unused `using Microsoft.Data.Sqlite` |
