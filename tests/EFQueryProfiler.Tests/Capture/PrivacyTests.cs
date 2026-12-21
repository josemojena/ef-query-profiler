using System.Text.Json;
using EFQueryProfiler.Privacy;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Capture;

public sealed class PrivacyTests(PostgresFixture postgres)
{
    private const string Canary = "s3cr3t-canary-7f1d";
    private readonly CommandCaptureTests _capture = new(postgres);

    [Fact]
    public async Task A_secret_in_a_parameter_literal_tag_or_error_is_never_kept()
    {
        var logs = new LogCollector();
        var terminal = new StringWriter();
        await using var app = await _capture.StartAppAsync(
            web => web.MapGet("/leak", async (AppDbContext db, CancellationToken ct) =>
            {
                var name = Canary;
                await db.Users.Where(u => u.Name == name).CountAsync(ct);
                await db.Users.Where(u => u.Name == Canary).CountAsync(ct);
                await db.Users.TagWith(Canary).CountAsync(ct);
                await Assert.ThrowsAsync<PostgresException>(() =>
                    db.Database.SqlQueryRaw<int>($"SELECT '{Canary}'::int AS \"Value\"").ToListAsync(ct));
            }),
            services => services
                .AddLogging(logging => logging.AddProvider(logs))
                .Configure<QueryProfilerOptions>(options => (options.Log, options.Output) = (true, terminal)));

        var profile = await CommandCaptureTests.GetProfileAsync(app, "/leak");

        Assert.Equal(4, profile.Queries.Length);
        Assert.Equal(1, profile.Summary.ErrorCount);
        Assert.Contains(profile.Queries, q => q.Sql.Contains("'?'"));
        Assert.DoesNotContain(Canary, Json(app));
        Assert.DoesNotContain(logs.From("EFQueryProfiler"), entry => entry.Contains(Canary));
        Assert.Contains(profile.Token, terminal.ToString());
        Assert.DoesNotContain(Canary, terminal.ToString());
    }

    private static string Json(ProfiledApp app) =>
        string.Join('\n', app.History.Snapshot().Select(p => JsonSerializer.Serialize(p, ProfileJson.Default.Profile)));

    [Fact]
    public async Task With_sensitive_data_logging_values_are_shown_except_secret_ones()
    {
        await using var app = await _capture.StartAppAsync(
            web => web.MapGet("/values", async (AppDbContext db, CancellationToken ct) =>
            {
                var name = "Ada Lovelace";
                await db.Users.Where(u => u.Name == name).CountAsync(ct);
                var apiKey = "k-123";
                await db.Database.SqlQuery<int>(
                    $"""SELECT 1 AS "Value" FROM (SELECT "Name" AS api_key FROM "Users") AS t WHERE t.api_key = {apiKey}""")
                    .ToListAsync(ct);
            }),
            sensitiveDataLogging: true);

        var profile = await CommandCaptureTests.GetProfileAsync(app, "/values");

        Assert.Equal(["Ada Lovelace"], profile.Queries[0].Params);
        Assert.Equal([SqlPrivacy.Redacted], profile.Queries[1].Params);
    }

    [Fact]
    public async Task Identical_queries_share_a_duplicate_key_that_is_never_serialized()
    {
        await using var app = await _capture.StartAppAsync(web => web.MapGet("/twice", async (AppDbContext db, CancellationToken ct) =>
        {
            foreach (var name in new[] { "Ada Lovelace", "Ada Lovelace", "Alan Turing" })
                await db.Users.Where(u => u.Name == name).CountAsync(ct);
        }));

        var queries = (await CommandCaptureTests.GetProfileAsync(app, "/twice")).Queries;

        Assert.NotNull(queries[0].DuplicateKey);
        Assert.Equal(queries[0].DuplicateKey, queries[1].DuplicateKey);
        Assert.NotEqual(queries[0].DuplicateKey, queries[2].DuplicateKey);
        Assert.All(queries, q => Assert.Empty(q.Params));
        Assert.DoesNotContain(queries[0].DuplicateKey!, Json(app));
    }
}
