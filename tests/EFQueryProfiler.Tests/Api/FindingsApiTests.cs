using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Api;

public sealed class FindingsApiTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_query_s_findings_come_by_its_id_and_a_query_without_any_is_left_out()
    {
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/users", async (AppDbContext db, string text, int skip, CancellationToken ct) =>
            {
                await db.Users.Where(u => u.Name.Contains(text)).ToListAsync(ct);
                await db.Users.OrderBy(u => u.Name).Skip(skip).Take(10).ToListAsync(ct);
                await db.Users.Where(u => u.Id == 1).ToListAsync(ct);
            }),
            services: services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));

        var response = await app.Client.GetAsync("/users?text=a&skip=20", Ct);
        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        var queries = (await app.WaitForProfileAsync(token)).Queries;
        var findings = await app.Client.GetFromJsonAsync<JsonElement>($"/_profiler/api/profiles/{token}/findings", Ct);

        Assert.Equal([queries[0].Id, queries[1].Id], findings.EnumerateObject().Select(p => p.Name));
        var wildcard = Assert.Single(findings.GetProperty(queries[0].Id).EnumerateArray());
        Assert.Equal("leading-wildcard", wildcard.GetProperty("rule").GetString());
        Assert.Equal("warning", wildcard.GetProperty("severity").GetString());
        Assert.Equal("query", wildcard.GetProperty("about").GetString());
        Assert.Contains("modelBuilder.Entity<User>()", wildcard.GetProperty("fix").GetProperty("code").GetString());
        Assert.False(wildcard.TryGetProperty("unchecked", out _));
        var paging = findings.GetProperty(queries[1].Id).EnumerateArray().ToDictionary(f => f.GetProperty("rule").GetString()!);
        Assert.Equal(["deep-offset", "unstable-order"], paging.Keys.Order());
        Assert.True(paging["deep-offset"].GetProperty("unchecked").GetBoolean());
    }

    [Theory]
    [InlineData("a", "short-pattern")]
    [InlineData("abc", "leading-wildcard")]
    public async Task With_values_shown_the_pattern_contains_sends_decides_between_short_and_leading(string text, string rule)
    {
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/users", (AppDbContext db, string text, CancellationToken ct) => db.Users.Where(u => u.Name.Contains(text)).ToListAsync(ct)),
            services: services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString).EnableSensitiveDataLogging()));

        var response = await app.Client.GetAsync($"/users?text={text}", Ct);
        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        var query = Assert.Single((await app.WaitForProfileAsync(token)).Queries);
        var findings = await app.Client.GetFromJsonAsync<JsonElement>($"/_profiler/api/profiles/{token}/findings", Ct);

        Assert.Equal($"%{text}%", Assert.Single(query.Params));
        Assert.Equal([rule], findings.GetProperty(query.Id).EnumerateArray().Select(f => f.GetProperty("rule").GetString()));
    }

    [Fact]
    public async Task Meta_offers_findings_and_an_unknown_profile_has_none()
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/", () => "ok"));

        var meta = await app.Client.GetFromJsonAsync<JsonElement>("/_profiler/api/meta", Ct);
        var unknown = await app.Client.GetAsync("/_profiler/api/profiles/zzzzzz/findings", Ct);

        Assert.True(meta.GetProperty("findings").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
