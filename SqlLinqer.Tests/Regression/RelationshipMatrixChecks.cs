using System.Linq.Expressions;
using SqlLinqer.Components.Ordering;
using SqlLinqer.Components.Render;
using SqlLinqer.Components.Select;
using SqlLinqer.Connections;
using SqlLinqer.Extensions.StringExtensions;
using SqlLinqer.Modeling;
using SqlLinqer.Queries.Typed;

namespace SqlLinqer.Tests.Regression;

// Every relationship kind and path shape, selected, filtered, ordered and paged on each live provider.
// Expected results come from an in-memory model of the same rows. A new path needs only its
// expressions and its navigation over that model; every operator check then applies to it.
internal static class RelationshipMatrixChecks
{
    private sealed record PersonRow(int Id, string Name, int? ManagerId);
    private sealed record LinkRow(int FromId, int ToId, string Kind);
    private sealed record RootRow(int Id, string Name, int? OwnerId);
    private sealed record MemberRow(int RootId, int PersonId, string Role);
    private sealed record ItemRow(int Id, int RootId, int PersonId, string Name);
    // A row reached by a path. Id is null when a one-to-one step finds no row.
    private readonly record struct Leaf(int? Id, string Name);

    // Person 5 has no name. Link (3,1) runs in the reverse direction, (1,1) links a person to
    // themself, and (5,4) reaches a person through a link whose other end has no name.
    private static readonly PersonRow[] People = [new(1, "Alice", 2), new(2, "Bob", 3), new(3, "Carl", null), new(4, "Dave", 1), new(5, null, 4)];
    private static readonly LinkRow[] Links = [new(1, 2, "friend"), new(3, 1, "foe"), new(1, 1, "friend"), new(5, 4, "friend")];
    private static readonly RootRow[] Roots = [new(1, "same", 1), new(2, "same", 2), new(3, "other", null), new(4, "other", 1), new(5, "same", 5)];
    private static readonly MemberRow[] Members = [new(1, 1, "a"), new(1, 2, "b"), new(2, 2, "a"), new(4, 1, "a"), new(5, 5, "a")];
    private static readonly ItemRow[] Items = [new(1, 1, 1, "first"), new(2, 1, 2, "second"), new(3, 2, 1, "third"), new(4, 4, 2, "fourth"), new(5, 5, 5, "fifth")];

    private static PersonRow Person(int? id) => People.SingleOrDefault(x => x.Id == id);
    private static RootRow Root(int id) => Roots.Single(x => x.Id == id);
    private static Leaf Of(PersonRow person) => new(person?.Id, person?.Name);
    private static Leaf Of(ItemRow item) => new(item.Id, item.Name);

    private static IEnumerable<PersonRow> ReportsOf(PersonRow person) => People.Where(x => x.ManagerId == person.Id);
    // A link names the parent at either end; the related row is the other end, never the parent.
    private static IEnumerable<PersonRow> PeersOf(PersonRow person, Func<LinkRow, bool> link = null, Func<PersonRow, bool> related = null)
        => Links.Where(l => (l.FromId == person.Id || l.ToId == person.Id) && (link?.Invoke(l) ?? true))
            .SelectMany(l => People.Where(c => (c.Id == l.FromId || c.Id == l.ToId) && c.Id != person.Id && (related?.Invoke(c) ?? true)));
    private static IEnumerable<PersonRow> FollowingOf(PersonRow person) => Links.Where(l => l.FromId == person.Id).Select(l => Person(l.ToId));
    private static IEnumerable<PersonRow> MembersOf(RootRow root, Func<MemberRow, bool> member = null)
        => Members.Where(m => m.RootId == root.Id && (member?.Invoke(m) ?? true)).Select(m => Person(m.PersonId));
    private static IEnumerable<ItemRow> ItemsOf(RootRow root) => Items.Where(x => x.RootId == root.Id);

    private sealed class Model<T>
    {
        internal string Name;
        internal int[] Keys;
        internal Expression<Func<T, int>> Key;
        internal Func<T, int> KeyOf;
    }

    private sealed class Path<T>
    {
        internal string Label;
        internal Expression<Func<T, string>> Name;
        internal Expression<Func<T, int>> Id;
        internal Func<int, IEnumerable<Leaf>> Leaves;
    }

    private static Path<T> P<T>(string label, Expression<Func<T, string>> name, Expression<Func<T, int>> id, Func<int, IEnumerable<Leaf>> leaves)
        => new() { Label = label, Name = name, Id = id, Leaves = leaves };

