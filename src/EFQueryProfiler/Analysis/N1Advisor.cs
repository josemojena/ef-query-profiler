using System.Collections.Immutable;
using System.Globalization;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFQueryProfiler.Analysis;

/// <summary>
/// For each N+1, what the loop repeats and the LINQ that would replace it. The evidence is the repeated
/// SQL, the EF Core model of the context that ran it and the call before the loop; what it cannot see,
/// it says it does not know. It suggests code, and never changes the app's.
/// </summary>
internal static class N1Advisor
{
    private const int Listed = 10;
    private const string Generic =
        "The loop runs the same statement for each item: load them with the query before, with Include or a projection, or read them all at once with Contains.";

    /// <param name="root">The project root, to read the app's own statements; null not to read them.</param>
    public static Dictionary<string, N1Fix> Fixes(Profile profile, string? root = null)
    {
        var fixes = new Dictionary<string, N1Fix>();
        foreach (var warning in profile.Warnings)
            if (warning is { Kind: WarningKind.NPlusOne, QueryIds: [var first, ..] })
                fixes[first] = Fix(profile, warning.QueryIds, root);
        return fixes;
    }

    private static N1Fix Fix(Profile profile, ImmutableArray<string> ids, string? root)
    {
        var queries = profile.Queries.Where(q => ids.Contains(q.Id)).ToList();
        var first = queries[0];
        var ops = queries.Select(q => q.OpId).OfType<string>().Distinct()
            .Select(id => profile.Operations.First(op => op.Id == id)).ToList();
        var basis = new N1Fix(
            ops.Count > 0 ? Label(ops[0]) : "SQL",
            ops.Count > 0 ? ops.Count : queries.Count,
            first.Origin is [var frame, ..] ? frame : null,
            null, null, null, [], null, FixConfidence.Low);
        if (ops.Any(op => op.Model != ops[0].Model || op.Action != ops[0].Action))
            return basis with { Note = "The calls differ: no single query replaces them." };
        if (SqlWrite.Parse(first.Sql) is { } write)
            return Writes(basis, write, queries, ops.Count > 0 ? ops.Sum(op => op.QueryIds.Length) : queries.Count);
        if (SqlStatement.Parse(first.Sql) is not { } loop || loop.Keys.Length == 0)
            return basis with { Note = Generic };
        if (KeyOf(loop, queries) is not { } key)
            return basis with { Note = "More than one value changes each time: no single query replaces the loop as it is." };

        var values = ValuesOf(key.Parameter, queries);
        var mapped = first.Model is { } model ? Mapped.Find(model, loop.Table) : null;
        var property = mapped?.Property(key.Column);
        var loopQueries = ops.Count > 0 ? ops.Sum(op => op.QueryIds.Length) : queries.Count;
        var context = new Context(profile, first, ops.FirstOrDefault(), loop, mapped, values, loopQueries, basis.Times, root, Call("Skip", loop.Offset, queries), Call("Take", loop.Limit, queries));
        var found = property switch
        {
            null => null,
            _ when property.GetContainingForeignKeys().FirstOrDefault(fk => fk.Properties.Count == 1) is { } fk => Children(context, fk),
            _ when property.IsPrimaryKey() => Parent(context, property),
            _ => null,
        } ?? Unrelated(context, property?.Name ?? key.Column);

        var notes = new List<string>();
        if (found.Note is { } note)
            notes.Add(note);
        if (loop.OtherFilters)
            notes.Add($"The loop also filters on more than {property?.Name ?? key.Column}: keep those filters in the new query.");
        if (context.Skip + context.Take != "" && (loop.OtherOrder || loop.Order.Any(o => mapped?.Property(o.Column) is null)))
            notes.Add("Its order decides which rows it takes, and cannot be written here: keep its OrderBy in the new query.");
        if (values.Length > 0 && values.Distinct().Count() < basis.Times)
            notes.Add($"{basis.Times - values.Distinct().Count()} of the {basis.Times} calls repeat a {property?.Name ?? key.Column} already asked for.");
        if (mapped?.Entity.GetDeclaredQueryFilters().Count > 0)
            notes.Add($"{mapped.Entity.ClrType.Name} has a global query filter: each option applies it, as the loop did.");

        return basis with
        {
            Varying = new FixVarying(property?.Name ?? key.Column, [.. values.Distinct().Take(Listed)], values.Distinct().Count()),
            Source = found.Source,
            Relation = found.Relation,
            Options = found.Options,
            Note = notes.Count > 0 ? string.Join(" ", notes) : null,
            Confidence = loop.OtherFilters && found.Confidence == FixConfidence.High ? FixConfidence.Medium : found.Confidence,
        };
    }

