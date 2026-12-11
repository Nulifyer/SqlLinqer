using System.Linq.Expressions;
using SqlLinqer.Components.Render;
using SqlLinqer.Connections;
using SqlLinqer.Extensions.StringExtensions;
using SqlLinqer.Modeling;
using SqlLinqer.Queries.Typed;

namespace SqlLinqer.Tests.Regression;

// Two tenants keep the same tables in their own schemas, and both use tables in one fixed
// schema. A query names the tenant schema; tables mapped to the fixed schema stay there.
// Each tenant must see only its own rows through every relationship kind, in selects, filters,
// ordering, paging and writes.
//
// The tenant schemas get unique names and are always removed. The fixed schema's name is a
// constant, because attributes need one; it is created only when absent and is never removed
// unless this check created it. On MySQL a schema is a database.
internal static class SchemaRelationshipChecks
{
    internal const string Shared = "sqllinqer_shared";

    private sealed record PersonRow(int Id, string Name, int? ManagerId);
    private sealed record NamedRow(int Id, int OwnerId, string Name);
    private sealed record Tenant(string Label, PersonRow[] People, (int From, int To)[] Links, NamedRow[] Pets, (int Id, string Name)[] Groups)
    {
        internal string Schema;
    }

    // The tenants reuse person ids with different names, so a row read from the wrong schema shows.
    private static readonly Tenant[] Tenants =
    [
        new("a", [new(1, "Ann", 2), new(2, "Ben", null), new(3, "Cy", 2), new(4, null, 1)],
            [(1, 2), (3, 1)], [new(1, 1, "rex"), new(2, 3, "tom")], [(1, "red"), (2, "blue")]),
        new("b", [new(1, "Zed", null), new(2, "Yan", 1), new(3, "Xia", 1)],
            [(2, 3)], [new(1, 2, "zap")], [(1, "green")]),
    ];
    // Shared rows name person and group ids. Each tenant sees the ones whose ids it has.
    private static readonly (int From, int To)[] SharedLinks = [(1, 3), (4, 2)];
    private static readonly (int PersonId, int GroupId)[] Memberships = [(1, 1), (1, 2), (3, 2), (2, 1)];
    private static readonly NamedRow[] Badges = [new(1, 1, "gold"), new(2, 3, "silver"), new(3, 4, "bronze")];

    private readonly record struct Leaf(int? Id, string Name);

    private sealed class Path
    {
        internal string Label;
        internal Expression<Func<SchemaPerson, string>> Name;
        internal Func<Tenant, PersonRow, IEnumerable<Leaf>> Leaves;
        // A one-to-one from the root is joined, so a negated filter follows SQL: a missing row's NULL matches nothing.
        internal bool Joined;
    }

    private static PersonRow Person(Tenant tenant, int? id) => tenant.People.SingleOrDefault(x => x.Id == id);
    private static IEnumerable<PersonRow> Ends(Tenant tenant, PersonRow person, IEnumerable<(int From, int To)> links)
        => links.Where(l => l.From == person.Id || l.To == person.Id)
            .SelectMany(l => tenant.People.Where(c => (c.Id == l.From || c.Id == l.To) && c.Id != person.Id));
    private static IEnumerable<PersonRow> PeersOf(Tenant tenant, PersonRow person) => Ends(tenant, person, tenant.Links);
    private static IEnumerable<PersonRow> SharedPeersOf(Tenant tenant, PersonRow person) => Ends(tenant, person, SharedLinks);
    private static IEnumerable<NamedRow> PetsOf(Tenant tenant, PersonRow person) => tenant.Pets.Where(x => x.OwnerId == person.Id);
    private static IEnumerable<NamedRow> BadgesOf(PersonRow person) => Badges.Where(x => x.OwnerId == person.Id);
    private static IEnumerable<(int Id, string Name)> GroupsOf(Tenant tenant, PersonRow person)
        => Memberships.Where(m => m.PersonId == person.Id).SelectMany(m => tenant.Groups.Where(g => g.Id == m.GroupId));