    internal static void Run(BaseConnector connector, Action<string, Action> test)
    {
        string schema = connector.Options.DefaultSchema;
        string Q(string name) => name.DbWrap(connector.DbFlavor);
        string T(string name) => string.IsNullOrEmpty(schema) ? Q(name) : Q(schema) + "." + Q(name);
        void Sql(string sql) => Result(connector.ExecuteNonQuery(new RenderedQuery(sql)));
        string Text(string value) => value == null ? "NULL" : "'" + value + "'";
        string Int(int? value) => value?.ToString() ?? "NULL";

        Sql($"CREATE TABLE {T("matrix_people")} ({Q("Id")} INTEGER PRIMARY KEY, {Q("Name")} VARCHAR(40), {Q("ManagerId")} INTEGER);" +
            $"CREATE TABLE {T("matrix_links")} ({Q("FromId")} INTEGER, {Q("ToId")} INTEGER, {Q("Kind")} VARCHAR(10));" +
            $"CREATE TABLE {T("matrix_roots")} ({Q("Id")} INTEGER PRIMARY KEY, {Q("Name")} VARCHAR(40), {Q("OwnerId")} INTEGER);" +
            $"CREATE TABLE {T("matrix_members")} ({Q("RootId")} INTEGER, {Q("PersonId")} INTEGER, {Q("Role")} VARCHAR(10));" +
            $"CREATE TABLE {T("matrix_items")} ({Q("Id")} INTEGER PRIMARY KEY, {Q("RootId")} INTEGER, {Q("PersonId")} INTEGER, {Q("Name")} VARCHAR(40));");
        try
        {
            Sql($"INSERT INTO {T("matrix_people")} VALUES {string.Join(",", People.Select(x => $"({x.Id},{Text(x.Name)},{Int(x.ManagerId)})"))};" +
                $"INSERT INTO {T("matrix_links")} VALUES {string.Join(",", Links.Select(x => $"({x.FromId},{x.ToId},{Text(x.Kind)})"))};" +
                $"INSERT INTO {T("matrix_roots")} VALUES {string.Join(",", Roots.Select(x => $"({x.Id},{Text(x.Name)},{Int(x.OwnerId)})"))};" +
                $"INSERT INTO {T("matrix_members")} VALUES {string.Join(",", Members.Select(x => $"({x.RootId},{x.PersonId},{Text(x.Role)})"))};" +
                $"INSERT INTO {T("matrix_items")} VALUES {string.Join(",", Items.Select(x => $"({x.Id},{x.RootId},{x.PersonId},{Text(x.Name)})"))};");

            var people = new Model<MatrixPerson> { Name = "person", Keys = People.Select(x => x.Id).ToArray(), Key = x => x.Id, KeyOf = x => x.Id };
            var roots = new Model<MatrixRoot> { Name = "root", Keys = Roots.Select(x => x.Id).ToArray(), Key = x => x.Id, KeyOf = x => x.Id };
            var items = new Model<MatrixItem> { Name = "item", Keys = Items.Select(x => x.Id).ToArray(), Key = x => x.Id, KeyOf = x => x.Id };

            var personPaths = new[]
            {
                P<MatrixPerson>("one-to-many Reports", x => x.Reports.First().Name, x => x.Reports.First().Id, id => ReportsOf(Person(id)).Select(Of)),
                P<MatrixPerson>("bidirectional Peers", x => x.Peers.First().Name, x => x.Peers.First().Id, id => PeersOf(Person(id)).Select(Of)),
                P<MatrixPerson>("typed bidirectional TypedPeers", x => x.TypedPeers.First().Name, x => x.TypedPeers.First().Id, id => PeersOf(Person(id)).Select(Of)),
                P<MatrixPerson>("bidirectional with link condition FriendPeers", x => x.FriendPeers.First().Name, x => x.FriendPeers.First().Id,
                    id => PeersOf(Person(id), link: l => l.Kind == "friend").Select(Of)),
                P<MatrixPerson>("bidirectional with related-row condition BobPeers", x => x.BobPeers.First().Name, x => x.BobPeers.First().Id,
                    id => PeersOf(Person(id), related: c => c.Name == "Bob").Select(Of)),
                P<MatrixPerson>("directed many-to-many Following", x => x.Following.First().Name, x => x.Following.First().Id, id => FollowingOf(Person(id)).Select(Of)),
                P<MatrixPerson>("one-to-one then bidirectional Manager.Peers", x => x.Manager.Peers.First().Name, x => x.Manager.Peers.First().Id,
                    id => Person(Person(id).ManagerId) is { } manager ? PeersOf(manager).Select(Of) : []),
                P<MatrixPerson>("one-to-one then one-to-many Manager.Reports", x => x.Manager.Reports.First().Name, x => x.Manager.Reports.First().Id,
                    id => Person(Person(id).ManagerId) is { } manager ? ReportsOf(manager).Select(Of) : []),
                P<MatrixPerson>("nested bidirectional Peers.Peers", x => x.Peers.First().Peers.First().Name, x => x.Peers.First().Peers.First().Id,
                    id => PeersOf(Person(id)).SelectMany(p => PeersOf(p)).Select(Of)),
                P<MatrixPerson>("one-to-many then bidirectional Reports.Peers", x => x.Reports.First().Peers.First().Name, x => x.Reports.First().Peers.First().Id,
                    id => ReportsOf(Person(id)).SelectMany(p => PeersOf(p)).Select(Of)),
                P<MatrixPerson>("bidirectional then one-to-many Peers.Reports", x => x.Peers.First().Reports.First().Name, x => x.Peers.First().Reports.First().Id,
                    id => PeersOf(Person(id)).SelectMany(ReportsOf).Select(Of)),
                P<MatrixPerson>("bidirectional then one-to-one Peers.Manager", x => x.Peers.First().Manager.Name, x => x.Peers.First().Manager.Id,
                    id => PeersOf(Person(id)).Select(p => Of(Person(p.ManagerId)))),
                P<MatrixPerson>("bidirectional then directed Peers.Following", x => x.Peers.First().Following.First().Name, x => x.Peers.First().Following.First().Id,
                    id => PeersOf(Person(id)).SelectMany(FollowingOf).Select(Of)),
            };
            var rootPaths = new[]
            {
                P<MatrixRoot>("many-to-many Members", x => x.Members.First().Name, x => x.Members.First().Id, id => MembersOf(Root(id)).Select(Of)),
                P<MatrixRoot>("typed many-to-many TypedMembers", x => x.TypedMembers.First().Name, x => x.TypedMembers.First().Id, id => MembersOf(Root(id)).Select(Of)),
                P<MatrixRoot>("many-to-many with parent condition SameMembers", x => x.SameMembers.First().Name, x => x.SameMembers.First().Id,
                    id => Root(id).Name == "same" ? MembersOf(Root(id)).Select(Of) : []),
                P<MatrixRoot>("many-to-many with link condition RoleMembers", x => x.RoleMembers.First().Name, x => x.RoleMembers.First().Id,
                    id => MembersOf(Root(id), m => m.Role == "a").Select(Of)),
                P<MatrixRoot>("many-to-many with related-row condition BobMembers", x => x.BobMembers.First().Name, x => x.BobMembers.First().Id,
                    id => MembersOf(Root(id)).Where(p => p.Name == "Bob").Select(Of)),
                P<MatrixRoot>("one-to-many Items", x => x.Items.First().Name, x => x.Items.First().Id, id => ItemsOf(Root(id)).Select(Of)),
                P<MatrixRoot>("one-to-many with two-column condition OwnItems", x => x.OwnItems.First().Name, x => x.OwnItems.First().Id,
                    id => ItemsOf(Root(id)).Where(i => i.PersonId == Root(id).OwnerId).Select(Of)),
                P<MatrixRoot>("one-to-one then bidirectional Owner.Peers", x => x.Owner.Peers.First().Name, x => x.Owner.Peers.First().Id,
                    id => Person(Root(id).OwnerId) is { } owner ? PeersOf(owner).Select(Of) : []),
                P<MatrixRoot>("one-to-one then one-to-many Owner.Reports", x => x.Owner.Reports.First().Name, x => x.Owner.Reports.First().Id,
                    id => Person(Root(id).OwnerId) is { } owner ? ReportsOf(owner).Select(Of) : []),
                P<MatrixRoot>("many-to-many then bidirectional Members.Peers", x => x.Members.First().Peers.First().Name, x => x.Members.First().Peers.First().Id,
                    id => MembersOf(Root(id)).SelectMany(p => PeersOf(p)).Select(Of)),
                P<MatrixRoot>("one-to-many, one-to-one then bidirectional Items.Person.Peers", x => x.Items.First().Person.Peers.First().Name,
                    x => x.Items.First().Person.Peers.First().Id, id => ItemsOf(Root(id)).SelectMany(i => PeersOf(Person(i.PersonId))).Select(Of)),
            };
            var itemPaths = new[]
            {
                P<MatrixItem>("one-to-one then many-to-many Root.Members", x => x.Root.Members.First().Name, x => x.Root.Members.First().Id,
                    id => MembersOf(Root(Items.Single(i => i.Id == id).RootId)).Select(Of)),
                P<MatrixItem>("one-to-one then conditioned many-to-many Root.SameMembers", x => x.Root.SameMembers.First().Name, x => x.Root.SameMembers.First().Id,
                    id => Root(Items.Single(i => i.Id == id).RootId) is { Name: "same" } root ? MembersOf(root).Select(Of) : []),
                P<MatrixItem>("two one-to-ones then bidirectional Root.Owner.Peers", x => x.Root.Owner.Peers.First().Name, x => x.Root.Owner.Peers.First().Id,
                    id => Person(Root(Items.Single(i => i.Id == id).RootId).OwnerId) is { } owner ? PeersOf(owner).Select(Of) : []),
            };

            foreach (var path in personPaths) PathChecks(connector, test, people, path);
            foreach (var path in rootPaths) PathChecks(connector, test, roots, path);
            foreach (var path in itemPaths) PathChecks(connector, test, items, path);

            string Ids(IEnumerable<PersonRow> rows) => string.Join(",", rows.Select(x => x.Id).Order());
            SelectChecks(connector, test, people, "one-to-many Reports", q => q.Select(x => x.Reports),
                x => x.Reports.Select(y => y.Id.ToString()), id => ReportsOf(Person(id)).Select(x => x.Id.ToString()));
            SelectChecks(connector, test, people, "bidirectional Peers", q => q.Select(x => x.Peers),
                x => x.Peers.Select(y => y.Id.ToString()), id => PeersOf(Person(id)).Select(x => x.Id.ToString()));
            SelectChecks(connector, test, people, "typed bidirectional TypedPeers", q => q.Select(x => x.TypedPeers),
                x => x.TypedPeers.Select(y => y.Id.ToString()), id => PeersOf(Person(id)).Select(x => x.Id.ToString()));
            SelectChecks(connector, test, people, "bidirectional with link condition FriendPeers", q => q.Select(x => x.FriendPeers),
                x => x.FriendPeers.Select(y => y.Id.ToString()), id => PeersOf(Person(id), link: l => l.Kind == "friend").Select(x => x.Id.ToString()));
            SelectChecks(connector, test, people, "bidirectional with related-row condition BobPeers", q => q.Select(x => x.BobPeers),
                x => x.BobPeers.Select(y => y.Id.ToString()), id => PeersOf(Person(id), related: c => c.Name == "Bob").Select(x => x.Id.ToString()));
            SelectChecks(connector, test, people, "directed many-to-many Following", q => q.Select(x => x.Following),
                x => x.Following.Select(y => y.Id.ToString()), id => FollowingOf(Person(id)).Select(x => x.Id.ToString()));
            SelectChecks(connector, test, people, "nested bidirectional Peers.Peers", q => q.Select(x => x.Peers).Select(x => x.Peers.First().Peers),
                x => x.Peers.Select(y => y.Id + ":" + string.Join(",", y.Peers.Select(z => z.Id).Order())),
                id => PeersOf(Person(id)).Select(y => y.Id + ":" + Ids(PeersOf(y))));
            SelectChecks(connector, test, people, "one-to-one then bidirectional Manager.Peers", q => q.Select(x => x.Manager).Select(x => x.Manager.Peers),
                x => x.Manager == null ? [] : x.Manager.Peers.Select(y => y.Id.ToString()),
                id => Person(Person(id).ManagerId) is { } manager ? PeersOf(manager).Select(x => x.Id.ToString()) : []);
            SelectChecks(connector, test, roots, "many-to-many Members", q => q.Select(x => x.Members),
                x => x.Members.Select(y => y.Id.ToString()), id => MembersOf(Root(id)).Select(x => x.Id.ToString()));
            SelectChecks(connector, test, roots, "typed many-to-many TypedMembers", q => q.Select(x => x.TypedMembers),
                x => x.TypedMembers.Select(y => y.Id.ToString()), id => MembersOf(Root(id)).Select(x => x.Id.ToString()));
            SelectChecks(connector, test, roots, "many-to-many with parent condition SameMembers", q => q.Select(x => x.SameMembers),
                x => x.SameMembers.Select(y => y.Id.ToString()), id => Root(id).Name == "same" ? MembersOf(Root(id)).Select(x => x.Id.ToString()) : []);
            SelectChecks(connector, test, roots, "many-to-many with link condition RoleMembers", q => q.Select(x => x.RoleMembers),
                x => x.RoleMembers.Select(y => y.Id.ToString()), id => MembersOf(Root(id), m => m.Role == "a").Select(x => x.Id.ToString()));
            SelectChecks(connector, test, roots, "many-to-many with related-row condition BobMembers", q => q.Select(x => x.BobMembers),
                x => x.BobMembers.Select(y => y.Id.ToString()), id => MembersOf(Root(id)).Where(p => p.Name == "Bob").Select(x => x.Id.ToString()));
            SelectChecks(connector, test, roots, "one-to-many with two-column condition OwnItems", q => q.Select(x => x.OwnItems),
                x => x.OwnItems.Select(y => y.Id.ToString()), id => ItemsOf(Root(id)).Where(i => i.PersonId == Root(id).OwnerId).Select(x => x.Id.ToString()));
            SelectChecks(connector, test, roots, "many-to-many then bidirectional Members.Peers", q => q.Select(x => x.Members).Select(x => x.Members.First().Peers),
                x => x.Members.Select(y => y.Id + ":" + string.Join(",", y.Peers.Select(z => z.Id).Order())),
                id => MembersOf(Root(id)).Select(y => y.Id + ":" + Ids(PeersOf(y))));
            SelectChecks(connector, test, roots, "one-to-one then bidirectional Owner.Peers", q => q.Select(x => x.Owner).Select(x => x.Owner.Peers),
                x => x.Owner == null ? [] : x.Owner.Peers.Select(y => y.Id.ToString()),
                id => Person(Root(id).OwnerId) is { } owner ? PeersOf(owner).Select(x => x.Id.ToString()) : []);
            SelectChecks(connector, test, items, "one-to-one then many-to-many Root.Members", q => q.Select(x => x.Root).Select(x => x.Root.Members),
                x => x.Root.Members.Select(y => y.Id.ToString()), id => MembersOf(Root(Items.Single(i => i.Id == id).RootId)).Select(x => x.Id.ToString()));

            CombinationChecks(connector, test, people, personPaths);
        }
        finally
        {
            Sql($"DROP TABLE {T("matrix_items")}; DROP TABLE {T("matrix_members")}; DROP TABLE {T("matrix_roots")}; DROP TABLE {T("matrix_links")}; DROP TABLE {T("matrix_people")};");
        }
    }

