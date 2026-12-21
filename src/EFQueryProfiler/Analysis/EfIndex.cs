using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFQueryProfiler.Analysis;

/// <summary>How the EF Core model would declare an index the database lacks, or that it already does.</summary>
/// <param name="Entity">The entity mapped to the table.</param>
/// <param name="Code">The HasIndex call for OnModelCreating.</param>
/// <param name="Declared">The model already has this index, by this name: the database lacks a migration.</param>
internal sealed record EfIndexCode(string Entity, string? Code, string? Declared);

/// <summary>
/// Writes an index as HasIndex only when the model maps it without doubt: the table to one entity,
/// in the same schema, and every column to one of that entity's own properties. Otherwise the SQL alone says it.
/// </summary>
internal static class EfIndex
{
    // PostgreSQL's limit on a name, which EF Core's names for indexes keep to.
    private const int NameLength = 63;

    public static EfIndexCode? For(IModel? model, string schema, string table, IReadOnlyList<IndexColumn> columns, string name, string? operatorClass = null)
    {
        if (model is null || Mapping(model, schema, table) is not { } mapping)
            return null;
        var entity = (IEntityType)mapping.TypeBase;
        var properties = columns
            .Select(column => mapping.ColumnMappings.FirstOrDefault(m => m.Column.Name == column.Name)?.Property)
            .ToList();
        if (properties.Any(p => p is null))
            return null;
        var mapped = properties.OfType<IProperty>().ToList();
        var declared = operatorClass is null
            ? entity.GetIndexes().FirstOrDefault(index => index.Properties.SequenceEqual(mapped) && index.GetFilter() is null)
            : null;
        if (declared is not null)
            return new EfIndexCode(entity.ClrType.Name, null, declared.GetDatabaseName() ?? declared.Name ?? name);

        var letter = N1Advisor.Letter(entity);
        // A shadow property has no member for a lambda to name: the string overload names it.
        var on = mapped.Any(p => p.IsShadowProperty())
            ? string.Join(", ", mapped.Select(p => $"\"{p.Name}\""))
            : mapped.Count == 1
                ? $"{letter} => {letter}.{mapped[0].Name}"
                : $"{letter} => new {{ {string.Join(", ", mapped.Select(p => $"{letter}.{p.Name}"))} }}";
        var conventional = $"IX_{table}_{string.Join("_", columns.Select(c => c.Name))}";
        var lines = new List<string> { $"modelBuilder.Entity<{entity.ClrType.Name}>()", $"    .HasIndex({on})" };
        if (name != conventional[..Math.Min(conventional.Length, NameLength)])
            lines.Add($"    .HasDatabaseName(\"{name}\")");
        if (columns.Any(c => c.Descending))
            lines.Add($"    .IsDescending({string.Join(", ", columns.Select(c => c.Descending ? "true" : "false"))})");
        if (operatorClass is not null)
            lines.Add($"    .HasOperators(\"{operatorClass}\")");
        lines[^1] += ";";
        return new EfIndexCode(entity.ClrType.Name, string.Join("\n", lines), null);
    }

    // The one entity mapped to the table as its own, not owned and not a derived type of another.
    private static ITableMapping? Mapping(IModel model, string schema, string table)
    {
        var defaultSchema = model.GetDefaultSchema() ?? "public";
        var found = model.GetRelationalModel().Tables
            .Where(t => t.Name == table && (t.Schema ?? defaultSchema) == schema)
            .SelectMany(t => t.EntityTypeMappings)
            .Where(m => m.TypeBase is IEntityType { BaseType: null } type && !type.IsOwned())
            .ToList();
        return found.Count == 1 ? found[0] : null;
    }
}
