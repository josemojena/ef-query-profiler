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
            var statement = new StringBuilder();
            foreach (var line in File.ReadLines(Path.Combine(root, frame.File)).Skip(frame.Line - 1).Take(StatementLines))
            {
                statement.AppendLine(line);
                if (line.Contains(';', StringComparison.Ordinal))
                    break;
            }
            return statement.Length == 0 ? null : statement.ToString().Contains(".Select(", StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