    private static string Set(IEnumerable<int> ids) => "{" + string.Join(",", ids) + "}";

    private static List<int> Keys<T>(BaseConnector connector, Model<T> model, SelectQuery<T> query) where T : class
        => Result(query.Execute(connector)).Select(model.KeyOf).ToList();

    private static SelectQuery<T> Query<T>(BaseConnector connector, Model<T> model) where T : class
        => new SelectQuery<T>(connector.Options.DefaultSchema).SelectRootColumns().OrderBy(model.Key, SqlDir.ASC);

    // Positive operators match a parent when any reached row matches. Negated operators match a
    // parent when no reached row matches the positive form, including a parent that reaches none.
    private static void PathChecks<T>(BaseConnector connector, Action<string, Action> test, Model<T> model, Path<T> path) where T : class
    {
        string prefix = $"relationship matrix: {model.Name} {path.Label}";
        var leaves = model.Keys.ToDictionary(k => k, k => path.Leaves(k).ToList());
        IEnumerable<int> Where(Func<Leaf, bool> match) => model.Keys.Where(k => leaves[k].Any(match));
        IEnumerable<int> WhereNone(Func<Leaf, bool> match) => model.Keys.Where(k => !leaves[k].Any(match));
        // Every name in the fixture, so a condition that should exclude a row is tested with that row's value.
        var names = People.Select(x => x.Name).Concat(Items.Select(x => x.Name)).Where(x => x != null).Distinct().Order(StringComparer.Ordinal).Append("Nobody").ToList();

        test($"{prefix}: equal and not equal", () =>
        {
            var errors = new List<string>();
            foreach (string name in names)
            {
                Compare(errors, $"= '{name}'", Where(x => x.Name == name), Keys(connector, model, Query(connector, model).Where(path.Name, name, SqlOp.EQ)));
                Compare(errors, $"!= '{name}'", WhereNone(x => x.Name == name), Keys(connector, model, Query(connector, model).Where(path.Name, name, SqlOp.NOT)));
            }
            Report(errors);
        });
        test($"{prefix}: IS NULL and IS NOT NULL", () =>
        {
            var errors = new List<string>();
            Compare(errors, "IS NULL", Where(x => x.Name == null), Keys(connector, model, Query(connector, model).Where(path.Name, SqlNull.NULL, SqlOp.EQ)));
            Compare(errors, "IS NOT NULL", WhereNone(x => x.Name == null), Keys(connector, model, Query(connector, model).Where(path.Name, SqlNull.NULL, SqlOp.NOT)));
            Report(errors);
        });
        test($"{prefix}: LIKE and NOT LIKE", () =>
        {
            // No fixture value contains an upper-case I, so case-sensitive and case-insensitive LIKE agree.
            var errors = new List<string>();
            Compare(errors, "LIKE '%i%'", Where(x => x.Name?.Contains('i') == true), Keys(connector, model, Query(connector, model).Where(path.Name, "%i%", SqlOp.LIKE)));
            Compare(errors, "NOT LIKE '%i%'", WhereNone(x => x.Name?.Contains('i') == true), Keys(connector, model, Query(connector, model).Where(path.Name, "%i%", SqlOp.NOTLIKE)));
            Report(errors);
        });
        test($"{prefix}: IN and NOT IN", () =>
        {
            var errors = new List<string>();
            int[] values = [2, 3];
            Compare(errors, "IN (2,3)", Where(x => x.Id is 2 or 3), Keys(connector, model, Query(connector, model).Where(path.Id, values, SqlArrayOp.IN)));
            Compare(errors, "NOT IN (2,3)", WhereNone(x => x.Id is 2 or 3), Keys(connector, model, Query(connector, model).Where(path.Id, values, SqlArrayOp.NOTIN)));
            Report(errors);
        });
        test($"{prefix}: ordered by the first or last related value", () =>
        {
            var errors = new List<string>();
            foreach (var dir in new[] { SqlDir.ASC, SqlDir.DESC })
            {
                // Ascending sorts by the smallest related value and descending by the largest.
                string KeyOf(int key)
                {
                    var values = leaves[key].Select(x => x.Name).Where(x => x != null).ToList();
                    return values.Count == 0 ? null : dir == SqlDir.ASC ? values.Min(StringComparer.Ordinal) : values.Max(StringComparer.Ordinal);
                }
                var query = new SelectQuery<T>(connector.Options.DefaultSchema).SelectRootColumns().OrderBy(path.Name, dir).ThenBy(model.Key, SqlDir.ASC);
                CompareOrder(errors, dir.ToString(), model.Keys, KeyOf, dir, () => Keys(connector, model, query));
            }
            Report(errors);
        });
        test($"{prefix}: paged filter keeps its total", () =>
        {
            var errors = new List<string>();
            foreach (string name in names.Take(names.Count - 1))
            {
                var expected = Where(x => x.Name == name).ToList();
                var response = Query(connector, model).Where(path.Name, name, SqlOp.EQ).Page(2, 1).ExecuteWithTotalCount(connector);
                var page = Result(response).Select(model.KeyOf).ToList();
                if (response.TotalResults != expected.Count || !page.SequenceEqual(expected.Skip(1).Take(1)))
                    errors.Add($"= '{name}' page 2 of 1: expected {Set(expected.Skip(1).Take(1))} of {expected.Count}, got {Set(page)} of {response.TotalResults}");
            }
            Report(errors);
        });
    }

