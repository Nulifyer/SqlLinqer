[Documentation](../README.md) · [Project README](../../README.md)

# Model mappings, keys, and relationships

The query examples use these models for users, permissions, and their linking table.
Map models to existing tables with `SqlTable`. Use `SqlColumn` when a column name differs from its C# member name.

Use `SqlLinqerPrimaryKeyObject<T, TKey>` for a model with a primary key.
Use `SqlLinqerObject<T>` for a model without one.

## Use ordinary classes

The base classes supply convenient static query factories. Generic builders also accept ordinary mapped classes:

```csharp
using SqlLinqer.Modeling;
using SqlLinqer.Queries.Typed;

[SqlTable("Users")]
public class UserRow
{
    [SqlPrimaryKey, SqlColumn("id")]
    public int Id { get; set; }

    [SqlColumn("name")]
    public string Name { get; set; }
}
```

Execute the builder with your configured connector:

```csharp
var response = new SelectQuery<UserRow>(connector.Options.DefaultSchema)
    .SelectRootColumns()
    .OrderBy(user => user.Id, SqlDir.ASC)
    .Execute(connector);

if (response.State != ResponseState.Valid)
    throw response.Error;
```

The constructor's schema argument uses your connector's fallback schema when the model does not specify one.
Import `SqlLinqer` for operators and response states.
Use this approach to adopt SqlLinqer for one query while keeping your existing class inheritance.

## Share a class between the database and API

Use SqlLinqer attributes to control database mappings and your serializer attributes to control API output.
It ignores API JSON attributes, including `JsonIgnore`, `JsonPropertyName`, `JsonConverter`, and `JsonConstructor`.
Application serializer options do not affect database loading.
Constructors and converters selected only by API JSON configuration do not control SQL loading.

Mapped `byte[]` results use native binary provider values and remain independently owned after the reader closes.
For nullable binary parameters, declare `SqlColumn` with `System.Data.DbType.Binary` so SQL Server receives a typed binary NULL.
The same SQL model contract applies to `Execute`, `ExecuteAsync`, and `ExecuteAsyncStream`.

```csharp
using System.Text.Json.Serialization;
using SqlLinqer.Modeling;

[SqlTable("Users")]
public class ApiUser : SqlLinqerPrimaryKeyObject<ApiUser, int>
{
    [SqlPrimaryKey]
    public int Id { get; set; }

    [SqlColumn("user_name")]
    [JsonPropertyName("displayName")]
    public string Name { get; set; }

    [JsonIgnore]
    public string InternalNote { get; set; }

    [SqlIgnore]
    public string ApiOnly { get; set; }
}
```

SQL loads `Name` from `user_name` and can load `InternalNote`. Normal API serialization writes `displayName` and omits `InternalNote`.
`ApiOnly` is excluded from SQL mappings but remains available to the API serializer.
Use `SqlIgnore` to exclude a database member. Use `SqlAutoSelectExclude` to omit it from automatic selection.

SQL loading uses a public or private parameterless constructor when one exists.
Otherwise, a class needs one public constructor whose parameter names and types match its mapped members. Parameters can use either a C# member name or its `SqlColumn` name.
This rule supports anonymous projections and does not use `JsonConstructor` to select a constructor.
Private API members do not become database members through `JsonInclude`.

## Permission

This model has a database-generated integer key:

```csharp
using SqlLinqer.Modeling;

[SqlTable("Permissions", schema: "dbo")]
public class Permission : SqlLinqerPrimaryKeyObject<Permission, int>
{
    [SqlPrimaryKey(dbGenerated: true)]
    [SqlColumn("id")]
    public int? Id;

    [SqlColumn("name")]
    public string Name;

    public Permission() { }

    public Permission(string name)
    {
        Name = name;
    }
}
```

## User

This model generates its own ID and defines relationships to other models.
The relationships use `SqlAutoSelectExclude` so queries can select them explicitly.

