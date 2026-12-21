using Samples.Shared.Data;
using Samples.Shared.Lab;

namespace MinimalApi.Lab;

public static class QueryLab
{
    extension(IEndpointRouteBuilder app)
    {
        public RouteGroupBuilder MapQueryLab()
        {
            var lab = app.MapGroup("/lab");
            lab.MapGet("/nplus1", (AppDbContext db, CancellationToken ct) => UserPostsQueries.NPlusOneAsync(db, ct));
            lab.MapGet("/fixed", (AppDbContext db, CancellationToken ct) => UserPostsQueries.ProjectionAsync(db, ct));
            lab.MapGet("/include", (AppDbContext db, CancellationToken ct) => UserPostsQueries.IncludeAsync(db, ct));
            lab.MapGet("/split", (AppDbContext db, CancellationToken ct) => UserPostsQueries.SplitQueryAsync(db, ct));
            lab.MapGet("/contains", (AppDbContext db, CancellationToken ct) => UserPostsQueries.ContainsAsync(db, ct));
            lab.MapGet("/saves", (AppDbContext db, CancellationToken ct) => UserWrites.RenameEachAsync(db, ct));
            lab.MapGet("/search", (AppDbContext db, string? text, int? page, CancellationToken ct) =>
                UserSearch.PageAsync(db, text ?? "a", page ?? 0, ct));
            return lab;
        }
    }
}
