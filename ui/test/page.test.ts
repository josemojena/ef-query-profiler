import assert from "node:assert/strict";
import { describe, it } from "node:test";
import type { Profile, ProfileListItem, Stats } from "../src/core/index.js";
import { emptyAnalysis } from "../src/ui/analysis.js";
import { renderPage, type PageState } from "../src/ui/page-view.js";
import { emptySession } from "../src/ui/session.js";
import { runnableSql } from "../src/ui/format.js";
import fixed from "./fixtures/fixed.json" with { type: "json" };
import health from "./fixtures/health.json" with { type: "json" };
import list from "./fixtures/list.json" with { type: "json" };
import nplus1 from "./fixtures/nplus1.json" with { type: "json" };
import stats from "./fixtures/stats.json" with { type: "json" };
import fixes from "./fixtures/fixes.json" with { type: "json" };
import search from "./fixtures/search.json" with { type: "json" };
import findings from "./fixtures/findings.json" with { type: "json" };
import type { Finding } from "../src/analysis/analyze.js";
import type { N1Fix } from "../src/analysis/n1.js";

// The fixtures are what the .NET API served for the MinimalApi sample: scripts/fixtures.sh.
const page = (patch: Partial<PageState>): string =>
  renderPage({
    base: "/_profiler",
    root: "/repo",
    editor: "vscode",
    expanded: new Set(),
    analysis: emptyAnalysis(),
    session: emptySession(),
    list: list as ProfileListItem[],
    filter: "",
    group: "all",
    view: "requests",
    tab: "queries",
    theme: "dark",
    analyzes: false,
    ...patch,
  });

const text = (html: string) =>
  html
    .replace(/<[^>]+>/g, " ")
    .replaceAll("&quot;", "\"")
    .replaceAll("&lt;", "<")
    .replaceAll("&gt;", ">")
    .replaceAll("&amp;", "&")
    .replace(/\s+/g, " ");

describe("the panel, fed by the .NET API", () => {
  it("lists the requests", () => {
    const html = text(page({}));
    for (const url of ["/health", "/lab/fixed", "/lab/nplus1"]) assert.match(html, new RegExp(url));
  });

  it("separates requests, tasks and the work between requests once there is more than requests", () => {
    assert.doesNotMatch(page({}), /data-action="group"/);
    const first = (list as ProfileListItem[])[0]!;
    const work: ProfileListItem[] = [
      { ...first, token: "aaaaaa", kind: "task", request: { method: "", url: "import-users" }, received: true, outcome: "running" },
      { ...first, token: "bbbbbb", kind: "startup", request: { method: "", url: "MinimalApi" } },
      { ...first, token: "cccccc", kind: "script", request: { method: "", url: "ConsoleReport" }, received: true },
      ...(list as ProfileListItem[]),
    ];

    const all = text(page({ list: work }));
    assert.match(all, /All \( 6 \)/);
    assert.match(all, /Requests \( 3 \) Tasks \( 2 \) Between requests \( 1 \)/);
    // A console app's whole run is work it was told to do, as a task is.
    const tasks = text(page({ list: work, group: "tasks" }));
    assert.match(tasks, /import-users sent · running · /);
    assert.match(tasks, /ConsoleReport sent · /);
    assert.doesNotMatch(tasks, /MinimalApi|\/lab\/fixed/);
  });

  it("shows an N+1 as one grouped row and explains it", () => {
    const html = page({ profile: nplus1 as Profile });
    assert.match(html, /N\+1 ×6/);
    assert.match(text(html), /7 queries/i);
    assert.match(text(page({ profile: nplus1 as Profile, tab: "warnings" })), /ran 6 times/);
  });

  it("names each query after the EF Core call that ran it", () => {
    assert.match(text(page({ profile: nplus1 as Profile })), /Posts\.ToListAsync · 6 times from the same place/);
    const operations = text(page({ profile: nplus1 as Profile, tab: "operations" }));
    assert.match(operations, /Users\.ToListAsync .* 1 query/);
    assert.doesNotMatch(operations, /\{\}/);
    assert.match(text(page({ view: "stats", stats: stats as Stats })), /By model Model Operations Time Users 3 [\d.]+ ms Posts 6 [\d.]+ ms/);
  });

  it("opens an N+1 on the LINQ that replaces its loop, with the evidence behind it", () => {
    const analysis = { ...emptyAnalysis(), fixes: { fixes: fixes as Record<string, N1Fix> }, tabs: { q_2: "fix" as const } };
    const html = page({ profile: nplus1 as Profile, expanded: new Set(["q_2"]), analysis });
    assert.match(text(html), /Fix the N\+1 1 query instead of 7/);
    assert.match(text(html), /once for each AuthorId \. They are the 6 rows Users\.ToListAsync read just before/);
    assert.match(text(html), /Post\.AuthorId points to User in your EF Core model\. High confidence/);
    assert.match(html, /<span class="added">.*Posts = u\.Posts\.OrderBy\(p =&gt; p\.Id\)\.Select\(p =&gt; p\.Title\)\.ToList\(\),<\/span>/);
    assert.match(text(html), /One query for all of them 2 queries instead of 7/);
  });

  it("shows the rows each query read", () => {
    const queries = text(page({ profile: nplus1 as Profile }));
    assert.match(queries, /Users\.ToListAsync Explain › 6 /);
    assert.match(queries, /N\+1 ×6 Posts\.ToListAsync · 6 times from the same place Fix the N\+1 › Explain › 6 × 2 /);
  });

  it("shows the line each query came from", () => {
    const html = text(page({ profile: nplus1 as Profile }));
    assert.match(html, /samples\/Shared\/Lab\/UserPostsQueries\.cs:10 open in editor/);
    assert.match(html, /samples\/Shared\/Lab\/UserPostsQueries\.cs:18 open in editor/);
  });

  it("shows a request with one query and one with none", () => {
    assert.match(text(page({ profile: fixed as Profile })), /FROM "Users"/);
    assert.doesNotMatch(page({ profile: health as Profile }), /class="badge n1"/);
  });

  it("shows the stats", () => {
    const html = text(page({ view: "stats", stats: stats as Stats }));
    assert.match(html, /Posts/);
  });

  it("says how many queries were only counted past the limit", () => {
    const source = nplus1 as Profile;
    const queries = Array.from({ length: 1_000 }, (_, i) => ({ ...source.queries[1]!, id: `q_${i + 1}` }));
    const many: Profile = {
      ...source,
      queries,
      warnings: [
        { kind: "n+1", queryIds: queries.map((q) => q.id), fingerprint: source.queries[1]!.fingerprint },
        { kind: "truncated", queryIds: [] },
      ],
      summary: { ...source.summary, queryCount: 1_000, unrecordedQueries: 1 },
    };
    const html = text(page({ profile: many, tab: "warnings" }));
    assert.match(html, /1,001 queries: the first 1,000 are here/);
  });

  it("shows SQL as text, never as markup", () => {
    const source = fixed as Profile;
    const sql = `SELECT u."<img src=x onerror=alert(1)>" FROM "Users" AS u`;
    const html = page({ profile: { ...source, queries: [{ ...source.queries[0]!, sql }] } });
    assert.doesNotMatch(html, /<img/);
    assert.match(html, /&lt;img src=x onerror=alert\(1\)&gt;/);
  });

  it("offers the fix of an N+1 and the plan, but no measuring the server will not do", () => {
    const html = page({ profile: nplus1 as Profile });
    assert.match(html, /Fix the N\+1 ›/);
    assert.match(html, /Explain ›/);
    const open = text(page({ profile: nplus1 as Profile, expanded: new Set(["q_1"]) }));
    assert.match(open, /Explain plan estimated Copy runnable SQL/);
    assert.doesNotMatch(open, /Measure it/);
    const measurable = structuredClone(nplus1 as Profile);
    measurable.queries[0]!.database!.measurable = true;
    assert.match(text(page({ profile: measurable, expanded: new Set(["q_1"]) })), /Measure it runs it, rolled back/);
    const statsPage = text(page({ view: "stats", stats: stats as Stats }));
    assert.doesNotMatch(statsPage, /Analysis of the session/);
    assert.match(text(page({ view: "stats", stats: stats as Stats, analyzes: true })), /Analysis of the session/);
  });

  it("leaves placeholders alone when the values were not captured", () => {
    const query = (nplus1 as Profile).queries[1]!;
    assert.deepEqual(query.params, []);
    assert.equal(runnableSql(query), query.sql);
  });
});