```csharp
using System;
using System.Collections.Generic;
using SqlLinqer.Modeling;

[SqlTable("Users")]
public class User : SqlLinqerPrimaryKeyObject<User, string>
{
    [SqlPrimaryKey(dbGenerated: false)]
    [SqlColumn("id")]
    public string Id { get; set; }

    [SqlColumn("username")]
    public string Username { get; set; }

    [SqlColumn("name")]
    public string Name { get; set; }

    [SqlColumn("email")]
    public string Email { get; set; }

    [SqlColumn("manager")]
    public string ManagerId { get; set; }

    [SqlOneToOne(nameof(ManagerId)), SqlAutoSelectExclude]
    public User Manager;

    [SqlOneToMany(nameof(UserPermission.UserId)), SqlAutoSelectExclude]
    public List<UserPermission> UserPermissions;

    [SqlManyToMany(typeof(UserPermission), nameof(UserPermission.UserId), nameof(UserPermission.PermissionId)), SqlAutoSelectExclude]
    public IEnumerable<Permission> Permissions;

    public User()
    {
        Id = Guid.NewGuid().ToString();
    }
}
```

`ManagerId` references another user's `Id`. `UserPermissions` loads linking records. `Permissions` loads permission models through those records.

If you do not need a linking model, replace the `Permissions` attribute with this mapping:

```csharp
[SqlManyToMany("UserPermissions", "user_id", "permission_id"), SqlAutoSelectExclude]
public IEnumerable<Permission> Permissions;
```

The string arguments name the database table and columns. The model-based mapping uses C# member names through `nameof`.

## UserPermission

This model represents a user-permission link. Use its parameterless constructor when loading records or its other constructor when creating a link.

```csharp
using System;
using SqlLinqer.Modeling;

[SqlTable("UserPermissions")]
public class UserPermission : SqlLinqerObject<UserPermission>
{
    [SqlColumn("user_id")]
    public string UserId;

    [SqlColumn("permission_id")]
    public int PermissionId;

    [SqlOneToOne(nameof(UserId)), SqlAutoSelectExclude]
    public User User;

    [SqlOneToOne(nameof(PermissionId)), SqlAutoSelectExclude]
    public Permission Permission;

    public UserPermission() { }

    public UserPermission(User user, Permission permission)
    {
        if (user == null)
            throw new ArgumentNullException(nameof(user));
        if (permission == null)
            throw new ArgumentNullException(nameof(permission));
        if (!permission.Id.HasValue)
            throw new ArgumentException("Permission must have an ID.", nameof(permission));

        User = user;
        UserId = user.Id;
        Permission = permission;
        PermissionId = permission.Id.Value;
    }
}
```

## Links in either direction

Use `SqlBiDirectionalManyToMany` when a link row connects two rows of the same kind and its column order carries no meaning, such as a friendship:

```csharp
[SqlTable("people")]
public class Person
{
    [SqlPrimaryKey] public int Id { get; set; }
    public string Name { get; set; }

    [SqlBiDirectionalManyToMany("friendships", "FromId", "ToId"), SqlAutoSelectExclude]
    public List<Person> Friends { get; set; }
}
```

One link row makes each person a friend of the other. The row `(Bob, Alice)` gives Bob the friend Alice and Alice the friend Bob, whichever column holds each person.

Each link row produces one related row. If the table also holds `(Alice, Bob)`, Alice lists Bob twice and Bob lists Alice twice, matching the data. Store each pair once to list each friend once. Filters only test whether a match exists, so duplicate rows do not change which people a filter returns.

A row that links a person to themself does not make them their own friend. Use `SqlManyToMany` when the column order matters, such as follower and followed.

## Schemas

A query's schema argument applies to every table whose model does not name a schema, including related and linking tables.
A model with `[SqlTable(name, schema)]` stays in that schema, whatever the query's schema is.
A linking table named in the attribute can also name its schema: `[SqlManyToMany("shared", "UserPermissions", "user_id", "permission_id")]`.

This lets one model serve a schema per tenant or environment. A query for one tenant reads only that tenant's tables, plus the tables mapped to a fixed schema:

```csharp
var tenantUsers = new SelectQuery<User>(tenantSchema)
    .SelectRootColumns()
    .Select(x => x.Permissions)
    .Execute(connector);
```

On MySQL, a schema is a database.

## Control automatic operations

`SelectAuto`, `InsertAuto`, and `UpdateAuto` use the model's automatic-operation attributes.
Use an `Exclude` attribute to omit a member. Use an include attribute to select a relationship automatically.

For example, change these members on `User` to omit `ManagerId` from automatic selects and include `Permissions`:

```csharp
[SqlColumn("manager"), SqlAutoSelectExclude]
public string ManagerId { get; set; }

[SqlManyToMany(typeof(UserPermission), nameof(UserPermission.UserId), nameof(UserPermission.PermissionId)), SqlAutoSelect]
public IEnumerable<Permission> Permissions;
```
