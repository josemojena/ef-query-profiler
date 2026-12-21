using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class SourceCodeTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("source-code-").FullName;

    [Fact]
    public void A_foreach_over_entities_does_not_borrow_the_select_in_its_body()
    {
        var frame = Write("""
                    foreach (var user in await db.Users.OrderBy(u => u.Id).ToListAsync())
                        result.Add(new UserTitles(user.Name, await db.Posts.Where(p => p.AuthorId == user.Id).Select(p => p.Title).ToListAsync()));
            """, line: 1, column: 30);

        Assert.False(SourceCode.Projects(_root, frame));
    }

    [Fact]
    public void A_foreach_over_a_projection_projects()
    {
        var frame = Write("""
                    foreach (var user in await db.Users.Select(u => new { u.Id, u.Name }).ToListAsync())
                    {
                        titles.Add(await db.Posts.CountAsync(p => p.AuthorId == user.Id));
                    }
            """, line: 1, column: 30);

        Assert.True(SourceCode.Projects(_root, frame));
    }

    [Fact]
    public void A_chain_over_several_lines_is_read_to_its_semicolon()
    {
        var frame = Write("""
                    var users = await db.Users
                        .Where(u => u.Name != "")
                        .Select(u => new { u.Id, u.Name })
                        .ToListAsync();
                    var posts = await db.Posts.Select(p => p.Title).ToListAsync();
            """, line: 1, column: 13);

        Assert.True(SourceCode.Projects(_root, frame));
    }

    [Fact]
    public void A_statement_ends_at_its_semicolon()
    {
        var frame = Write("""
                    var users = await db.Users.ToListAsync();
                    var titles = await db.Posts.Select(p => p.Title).ToListAsync();
            """, line: 1, column: 13);

        Assert.False(SourceCode.Projects(_root, frame));
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("../outside.cs")]
    [InlineData("missing.cs")]
    public void A_file_it_must_not_or_cannot_read_is_unknown(string file)
    {
        Assert.Null(SourceCode.Projects(_root, new OriginFrame(file, 1, 1, null)));
    }

    private OriginFrame Write(string code, int line, int column)
    {
        File.WriteAllText(Path.Combine(_root, "Code.cs"), code);
        return new OriginFrame("Code.cs", line, column, null);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