    private static readonly Path[] Paths =
    [
        new() { Label = "one-to-one Manager", Name = x => x.Manager.Name, Joined = true,
            Leaves = (t, p) => [new Leaf(Person(t, p.ManagerId)?.Id, Person(t, p.ManagerId)?.Name)] },
        new() { Label = "one-to-many Pets", Name = x => x.Pets.First().Name,
            Leaves = (t, p) => PetsOf(t, p).Select(x => new Leaf(x.Id, x.Name)) },
        new() { Label = "link in the query schema Peers", Name = x => x.Peers.First().Name,
            Leaves = (t, p) => PeersOf(t, p).Select(x => new Leaf(x.Id, x.Name)) },
        new() { Label = "link in an explicit schema SharedPeers", Name = x => x.SharedPeers.First().Name,
            Leaves = (t, p) => SharedPeersOf(t, p).Select(x => new Leaf(x.Id, x.Name)) },
        new() { Label = "child in a fixed schema Badges", Name = x => x.Badges.First().Name,
            Leaves = (t, p) => BadgesOf(p).Select(x => new Leaf(x.Id, x.Name)) },
        new() { Label = "typed link in a fixed schema Groups", Name = x => x.Groups.First().Name,
            Leaves = (t, p) => GroupsOf(t, p).Select(x => new Leaf(x.Id, x.Name)) },
        new() { Label = "explicit schema then query schema SharedPeers.Pets", Name = x => x.SharedPeers.First().Pets.First().Name,
            Leaves = (t, p) => SharedPeersOf(t, p).SelectMany(x => PetsOf(t, x)).Select(x => new Leaf(x.Id, x.Name)) },
        new() { Label = "query schema then fixed schema Peers.Badges", Name = x => x.Peers.First().Badges.First().Name,
            Leaves = (t, p) => PeersOf(t, p).SelectMany(BadgesOf).Select(x => new Leaf(x.Id, x.Name)) },
    ];