    // Npgsql's default MaxBatchSize: 2,000 inserts in one SaveChanges took two commands.
    private const int NpgsqlBatchSize = 1000;

    /// <summary>
    /// A loop of writes. SaveChanges once after it sends them together; ExecuteUpdate or ExecuteDelete
    /// with Contains only where they behave as the loop did: no concurrency token, the same values for
    /// every row, and no relation EF Core cascades in memory.
    /// </summary>
    private static N1Fix Writes(N1Fix basis, SqlWrite write, List<QueryRecord> queries, int loopQueries)
    {
        var first = queries[0];
        if (first.Model is not { } model || Mapped.Find(model, write.Table) is not { } mapped)
            return basis with { Note = "The loop writes one row at a time: save them together after it, or write them all with one statement." };

        var entity = mapped.Entity;
        var set = SetName(first.Context, entity);
        var item = Camel(entity.ClrType.Name);
        var verb = write.Kind.ToString().ToUpperInvariant();
        var key = write.Keys is [var only] && mapped.Property(only.Column) is { } property && property.IsPrimaryKey() ? (Property: property, only.Parameter) : default;
        var keyValues = key.Property is null ? [] : ValuesOf(key.Parameter, queries);
        var options = new List<FixOption>();
        var notes = new List<string> { $"Each call wrote one {verb} on {write.Table}." };
        var confidence = FixConfidence.High;

        if (first.Source == CommandSource.SaveChanges)
        {
            var change = write.Kind switch
            {
                WriteKind.Insert => $"    db.{set}.Add({item});",
                WriteKind.Update => $"    // change {item}, as the loop does now",
                _ => $"    db.{set}.Remove({item});",
            };
            options.Add(new FixOption(
                "One SaveChanges after the loop", "SaveChanges",
                [
                    new($"foreach (var {item} in {Camel(set)})"),
                    new("{"),
                    new(change),
                    new("}"),
                    new("await db.SaveChangesAsync();", true),
                ],
                (basis.Times + NpgsqlBatchSize - 1) / NpgsqlBatchSize, loopQueries,
                "EF Core sends the statements together, up to 1,000 in one command with Npgsql. AddRange instead of Add changes nothing: what saves queries is calling SaveChanges once."
                    + " It is one transaction: all of them are saved or none, where the loop kept the rows saved before a failure."
                    + (write.Kind == WriteKind.Insert ? $" Generated keys are set on each {item} when SaveChanges returns: code in the loop that reads them goes after it." : "")));
            if (write.Kind == WriteKind.Insert && basis.Times >= NpgsqlBatchSize)
                notes.Add("For many thousands of rows, Npgsql's binary COPY (BeginBinaryImport) is faster than any batch: EF Core has no bulk insert of its own.");
            if (write.Kind != WriteKind.Insert)
            {
                if (WhyNotInOneStatement(write, mapped, key.Property, queries) is { } why)
                    notes.Add(why);
                else
                    options.Add(OneStatement(
                        write, mapped, set, key.Property!, keyValues, queries, loopQueries, "One statement, without the change tracker",
                        "It skips the change tracker: entities already loaded keep their old values, and SaveChanges interceptors and events do not run. "));
            }
        }
        else if (key.Property is not null && write.Kind != WriteKind.Insert)
        {
            var values = SetValues(write, queries);
            if (write.Kind == WriteKind.Update && values is { Same: false })
                notes.Add("Each row gets its own value: one ExecuteUpdate cannot do that; loading them and calling SaveChanges once writes them in one go.");
            else
            {
                var title = write.Kind == WriteKind.Update && values is null ? "One statement for all of them, if every row gets the same value" : "One statement for all of them";
                options.Add(OneStatement(write, mapped, set, key.Property, keyValues, queries, loopQueries, title));
                if (title.Contains(" if ", StringComparison.Ordinal))
                    confidence = FixConfidence.Medium;
            }
            if (write.OtherFilters)
                notes.Add("The loop also filters on more than the key: keep those filters in the new statement.");
        }
        else
        {
            notes.Add("The loop writes with more than a key changing each time: no single statement replaces it as it is.");
            confidence = FixConfidence.Low;
        }

        return basis with
        {
            Varying = key.Property is null ? null : new FixVarying(key.Property.Name, [.. keyValues.Distinct().Take(Listed)], keyValues.Distinct().Count()),
            Options = [.. options],
            Note = string.Join(" ", notes),
            Confidence = confidence,
        };
    }

