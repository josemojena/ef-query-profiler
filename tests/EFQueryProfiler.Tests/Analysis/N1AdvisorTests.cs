using EFQueryProfiler.Analysis;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;
using Samples.Shared.Lab;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class N1AdvisorTests(PostgresFixture postgres)
{
    private static readonly string Root = SourceOrigin.FindRoot(AppContext.BaseDirectory);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_loop_over_a_projection_gets_the_member_added_to_that_projection_and_a_batch_with_Contains()
    {
        var fix = await FixAsync((db, ct) => UserPostsQueries.NPlusOneAsync(db, ct));

        Assert.Equal(("Posts.ToListAsync", 6, FixConfidence.High), (fix.Operation, fix.Times, fix.Confidence));
        Assert.Equal("Post.AuthorId points to User", fix.Relation);
        Assert.Equal(new FixSource("Users.ToListAsync", fix.Source!.Origin, 6), fix.Source);
        Assert.Equal(10, fix.Source.Origin!.Line);
        Assert.Equal(["projection", "Contains"], fix.Options.Select(o => o.Short));
        Assert.Equal([(1, 7), (2, 7)], fix.Options.Select(o => (o.Queries, o.Instead)));
        Assert.Equal(
            ["        Posts = u.Posts.OrderBy(p => p.Id).Select(p => p.Title).ToList(),"],
            fix.Options[0].Lines.Where(l => l.Added == true).Select(l => l.Text));
        Assert.Contains("    .Select(p => new { p.AuthorId, p.Title })", fix.Options[1].Lines.Select(l => l.Text));
    }

    [Fact]
    public async Task Without_the_app_s_code_a_query_reading_every_column_may_load_entities_or_project_so_both_are_offered()
    {
        var fix = await FixAsync((db, ct) => UserPostsQueries.NPlusOneAsync(db, ct), root: null);

        Assert.Equal(["include", "projection", "Contains"], fix.Options.Select(o => o.Short));
        Assert.Equal("In the query before, if it loads whole Users", fix.Options[0].Title);
        Assert.Equal("In the query before, if it projects with Select", fix.Options[1].Title);
    }

    [Fact]
    public async Task A_loop_over_loaded_entities_gets_an_Include()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            var users = await db.Users.OrderBy(u => u.Id).Take(5).ToListAsync(ct);
            foreach (var user in users)
                await db.Posts.Where(p => p.AuthorId == user.Id).ToListAsync(ct);
        });

        Assert.Equal(["include", "Contains"], fix.Options.Select(o => o.Short));
        Assert.Equal(["    .Include(u => u.Posts)"], fix.Options[0].Lines.Where(l => l.Added == true).Select(l => l.Text));
        Assert.Equal((1, 6), (fix.Options[0].Queries, fix.Options[0].Instead));
    }

    [Fact]
    public async Task A_call_before_that_read_another_number_of_rows_is_not_where_the_loop_s_values_came_from()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            await db.Users.OrderBy(u => u.Id).Take(2).ToListAsync(ct);
            foreach (var id in (int[])[1, 2, 3, 4, 5])
                await db.Posts.Where(p => p.AuthorId == id).ToListAsync(ct);
        });

        Assert.Equal((FixConfidence.Medium, null), (fix.Confidence, fix.Source));
        Assert.Equal("Post.AuthorId points to User", fix.Relation);
        var option = Assert.Single(fix.Options);
        Assert.Equal(("Contains", 1, 5), (option.Short, option.Queries, option.Instead));
        Assert.Equal("List<int> authorIds = [/* the AuthorId values the loop used */];", option.Lines[0].Text);
    }

    [Fact]
    public async Task A_loop_of_counts_gets_one_GroupBy()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            var users = await db.Users.OrderBy(u => u.Id).Take(5).ToListAsync(ct);
            foreach (var user in users)
                await db.Posts.CountAsync(p => p.AuthorId == user.Id, ct);
        });

        var option = Assert.Single(fix.Options);
        Assert.Equal(("GroupBy", 2, 6), (option.Short, option.Queries, option.Instead));
        Assert.Contains("    .GroupBy(p => p.AuthorId)", option.Lines.Select(l => l.Text));
        Assert.StartsWith("Take each one's with postCounts.GetValueOrDefault(user.Id)", option.Note);
    }

    [Fact]
    public async Task A_loop_that_looks_up_each_row_s_parent_gets_an_Include_of_the_parent()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            var posts = await db.Posts.OrderBy(p => p.Id).Take(12).ToListAsync(ct);
            foreach (var post in posts)
                await db.Users.FindAsync([post.AuthorId], ct);
        });

        Assert.Equal(("Users.FindAsync", FixConfidence.High), (fix.Operation, fix.Confidence));
        Assert.Equal("Post.AuthorId points to User", fix.Relation);
        Assert.Equal(["include", "Contains"], fix.Options.Select(o => o.Short));
        Assert.Equal(["    .Include(p => p.Author)"], fix.Options[0].Lines.Where(l => l.Added == true).Select(l => l.Text));
        Assert.Contains("    .ToDictionaryAsync(u => u.Id);", fix.Options[1].Lines.Select(l => l.Text));
        Assert.Contains("FindAsync looks in the change tracker first", fix.Options[1].Note ?? "");
    }

    [Fact]
    public async Task A_key_no_relation_explains_gets_only_the_generic_batch_with_low_confidence()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var name in (string[])["a", "b", "c", "d", "e"])
                await db.Users.Where(u => u.Name == name).ToListAsync(ct);
        }, sensitive: true);

        Assert.Equal((FixConfidence.Low, null), (fix.Confidence, fix.Relation));
        var varying = Assert.IsType<FixVarying>(fix.Varying);
        Assert.Equal(("Name", 5), (varying.Path, varying.Count));
        Assert.Equal(["a", "b", "c", "d", "e"], varying.Values.Select(v => v?.ToString()));
        var option = Assert.Single(fix.Options);
        Assert.Equal("List<string> names = [\"a\", \"b\", \"c\", \"d\", \"e\"];", option.Lines[0].Text);
    }

    [Fact]
    public async Task A_loop_that_takes_a_few_of_each_keeps_its_Skip_and_Take()
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(5).ToListAsync(ct))
                await db.Posts.Where(p => p.AuthorId == user.Id).OrderBy(p => p.Id).Skip(1).Take(3).Select(p => p.Title).ToListAsync(ct);
        }, root: null, sensitive: true);

        Assert.Equal(["include", "projection", "Contains"], fix.Options.Select(o => o.Short));
        Assert.Equal(
            ["    .Include(u => u.Posts.OrderBy(p => p.Id).Skip(1).Take(3))", "        Posts = u.Posts.OrderBy(p => p.Id).Skip(1).Take(3).Select(p => p.Title).ToList(),"],
            fix.Options.SelectMany(o => o.Lines).Where(l => l.Added == true).Select(l => l.Text));
        Assert.StartsWith("It reads every match: take each one's with postsByAuthor[user.Id].Skip(1).Take(3).", fix.Options[2].Note);
    }

    [Fact]
    public async Task A_hidden_or_changing_Take_is_left_to_write_and_never_guessed()
    {
        var hidden = await FixAsync((db, ct) => TakeAsync(db, _ => 3, ct));
        var changing = await FixAsync((db, ct) => TakeAsync(db, id => id, ct), sensitive: true);

        foreach (var fix in (N1Fix[])[hidden, changing])
            Assert.Equal(
                ["    .Include(u => u.Posts.OrderBy(p => p.Id).Take(/* as the loop does */))"],
                fix.Options[0].Lines.Where(l => l.Added == true).Select(l => l.Text));

        static async Task TakeAsync(AppDbContext db, Func<int, int> count, CancellationToken ct)
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(5).ToListAsync(ct))
                await db.Posts.Where(p => p.AuthorId == user.Id).OrderBy(p => p.Id).Take(count(user.Id)).ToListAsync(ct);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_loop_that_reads_one_of_each_gets_one_of_each(bool single)
    {
        var fix = await FixAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(5).ToListAsync(ct))
            {
                var posts = db.Posts.Where(p => p.AuthorId == user.Id && p.Id > 0).OrderBy(p => p.Id);
                _ = single ? await posts.Where(p => p.Id < 0).SingleOrDefaultAsync(ct) : await posts.FirstOrDefaultAsync(ct);
            }
        });

        Assert.Equal(
            ["    .Include(u => u.Posts.OrderBy(p => p.Id).Take(1))"],
            fix.Options[0].Lines.Where(l => l.Added == true).Select(l => l.Text));
        Assert.StartsWith("It reads every match: take the first of each with postsByAuthor[user.Id].FirstOrDefault().", fix.Options[1].Note);
    }

    [Fact]
    public async Task An_order_that_cannot_be_written_is_said_when_it_decides_which_rows_are_taken()
    {
        var few = await FixAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(5).ToListAsync(ct))
                await db.Posts.Where(p => p.AuthorId == user.Id).OrderBy(p => p.Title.Length).Take(3).ToListAsync(ct);
        });
        var all = await FixAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(5).ToListAsync(ct))
                await db.Posts.Where(p => p.AuthorId == user.Id).OrderBy(p => p.Title.Length).ToListAsync(ct);
        });

        Assert.Contains("keep its OrderBy", few.Note ?? "");
        Assert.DoesNotContain("keep its OrderBy", all.Note ?? "");
    }

    private async Task<N1Fix> FixAsync(Func<AppDbContext, CancellationToken, Task> run, string? root = "", bool sensitive = false)
    {
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/loop", async (AppDbContext db, CancellationToken ct) => { await run(db, ct); return "done"; }),
            services: services => services.AddDbContext<AppDbContext>(db =>
            {
                db.UseNpgsql(postgres.ConnectionString);
                if (sensitive)
                    db.EnableSensitiveDataLogging();
            }));
        var response = await app.Client.GetAsync("/loop", Ct);
        response.EnsureSuccessStatusCode();
        var profile = await app.WaitForProfileAsync(Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)));

        return Assert.Single(N1Advisor.Fixes(profile, root == "" ? Root : root).Values);
    }
}
