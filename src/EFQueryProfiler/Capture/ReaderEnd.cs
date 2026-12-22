using System.Collections.Concurrent;
using System.Data.Common;

namespace EFQueryProfiler.Capture;

/// <summary>How a query's reader stood when EF Core closed it.</summary>
/// <param name="ReadCount">Calls to Read, including the last one that found no row.</param>
/// <param name="RecordsAffected">The rows a write changed, or -1 for a query.</param>
/// <param name="OnRow">True when the app stopped before the last row; null when the provider does not tell.</param>
/// <param name="Buffered">EF Core copied the rows first, as for a split query or with retries, and its copy does not tell how many.</param>
internal sealed record ReaderEnd(int ReadCount, int RecordsAffected, bool? OnRow, bool Buffered = false)
{
    private static readonly ConcurrentDictionary<Type, Func<DbDataReader, bool>?> OnRowByType = new();

    public static ReaderEnd Of(DbDataReader reader, int readCount, int recordsAffected) =>
        new(readCount, recordsAffected, OnRowByType.GetOrAdd(reader.GetType(), Lookup) is { } onRow ? onRow(reader) : null, reader.GetType().Name == "BufferedDataReader");

    // Npgsql's reader has IsOnRow. The library does not depend on Npgsql, so it looks the property up by name.
    private static Func<DbDataReader, bool>? Lookup(Type type) =>
        type.GetProperty("IsOnRow", typeof(bool))?.GetMethod is { } getter ? reader => (bool)getter.Invoke(reader, null)! : null;

    public int? Rows => RecordsAffected < 0 && OnRow == false && ReadCount > 0 ? ReadCount - 1 : null;

    public int? ChangedRows => RecordsAffected >= 0 ? RecordsAffected : null;
}