    /// <summary>Why ExecuteUpdate or ExecuteDelete would not do what the loop's SaveChanges did; null when they would.</summary>
    private static string? WhyNotInOneStatement(SqlWrite write, Mapped mapped, IProperty? key, List<QueryRecord> queries)
    {
        if (mapped.Entity.GetProperties().Any(p => p.IsConcurrencyToken))
            return $"{mapped.Entity.ClrType.Name} has a concurrency token that SaveChanges checks: ExecuteUpdate and ExecuteDelete would not, so stay with SaveChanges.";
        if (key is null || write.OtherFilters)
            return "Each statement finds its row by more than its key: stay with SaveChanges.";
        if (write.Kind == WriteKind.Delete
            && mapped.Entity.GetReferencingForeignKeys().FirstOrDefault(fk => fk.DeleteBehavior is DeleteBehavior.ClientCascade or DeleteBehavior.ClientSetNull) is { } fk)
            return $"Deleting a {mapped.Entity.ClrType.Name} makes EF Core change the {fk.DeclaringEntityType.ClrType.Name} rows it has loaded: ExecuteDelete would leave them to the database.";
        return SetValues(write, queries) switch
        {
            _ when write.Kind == WriteKind.Delete => null,
            null => "ExecuteUpdate fits only if every row gets the same values, and they are hidden here: EnableSensitiveDataLogging() shows them.",
            { Same: false } => "Each row gets its own values: only SaveChanges writes them in one go.",
            _ => null,
        };
    }

    private sealed record SetValuesSeen(bool Same, ImmutableArray<object?> First);

    /// <summary>Whether every UPDATE of the loop set the same values; null when they are hidden.</summary>
    private static SetValuesSeen? SetValues(SqlWrite write, List<QueryRecord> queries)
    {
        var first = ImmutableArray.CreateBuilder<object?>();
        var same = true;
        foreach (var value in write.Sets)
        {
            if (value.Parameter is null)
            {
                first.Add(null);
                continue;
            }
            var values = ValuesOf(value.Parameter, queries);
            if (values.IsEmpty)
                return null;
            same &= values.Distinct().Count() == 1;
            first.Add(values[0]);
        }
        return new SetValuesSeen(same, first.ToImmutable());
    }

    private static FixOption OneStatement(
        SqlWrite write, Mapped mapped, string set, IProperty key, ImmutableArray<object?> keyValues, List<QueryRecord> queries, int loopQueries, string title,
        string before = "")
    {
        var e = Letter(mapped.Entity);
        var keys = Camel(key.Name) + "s";
        var seen = SetValues(write, queries);
        var setters = write.Sets.Select((value, i) =>
            mapped.Property(value.Column) is { } property
                ? $".SetProperty({e} => {e}.{property.Name}, {(value.Parameter is null ? "/* as the loop sets it */ default" : seen is null ? "/* the value */ default" : Literal(seen.First[i]))})"
                : $"/* {value.Column}, as the loop sets it */");
        var method = write.Kind == WriteKind.Update ? "ExecuteUpdateAsync" : "ExecuteDeleteAsync";
        return new FixOption(
            title, method[..^5],
            [
                new(KeyList(keys, key, keyValues)),
                new($"await db.{set}"),
                new($"    .Where({e} => {keys}.Contains({e}.{key.Name}))"),
                new(write.Kind == WriteKind.Update ? $"    .ExecuteUpdateAsync(s => s{string.Concat(setters)});" : "    .ExecuteDeleteAsync();"),
            ],
            1, loopQueries,
            $"{before}{method} returns how many rows it changed. Global query filters apply to it as they did to the loop.");
    }

    private sealed record Context(
        Profile Profile,
        QueryRecord First,
        OperationRecord? FirstOperation,
        SqlStatement Loop,
        Mapped? Mapped,
        ImmutableArray<object?> Values,
        int LoopQueries,
        int Times,
        string? Root,
        string Skip,
        string Take)
    {
        /// <summary>The loop's Skip and Take, to write after its order.</summary>
        public string Page => Skip + (Read == Read.First ? "" : Take);

        public Read Read => Loop.Select switch
        {
            SelectKind.Count => Read.Count,
            SelectKind.Exists => Read.Exists,
            // EF Core writes First as LIMIT 1 and Single as LIMIT 2; a Take is a parameter, or its own number.
            _ when Loop.Limit == "1" || Loop.Limit == "2" && FirstOperation?.Action.StartsWith("Single", StringComparison.Ordinal) == true => Read.First,
            _ => Read.List,
        };
    }

