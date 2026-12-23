#!/usr/bin/env bash
# Packs the library, installs it into a new `dotnet new web` app, and checks what a first-time
# user would see: recording in Development, nothing at all in Production.
set -euo pipefail

repo="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
port="${CLEAN_INSTALL_PORT:-5099}"
efcore="${EF_CORE_VERSION:-10.0.16}"
trap 'kill "${app_pid:-}" 2>/dev/null || true; rm -rf "$work"' EXIT
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

dotnet pack "$repo/src/EFQueryProfiler" -c Release -o "$work/feed" -v q
# Its own package cache, only from here on: packing restores the published version to compare the API,
# and a package of the same version must not stand in for this one.
export NUGET_PACKAGES="$work/packages"
package="$(basename "$(ls "$work"/feed/EFQueryProfiler.*.nupkg)" .nupkg)"
version="${package#EFQueryProfiler.}"
echo "Installing EFQueryProfiler $version into a new app with EF Core $efcore"

cd "$work"
dotnet new web -n Blog -o app --no-update-check > /dev/null
cat > nuget.config <<XML
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$work/feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="EFQueryProfiler" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
XML
cd app
dotnet add package EFQueryProfiler --version "$version" > /dev/null
grep -qF "\"source\": \"$work/feed\"" "$NUGET_PACKAGES/efqueryprofiler/$version/.nupkg.metadata" || { echo "FAIL: installed another build of $version"; exit 1; }
dotnet add package Microsoft.EntityFrameworkCore.Sqlite --version "$efcore" > /dev/null
cat > Program.cs <<'CS'
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<BlogDb>(options => options.UseSqlite("Data Source=blog.db"));
builder.Services.AddQueryProfiler();

var app = builder.Build();
if (app.Environment.IsDevelopment())
{
    app.UseQueryProfiler();
}

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BlogDb>();
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();
    for (var i = 1; i <= 6; i++)
        db.Authors.Add(new Author { Name = $"Author {i}", Posts = [new Post { Title = $"Post {i}" }] });
    await db.SaveChangesAsync();
}

app.MapGet("/titles", async (BlogDb db) =>
{
    var titles = new List<string>();
    foreach (var author in await db.Authors.ToListAsync())
        titles.AddRange(await db.Posts.Where(p => p.AuthorId == author.Id).Select(p => p.Title).ToListAsync());
    return titles;
});

app.Run();

public sealed class BlogDb(DbContextOptions<BlogDb> options) : DbContext(options)
{
    public DbSet<Author> Authors => Set<Author>();
    public DbSet<Post> Posts => Set<Post>();
}

public sealed class Author
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public List<Post> Posts { get; set; } = [];
}

public sealed class Post
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public int AuthorId { get; set; }
}
CS
dotnet build -v q > /dev/null

start() {
  ASPNETCORE_ENVIRONMENT="$1" dotnet run --no-build --no-launch-profile --urls "http://127.0.0.1:$port" > "$work/$1.log" 2>&1 &
  app_pid=$!
  for _ in $(seq 1 60); do curl -sf -o /dev/null "http://127.0.0.1:$port/titles" && return; sleep 1; done
  cat "$work/$1.log"; echo "The app did not start in $1"; exit 1
}
stop() { kill "$app_pid"; wait "$app_pid" 2>/dev/null || true; app_pid=; }
fail() { echo "FAIL: $1"; exit 1; }

start Development
token="$(curl -s -D - -o /dev/null "http://127.0.0.1:$port/titles" | tr -d '\r' | awk -F': ' 'tolower($1)=="x-debug-token" {print $2}')"
[[ "$token" =~ ^[0-9a-f]{6}$ ]] || fail "no X-Debug-Token in Development"
profile="$(curl -sf "http://127.0.0.1:$port/_profiler/api/profiles/$token")"
# System.Text.Json writes the + of "n+1" as \u002B.
grep -qE '"kind":"n(\+|\\u002B)1"' <<< "$profile" || fail "the loop was not reported as an N+1"
[[ "$(curl -s -o /dev/null -w '%{http_code} %{content_type}' "http://127.0.0.1:$port/_profiler")" == "200 text/html"* ]] || fail "no panel in Development"
[[ "$(curl -s -o /dev/null -w '%{http_code}' "http://127.0.0.1:$port/_profiler/ui.js")" == 200 ]] || fail "no panel script"
stop
echo "Development: recorded $token with its N+1, panel served"

start Production
curl -s -D - -o /dev/null "http://127.0.0.1:$port/titles" | grep -qi '^x-debug-token' && fail "a token in Production"
[[ "$(curl -s -o /dev/null -w '%{http_code}' "http://127.0.0.1:$port/_profiler")" == 404 ]] || fail "a panel in Production"
stop
echo "Production: nothing recorded, no panel"
