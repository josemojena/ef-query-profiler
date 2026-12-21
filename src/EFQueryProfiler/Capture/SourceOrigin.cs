using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using EFQueryProfiler.Storage;

using Microsoft.EntityFrameworkCore.Infrastructure;

namespace EFQueryProfiler.Capture;

/// <summary>Where a query came from: the app's line and, when the stack shows it, the EF Core method it called there.</summary>
/// <param name="OnDatabase">The app called a method of <c>Database</c>, such as BeginTransaction, which runs no query of its own.</param>
internal sealed record CallSite(OriginFrame Origin, string? Action, bool OnDatabase = false);

/// <summary>
/// Finds the line of the app's code behind a query. The app's code is whatever was compiled from
/// files under <see cref="Root"/>: EF Core, Npgsql and packages have no symbols or point elsewhere.
/// </summary>
internal sealed partial class SourceOrigin(string root, bool captureStacks)
{
    private static readonly Assembly Own = typeof(SourceOrigin).Assembly;

    public string Root { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    /// <summary>The repository the app is in, or else its content root.</summary>
    public static string FindRoot(string contentRoot)
    {
        for (var dir = new DirectoryInfo(contentRoot); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
                return dir.FullName;
        }
        return contentRoot;
    }

    /// <summary>
    /// The innermost of the app's frames on the current stack, if it was built with symbols, and
    /// the method it called: the frame just inside it is the EF Core or LINQ method the app called.
    /// </summary>
    public CallSite? Capture()
    {
        if (!captureStacks)
            return null;

        // Frames further out may belong to methods that already returned: an awaited task's
        // continuation runs inline, on top of the code that completed it.
        MethodBase? called = null;
        foreach (var frame in new StackTrace(1, fNeedFileInfo: true).GetFrames())
        {
            if (frame.GetMethod() is not { } method || method.DeclaringType?.Assembly == Own)
                continue;
            if (Relative(frame.GetFileName()) is { } file)
            {
                var origin = new OriginFrame(file, frame.GetFileLineNumber(), frame.GetFileColumnNumber() is > 0 and var column ? column : null, Name(method));
                return new CallSite(origin, called is null ? null : Action(called), called is not null && OnDatabase(called));
            }
            called = method;
        }
        return null;
    }

    private static bool OnDatabase(MethodBase called) =>
        called.DeclaringType == typeof(DatabaseFacade)
        || called.IsStatic && called.GetParameters() is [{ ParameterType: var first }, ..] && first == typeof(DatabaseFacade);

    private static string Action(MethodBase called) => called.Name switch
    {
        // Enumerating a query runs it from EF Core's enumerator.
        "MoveNext" => "foreach",
        "MoveNextAsync" => "await foreach",
        var name => name,
    };

    /// <summary>The call site TagWithCallSite() writes into the SQL, as <c>-- File: path:line</c>.</summary>
    public CallSite? FromTag(string sql)
    {
        var tag = CallSiteTag.Match(sql);
        if (!tag.Success || Relative(tag.Groups["file"].Value) is not { } file)
            return null;
        return new CallSite(new OriginFrame(file, int.Parse(tag.Groups["line"].ValueSpan, CultureInfo.InvariantCulture), null, null), null);
    }

    private string? Relative(string? file)
    {
        if (string.IsNullOrEmpty(file) || !Path.IsPathFullyQualified(file))
            return null;
        var relative = Path.GetRelativePath(Root, file);
        if (Path.IsPathFullyQualified(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return null;
        return relative.Replace('\\', '/');
    }

    /// <summary>What a person calls the method: async methods and lambdas compile to generated names.</summary>
    internal static string Name(MethodBase method)
    {
        var name = method.Name;
        var type = method.DeclaringType;
        var lambda = false;
        // An async method or iterator runs as MoveNext of a type named <Method>d__N; a lambda as a
        // method named <Method>b__N of a closure type; an async lambda as both.
        while (type is { DeclaringType: { } outer } && type.Name.StartsWith('<'))
        {
            if (name == "MoveNext" && Generated(type.Name) is { Length: > 0 } inner)
            {
                lambda |= type.Name.Contains(">b__", StringComparison.Ordinal);
                name = inner;
            }
            type = outer;
        }
        if (name.StartsWith('<'))
        {
            lambda = true;
            name = Generated(name);
        }
        name = lambda ? $"{name} lambda" : name;
        return type is null ? name : $"{type.Name.Split('`')[0]}.{name}";
    }

    private static string Generated(string name) => GeneratedName.Match(name).Groups[1].Value;

    [GeneratedRegex(@"<+([^<>]*)>")]
    private static partial Regex GeneratedName { get; }

    [GeneratedRegex(@"^-- file: (?<file>.+):(?<line>\d+)\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex CallSiteTag { get; }
}