    private enum Read
    {
        List,
        First,
        Count,
        Exists,
    }

    private sealed record Found(
        ImmutableArray<FixOption> Options,
        FixConfidence Confidence,
        FixSource? Source = null,
        string? Relation = null,
        string? Note = null);

    /// <summary>The loop reads the rows that point to each item: <c>Post.AuthorId = user.Id</c>.</summary>
    private static Found? Children(Context c, IForeignKey fk)
    {
        var child = c.Mapped!;
        var principal = Mapped.Of(fk.PrincipalEntityType);
        var keyProperty = fk.Properties[0];
        var relation = $"{child.Entity.ClrType.Name}.{keyProperty.Name} points to {fk.PrincipalEntityType.ClrType.Name}";
        var sourceOp = principal is null ? null : SourceOf(c, principal.Table, rows => rows == c.Times);
        var source = sourceOp is null ? null : Mapped.Statement(c.Profile, sourceOp);

        var p = Letter(child.Entity);
        var childSet = SetName(c.First.Context, child.Entity);
        var order = OrderOf(c.Loop, child, p);
        var shape = ShapeOf(c.Loop, child, p);
        var keys = Camel(keyProperty.Name) + "s";
        var sourceQueries = sourceOp?.QueryIds.Length ?? 0;
        var options = new List<FixOption>();

        if (sourceOp is not null && fk.PrincipalToDependent is { } navigation && principal is not null && source is not null)
        {
            var u = Letter(principal.Entity, avoid: p);
            var inner = $"{u}.{navigation.Name}{order}{c.Page}{shape.Select}";
            var before = SourceShapeOf(c, source, principal, sourceOp);
            var (asEntities, asProjection) = Titles(before, SetName(c.First.Context, principal.Entity));
            if (before.Entities && c.Read is Read.List or Read.First)
            {
                var take = c.Read == Read.First ? ".Take(1)" : "";
                options.Add(new FixOption(
                    asEntities,
                    "include",
                    [
                        new($"var {Camel(SetName(c.First.Context, principal.Entity))} = await db.{SetName(c.First.Context, principal.Entity)}"),
                        new($"    .Include({u} => {u}.{navigation.Name}{order}{c.Page}{take})", true),
                        new("    // … the rest of your query, as it is"),
                        new($"    {Terminal(sourceOp.Action)};"),
                    ],
                    1,
                    sourceQueries + c.LoopQueries,
                    $"Each {Camel(principal.Entity.ClrType.Name)} comes with its {navigation.Name}; the loop goes."
                        + (shape.Select.Length > 0 ? $" Include reads every column of {child.Entity.ClrType.Name}; the loop read only {string.Join(", ", shape.Properties)}." : "")
                        + (SqlStatement.HasJoin(c.Profile.Queries.First(q => q.Id == sourceOp.QueryIds[0]).Sql)
                            ? " The query already joins another table: if that is a collection too, add AsSplitQuery() so the rows do not multiply."
                            : "")));
            }
            if (before.Projected is { } projected)
            {
                var member = c.Read switch
                {
                    Read.Count => $"{navigation.Name}Count = {u}.{navigation.Name}.Count()",
                    Read.Exists => $"Has{navigation.Name} = {u}.{navigation.Name}.Any()",
                    Read.First => $"First{child.Entity.ClrType.Name} = {inner}.FirstOrDefault()",
                    _ => $"{navigation.Name} = {inner}.ToList()",
                };
                options.Add(new FixOption(
                    asProjection,
                    "projection",
                    SourceQuery(c.First.Context, principal, sourceOp, u, projected, member),
                    1,
                    sourceQueries + c.LoopQueries,
                    $"Each {Camel(principal.Entity.ClrType.Name)} comes with its {member[..member.IndexOf(' ', StringComparison.Ordinal)]}; the loop goes. Projecting into a class of yours? Add the member there."));
            }
        }

        var keySource = sourceOp is not null && principal is not null
            ? $"var {keys} = {Camel(SetName(c.First.Context, principal.Entity))}.Select({Letter(principal.Entity, avoid: p)} => {Letter(principal.Entity, avoid: p)}.{fk.PrincipalKey.Properties[0].Name}).ToList();"
            : KeyList(keys, keyProperty, c.Values);
        var item = $"{Camel(fk.PrincipalEntityType.ClrType.Name)}.{fk.PrincipalKey.Properties[0].Name}";
        options.Add(Batch(c, child, childSet, p, keyProperty.Name, keys, keySource, order, shape, sourceQueries, fk.PrincipalEntityType.ClrType.Name, item));

        return new Found(
            [.. options],
            sourceOp is not null ? FixConfidence.High : FixConfidence.Medium,
            sourceOp is null ? null : new FixSource(Label(sourceOp), sourceOp.Origin is [var frame, ..] ? frame : null, RowsOf(c.Profile, sourceOp) ?? 0),
            relation);
    }

