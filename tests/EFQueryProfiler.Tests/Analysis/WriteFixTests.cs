using EFQueryProfiler.Analysis;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class WriteFixTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Saving_each_new_row_in_the_loop_becomes_one_SaveChanges_after_it()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var name in Names)
            {
                db.Users.Add(new User { Name = name });
                await db.SaveChangesAsync(ct);
            }
        });

        Assert.Equal(("SaveChangesAsync", 6, FixConfidence.High, null), (fix.Operation, fix.Times, fix.Confidence, fix.Varying));
        var option = Assert.Single(fix.Options);
        Assert.Equal(("SaveChanges", 1, 6), (option.Short, option.Queries, option.Instead));
        Assert.Equal(["await db.SaveChangesAsync();"], option.Lines.Where(l => l.Added == true).Select(l => l.Text));
        Assert.Contains("    db.Users.Add(user);", option.Lines.Select(l => l.Text));
        Assert.Contains("AddRange instead of Add changes nothing", option.Note);
        Assert.Contains("Generated keys are set on each user", option.Note);
        Assert.StartsWith("Each call wrote one INSERT on Users.", fix.Note);
    }

    [Fact]
    public async Task Updates_with_the_same_values_may_also_be_one_ExecuteUpdate()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(6).ToListAsync(ct))
            {
                user.Name = "Renamed";
                await db.SaveChangesAsync(ct);
            }
        }, sensitive: true);

        Assert.Equal(["SaveChanges", "ExecuteUpdate"], fix.Options.Select(o => o.Short));
        Assert.Equal(
            ["List<int> ids = [1, 2, 3, 4, 5, 6];", "await db.Users", "    .Where(u => ids.Contains(u.Id))", "    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Name, \"Renamed\"));"],
            fix.Options[1].Lines.Select(l => l.Text));
        Assert.StartsWith("It skips the change tracker", fix.Options[1].Note);
    }

    [Theory]
    [InlineData(true, "Each row gets its own values: only SaveChanges writes them in one go.")]
    [InlineData(false, "ExecuteUpdate fits only if every row gets the same values, and they are hidden here")]
    public async Task Updates_with_values_of_their_own_or_hidden_stay_with_SaveChanges(bool sensitive, string why)
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(6).ToListAsync(ct))
            {
                user.Name += " renamed";
                await db.SaveChangesAsync(ct);
            }
        }, sensitive);

        Assert.Equal(["SaveChanges"], fix.Options.Select(o => o.Short));
        Assert.Contains(why, fix.Note);
    }

    [Fact]
    public async Task Removing_rows_one_SaveChanges_at_a_time_may_also_be_one_ExecuteDelete()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var post in await db.Posts.OrderBy(p => p.Id).Take(6).ToListAsync(ct))
            {
                db.Posts.Remove(post);
                await db.SaveChangesAsync(ct);
            }
        });

        Assert.Equal(["SaveChanges", "ExecuteDelete"], fix.Options.Select(o => o.Short));
        Assert.Equal("List<int> ids = [/* the Id values the loop used */];", fix.Options[1].Lines[0].Text);
        Assert.Equal("    .ExecuteDeleteAsync();", fix.Options[1].Lines[^1].Text);
    }

    [Fact]
    public async Task A_loop_of_ExecuteDelete_by_key_becomes_one_with_Contains()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var id in (int[])[1, 2, 3, 4, 5, 6])
                await db.Posts.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
        }, sensitive: true);

        Assert.Equal(("Posts.ExecuteDeleteAsync", FixConfidence.High), (fix.Operation, fix.Confidence));
        var option = Assert.Single(fix.Options);
        Assert.Equal(("ExecuteDelete", 1, 6), (option.Short, option.Queries, option.Instead));
        Assert.Equal("List<int> ids = [1, 2, 3, 4, 5, 6];", option.Lines[0].Text);
    }

    [Fact]
    public async Task A_loop_of_ExecuteUpdate_with_hidden_values_is_one_statement_only_if_they_are_the_same()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var id in (int[])[1, 2, 3, 4, 5, 6])
                await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Name, "Same"), ct);
        });

        Assert.Equal(FixConfidence.Medium, fix.Confidence);
        var option = Assert.Single(fix.Options);
        Assert.Equal("One statement for all of them, if every row gets the same value", option.Title);
        Assert.EndsWith(".SetProperty(u => u.Name, /* the value */ default));", option.Lines[^1].Text);
    }

    [Fact]
    public async Task What_it_suggests_leaves_the_same_rows_as_the_loop_with_one_statement()
    {
        var loop = await RunAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(6).ToListAsync(ct))
            {
                user.Name = "Renamed";
                await db.SaveChangesAsync(ct);
            }
        });
        var once = await RunAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(6).ToListAsync(ct))
                user.Name = "Renamed";
            await db.SaveChangesAsync(ct);
        });
        var bulk = await RunAsync(async (db, ct) =>
        {
            List<int> ids = [1, 2, 3, 4, 5, 6];
            await db.Users.Where(u => ids.Contains(u.Id)).ExecuteUpdateAsync(s => s.SetProperty(u => u.Name, "Renamed"), ct);
        });

        Assert.Equal(loop.Rows, once.Rows);
        Assert.Equal(loop.Rows, bulk.Rows);
        Assert.Equal((6, 1, 1), (loop.Updates, once.Updates, bulk.Updates));
    }

    private static readonly string[] Names = ["Ada", "Grace", "Linus", "Barbara", "Edsger", "Frances"];

    /// <summary>Runs the writes in a transaction rolled back, and reads the users they leave before it is.</summary>
    private async Task<(string Rows, int Updates)> RunAsync(Func<AppDbContext, CancellationToken, Task> run)
    {
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/writes", async (AppDbContext db, CancellationToken ct) =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await run(db, ct);
                return await db.Users.AsNoTracking().Where(u => u.Id <= 6).OrderBy(u => u.Id).Select(u => new { u.Id, u.Name }).ToListAsync(ct);
            }),
            services: services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));
        var response = await app.Client.GetAsync("/writes", Ct);
        response.EnsureSuccessStatusCode();
        var profile = await app.WaitForProfileAsync(Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)));
        return (await response.Content.ReadAsStringAsync(Ct), profile.Queries.Count(q => q.Sql.StartsWith("UPDATE", StringComparison.Ordinal)));
    }

    private async Task<N1Fix> FixAsync(Func<AppDbContext, CancellationToken, Task> run, bool sensitive = false)
    {
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/loop", async (AppDbContext db, CancellationToken ct) =>
            {
                // Rolled back, so tests reading the same rows in parallel never see these writes.
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await run(db, ct);
                return "done";
            }),
            services: services => services.AddDbContext<AppDbContext>(db =>
            {
                db.UseNpgsql(postgres.ConnectionString);
                if (sensitive)
                    db.EnableSensitiveDataLogging();
            }));
        var response = await app.Client.GetAsync("/loop", Ct);
        response.EnsureSuccessStatusCode();
        var profile = await app.WaitForProfileAsync(Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)));

        return Assert.Single(N1Advisor.Fixes(profile).Values);
    }
}
