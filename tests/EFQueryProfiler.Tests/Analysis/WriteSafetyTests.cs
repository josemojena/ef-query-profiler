using System.ComponentModel.DataAnnotations;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class WriteSafetyTests
{
    [Fact]
    public void A_concurrency_token_keeps_the_loop_on_SaveChanges()
    {
        var fix = Fix("UPDATE \"Folders\" SET \"Name\" = @p0 WHERE \"Id\" = @p1 AND \"Version\" = @p2;");

        Assert.Equal(["SaveChanges"], fix.Options.Select(o => o.Short));
        Assert.Contains("Folder has a concurrency token that SaveChanges checks", fix.Note);
    }

    [Fact]
    public void Rows_EF_Core_changes_in_memory_on_delete_keep_the_loop_on_SaveChanges()
    {
        var fix = Fix("DELETE FROM \"Tags\" WHERE \"Id\" = @p0;");

        Assert.Equal(["SaveChanges"], fix.Options.Select(o => o.Short));
        Assert.Contains("Deleting a Tag makes EF Core change the Note rows it has loaded", fix.Note);
    }

    private static N1Fix Fix(string sql)
    {
        using var db = new NotesContext();
        var queries = Enumerable.Range(1, 6).Select(i => new QueryRecord
        {
            Id = $"q_{i}",
            Sql = sql,
            Fingerprint = "f",
            StartMs = i,
            Outcome = QueryOutcome.Completed,
            Source = CommandSource.SaveChanges,
            Context = typeof(NotesContext),
            Model = db.Model,
        }).ToList();
        var profile = new Profile
        {
            Token = "a1b2c3",
            Kind = ProfileKind.Api,
            Request = new RequestInfo("GET", "/", null, null),
            Outcome = ProfileOutcome.Completed,
            StartedAt = 0,
            DurationMs = 10,
            Framework = new FrameworkInfo("aspnetcore", null),
            Queries = [.. queries],
            Warnings = [new Warning(WarningKind.NPlusOne, [.. queries.Select(q => q.Id)])],
            Summary = new ProfileSummary(6, 6, 0, 0, null),
        };
        return Assert.Single(N1Advisor.Fixes(profile).Values);
    }

    private sealed class NotesContext() : DbContext(new DbContextOptionsBuilder<NotesContext>().UseNpgsql("Host=unused").Options)
    {
        public DbSet<Folder> Folders => Set<Folder>();
        public DbSet<Tag> Tags => Set<Tag>();
        public DbSet<Note> Notes => Set<Note>();
    }

    private sealed class Folder
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        [ConcurrencyCheck] public int Version { get; set; }
    }

    private sealed class Tag
    {
        public int Id { get; set; }
    }

    // An optional relation: EF Core sets TagId to null on the notes it has loaded when their tag goes.
    private sealed class Note
    {
        public int Id { get; set; }
        public int? TagId { get; set; }
        public Tag? Tag { get; set; }
    }
}
