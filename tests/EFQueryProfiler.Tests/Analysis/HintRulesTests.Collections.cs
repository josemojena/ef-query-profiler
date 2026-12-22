using System.Collections.Immutable;
using EFQueryProfiler.Analysis;
using Microsoft.EntityFrameworkCore;

namespace EFQueryProfiler.Tests.Analysis;

// The SQL is the one EF Core writes as the test runs, for both databases: the rule reads its shape.
public sealed partial class HintRulesTests
{
    private const string Npgsql = "Npgsql.EntityFrameworkCore.PostgreSQL";
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";

    private static readonly Dictionary<string, (Func<BlogContext, IQueryable> Query, string Names)> Multiplied = new()
    {
        ["two includes"] = (db => db.Users.Include(u => u.Posts).Include(u => u.Comments), "Posts and Comments"),
        ["three, and a reference"] = (db => db.Users.Include(u => u.Bio).Include(u => u.Posts).Include(u => u.Comments).Include(u => u.Likes), "Posts, Comments and Likes"),
        ["a page"] = (db => db.Users.OrderBy(u => u.Name).Take(5).Include(u => u.Posts).Include(u => u.Comments), "Posts and Comments"),
        ["filtered and cut"] = (db => db.Users.Include(u => u.Posts.OrderBy(p => p.Id).Take(3)).Include(u => u.Comments.Where(c => c.Body != "")), "Posts and Comments"),
        ["many to many"] = (db => db.Posts.Include(p => p.Tags).Include(p => p.Comments), "Tags and Comments"),
        ["below a collection"] = (db => db.Users.Include(u => u.Posts).ThenInclude(p => p.Comments).Include(u => u.Posts).ThenInclude(p => p.Tags), "Comments and Tags"),
        ["below a reference"] = (db => db.Posts.Include(p => p.Author).ThenInclude(u => u!.Likes).Include(p => p.Comments), "Likes and Comments"),
        ["lists in a projection"] = (db => db.Users.Select(u => new { Titles = u.Posts.Select(p => p.Title).ToList(), Bodies = u.Comments.Select(c => c.Body).ToList() }), "Posts and Comments"),
        ["below the first of a list"] = (db => db.Users.Select(u => new { Comments = u.Posts.OrderBy(p => p.Id).First().Comments.ToList(), Likes = u.Likes.ToList() }), "Likes and Comments"),
        ["a key of two columns"] = (db => db.Places.Include(p => p.Signs).Include(p => p.Doors), "Doors and Signs"),
    };

    private static readonly Dictionary<string, Func<BlogContext, IQueryable>> NotMultiplied = new()
    {
        ["one collection"] = db => db.Users.Include(u => u.Posts),
        ["one inside another"] = db => db.Users.Include(u => u.Posts).ThenInclude(p => p.Comments),
        ["a collection and references"] = db => db.Posts.Include(p => p.Author).ThenInclude(u => u!.Bio).Include(p => p.Comments),
        ["split"] = db => db.Users.Include(u => u.Posts).Include(u => u.Comments).AsSplitQuery(),
        ["the first of a list and another"] = db => db.Users.Select(u => new { First = u.Comments.OrderBy(c => c.Id).FirstOrDefault(), u.Posts }),
        ["counts"] = db => db.Users.Select(u => new { Posts = u.Posts.Count, Comments = u.Comments.Count }),
        ["joins the app wrote"] = db => db.Users
            .LeftJoin(db.Posts, u => u.Id, p => p.AuthorId, (u, p) => new { u, p })
            .LeftJoin(db.Comments, x => x.u.Id, c => c.UserId, (x, c) => new { x.u.Name, x.p!.Title, c!.Body })
            .OrderBy(x => x.Name),
        ["a chain the app wrote"] = db => db.Users
            .LeftJoin(db.Posts, u => u.Id, p => p.AuthorId, (u, p) => new { u, p })
            .LeftJoin(db.Comments, x => x.p!.Id, c => c.PostId, (x, c) => new { x.u.Name, PostId = x.p!.Id, c!.Body })
            .OrderBy(x => x.PostId),
    };

    public static TheoryData<string, string> MultipliedCases() => Both(Multiplied.Keys);
    public static TheoryData<string, string> NotMultipliedCases() => Both(NotMultiplied.Keys);

    private static TheoryData<string, string> Both(IEnumerable<string> names) =>
        new(names.SelectMany(name => new[] { (name, Npgsql), (name, Sqlite) }));

    [Theory]
    [MemberData(nameof(MultipliedCases))]
    public void Collections_loaded_side_by_side_multiply_and_suggest_a_split_query(string name, string provider)
    {
        var (query, names) = Multiplied[name];

        var finding = Single("multiplied-rows", Findings(query, provider, rows: 12));

        Assert.StartsWith($"{names} are joined side by side", finding.Message);
        Assert.EndsWith("This run returned 12 rows.", finding.Message);
        Assert.Equal(Severity.Info, finding.Severity);
        Assert.Equal(".AsSplitQuery()", finding.Fix?.Code);
    }

