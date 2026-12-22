// samples/Demo in a real browser, running at PROFILER_DEMO_URL: every scenario finds what its page
// says it does, and the bar and the panel follow along.
import assert from "node:assert/strict";
import { after, before, test } from "node:test";
import { chromium } from "playwright";

const base = process.env.PROFILER_DEMO_URL ?? "http://localhost:5082";
let browser;
let context;
let demo;
let scenarios;

before(async () => {
  browser = await chromium.launch();
  context = await browser.newContext();
  demo = await context.newPage();
  await demo.goto(base);
  scenarios = await demo.locator("li").evaluateAll((items) =>
    items.map((li) => ({ path: li.querySelector("button").dataset.path, finds: li.querySelector("code").textContent })));
});

after(() => browser?.close());

async function api(path) {
  const response = await fetch(`${base}/_profiler/api${path}`, { headers: { "X-Query-Profiler": "1" } });
  assert.equal(response.status, 200, `${path} answered ${response.status}`);
  return response.json();
}

test("every scenario finds what the page says", async () => {
  assert.ok(scenarios.length >= 10);
  for (const { path, finds } of scenarios) {
    const response = await fetch(`${base}${path}`);
    await response.arrayBuffer();
    const token = response.headers.get("x-debug-token");
    const profile = await api(`/profiles/${token}`);
    const hints = await api(`/profiles/${token}/findings`);
    const analysis = await api(`/profiles/${token}/queries/${profile.queries[0].id}/analysis`);
    const found = [
      ...(profile.warnings ?? []).map((w) => w.kind),
      ...Object.values(hints).flat().map((f) => f.rule),
      ...analysis.findings.map((f) => f.rule),
    ];
    if (finds === "no findings") assert.deepEqual(found, [], path);
    else assert.ok(found.includes(finds), `${path} should find ${finds}, it found ${found.join(", ") || "nothing"}`);
  }
});

test("the bar counts the page's calls, and clearing the panel reaches another tab", async () => {
  const [first, second] = [await context.newPage(), await context.newPage()];
  await first.goto(`${base}/_profiler`);
  await second.goto(`${base}/_profiler`);

  await demo.locator('button[data-path="/demo/duplicate"]').click();

  const bar = demo.locator("query-profiler-toolbar");
  await bar.locator('[data-action="toggle"]', { hasText: /1\s*call.*2\s*queries.*1\s*warning/s }).waitFor({ timeout: 5000 });
  await bar.locator('[data-action="toggle"]').click();
  await bar.getByText("/demo/duplicate").first().waitFor({ timeout: 5000 });
  for (const tab of [first, second])
    await tab.locator('query-profiler-page a.item:has-text("/demo/duplicate")').first().waitFor({ timeout: 5000 });

  await first.locator('query-profiler-page [data-action="clear"]').click();

  for (const tab of [first, second])
    await tab.waitForFunction(() => !document.querySelector("query-profiler-page").shadowRoot.querySelector("a.item"), null, { timeout: 5000 });
  assert.equal((await api("/profiles")).length, 0);
});
