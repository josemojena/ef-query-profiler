using System.Collections;
using System.Collections.Immutable;

namespace EFQueryProfiler.Privacy;

internal static class ParameterValue
{
    private const int MaxString = 2_048;
    private const int MaxItems = 100;

    public static object? Sanitize(object? value, int depth = 0) => value switch
    {
        null or DBNull => null,
        string text => text.Length > MaxString ? text[..MaxString] + "…" : text,
        bool or long or double or decimal => value,
        byte or sbyte or short or ushort or int or uint => Convert.ToInt64(value),
        float number => (double)number,
        ulong number => (decimal)number,
        DateTime date => date.ToString("O"),
        DateTimeOffset date => date.ToString("O"),
        DateOnly date => date.ToString("O"),
        TimeOnly time => time.ToString("O"),
        Guid or Enum => value.ToString(),
        byte[] bytes => $"<{bytes.Length} bytes>",
        IEnumerable items when depth == 0 =>
            ImmutableArray.CreateRange(items.Cast<object?>().Take(MaxItems).Select(item => Sanitize(item, depth + 1))),
        _ => $"<{value.GetType().Name}>",
    };
}
