using System.Text;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Analysis;

/// <summary>Reads the app's own statement at a line it ran a query from, when the SQL alone cannot tell.</summary>
internal static class SourceCode
{
    private const int StatementLines = 30;

    /// <summary>
    /// Whether the statement projects with Select: a query that reads every column of an entity and one
    /// that selects them all one by one send the same SQL. Null when the file cannot be read.
    /// </summary>
    public static bool? Projects(string? root, OriginFrame? frame)
    {
        if (root is null || frame is null || Path.IsPathRooted(frame.File) || frame.File.Split('/').Any(part => part is "" or ".." or "."))
            return null;
        try
        {
            var lines = File.ReadLines(Path.Combine(root, frame.File)).Skip(frame.Line - 1).Take(StatementLines).ToList();
            if (lines.Count == 0)
                return null;
            if (frame.Column is > 0 and var column && column <= lines[0].Length)
                lines[0] = lines[0][(column - 1)..];
            return Expression(lines).Contains(".Select(", StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // From the call's column, the expression ends with its statement or at the bracket that closes
    // what holds it: the header of `foreach (var u in await db.Users.ToListAsync())`, whose body
    // has no semicolon on that line and would be read too. A tag's origin has no column.
    private static string Expression(IEnumerable<string> lines)
    {
        var text = new StringBuilder();
        var depth = 0;
        foreach (var line in lines)
        {
            foreach (var c in line)
            {
                if (depth == 0 && c is ';' or '{')
                    return text.ToString();
                depth += c switch
                {
                    '(' or '[' or '{' => 1,
                    ')' or ']' or '}' => -1,
                    _ => 0,
                };
                if (depth < 0)
                    return text.ToString();
                text.Append(c);
            }
            text.AppendLine();
        }
        return text.ToString();
    }
}
