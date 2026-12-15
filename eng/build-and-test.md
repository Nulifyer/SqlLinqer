[Contributor documentation](README.md) · [Project README](../README.md)

# Building and testing

## Build and check

Run these commands from the repository root.

`SqlLinqer.Tests.Net10` tests .NET 10 compatibility. `SqlLinqer.Tests.NetFramework48` tests .NET Framework 4.8 compatibility and uses Npgsql 4.1.14.
The core targets .NET Standard 2.0 and 2.1. The 2.1 asset has no package dependencies; 2.0 retains the async-interface compatibility package.

```sh
dotnet build SqlLinqer.Tests.Net10/SqlLinqer.Tests.Net10.csproj
dotnet build SqlLinqer.Tests.NetFramework48/SqlLinqer.Tests.NetFramework48.csproj
dotnet run --project SqlLinqer.Tests
```

All automated suites use [SqlLinqer.Tests](test-suites.md).
For the complete repeatable run, including real PostgreSQL, MySQL, and SQL Server databases:

```sh
SQLLINQER_SQLSERVER_IMAGE=mcr.microsoft.com/mssql/server:2022-latest bash TestDBs/test-containers.sh --engine docker
# If Docker requires sudo, run this from your terminal:
bash TestDBs/test-containers.sh --sudo
```

The runner builds once, runs every suite in an isolated container environment, saves one result log, and removes its containers and volumes.
It supports Docker or Podman. Use `--host` to run tests on the host with random localhost database ports.
Failures remain nonzero, including live database and cleanup failures.
Direct Azure SQL testing is optional and uses the same shared server fixtures.

`dotnet run --project SqlLinqer.Tests` runs local regression, SQLite, DuckDB, and offline provider checks without server connections.
Use `-- --suite regression`, `sqlite`, `duckdb`, `sql-server`, or `integration` for focused checks, and `--filter <text>` to run only checks whose names contain the text.
Pass the same options to the container runner after `--`, for example `bash TestDBs/test-containers.sh -- --filter "relationship matrix"`.
The two compatibility test programs require the employee database described in their connection settings.

## Package vulnerabilities

```sh
bash eng/audit-packages.sh
```

The script restores every project and fails when a direct or transitive package has a known vulnerability of any severity. It also fails when NuGet cannot read the vulnerability data.
CI runs it before the builds, so a new advisory can fail a pull request that changed no package.
Update the package that brings in the vulnerable one. If no fixed version of that package exists, reference a fixed version of the vulnerable package directly.

## Adoption integrations and sample

```sh
dotnet run --project SqlLinqer.Integrations.Tests -c Release -p:GeneratePackageOnBuild=false
python3 samples/SqlLinqer.MinimalApi/check.py
```

Integration checks cover default/keyed DI lifetimes, actual SQLite execution, generated-key metadata, log redaction, activity parentage, concurrency, cancellation, and stream disposal. The sample checks launch and stop their own HTTP process.

The optional DI and diagnostics projects target .NET Standard 2.0 and can be packed locally with `dotnet pack <project> -c Release -p:GeneratePackageOnBuild=false`. The sample and integration checks target .NET 10. The release workflow stages and publishes the core, DI, and diagnostics packages together.

## Performance profiles

The [profiling runner](profiling.md) records warmed model construction, capture, compilation, native mapping, and SQL Server streaming separately. It exports original traces, Speedscope data, and interactive flame graphs. Use its Linux CPU cross-check to distinguish managed sampling/GC safe-point bias from CPU hotspots, then verify any optimization with uninstrumented benchmarks.

## Source organization

Keep a cohesive type in one file. Use partials when a large type has distinct capabilities that share its state.
Keep the base type, implemented interfaces, generic constraints, and constructors in the primary file.
Group synchronous and asynchronous methods with the capability and helpers they implement.

Connector partials separate common setup, buffered execution, native model reads, tabular reads, and streaming.
Typed selects separate query building, buffered execution, and streaming. Inserts separate query building, ordinary execution, and TVP execution.
Update, delete, and primary-key writer partials group synchronous and asynchronous buffered methods in `.Execution.cs`.
Projection function definitions live in the projection builder's `.Functions.cs` partial.
Independent mapping algorithms and resource owners remain separate types. File length alone does not require a partial.

`Queries/Execution` owns behavior shared by several query types: select execution, single-command write key capture, and primary-key response conversion.
Model and projection selects use the same count and streaming decisions. Insert batching keeps its own batch aggregation and transaction lifetime.

`Queries/Raw` holds the `BeginSql` builder. `Compilation/SqlMarkers.cs` finds its `@name` markers.
`BaseConnector.ResolveConnection` chooses the connection for every execution: a supplied transaction's connection, the connection of a `SessionConnector`, or a new one.
`Connections/ExecutionScope.cs` owns the connection and the owned transaction of one execution. A single command, the batches of one insert, a table-valued insert, and a stream all open one scope, so ownership, commit, rollback, and disposal have one implementation.
Table type and lease management pass `independent` to stay on their own connections.
`RenderedQuery.Transactional` decides whether execution opens an owned transaction. The compiler sets it for a write and clears it for a read. A hand-rendered command leaves it null, and the terminal decides.
`SqlDialect.Value` is the single place a value becomes SQL: a server value such as `SqlTime.NOW` renders an expression, and any other value binds a parameter. Filters, updates, inserted rows, and conflict updates all call it.
An insert's conflict action (`Components/Insert/InsertConflict.cs`) holds ordinary `UpdateStatement` assignments and a `WhereCollection` condition.
`Components/Insert/InsertConflict.cs` renders an insert's conflict action for each dialect.

Callable definitions live in `Modeling`. Their internal typed queries capture each call's inputs, `Compilation/CallablePreparation.cs` prepares SQL and parameter bindings, and `BaseConnector.Callable.cs` reads rows and execution metadata.
Callable responses follow the `SqlResponse<List<T>>` contract through `SqlCallableResponse<T>`.
Shared many-to-many mapping lives in `Components/Joins`; both directions retain their distinct join conditions.