    /// <summary>The loop looks up the item each row points to: <c>User.Id = post.AuthorId</c>.</summary>
    private static Found? Parent(Context c, IProperty key)
    {
        var parent = c.Mapped!;
        var candidates = parent.Entity.GetReferencingForeignKeys()
            .Where(fk => fk.Properties.Count == 1 && fk.PrincipalKey.Properties[0] == key)
            .Select(fk => (Fk: fk, Dependent: Mapped.Of(fk.DeclaringEntityType)))
            .Where(each => each.Dependent is not null)
            .ToList();
        var (fk, dependent, sourceOp) = candidates
            .Select(each => (each.Fk, each.Dependent, Op: SourceOf(c, each.Dependent!.Table, rows => rows >= c.Times)))
            .OrderByDescending(each => each.Op?.StartMs ?? double.MinValue)
            .FirstOrDefault(each => each.Op is not null || candidates.Count == 1);
        if (fk is null || dependent is null)
            return null;

        var u = Letter(parent.Entity);
        var d = Letter(dependent.Entity, avoid: u);
        var parentSet = SetName(c.First.Context, parent.Entity);
        var dependentSet = SetName(c.First.Context, dependent.Entity);
        var shape = ShapeOf(c.Loop, parent, u);
        var keys = Camel(fk.Properties[0].Name) + "s";
        var sourceQueries = sourceOp?.QueryIds.Length ?? 0;
        var source = sourceOp is null ? null : Mapped.Statement(c.Profile, sourceOp);
        var options = new List<FixOption>();

        if (sourceOp is not null && source is not null && fk.DependentToPrincipal is { } navigation)
        {
            var bang = fk.IsRequired ? "" : "!";
            var before = SourceShapeOf(c, source, dependent, sourceOp);
            var (asEntities, asProjection) = Titles(before, dependentSet);
            if (before.Entities)
                options.Add(new FixOption(
                    asEntities, "include",
                    [
                        new($"var {Camel(dependentSet)} = await db.{dependentSet}"),
                        new($"    .Include({d} => {d}.{navigation.Name})", true),
                        new("    // … the rest of your query, as it is"),
                        new($"    {Terminal(sourceOp.Action)};"),
                    ],
                    1, sourceQueries + c.LoopQueries,
                    $"Each {Camel(dependent.Entity.ClrType.Name)} comes with its {navigation.Name}; the loop of lookups goes."));
            if (before.Projected is { } projected)
            {
                var member = shape.Properties switch
                {
                    [] => $"{navigation.Name} = {d}.{navigation.Name}",
                    [var one] => $"{navigation.Name}{one} = {d}.{navigation.Name}{bang}.{one}",
                    var many => $"{navigation.Name} = new {{ {string.Join(", ", many.Select(name => $"{d}.{navigation.Name}{bang}.{name}"))} }}",
                };
                options.Add(new FixOption(
                    asProjection, "projection",
                    SourceQuery(c.First.Context, dependent, sourceOp, d, projected, member),
                    1, sourceQueries + c.LoopQueries,
                    $"Each {Camel(dependent.Entity.ClrType.Name)} comes with its {navigation.Name}; the loop of lookups goes."));
            }
        }

        var keySource = sourceOp is not null
            ? $"var {keys} = {Camel(dependentSet)}.Select({d} => {d}.{fk.Properties[0].Name}).Distinct().ToList();"
            : KeyList(keys, fk.Properties[0], c.Values);
        var byKey = Camel(fk.DependentToPrincipal?.Name ?? parent.Entity.ClrType.Name) + "s";
        options.Add(new FixOption(
            "One query for all of them", "Contains",
            [
                new(keySource),
                new($"var {byKey} = await db.{parentSet}"),
                new($"    .Where({u} => {keys}.Contains({u}.{key.Name}))"),
                .. shape.Properties.Length > 0
                    ? [new FixLine($"    .Select({u} => new {{ {string.Join(", ", shape.Properties.Prepend(key.Name).Distinct().Select(name => $"{u}.{name}"))} }})")]
                    : ImmutableArray<FixLine>.Empty,
                new($"    .ToDictionaryAsync({u} => {u}.{key.Name});"),
            ],
            sourceQueries + 1, sourceQueries + c.LoopQueries,
            $"Then find each one with {byKey}[{Camel(dependent.Entity.ClrType.Name)}.{fk.Properties[0].Name}]."
                + (fk.IsRequired ? "" : $" A {Camel(dependent.Entity.ClrType.Name)} with no {fk.Properties[0].Name} has none: leave it out of {keys}.")
                + (c.FirstOperation?.Action.StartsWith("Find", StringComparison.Ordinal) == true
                    ? " FindAsync looks in the change tracker first, so an item already loaded costs no query."
                    : "")));

        return new Found(
            [.. options],
            sourceOp is not null ? FixConfidence.High : FixConfidence.Medium,
            sourceOp is null ? null : new FixSource(Label(sourceOp), sourceOp.Origin is [var frame, ..] ? frame : null, RowsOf(c.Profile, sourceOp) ?? 0),
            $"{dependent.Entity.ClrType.Name}.{fk.Properties[0].Name} points to {parent.Entity.ClrType.Name}");
    }