    [Theory]
    [MemberData(nameof(NotMultipliedCases))]
    public void One_collection_a_chain_or_the_apps_own_joins_multiply_nothing(string name, string provider) =>
        Assert.DoesNotContain(Findings(NotMultiplied[name], provider, rows: 12), f => f.Rule == "multiplied-rows");

    [Fact]
    public void A_list_joined_with_lateral_counts_too() =>
        Assert.StartsWith("Posts and Comments are joined", Single("multiplied-rows", Findings(
            db => db.Users.Select(u => new { Titles = u.Posts.Select(p => p.Title).Distinct().ToList(), Bodies = u.Comments.ToList() }), Npgsql, rows: 12)).Message);

    [Fact]
    public void The_product_grows_with_each_collection() =>
        Assert.Equal(
            "Posts, Comments and Likes are joined side by side, so every combination of them is a row: 10 of each come back as 1,000 rows, not 30.",
            Single("multiplied-rows", Findings(Multiplied["three, and a reference"].Query, Npgsql, rows: null)).Message);

    [Fact]
    public void Many_multiplied_rows_are_a_warning_and_the_only_one_about_rows()
    {
        var many = Findings(Multiplied["two includes"].Query, Npgsql, rows: 5000);

        Assert.Equal(Severity.Warning, Single("multiplied-rows", many).Severity);
        Assert.DoesNotContain(many, f => f.Rule == "many-rows");
        Single("many-rows", Findings(NotMultiplied["one collection"], Npgsql, rows: 5000));
    }

    [Fact]
    public void Without_a_model_nothing_says_which_joins_are_collections()
    {
        using var db = new BlogContext(Npgsql);
        var query = Query(Multiplied["two includes"].Query(db).ToQueryString()) with { Model = null };

        Assert.DoesNotContain(HintAnalyzer.Of(query), f => f.Rule == "multiplied-rows");
    }

    private static ImmutableArray<Finding> Findings(Func<BlogContext, IQueryable> query, string provider, int? rows)
    {
        using var db = new BlogContext(provider);
        var shown = query(db).ToQueryString();
        // For SQLite it begins with the shell's ".param set", which never reaches the database.
        var sql = shown[shown.IndexOf("SELECT", StringComparison.Ordinal)..];
        return HintAnalyzer.Of(Query(sql) with { Context = typeof(BlogContext), Model = db.Model, Provider = provider, Rows = rows });
    }

    private sealed class BlogContext(string provider) : DbContext
    {
        public DbSet<BlogUser> Users => Set<BlogUser>();
        public DbSet<BlogPost> Posts => Set<BlogPost>();
        public DbSet<BlogComment> Comments => Set<BlogComment>();
        public DbSet<Place> Places => Set<Place>();

        protected override void OnConfiguring(DbContextOptionsBuilder options) =>
            _ = provider == Npgsql ? options.UseNpgsql("Host=unused") : options.UseSqlite("Data Source=unused");

        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Entity<BlogUser>().HasMany(u => u.Posts).WithOne(p => p.Author).HasForeignKey(p => p.AuthorId);
            model.Entity<BlogUser>().HasMany(u => u.Comments).WithOne().HasForeignKey(c => c.UserId);
            model.Entity<BlogUser>().HasMany(u => u.Likes).WithOne().HasForeignKey(l => l.UserId);
            model.Entity<BlogUser>().HasOne(u => u.Bio).WithOne().HasForeignKey<Bio>(b => b.UserId);
            model.Entity<BlogPost>().HasMany(p => p.Comments).WithOne().HasForeignKey(c => c.PostId);
            model.Entity<Place>().HasKey(p => new { p.City, p.Number });
            model.Entity<Place>().HasMany(p => p.Signs).WithOne().HasForeignKey(s => new { s.City, s.Number });
            model.Entity<Place>().OwnsMany(p => p.Doors);
        }
    }

    private sealed class BlogUser
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public Bio? Bio { get; set; }
        public List<BlogPost> Posts { get; } = [];
        public List<BlogComment> Comments { get; } = [];
        public List<Like> Likes { get; } = [];
    }

    private sealed class Bio
    {
        public int Id { get; set; }
        public int UserId { get; set; }
    }

    private sealed class Like
    {
        public int Id { get; set; }
        public int UserId { get; set; }
    }

    private sealed class BlogPost
    {
        public int Id { get; set; }
        public string Title { get; set; } = "";
        public int AuthorId { get; set; }
        public BlogUser? Author { get; set; }
        public List<BlogComment> Comments { get; } = [];
        public List<BlogTag> Tags { get; } = [];
    }

    private sealed class BlogComment
    {
        public int Id { get; set; }
        public string Body { get; set; } = "";
        public int UserId { get; set; }
        public int PostId { get; set; }
    }

    private sealed class BlogTag
    {
        public int Id { get; set; }
        public List<BlogPost> Posts { get; } = [];
    }

    private sealed class Place
    {
        public string City { get; set; } = "";
        public int Number { get; set; }
        public List<Sign> Signs { get; } = [];
        public List<Door> Doors { get; } = [];
    }

    private sealed class Sign
    {
        public int Id { get; set; }
        public string City { get; set; } = "";
        public int Number { get; set; }
    }

    private sealed class Door
    {
        public string Color { get; set; } = "";
    }
}