    private static void SelectChecks<T>(BaseConnector connector, Action<string, Action> test, Model<T> model, string label,
        Func<SelectQuery<T>, SelectQuery<T>> select, Func<T, IEnumerable<string>> read, Func<int, IEnumerable<string>> expected) where T : class
    {
        foreach (string mode in new[] { "sync", "async", "stream" })
            test($"relationship matrix: {model.Name} {label}: selected collection, {mode}", () =>
            {
                var rows = ComplexRelationshipChecks.Read(select(Query(connector, model)), connector, mode);
                Check(rows.Select(model.KeyOf).SequenceEqual(model.Keys), $"Root rows changed: {Set(rows.Select(model.KeyOf))}");
                var errors = new List<string>();
                foreach (var row in rows)
                {
                    string actual = string.Join(" ", read(row).Order(StringComparer.Ordinal));
                    string wanted = string.Join(" ", expected(model.KeyOf(row)).Order(StringComparer.Ordinal));
                    if (actual != wanted) errors.Add($"{model.Name} {model.KeyOf(row)}: expected [{wanted}], got [{actual}]");
                }
                Report(errors);
            });
    }

    // Filters that combine paths, compare two columns, or page and order a selected collection.
    private static void CombinationChecks(BaseConnector connector, Action<string, Action> test, Model<MatrixPerson> people, Path<MatrixPerson>[] paths)
    {
        string schema = connector.Options.DefaultSchema;
        Path<MatrixPerson> Path(string label) => paths.Single(x => x.Label.EndsWith(label, StringComparison.Ordinal));
        var peers = Path(" Peers");
        var reports = Path(" Reports");
        bool Any(Path<MatrixPerson> path, int key, Func<Leaf, bool> match) => path.Leaves(key).Any(match);
        IEnumerable<int> Expect(Func<int, bool> match) => people.Keys.Where(match);
        SelectQuery<MatrixPerson> Query() => RelationshipMatrixChecks.Query(connector, people);

        test("relationship matrix: person root and one-to-one ordering place missing values like SQL Server", () =>
        {
            var errors = new List<string>();
            foreach (var dir in new[] { SqlDir.ASC, SqlDir.DESC })
            {
                var byName = new SelectQuery<MatrixPerson>(schema).SelectRootColumns().OrderBy(x => x.Name, dir).ThenBy(x => x.Id, SqlDir.ASC);
                CompareOrder(errors, $"Name {dir}", people.Keys, k => Person(k).Name, dir, () => Keys(connector, people, byName));
                var byManager = new SelectQuery<MatrixPerson>(schema).SelectRootColumns().OrderBy(x => x.Manager.Name, dir).ThenBy(x => x.Id, SqlDir.ASC);
                CompareOrder(errors, $"Manager.Name {dir}", people.Keys, k => Person(Person(k).ManagerId)?.Name, dir, () => Keys(connector, people, byManager));
            }
            Report(errors);
        });

        test("relationship matrix: person combined filters through one and two relationships", () =>
        {
            var errors = new List<string>();
            // Conditions on the same relationship apply to the same related row.
            Compare(errors, "Peers = Bob AND Peers.Id = 2", Expect(k => Any(peers, k, x => x.Name == "Bob" && x.Id == 2)),
                Keys(connector, people, Query().Where(x => x.Peers.First().Name, "Bob", SqlOp.EQ).Where(x => x.Peers.First().Id, 2, SqlOp.EQ)));
            Compare(errors, "Peers = Bob AND Peers.Id = 3", Expect(k => Any(peers, k, x => x.Name == "Bob" && x.Id == 3)),
                Keys(connector, people, Query().Where(x => x.Peers.First().Name, "Bob", SqlOp.EQ).Where(x => x.Peers.First().Id, 3, SqlOp.EQ)));
            Compare(errors, "Peers = Alice AND Peers != Carl", Expect(k => Any(peers, k, x => x.Name == "Alice") && !Any(peers, k, x => x.Name == "Carl")),
                Keys(connector, people, Query().Where(x => x.Peers.First().Name, "Alice", SqlOp.EQ).Where(x => x.Peers.First().Name, "Carl", SqlOp.NOT)));
            foreach (bool peersFirst in new[] { true, false })
            {
                var and = Query();
                var or = Query();
                var group = or.NewWhere(SqlWhereOp.OR);
                if (peersFirst)
                {
                    and.Where(x => x.Peers.First().Name, "Bob", SqlOp.EQ).Where(x => x.Reports.First().Name, "Dave", SqlOp.EQ);
                    group.Where(x => x.Peers.First().Name, "Alice", SqlOp.EQ).Where(x => x.Reports.First().Name, "Dave", SqlOp.EQ);
                }
                else
                {
                    and.Where(x => x.Reports.First().Name, "Dave", SqlOp.EQ).Where(x => x.Peers.First().Name, "Bob", SqlOp.EQ);
                    group.Where(x => x.Reports.First().Name, "Dave", SqlOp.EQ).Where(x => x.Peers.First().Name, "Alice", SqlOp.EQ);
                }
                or.Where(group);
                string order = peersFirst ? "Peers first" : "Reports first";
                Compare(errors, $"Peers = Bob AND Reports = Dave, {order}", Expect(k => Any(peers, k, x => x.Name == "Bob") && Any(reports, k, x => x.Name == "Dave")),
                    Keys(connector, people, and));
                Compare(errors, $"Peers = Alice OR Reports = Dave, {order}", Expect(k => Any(peers, k, x => x.Name == "Alice") || Any(reports, k, x => x.Name == "Dave")),
                    Keys(connector, people, or));
            }
            var mixed = Query();
            mixed.Where(mixed.NewWhere(SqlWhereOp.OR).Where(x => x.Peers.First().Name, "Alice", SqlOp.EQ).Where(x => x.Name, "Dave", SqlOp.EQ));
            Compare(errors, "Peers = Alice OR Name = Dave", Expect(k => Any(peers, k, x => x.Name == "Alice") || Person(k).Name == "Dave"), Keys(connector, people, mixed));
            Compare(errors, "Peers = Bob AND Name = Alice", Expect(k => Any(peers, k, x => x.Name == "Bob") && Person(k).Name == "Alice"),
                Keys(connector, people, Query().Where(x => x.Peers.First().Name, "Bob", SqlOp.EQ).Where(x => x.Name, "Alice", SqlOp.EQ)));
            Report(errors);
        });

        test("relationship matrix: person two-column filters through relationships", () =>
        {
            var errors = new List<string>();
            Compare(errors, "Peers.ManagerId = Id", Expect(k => PeersOf(Person(k)).Any(p => p.ManagerId == k)),
                Keys(connector, people, Query().Where(x => x.Peers.First().ManagerId, x => (int?)x.Id, SqlOp.EQ)));
            Compare(errors, "Reports.ManagerId = Id", Expect(k => ReportsOf(Person(k)).Any(p => p.ManagerId == k)),
                Keys(connector, people, Query().Where(x => x.Reports.First().ManagerId, x => (int?)x.Id, SqlOp.EQ)));
            Compare(errors, "Following.ManagerId = Id", Expect(k => FollowingOf(Person(k)).Any(p => p.ManagerId == k)),
                Keys(connector, people, Query().Where(x => x.Following.First().ManagerId, x => (int?)x.Id, SqlOp.EQ)));
            Report(errors);
        });

        test("relationship matrix: person filtered, ordered and paged selection of a bidirectional collection", () =>
        {
            var expected = people.Keys.Where(k => !Any(peers, k, x => x.Name == "Alice")).ToList();
            string KeyOf(int key) => PeersOf(Person(key)).Select(x => x.Name).Where(x => x != null).Max(StringComparer.Ordinal);
            var errors = new List<string>();
            var query = new SelectQuery<MatrixPerson>(schema).SelectRootColumns().Select(x => x.Peers)
                .Where(x => x.Peers.First().Name, "Alice", SqlOp.NOT).OrderBy(x => x.Peers.First().Name, SqlDir.DESC).ThenBy(x => x.Id, SqlDir.ASC);
            CompareOrder(errors, "NOT Alice, DESC", expected, KeyOf, SqlDir.DESC, () => Keys(connector, people, query));
            var page = query.Page(1, 1).ExecuteWithTotalCount(connector);
            var rows = Result(page);
            if (page.TotalResults != expected.Count || rows.Count != 1 || !expected.Contains(rows[0].Id))
                errors.Add($"page 1 of 1: expected one of {Set(expected)} with total {expected.Count}, got {Set(rows.Select(x => x.Id))} of {page.TotalResults}");
            else if (rows[0].Peers.Select(x => x.Id).Order().SequenceEqual(PeersOf(Person(rows[0].Id)).Select(x => x.Id).Order()) == false)
                errors.Add($"page 1 of 1: person {rows[0].Id} lost its peers");
            Report(errors);
        });

        test("relationship matrix: person nested page and DISTINCT of a bidirectional collection", () =>
        {
            var errors = new List<string>();
            var paged = Query().Select(x => x.Peers);
            var nested = paged.Selects.GetAll<SelectRelationship>().Single().SubQuery;
            nested.OrderBys.AddStatement(new ColumnOrderBy(nested.Table.PrimaryKey, SqlDir.DESC));
            nested.PagingControls.SetPage(1, 1);
            foreach (var row in Result(paged.Execute(connector)))
            {
                var wanted = PeersOf(Person(row.Id)).Select(x => x.Id).OrderDescending().Take(1);
                if (!row.Peers.Select(x => x.Id).SequenceEqual(wanted))
                    errors.Add($"person {row.Id} first peer by Id DESC: expected {Set(wanted)}, got {Set(row.Peers.Select(x => x.Id))}");
            }
            foreach (var row in Result(Query().Select(x => x.Peers).Distinct().Execute(connector)))
            {
                var wanted = PeersOf(Person(row.Id)).Select(x => x.Id).Order();
                if (!row.Peers.Select(x => x.Id).Order().SequenceEqual(wanted))
                    errors.Add($"DISTINCT person {row.Id}: expected {Set(wanted)}, got {Set(row.Peers.Select(x => x.Id).Order())}");
            }
            Report(errors);
        });

        test("relationship matrix: person projection ordered by a projected bidirectional collection", () =>
        {
            var errors = new List<string>();
            foreach (var dir in new[] { SqlDir.ASC, SqlDir.DESC })
            {
                string KeyOf(int key)
                {
                    var values = PeersOf(Person(key)).Select(x => x.Name).Where(x => x != null).ToList();
                    return values.Count == 0 ? null : dir == SqlDir.ASC ? values.Min(StringComparer.Ordinal) : values.Max(StringComparer.Ordinal);
                }
                var query = new SelectQueryInitializer<MatrixPerson>(schema)
                    .BuildQuery(q => new { Id = q.Select(x => x.Id), Team = q.Select(x => x.Peers) })
                    .OrderBy(x => x.Team.First().Name, dir).ThenBy(x => x.Id, SqlDir.ASC);
                CompareOrder(errors, dir.ToString(), people.Keys, KeyOf, dir, () => Result(query.Execute(connector)).Select(x => x.Id).ToList());
            }
            Report(errors);
        });
    }

