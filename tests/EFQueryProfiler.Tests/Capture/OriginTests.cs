using System.Runtime.CompilerServices;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Samples.Shared.Data;
using Samples.Shared.Lab;

namespace EFQueryProfiler.Tests.Capture;

public sealed class OriginTests(PostgresFixture postgres)
{
    private const string ThisFile = "tests/EFQueryProfiler.Tests/Capture/OriginTests.cs";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_query_points_to_its_line_even_the_first_on_a_new_physical_connection()
    {
        List<int> lines = [];
        await using var app = await StartAsync(web => web.MapGet("/queries", async (AppDbContext db, CancellationToken ct) =>
        {
            lines.Add(Line()); await db.Users.CountAsync(ct);
            lines.Add(Line()); await db.Posts.CountAsync(ct);
            foreach (var id in new[] { 1, 2 })
            {
                lines.Add(Line()); await db.Users.Where(u => u.Id == id).ToListAsync(ct);
            }
        }), pool: nameof(Each_query_points_to_its_line_even_the_first_on_a_new_physical_connection));

        var profile = await GetProfileAsync(app, "/queries");

        Assert.Equal(lines.Select(line => (ThisFile, line)), profile.Queries.Select(q => Single(q.Origin)).Select(f => (f.File, f.Line)));
        Assert.All(profile.Queries, q => Assert.Equal("OriginTests.Each_query_points_to_its_line_even_the_first_on_a_new_physical_connection lambda", Single(q.Origin).Fn));
    }

    [Fact]
    public async Task A_query_in_a_library_method_points_to_that_method()
    {
        await using var app = await StartAsync(web =>
            web.MapGet("/nplus1", (AppDbContext db, CancellationToken ct) => UserPostsQueries.NPlusOneAsync(db, ct)));

        var profile = await GetProfileAsync(app, "/nplus1");

        Assert.All(profile.Queries, q => Assert.Equal("UserPostsQueries.NPlusOneAsync", Single(q.Origin).Fn));
        Assert.Equal([10, 18, 18, 18, 18, 18, 18], profile.Queries.Select(q => Single(q.Origin).Line));
        Assert.Equal("samples/Shared/Lab/UserPostsQueries.cs", Single(profile.Queries[0].Origin).File);
    }

    [Fact]
    public async Task A_split_query_leaves_unknown_what_it_cannot_tell()
    {
        await using var app = await StartAsync(web =>
            web.MapGet("/split", (AppDbContext db, CancellationToken ct) => UserPostsQueries.SplitQueryAsync(db, ct)));

        var profile = await GetProfileAsync(app, "/split");

        Assert.Equal(2, profile.Queries.Length);
        Assert.Equal(41, Single(profile.Queries[0].Origin).Line);
        Assert.True(profile.Queries[1].Origin is null || Single(profile.Queries[1].Origin).Line == 41);
    }

    [Fact]
    public async Task Without_stacks_a_query_tagged_with_its_call_site_still_has_its_line_and_the_sql_shows_no_path()
    {
        var line = 0;
        await using var app = await StartAsync(web => web.MapGet("/tagged", async (AppDbContext db, CancellationToken ct) =>
        {
            await db.Users.CountAsync(ct);
            line = Line(); await db.Users.TagWithCallSite().CountAsync(ct);
        }), captureStacks: false);

        var profile = await GetProfileAsync(app, "/tagged");

        Assert.Null(profile.Queries[0].Origin);
        Assert.Equal(new OriginFrame(ThisFile, line, null, null), Single(profile.Queries[1].Origin));
        Assert.DoesNotContain("File:", profile.Queries[1].Sql);
        Assert.DoesNotContain(Path.DirectorySeparatorChar + "Capture", profile.Queries[1].Sql);
    }

    [Fact]
    public void Code_outside_the_root_is_not_the_app_s()
    {
        var elsewhere = new SourceOrigin(Path.GetTempPath(), captureStacks: true);

        Assert.Null(elsewhere.Capture());
        Assert.Null(elsewhere.FromTag("-- File: /home/someone/App/Program.cs:12\nSELECT 1"));
    }

    [Fact]
    public void The_root_is_the_repository_the_app_is_in()
    {
        var root = SourceOrigin.FindRoot(AppContext.BaseDirectory);

        Assert.True(Directory.Exists(Path.Combine(root, ".git")), root);
        Assert.Equal(root, new SourceOrigin(root, captureStacks: true).Root);
    }

    [Theory]
    [InlineData(nameof(UserPostsQueries.NPlusOneAsync), "UserPostsQueries.NPlusOneAsync")]
    [InlineData(nameof(UserPostsQueries.ProjectionAsync), "UserPostsQueries.ProjectionAsync")]
    public void Async_methods_are_named_as_written(string method, string expected)
    {
        var declared = typeof(UserPostsQueries).GetMethod(method)!;
        var runs = declared.GetCustomAttributes(typeof(AsyncStateMachineAttribute), false) is [AsyncStateMachineAttribute machine]
            ? machine.StateMachineType.GetMethod("MoveNext", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            : declared;

        Assert.Equal(expected, SourceOrigin.Name(runs));
    }

    private static OriginFrame Single(System.Collections.Immutable.ImmutableArray<OriginFrame>? origin) =>
        Assert.Single(Assert.NotNull(origin));

    private static int Line([CallerLineNumber] int line = 0) => line;

    private Task<ProfiledApp> StartAsync(Action<WebApplication> map, bool captureStacks = true, string? pool = null) =>
        ProfiledApp.StartAsync(map, services: services =>
        {
            var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { ApplicationName = pool ?? "origin-tests" };
            services.AddDbContext<AppDbContext>(db => db.UseNpgsql(connection.ConnectionString));
            services.Configure<QueryProfilerOptions>(options => options.CaptureOrigin = captureStacks);
        });

    private static async Task<Profile> GetProfileAsync(ProfiledApp app, string path)
    {
        var response = await app.Client.GetAsync(path, Ct);
        response.EnsureSuccessStatusCode();
        return await app.WaitForProfileAsync(Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)));
    }
}
