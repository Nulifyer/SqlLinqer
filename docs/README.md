[Project README](../README.md) · [NuGet package](https://www.nuget.org/packages/SqlLinqer/)

# Using SqlLinqer

Build explicit queries over your existing SQL tables and load selected relationships into nested C# models.
Use the guides below to build search endpoints, paged responses, reports, and targeted writes.

These guides describe the current repository. For a published package, use the documentation at its matching [release tag](https://github.com/Nulifyer/SqlLinqer/tags).

Start with [choosing SqlLinqer](choosing-sqllinqer.md) to understand the query style, relationship loading, and tradeoffs with other libraries.

## Getting started

1. [Install the package and run a complete example](getting-started/first-query.md).
2. [Connect to your database](getting-started/connections.md), with an optional default connector or dependency injection.
3. [Map your models](getting-started/model-mapping.md) to tables, keys, columns, and relationships.
4. [Select rows](queries/select.md) and [check the response](execution/responses-and-errors.md).

To move an application from 3.0.0, follow the [4.0.0 upgrade guide](getting-started/upgrade-to-4.md).

Try the [runnable minimal API](../samples/SqlLinqer.MinimalApi/README.md) for connector-based queries, DI, response helpers, and HTTP endpoints.

## Queries

- [Select, filter, sort, and page results](queries/select.md), including related models and aggregate reports.
- [Insert rows](queries/insert.md), read generated IDs, and update a row that already exists, always or under a condition.
- [Update rows](queries/update.md) by key or filter.
- [Delete rows](queries/delete.md) by key or filter.
- [Change relationships](queries/relationship-changes.md) to assign a manager or grant and remove permissions.
- [Call stored procedures](queries/stored-procedures.md) with input and output models, totals, and return codes.
- [Run hand-written SQL](queries/raw-sql.md) with named values and lists, on a pooled connection or one you hold open. Read rows, several result sets, or a stream.
- [Inspect SQL and reuse queries](queries/sql-and-query-reuse.md) without changing an existing query definition.

## Execution and results

- [Execute asynchronously and cancel queries](execution/sync-and-async.md).
- [Use transactions](execution/transactions.md) when several changes must succeed together, or keep several queries on one connection.
- [Read responses and handle errors](execution/responses-and-errors.md), including totals, affected rows, and generated IDs.
- [Observe queries with logs and tracing](execution/diagnostics.md), including runtime levels, streaming lifetimes and optional SQL details.
- [Choose result property types](execution/value-conversions.md) for numbers, dates, nulls, and other database values.
- [Process large results with streaming](execution/result-streaming.md), an experimental alternative to loading a complete list.