    private static void Compare(List<string> errors, string label, IEnumerable<int> expected, List<int> actual)
    {
        var wanted = expected.Order().ToList();
        if (!actual.Order().SequenceEqual(wanted)) errors.Add($"{label}: expected {Set(wanted)}, got {Set(actual.Order())}");
    }

    // Databases place NULL sort keys first or last, so parents without a related value must form
    // one block at either end. The rest follow the related value, then the root key.
    private static void CompareOrder(List<string> errors, string label, IEnumerable<int> keys, Func<int, string> sortKey, SqlDir dir, Func<List<int>> run)
    {
        List<int> actual;
        try { actual = run(); }
        catch (Exception error) { errors.Add($"{label}: {error.GetBaseException().Message}"); return; }
        var valued = keys.Where(k => sortKey(k) != null);
        var expected = (dir == SqlDir.ASC ? valued.OrderBy(sortKey, StringComparer.Ordinal) : valued.OrderByDescending(sortKey, StringComparer.Ordinal))
            .ThenBy(k => k).ToList();
        // Every provider follows SQL Server: rows without a value come first ascending and last descending.
        var missing = keys.Where(k => sortKey(k) == null).Order().ToList();
        expected = dir == SqlDir.ASC ? missing.Concat(expected).ToList() : expected.Concat(missing).ToList();
        if (!actual.SequenceEqual(expected))
            errors.Add($"{label}: expected {Set(expected)}, got {Set(actual)}");
    }