    /// <summary>No relation of the model explains the key: only the generic way, with Contains.</summary>
    private static Found Unrelated(Context c, string keyName)
    {
        var p = c.Mapped is null ? char.ToLowerInvariant(c.Loop.Table[0]).ToString() : Letter(c.Mapped.Entity);
        var set = c.Mapped is null ? c.Loop.Table : SetName(c.First.Context, c.Mapped.Entity);
        var keys = Camel(keyName) + "s";
        var keyProperty = c.Mapped?.Property(c.Loop.Keys[0].Column);
        var option = new FixOption(
            "One query for all of them", "Contains",
            [
                new(keyProperty is null ? $"List<object> {keys} = [/* the {keyName} values the loop used */];" : KeyList(keys, keyProperty, c.Values)),
                new($"var {Camel(set)} = await db.{set}"),
                new($"    .Where({p} => {keys}.Contains({p}.{keyName}))"),
                new("    .ToListAsync();"),
            ],
            1, c.LoopQueries,
            $"Then match each item to its rows by {keyName}"
                + (c.Skip + c.Take is { Length: > 0 } page ? $": the loop kept only {page} of each." : "."));
        return new Found([option], FixConfidence.Low);
    }

    private static FixOption Batch(
        Context c, Mapped child, string childSet, string p, string keyName, string keys, string keySource,
        string order, Shape shape, int sourceQueries, string principalName, string item)
    {
        var keyBase = keyName.EndsWith("Id", StringComparison.Ordinal) && keyName.Length > 2 ? keyName[..^2] : principalName;
        var head = new List<FixLine> { new(keySource) };
        var filter = $"    .Where({p} => {keys}.Contains({p}.{keyName}))";
        List<FixLine> body;
        string note;
        string title = "One query for all of them";
        string shortName = "Contains";
        switch (c.Read)
        {
            case Read.Count:
                var counts = Camel(child.Entity.ClrType.Name) + "Counts";
                body =
                [
                    new($"var {counts} = await db.{childSet}"),
                    new(filter),
                    new($"    .GroupBy({p} => {p}.{keyName})"),
                    new("    .Select(g => new { g.Key, Count = g.Count() })"),
                    new("    .ToDictionaryAsync(g => g.Key, g => g.Count);"),
                ];
                note = $"Take each one's with {counts}.GetValueOrDefault({item}): one with none is missing, so it counts 0.";
                shortName = "GroupBy";
                break;
            case Read.Exists:
                var with = $"{Camel(keyBase)}sWith{SetNameOrPlural(childSet)}";
                body =
                [
                    new($"var {with} = await db.{childSet}"),
                    new(filter),
                    new($"    .Select({p} => {p}.{keyName})"),
                    new("    .ToHashSetAsync();"),
                ];
                note = $"Then ask {with}.Contains({item}) for each one.";
                break;
            default:
                var rows = Camel(childSet);
                var lookup = $"{rows}By{keyBase}";
                body =
                [
                    new($"var {rows} = await db.{childSet}"),
                    new(filter),
                    .. order.Length > 0 ? [new FixLine("    " + order)] : ImmutableArray<FixLine>.Empty,
                    .. shape.Properties.Length > 0
                        ? [new FixLine($"    .Select({p} => new {{ {string.Join(", ", shape.Properties.Prepend(keyName).Distinct().Select(name => $"{p}.{name}"))} }})")]
                        : ImmutableArray<FixLine>.Empty,
                    new("    .ToListAsync();"),
                    new($"var {lookup} = {rows}.ToLookup({p} => {p}.{keyName});"),
                ];
                note = c.Read == Read.First
                    ? $"It reads every match: take the first of each with {lookup}[{item}]{c.Page}.FirstOrDefault()."
                    : c.Page.Length > 0
                    ? $"It reads every match: take each one's with {lookup}[{item}]{c.Page}."
                    : $"Then take each one's with {lookup}[{item}]: one with none gets an empty list.";
                break;
        }
        return new FixOption(
            title, shortName, [.. head, .. body], sourceQueries + 1, sourceQueries + c.LoopQueries,
            note + " PostgreSQL gets the keys as one array parameter, so the SQL keeps one shape however many there are.");
    }

