using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Capture;

public sealed class ContextsTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_context_types_in_one_request_keep_their_own_and_each_can_be_asked()
    {
        await using (var setup = new NpgsqlConnection(postgres.ConnectionString))
        {
            await setup.OpenAsync(Ct);
            await using var create = new NpgsqlCommand("""CREATE TABLE IF NOT EXISTS "ContextNotes" ("Id" int PRIMARY KEY, "Body" text NOT NULL)""", setup);
            await create.ExecuteNonQueryAsync(Ct);
        }
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/both", async (AppDbContext users, NotesContext notes, CancellationToken ct) =>
                $"{await users.Users.CountAsync(ct)} {await notes.Notes.CountAsync(ct)}"),
            services: services => services
                .AddSampleDatabase(postgres.ConnectionString)
                .AddDbContext<NotesContext>(db => db.UseNpgsql(postgres.ConnectionString)));

        using var response = await app.Client.GetAsync("/both", Ct);
        var profile = await app.WaitForProfileAsync(Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)));

        Assert.Equal([nameof(AppDbContext), nameof(NotesContext)], profile.Queries.Select(q => q.Database?.Id));
        foreach (var query in profile.Queries)
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, $"/_profiler/api/profiles/{profile.Token}/queries/{query.Id}/analysis");
            ask.Headers.Add("X-Query-Profiler", "1");
            using var answer = await app.Client.SendAsync(ask, Ct);
            var analysis = await answer.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.True(analysis.TryGetProperty("plan", out _), analysis.ToString());
        }
    }

    public sealed class NotesContext(DbContextOptions<NotesContext> options) : DbContext(options)
    {
        public DbSet<Note> Notes => Set<Note>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Note>().ToTable("ContextNotes");
    }

    public sealed class Note
    {
        public int Id { get; set; }
        public string Body { get; set; } = "";
    }
}