    internal static void Run(BaseConnector source, Action<string, Action> test)
    {
        var flavor = source.DbFlavor;
        string Q(string name) => name.DbWrap(flavor);
        string unique = Guid.NewGuid().ToString("N")[..8];
        foreach (var tenant in Tenants) tenant.Schema = $"sqllinqer_{unique}_{tenant.Label}";

        // SQLite attaches a schema to one connection, so every query here runs on one session.
        using var connection = source.OpenConnection();
        var db = source.OnConnection(connection);
        void Sql(string sql) => db.ExecuteNonQuery(new RenderedQuery(sql)).GetResultOrThrow();
        bool TrySql(string sql) => db.ExecuteNonQuery(new RenderedQuery(sql)).State == ResponseState.Valid;
        string Create(string schema) => flavor switch
        {
            DbFlavor.Sqlite => $"ATTACH DATABASE ':memory:' AS {Q(schema)}",
            DbFlavor.MySql => $"CREATE DATABASE {Q(schema)}",
            _ => $"CREATE SCHEMA {Q(schema)}",
        };
        var tables = new List<(string Schema, string Table)>();
        void Table(string schema, string table, string columns)
        {
            Sql($"CREATE TABLE {Q(schema)}.{Q(table)} ({columns})");
            tables.Add((schema, table));
        }
        void Drop(string schema)
        {
            foreach (var table in tables.Where(x => x.Schema == schema).Reverse())
                TrySql($"DROP TABLE {Q(schema)}.{Q(table.Table)}");
            TrySql(flavor switch
            {
                DbFlavor.Sqlite => $"DETACH DATABASE {Q(schema)}",
                DbFlavor.MySql => $"DROP DATABASE {Q(schema)}",
                _ => $"DROP SCHEMA {Q(schema)}",
            });
        }
        string Text(string value) => value == null ? "NULL" : "'" + value + "'";

        var created = new List<string>();
        try
        {
            string setupError = null;
            try
            {
                // The fixed schema is never replaced: a schema left by another run fails this check.
                if (!TrySql(Create(Shared)))
                    throw new InvalidOperationException($"Could not create schema {Shared}. It may be left from an earlier run, or the user may lack permission to create schemas.");
                created.Add(Shared);
                foreach (var tenant in Tenants)
                {
                    Sql(Create(tenant.Schema));
                    created.Add(tenant.Schema);
                }
                Table(Shared, "schema_shared_links", $"{Q("FromId")} INTEGER, {Q("ToId")} INTEGER");
                Table(Shared, "schema_memberships", $"{Q("PersonId")} INTEGER, {Q("GroupId")} INTEGER");
                Table(Shared, "schema_badges", $"{Q("Id")} INTEGER PRIMARY KEY, {Q("PersonId")} INTEGER, {Q("Name")} VARCHAR(40)");
                Sql($"INSERT INTO {Q(Shared)}.{Q("schema_shared_links")} VALUES {string.Join(",", SharedLinks.Select(x => $"({x.From},{x.To})"))}");
                Sql($"INSERT INTO {Q(Shared)}.{Q("schema_memberships")} VALUES {string.Join(",", Memberships.Select(x => $"({x.PersonId},{x.GroupId})"))}");
                Sql($"INSERT INTO {Q(Shared)}.{Q("schema_badges")} VALUES {string.Join(",", Badges.Select(x => $"({x.Id},{x.OwnerId},{Text(x.Name)})"))}");
                foreach (var tenant in Tenants)
                {
                    string s = tenant.Schema;
                    Table(s, "schema_people", $"{Q("Id")} INTEGER PRIMARY KEY, {Q("Name")} VARCHAR(40), {Q("ManagerId")} INTEGER");
                    Table(s, "schema_links", $"{Q("FromId")} INTEGER, {Q("ToId")} INTEGER");
                    Table(s, "schema_pets", $"{Q("Id")} INTEGER PRIMARY KEY, {Q("OwnerId")} INTEGER, {Q("Name")} VARCHAR(40)");
                    Table(s, "schema_groups", $"{Q("Id")} INTEGER PRIMARY KEY, {Q("Name")} VARCHAR(40)");
                    // People go through the library, so inserts are checked to use the tenant schema too.
                    new InsertQuery<SchemaPerson>(s).InsertAuto(tenant.People.Select(x => new SchemaPerson { Id = x.Id, Name = x.Name, ManagerId = x.ManagerId }).ToArray())
                        .Execute(db).GetResultOrThrow();
                    Sql($"INSERT INTO {Q(s)}.{Q("schema_links")} VALUES {string.Join(",", tenant.Links.Select(x => $"({x.From},{x.To})"))}");
                    Sql($"INSERT INTO {Q(s)}.{Q("schema_pets")} VALUES {string.Join(",", tenant.Pets.Select(x => $"({x.Id},{x.OwnerId},{Text(x.Name)})"))}");
                    Sql($"INSERT INTO {Q(s)}.{Q("schema_groups")} VALUES {string.Join(",", tenant.Groups.Select(x => $"({x.Id},{Text(x.Name)})"))}");
                }
            }
            catch (Exception error) { setupError = error.GetBaseException().Message; }
            if (setupError != null)
            {
                test("schemas: tenant and fixed schemas can be created", () => throw new InvalidOperationException(setupError));
                return;
            }
            foreach (var tenant in Tenants) TenantChecks(db, test, tenant);
        }
        finally
        {
            foreach (string schema in Enumerable.Reverse(created)) Drop(schema);
        }
    }

    private static SelectQuery<SchemaPerson> Query(Tenant tenant)
        => new SelectQuery<SchemaPerson>(tenant.Schema).SelectRootColumns().OrderBy(x => x.Id, SqlDir.ASC);
    private static List<int> Keys(BaseConnector db, SelectQuery<SchemaPerson> query) => query.Execute(db).GetResultOrThrow().Select(x => x.Id).ToList();
    private static string Set(IEnumerable<int> ids) => "{" + string.Join(",", ids) + "}";
    private static string Set(IEnumerable<string> values) => "{" + string.Join(",", values.Select(x => x ?? "NULL")) + "}";
    private static void Compare(List<string> errors, string label, IEnumerable<int> expected, List<int> actual)
    {
        if (!actual.SequenceEqual(expected)) errors.Add($"{label}: expected {Set(expected)}, got {Set(actual)}");
    }
    private static void Report(List<string> errors)
    {
        if (errors.Count > 0) throw new Exception(string.Join("; ", errors));
    }