    private static string SetNameOrPlural(string set) => set.StartsWith("Set<", StringComparison.Ordinal) ? "Rows" : set;

    /// <summary>The query before, its Select written from its SQL, with the loop's member added.</summary>
    private static ImmutableArray<FixLine> SourceQuery(Type? context, Mapped source, OperationRecord op, string u, ImmutableArray<string> projected, string member)
    {
        var set = SetName(context, source.Entity);
        return
        [
            new($"var {Camel(set)} = await db.{set}"),
            new("    // … your Where and OrderBy, as they are"),
            new($"    .Select({u} => new"),
            new("    {"),
            .. projected.Select(name => new FixLine($"        {u}.{name},")),
            new($"        {member},", true),
            new("    })"),
            new($"    {Terminal(op.Action)};"),
        ];
    }

    /// <summary>
    /// How the query before reads its rows: whole entities, or a projection and the properties it selects.
    /// Both when its SQL reads every column and its code cannot be read to tell.
    /// </summary>
    private sealed record SourceShape(bool Entities, ImmutableArray<string>? Projected)
    {
        public bool Either => Entities && Projected is not null;
    }

    private static SourceShape SourceShapeOf(Context c, SqlStatement source, Mapped mapped, OperationRecord op)
    {
        if (source.Select != SelectKind.Columns)
            return new SourceShape(false, null);
        var names = source.Columns.Select(mapped.Property).ToList();
        if (names.Any(name => name is null))
            return new SourceShape(false, null);
        ImmutableArray<string> properties = [.. names.Select(name => name!.Name)];
        if (!mapped.AllColumns.IsSubsetOf(source.Columns))
            return new SourceShape(false, properties);
        return SourceCode.Projects(c.Root, op.Origin is [var frame, ..] ? frame : null) switch
        {
            true => new SourceShape(false, properties),
            false => new SourceShape(true, null),
            null => new SourceShape(true, properties),
        };
    }

    private static (string Entities, string Projection) Titles(SourceShape shape, string set) => shape.Either
        ? ($"In the query before, if it loads whole {set}", "In the query before, if it projects with Select")
        : ("In the query before", "In the query before");

    private sealed record Shape(string Select, ImmutableArray<string> Properties);

    /// <summary>What the loop read of each row: whole entities, or some properties.</summary>
    private static Shape ShapeOf(SqlStatement loop, Mapped mapped, string p)
    {
        if (loop.Select != SelectKind.Columns || mapped.AllColumns.IsSubsetOf(loop.Columns))
            return new Shape("", []);
        var names = loop.Columns.Select(mapped.Property).ToList();
        if (names.Any(name => name is null))
            return new Shape("", []);
        ImmutableArray<string> properties = [.. names.Select(name => name!.Name)];
        return new Shape(
            properties is [var one] ? $".Select({p} => {p}.{one})" : $".Select({p} => new {{ {string.Join(", ", properties.Select(name => $"{p}.{name}"))} }})",
            properties);
    }

    private static string OrderOf(SqlStatement loop, Mapped mapped, string p)
    {
        var parts = new List<string>();
        foreach (var column in loop.Order)
        {
            if (mapped.Property(column.Column) is not { } property)
                return "";
            var verb = (parts.Count == 0 ? "OrderBy" : "ThenBy") + (column.Descending ? "Descending" : "");
            parts.Add($".{verb}({p} => {p}.{property.Name})");
        }
        return string.Concat(parts);
    }