    private static void Report(List<string> errors)
    {
        if (errors.Count > 0) throw new Exception(string.Join("; ", errors));
    }

    private static T Result<T>(SqlResponse<T> response) => response.State == ResponseState.Valid ? response.Result
        : throw new InvalidOperationException(response.Error?.GetBaseException().Message, response.Error);
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    [SqlTable("matrix_people")]
    internal sealed class MatrixPerson
    {
        [SqlPrimaryKey] public int Id { get; set; }
        public string Name { get; set; }
        public int? ManagerId { get; set; }
        [SqlOneToOne(nameof(ManagerId))] public MatrixPerson Manager { get; set; }
        [SqlOneToMany(nameof(ManagerId))] public List<MatrixPerson> Reports { get; set; }
        [SqlBiDirectionalManyToMany("matrix_links", "FromId", "ToId")] public List<MatrixPerson> Peers { get; set; }
        [SqlBiDirectionalManyToMany(typeof(MatrixLink), nameof(MatrixLink.FromId), nameof(MatrixLink.ToId))] public List<MatrixPerson> TypedPeers { get; set; }
        [SqlBiDirectionalManyToMany(typeof(MatrixLink), nameof(MatrixLink.FromId), nameof(MatrixLink.ToId))]
        [SqlConditionChildConstant(nameof(MatrixLink.Kind), "friend", SqlOp.EQ, apply_to_idx: 0)]
        public List<MatrixPerson> FriendPeers { get; set; }
        [SqlBiDirectionalManyToMany("matrix_links", "FromId", "ToId")]
        [SqlConditionChildConstant(nameof(Name), "Bob", SqlOp.EQ, apply_to_idx: 1)]
        public List<MatrixPerson> BobPeers { get; set; }
        [SqlManyToMany("matrix_links", "FromId", "ToId")] public List<MatrixPerson> Following { get; set; }
    }