describe("the hints a query's SQL gives", () => {
  const analysis = { ...emptyAnalysis(), findings: findings as Record<string, Finding[]> };

  it("shows the first one that was checked under the closed row", () => {
    const html = text(page({ profile: search as Profile, analysis }));
    assert.match(html, /Pages through "Users" ordered by "Name", which several rows can share.* and 1 more/);
    assert.doesNotMatch(html, /could not be checked/);
  });

  it("shows them all on the open row, the unchecked one marked, with the EF Core code first", () => {
    const html = page({ profile: search as Profile, analysis, expanded: new Set(["q_1"]) });
    const shown = text(html);
    assert.match(shown, /What it finds/);
    assert.match(shown, /not checked Skips rows by OFFSET, and how many is hidden/);
    assert.match(shown, /\.ThenBy\(u => u\.Id\)/);
    assert.match(shown, /modelBuilder\.HasPostgresExtension\("pg_trgm"\);/);
    assert.match(shown, /Show SQL/);
    assert.doesNotMatch(shown, /CREATE INDEX/);
    assert.match(shown, /EF Core docs.*PostgreSQL manual/);
    assert.match(shown, /What it finds.*Explain plan asks the database for its estimate, without running the query\. $/);
  });
});

describe("a request's status", () => {
  it("is an ellipsis only while the request runs", async () => {
    const { statusText } = await import("../src/ui/format.js");
    assert.equal(statusText({ response: { status: 200 }, outcome: "completed" }), 200);
    assert.equal(statusText({ outcome: undefined }), "…");
    assert.equal(statusText({ outcome: "failed" }), "failed");
    assert.equal(statusText({ outcome: "completed" }), "");
  });
});

describe("a link to the editor", () => {
  const frame = (file: string) => ({ file, line: 18, column: 13 });

  it("joins the root and the relative path", async () => {
    const { editorLink } = await import("../src/ui/format.js");
    assert.equal(
      editorLink(frame("samples/Shared/Lab/User Posts.cs"), "vscode", "/Users/me/app"),
      "vscode://file/Users/me/app/samples/Shared/Lab/User%20Posts.cs:18:13",
    );
    assert.equal(editorLink(frame("src/A.cs"), "cursor", "C:\\code\\app\\"), "cursor://file/C:/code/app/src/A.cs:18:13");
  });

  it("is left out for a path that could leave the root, an absolute one, or no root", async () => {
    const { editorLink } = await import("../src/ui/format.js");
    for (const file of ["../secrets.cs", "src/../../x.cs", "/etc/passwd", "C:/x.cs", "src//x.cs"])
      assert.equal(editorLink(frame(file), "vscode", "/Users/me/app"), undefined, file);
    assert.equal(editorLink(frame("src/A.cs"), "vscode", ""), undefined);
    assert.equal(editorLink(frame("src/A.cs"), "none", "/Users/me/app"), undefined);
  });
});