    /// <summary>The loop's Skip or Take: with its number when every call used the same one, else left to write.</summary>
    private static string Call(string method, string? operand, List<QueryRecord> queries)
    {
        if (operand is null)
            return "";
        if (operand.Length > 0 && char.IsAsciiDigit(operand[0]))
            return $".{method}({operand})";
        return ValuesOf(operand, queries).Distinct().ToList() is [{ } only]
            ? $".{method}({Literal(only)})"
            : $".{method}(/* as the loop does */)";
    }

    private static string KeyList(string name, IProperty key, ImmutableArray<object?> values)
    {
        var type = CSharpType(key.ClrType);
        var distinct = values.Distinct().ToList();
        if (distinct.Count == 0)
            return $"List<{type}> {name} = [/* the {key.Name} values the loop used */];";
        var shown = distinct.Take(Listed).Select(Literal);
        var more = distinct.Count > Listed ? $", /* … {distinct.Count - Listed} more */" : "";
        return $"List<{type}> {name} = [{string.Join(", ", shown)}{more}];";
    }

    private static string Literal(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
        bool flag => flag ? "true" : "false",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "null",
    };

    private static string CSharpType(Type type) => Nullable.GetUnderlyingType(type) is { } inner ? CSharpType(inner) + "?" : type switch
    {
        _ when type == typeof(int) => "int",
        _ when type == typeof(long) => "long",
        _ when type == typeof(short) => "short",
        _ when type == typeof(string) => "string",
        _ when type == typeof(bool) => "bool",
        _ when type == typeof(decimal) => "decimal",
        _ => type.Name,
    };

    /// <summary>How the query before ended: its terminal call, awaited when it was async.</summary>
    private static string Terminal(string action) => action switch
    {
        "foreach" or "await foreach" => ".ToListAsync()",
        _ when action.Contains(' ', StringComparison.Ordinal) => ".ToListAsync()",
        _ => $".{action}()",
    };

    private static (string Column, string Parameter)? KeyOf(SqlStatement loop, List<QueryRecord> queries)
    {
        if (loop.Keys is [var only])
            return only;
        var changing = loop.Keys.Where(k => ValuesOf(k.Parameter, queries) is { Length: > 0 } values && values.Distinct().Count() > 1).ToList();
        return changing is [var one] ? one : null;
    }

    private static ImmutableArray<object?> ValuesOf(string parameter, List<QueryRecord> queries)
    {
        var bare = Bare(parameter);
        var values = ImmutableArray.CreateBuilder<object?>();
        foreach (var query in queries)
        {
            var index = query.ParamNames.Select(Bare).ToList().IndexOf(bare);
            if (index < 0 || index >= query.Params.Length)
                return [];
            values.Add(query.Params[index]);
        }
        return values.ToImmutable();
    }

    private static string Bare(string name) => name.TrimStart('@', ':', '$');

    private static OperationRecord? SourceOf(Context c, string table, Func<int, bool> rowsMatch) =>
        c.Profile.Operations
            .Where(op => op.StartMs < c.First.StartMs && op != c.FirstOperation && op.Model == table)
            .LastOrDefault(op => RowsOf(c.Profile, op) is { } rows && rowsMatch(rows));

    private static int? RowsOf(Profile profile, OperationRecord op) =>
        op.QueryIds is [var first, ..] ? profile.Queries.FirstOrDefault(q => q.Id == first)?.Rows : null;

    private static string Label(OperationRecord op) => op.Model is null ? op.Action : $"{op.Model}.{op.Action}";

    internal static string SetName(Type? context, IEntityType entity) =>
        context?.GetProperties().FirstOrDefault(p => p.PropertyType == typeof(DbSet<>).MakeGenericType(entity.ClrType))?.Name
        ?? $"Set<{entity.ClrType.Name}>()";

    internal static string Letter(IEntityType entity, string? avoid = null)
    {
        var letter = char.ToLowerInvariant(entity.ClrType.Name[0]).ToString();
        return letter == avoid ? letter + "2" : letter;
    }

    private static string Camel(string name)
    {
        var bare = name.StartsWith("Set<", StringComparison.Ordinal) ? name[4..^3] + "s" : name;
        return char.ToLowerInvariant(bare[0]) + bare[1..];
    }
}