    private static void TenantChecks(SessionConnector db, Action<string, Action> test, Tenant tenant)
    {
        string prefix = $"schemas: tenant {tenant.Label}";
        var people = tenant.People.OrderBy(x => x.Id).ToList();

        foreach (string mode in new[] { "sync", "async", "stream" })
            test($"{prefix} selects every relationship from its own and the fixed schema, {mode}", () =>
            {
                var query = Query(tenant).Select(x => x.Manager).Select(x => x.Pets).Select(x => x.Peers).Select(x => x.SharedPeers)
                    .Select(x => x.Badges).Select(x => x.Groups).Select(x => x.SharedPeers.First().Pets);
                var rows = ComplexRelationshipChecks.Read(query, db, mode);
                var errors = new List<string>();
                Compare(errors, "people", people.Select(x => x.Id), rows.Select(x => x.Id).ToList());
                foreach (var row in rows)
                {
                    var expected = Person(tenant, row.Id);
                    void Same(string what, IEnumerable<string> want, IEnumerable<string> got)
                    {
                        var w = want.Order(StringComparer.Ordinal).ToList();
                        var g = (got ?? []).Order(StringComparer.Ordinal).ToList();
                        if (!w.SequenceEqual(g)) errors.Add($"person {row.Id} {what}: expected {Set(w)}, got {Set(g)}");
                    }
                    Same("name", [expected.Name], [row.Name]);
                    Same("manager", Person(tenant, expected.ManagerId) is { } m ? [m.Name] : [], row.Manager == null ? [] : [row.Manager.Name]);
                    Same("pets", PetsOf(tenant, expected).Select(x => x.Name), row.Pets?.Select(x => x.Name));
                    Same("peers", PeersOf(tenant, expected).Select(x => x.Name), row.Peers?.Select(x => x.Name));
                    Same("shared peers", SharedPeersOf(tenant, expected).Select(x => x.Name), row.SharedPeers?.Select(x => x.Name));
                    Same("badges", BadgesOf(expected).Select(x => x.Name), row.Badges?.Select(x => x.Name));
                    Same("groups", GroupsOf(tenant, expected).Select(x => x.Name), row.Groups?.Select(x => x.Name));
                    Same("shared peers' pets", SharedPeersOf(tenant, expected).SelectMany(x => PetsOf(tenant, x)).Select(x => x.Name),
                        row.SharedPeers?.SelectMany(x => x.Pets ?? []).Select(x => x.Name));
                }
                Report(errors);
            });

        // Names from both tenants and the fixed schema, so a row reached in the wrong schema is caught.
        var names = Tenants.SelectMany(t => t.People.Select(x => x.Name).Concat(t.Pets.Select(x => x.Name)).Concat(t.Groups.Select(x => x.Name)))
            .Concat(Badges.Select(x => x.Name)).Where(x => x != null).Distinct().Order(StringComparer.Ordinal).ToList();
        foreach (var path in Paths)
        {
            List<Leaf> Leaves(PersonRow person) => path.Leaves(tenant, person).ToList();
            IEnumerable<int> Any(Func<Leaf, bool> match) => people.Where(p => Leaves(p).Any(match)).Select(x => x.Id);
            IEnumerable<int> None(Func<Leaf, bool> match) => people.Where(p => !Leaves(p).Any(match)).Select(x => x.Id);
            test($"{prefix} filters through {path.Label}", () =>
            {
                var errors = new List<string>();
                foreach (string name in names)
                {
                    Compare(errors, $"= '{name}'", Any(x => x.Name == name), Keys(db, Query(tenant).Where(path.Name, name, SqlOp.EQ)));
                    var unequal = path.Joined ? Any(x => x.Name != null && x.Name != name) : None(x => x.Name == name);
                    Compare(errors, $"!= '{name}'", unequal, Keys(db, Query(tenant).Where(path.Name, name, SqlOp.NOT)));
                }
                Compare(errors, "IS NULL", Any(x => x.Name == null), Keys(db, Query(tenant).Where(path.Name, SqlNull.NULL, SqlOp.EQ)));
                Compare(errors, "IS NOT NULL", None(x => x.Name == null), Keys(db, Query(tenant).Where(path.Name, SqlNull.NULL, SqlOp.NOT)));
                Report(errors);
            });
            test($"{prefix} orders and pages through {path.Label}", () =>
            {
                var errors = new List<string>();
                foreach (var dir in new[] { SqlDir.ASC, SqlDir.DESC })
                {
                    // Ascending sorts by the smallest related value and descending by the largest.
                    // A person with no value comes first ascending and last descending, as on SQL Server.
                    string KeyOf(PersonRow person)
                    {
                        var values = Leaves(person).Select(x => x.Name).Where(x => x != null).ToList();
                        return values.Count == 0 ? null : dir == SqlDir.ASC ? values.Min(StringComparer.Ordinal) : values.Max(StringComparer.Ordinal);
                    }
                    var valued = people.Where(p => KeyOf(p) != null);
                    var sorted = (dir == SqlDir.ASC ? valued.OrderBy(KeyOf, StringComparer.Ordinal) : valued.OrderByDescending(KeyOf, StringComparer.Ordinal))
                        .ThenBy(x => x.Id).Select(x => x.Id).ToList();
                    var missing = people.Where(p => KeyOf(p) == null).Select(x => x.Id).ToList();
                    var expected = dir == SqlDir.ASC ? missing.Concat(sorted).ToList() : sorted.Concat(missing).ToList();
                    var ordered = new SelectQuery<SchemaPerson>(tenant.Schema).SelectRootColumns().OrderBy(path.Name, dir).ThenBy(x => x.Id, SqlDir.ASC);
                    Compare(errors, dir.ToString(), expected, Keys(db, ordered));
                    var page = new SelectQuery<SchemaPerson>(tenant.Schema).SelectRootColumns().OrderBy(path.Name, dir).ThenBy(x => x.Id, SqlDir.ASC)
                        .Page(2, 2).ExecuteWithTotalCount(db);
                    page.EnsureSuccess();
                    if (page.TotalResults != people.Count || !page.Result.Select(x => x.Id).SequenceEqual(expected.Skip(2).Take(2)))
                        errors.Add($"{dir} page 2 of 2: expected {Set(expected.Skip(2).Take(2))} of {people.Count}, got {Set(page.Result.Select(x => x.Id))} of {page.TotalResults}");
                }
                Report(errors);
            });
        }

        test($"{prefix} rendered SQL names only its own and the fixed schema", () =>
        {
            // SQLite reads selected collections with separate commands, so filters put every table in the rendered root command.
            var query = Query(tenant).Select(x => x.Peers).Select(x => x.SharedPeers).Select(x => x.Badges).Select(x => x.Groups)
                .Where(x => x.Peers.First().Name, "Nobody", SqlOp.NOT).Where(x => x.SharedPeers.First().Name, "Nobody", SqlOp.NOT)
                .Where(x => x.Groups.First().Name, "Nobody", SqlOp.NOT).OrderBy(x => x.Badges.First().Name, SqlDir.DESC);
            string sql = query.Render(db.DbFlavor).Text;
            string Wrapped(string schema) => schema.DbWrap(db.DbFlavor) + ".";
            foreach (var other in Tenants.Where(x => x != tenant))
                Check(!sql.Contains(other.Schema), $"The query names tenant {other.Label}'s schema");
            Check(sql.Contains(Wrapped(tenant.Schema) + "schema_links".DbWrap(db.DbFlavor)), "The link table is not in the query schema");
            Check(sql.Contains(Wrapped(Shared) + "schema_shared_links".DbWrap(db.DbFlavor)), "The explicit link schema is missing");
            Check(sql.Contains(Wrapped(Shared) + "schema_badges".DbWrap(db.DbFlavor)), "The fixed child schema is missing");
            Check(sql.Contains(Wrapped(Shared) + "schema_memberships".DbWrap(db.DbFlavor)), "The fixed typed link schema is missing");
            Check(sql.Contains(Wrapped(tenant.Schema) + "schema_groups".DbWrap(db.DbFlavor)), "The typed link's child is not in the query schema");
        });

        // Last, because it changes this tenant's rows.
        test($"{prefix} updates and deletes stay in their schema", () =>
        {
            var others = Tenants.Where(x => x != tenant).Select(x => (x, Read: Query(x).Execute(db).GetResultOrThrow().Select(p => (p.Id, p.Name)).ToList())).ToList();
            var person = people.First();
            Check(new UpdateQuery<SchemaPerson>(tenant.Schema).Update(x => x.Name, "changed").Where(x => x.Id, person.Id, SqlOp.EQ).Execute(db).GetResultOrThrow() == 1,
                "The update did not change one row");
            Check(Query(tenant).Where(x => x.Name, "changed", SqlOp.EQ).Execute(db).GetResultOrThrow().Single().Id == person.Id, "The update changed the wrong row");
            Check(new DeleteQuery<SchemaPerson>(tenant.Schema).Where(x => x.Id, person.Id, SqlOp.EQ).Execute(db).GetResultOrThrow() == 1,
                "The delete did not remove one row");
            Check(Keys(db, Query(tenant)).SequenceEqual(people.Skip(1).Select(x => x.Id)), "The delete removed the wrong rows");
            foreach (var (other, before) in others)
                Check(Query(other).Execute(db).GetResultOrThrow().Select(p => (p.Id, p.Name)).SequenceEqual(before), $"Tenant {other.Label} changed");
        });
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    [SqlTable("schema_people")]
    internal sealed class SchemaPerson
    {
        [SqlPrimaryKey(false)] public int Id { get; set; }
        public string Name { get; set; }
        public int? ManagerId { get; set; }
        [SqlOneToOne(nameof(ManagerId))] public SchemaPerson Manager { get; set; }
        [SqlOneToMany(nameof(SchemaPet.OwnerId))] public List<SchemaPet> Pets { get; set; }
        // No schema: the link table is in the query's schema.
        [SqlBiDirectionalManyToMany("schema_links", "FromId", "ToId")] public List<SchemaPerson> Peers { get; set; }
        // An explicit schema: the link table stays there whatever the query's schema is.
        [SqlBiDirectionalManyToMany(Shared, "schema_shared_links", "FromId", "ToId")] public List<SchemaPerson> SharedPeers { get; set; }
        [SqlOneToMany(nameof(SchemaBadge.PersonId))] public List<SchemaBadge> Badges { get; set; }
        [SqlManyToMany(typeof(SchemaMembership), nameof(SchemaMembership.PersonId), nameof(SchemaMembership.GroupId))] public List<SchemaGroup> Groups { get; set; }
    }

    [SqlTable("schema_pets")]
    internal sealed class SchemaPet
    {
        [SqlPrimaryKey] public int Id { get; set; }
        public int OwnerId { get; set; }
        public string Name { get; set; }
    }

    [SqlTable("schema_groups")]
    internal sealed class SchemaGroup
    {
        [SqlPrimaryKey] public int Id { get; set; }
        public string Name { get; set; }
    }

    [SqlTable("schema_badges", Shared)]
    internal sealed class SchemaBadge
    {
        [SqlPrimaryKey] public int Id { get; set; }
        public int PersonId { get; set; }
        public string Name { get; set; }
    }

    [SqlTable("schema_memberships", Shared)]
    internal sealed class SchemaMembership
    {
        public int PersonId { get; set; }
        public int GroupId { get; set; }
    }
}
