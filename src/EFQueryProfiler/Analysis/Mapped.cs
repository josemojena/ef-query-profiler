using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFQueryProfiler.Analysis;

/// <summary>An entity type and the table it is mapped to, to go from SQL names to the model's.</summary>
internal sealed class Mapped(IEntityType entity, ITableMapping mapping)
{
    public IEntityType Entity { get; } = entity;
    public string Table => mapping.Table.Name;
    public HashSet<string> AllColumns { get; } = [.. mapping.ColumnMappings.Select(m => m.Column.Name)];

    public IProperty? Property(string column) =>
        mapping.ColumnMappings.FirstOrDefault(m => m.Column.Name == column)?.Property;

    public static Mapped? Find(IModel model, string table) =>
        model.GetRelationalModel().Tables.FirstOrDefault(t => t.Name == table)?.EntityTypeMappings
            .Where(m => m.TypeBase is IEntityType { BaseType: null })
            .Select(m => new Mapped((IEntityType)m.TypeBase, m))
            .FirstOrDefault();

    /// <summary>The column a property is stored in, in this table.</summary>
    public string? Column(IProperty property) =>
        mapping.ColumnMappings.FirstOrDefault(m => m.Property == property)?.Column.Name;

    /// <summary>
    /// The column sets no two rows share: the keys, and the unique indexes without a filter
    /// over columns that cannot be NULL, since any number of rows can hold NULL in one.
    /// </summary>
    public IEnumerable<HashSet<string>> UniqueColumns() =>
        Entity.GetKeys().Select(key => key.Properties)
            .Concat(Entity.GetIndexes()
                .Where(index => index.IsUnique && index.GetFilter() is null && index.Properties.All(p => !p.IsNullable))
                .Select(index => index.Properties))
            .Select(properties => properties.Select(Column).ToList())
            .Where(columns => columns.All(column => column is not null))
            .Select(columns => columns.OfType<string>().ToHashSet());

    public static Mapped? Of(IEntityType entity) =>
        entity.GetTableMappings().FirstOrDefault() is { } mapping ? new Mapped(entity, mapping) : null;

    public static SqlStatement? Statement(Profile profile, OperationRecord op) =>
        op.QueryIds is [var first, ..] && profile.Queries.FirstOrDefault(q => q.Id == first) is { } query
            ? SqlStatement.Parse(query.Sql)
            : null;
}