    [SqlTable("matrix_links")]
    internal sealed class MatrixLink
    {
        public int FromId { get; set; }
        public int ToId { get; set; }
        public string Kind { get; set; }
    }

    [SqlTable("matrix_roots")]
    internal sealed class MatrixRoot
    {
        [SqlPrimaryKey] public int Id { get; set; }
        public string Name { get; set; }
        public int? OwnerId { get; set; }
        [SqlOneToOne(nameof(OwnerId))] public MatrixPerson Owner { get; set; }
        [SqlManyToMany("matrix_members", "RootId", "PersonId")] public List<MatrixPerson> Members { get; set; }
        [SqlManyToMany(typeof(MatrixMember), nameof(MatrixMember.RootId), nameof(MatrixMember.PersonId))] public List<MatrixPerson> TypedMembers { get; set; }
        [SqlManyToMany("matrix_members", "RootId", "PersonId")]
        [SqlConditionParentColumnConstant(nameof(Name), "same", SqlOp.EQ)]
        public List<MatrixPerson> SameMembers { get; set; }
        [SqlManyToMany(typeof(MatrixMember), nameof(MatrixMember.RootId), nameof(MatrixMember.PersonId))]
        [SqlConditionChildConstant(nameof(MatrixMember.Role), "a", SqlOp.EQ, apply_to_idx: 0)]
        public List<MatrixPerson> RoleMembers { get; set; }
        [SqlManyToMany("matrix_members", "RootId", "PersonId")]
        [SqlConditionChildConstant(nameof(MatrixPerson.Name), "Bob", SqlOp.EQ, apply_to_idx: 1)]
        public List<MatrixPerson> BobMembers { get; set; }
        [SqlOneToMany(nameof(MatrixItem.RootId))] public List<MatrixItem> Items { get; set; }
        [SqlOneToMany(nameof(MatrixItem.RootId))]
        [SqlConditionTwoColumn(nameof(OwnerId), nameof(MatrixItem.PersonId), SqlOp.EQ)]
        public List<MatrixItem> OwnItems { get; set; }
    }

    [SqlTable("matrix_members")]
    internal sealed class MatrixMember
    {
        public int RootId { get; set; }
        public int PersonId { get; set; }
        public string Role { get; set; }
    }

    [SqlTable("matrix_items")]
    internal sealed class MatrixItem
    {
        [SqlPrimaryKey] public int Id { get; set; }
        public int RootId { get; set; }
        public int PersonId { get; set; }
        public string Name { get; set; }
        [SqlOneToOne(nameof(RootId))] public MatrixRoot Root { get; set; }
        [SqlOneToOne(nameof(PersonId))] public MatrixPerson Person { get; set; }
    }
}
