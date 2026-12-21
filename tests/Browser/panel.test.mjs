// The panel in a real browser, against samples/MinimalApi running at PROFILER_APP_URL.
import assert from "node:assert/strict";
import { after, before, beforeEach, test } from "node:test";
import { chromium } from "playwright";

const base = process.env.PROFILER_APP_URL ?? "http://localhost:5080";
let browser;
let page;
let problems;

before(async () => {
  browser = await chromium.launch();
});

after(async () => {
  await browser?.close();
});

beforeEach(async (t) => {
  page = await browser.newPage({ viewport: { width: 1400, height: 900 } });
  problems = [];
  page.on("console", (m) => ["error", "warning"].includes(m.type()) && problems.push(`${m.type()}: ${m.text()}`));
  page.on("pageerror", (e) => problems.push(`page error: ${e.message}`));
  page.on("response", (r) => r.status() >= 400 && problems.push(`${r.status()} ${r.url()}`));
  t.after?.(() => page.close());
});

async function request(path) {
  const response = await fetch(`${base}${path}`);
  assert.equal(response.status, 200, `${path} answered ${response.status}`);
  return response.headers.get("x-debug-token");
}

const panel = () => page.locator("query-profiler-page");

test("a request's profile shows its loop", async () => {
  const token = await request("/lab/nplus1");

  await page.goto(`${base}/_profiler/${token}`);

  await panel().getByText("N+1 ×6").first().waitFor();
  assert.ok((await panel().locator('[data-action="explain-open"]').count()) > 0, "no Explain link");
  assert.deepEqual(problems, []);
});

test("the list shows a new request without reloading", async () => {
  await page.goto(`${base}/_profiler`);
  await panel().locator(".list").waitFor();
  const before = await panel().locator('.list a.item:has-text("/lab/fixed")').count();

  await request("/lab/fixed");

  await assert.doesNotReject(() =>
    panel().locator('.list a.item:has-text("/lab/fixed")').nth(before).waitFor({ timeout: 5000 }));
  assert.deepEqual(problems, []);
});

test("Explain shows the plan of a recorded query", async () => {
  const token = await request("/lab/fixed");
  await page.goto(`${base}/_profiler/${token}`);

  await panel().locator('[data-action="explain-open"]').first().click();

  const tools = panel().locator("tr.tools").first();
  await tools.waitFor();
  await assert.doesNotReject(() => tools.getByText(/Scan|Join|Sort|Aggregate/).first().waitFor({ timeout: 5000 }));
  assert.deepEqual(problems, []);
});
