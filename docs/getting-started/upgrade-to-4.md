[Documentation](../README.md) · [Project README](../../README.md)

# Upgrade from 3.0.0 to 4.0.0

Most code that builds and executes queries compiles unchanged on 4.0.0. Some queries return different rows or a different order, so check your filters and sorts before you deploy.

1. Update `SqlLinqer`, `SqlLinqer.Diagnostics`, and `SqlLinqer.Extensions.DependencyInjection` together. The three packages must have the same version.
2. Build. If you wrote a custom update operation, or a class that implements or extends a SqlLinqer query type, see [Code that must change](#code-that-must-change).
3. Review the queries listed under [Queries that can return different rows](#queries-that-can-return-different-rows).
4. Check code that depends on [transactions or error types](#transactions-and-errors).

If you upgrade from 2.x, first follow the [3.0.0 release notes](https://github.com/Nulifyer/SqlLinqer/releases/tag/v3.0.0).

## Queries that can return different rows

Find your database in the second column. The last column says what to look for in your code.

| Change | Databases | What to check |
| --- | --- | --- |
| `LIKE` and `NOTLIKE` ignore case. | PostgreSQL, DuckDB | Filters that relied on case. They can now match more rows, and `NOTLIKE` can match fewer. |
| `LIKEWORD`, `NOTLIKEWORD`, and `NOTLIKEWORDORNULL` find the word at any position. | PostgreSQL, MySQL | In 3.0.0 the word was found only when it was the whole value. `LIKEWORD` can now match more rows, and the negative forms fewer. |
| `LIKEWORD` and its negative forms ignore case. | PostgreSQL, DuckDB | Whole-word filters that relied on case. |
| NULL sorts first in ascending order and last in descending order. | PostgreSQL, DuckDB | Sorts and pages over a nullable column or a related value. |
| `NOT`, `NOTLIKE`, and `NOT IN` through a relationship keep the relationship's own mapped conditions. | All | Negated filters through a relationship with a condition attribute, such as `SqlConditionChildConstant`. |
| `IS NULL` through a collection matches only related rows that exist. | All | Filters that also expected parents without any related row. |
| Filters keep mapped conditions that name a parent column. | All | Filters through a relationship with `SqlConditionParentColumnConstant` or a two-column condition. |

The filter changes also apply to updates and deletes. An update or delete with such a filter can change rows that it left alone in 3.0.0.

### Case-sensitive matching

`SqlOp.LIKE` has no case-sensitive form on PostgreSQL or DuckDB. Use [hand-written SQL](../queries/raw-sql.md) for that query:

```csharp
var codes = connector.BeginSql("SELECT code FROM coupons WHERE code LIKE @pattern", new { pattern = "AB%" })
    .ExecuteList<string>()
    .GetResultOrThrow();
```

On SQL Server and MySQL, the column's collation still decides whether `LIKE` ignores case. See [Add optional search filters](../queries/select.md#add-optional-search-filters) for the rules on each database.

### Whole-word filters on MySQL

`LIKEWORD` renders `REGEXP_LIKE` on MySQL, which requires MySQL 8.0.4 or later. The other queries do not use it.

### NULL order

PostgreSQL and DuckDB now sort NULL as SQL Server, MySQL, and SQLite already did. SqlLinqer adds `NULLS FIRST` or `NULLS LAST` to each sort it renders for them.
A PostgreSQL index created with the default NULL order does not match the new order of a nullable column. If a sorted query depends on such an index, compare its plan and create the index with `NULLS FIRST`:

```sql
CREATE INDEX users_last_login ON users (last_login NULLS FIRST);
```

PostgreSQL can read that index backward for the descending sort.

## Transactions and errors

- **A write that returns rows runs in a transaction on every database.** This applies to `ExecuteWithOutput` and to the `BeginInsert<T, TKey>`, `BeginUpdate<T, TKey>`, and `BeginDelete<T, TKey>` builders. In 3.0.0 these writes ran without one on PostgreSQL, SQL Server, and MySQL. If you pass no transaction, SqlLinqer opens one, commits on success, and rolls back on failure. Each such write costs one more round trip. See [Transactions](../execution/transactions.md).
- **`ExecuteTvp` and multi-batch inserts wrap provider errors.** A failure to open the connection, or for `ExecuteTvp` also to begin or commit the transaction, now gives a `SqlResponseException`. If your code tests `response.Error` for a provider exception type, such as `SqlException`, test `response.Error.InnerException` instead. See [Where errors appear](../execution/responses-and-errors.md#where-errors-appear).

## Code that must change

Skip this section if your code only calls the builders.

### Custom update operations

An operation now returns only the assigned value. SqlLinqer writes the column on the left side of the assignment.

```csharp
// 3.0.0
public override string Render(UpdateQuery query, UpdateStatement statement, ParameterCollection parameters, DbFlavor flavor)
{
    var column = statement.UpdateColumn.Render(flavor);
    return $"{column} = UPPER({column})";
}

// 4.0.0
public override string RenderValue(UpdateStatement statement, ParameterCollection parameters, DbFlavor flavor)
    => $"UPPER({statement.UpdateColumn.Render(flavor)})";
```

1. Rename `Render` to `RenderValue`.
2. Remove the `query` parameter.
3. Return the expression without `column =`.

See [Define a custom operation](../queries/update.md#define-a-custom-operation).

### Classes that implement or extend query types

- A class that derives from `UpdateStatement` overrides `RenderValue` instead of `Render`.
- A class that implements `ITypedWhereCollection`, `IQueryTypedInsert`, or `IQueryTypedUpdate` must add the overloads that accept `SqlTime`.
- A class that derives from `SelectQueryBuilder<TBase>` must add the filtered aggregates and `StringAgg`.

## Replace workarounds

These features can replace hand-written SQL or extra queries in a 3.0.0 application:

- [Insert a row or update the existing one](../queries/insert.md#update-a-row-that-already-exists) in one statement.
- [Run hand-written SQL](../queries/raw-sql.md) with named values, lists, streams, and several result sets.
- [Read typed rows from a write](../queries/insert.md#read-returned-values).
- [Lock rows](../queries/select.md#lock-rows-for-update) and [claim the next queued row](../queries/select.md#claim-the-next-queued-row).
- [Count or sum only some rows in each group](../queries/select.md#count-or-sum-only-some-rows-in-each-group).
- [Check whether any row matches a filter](../queries/select.md#check-whether-any-row-matches-a-filter) without loading rows.
- [Use the database server's time](../queries/update.md#set-a-column-to-the-server-time) in writes and filters.
- [Keep several queries on one connection](../execution/transactions.md#keep-several-queries-on-one-connection).
