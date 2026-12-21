import assert from "node:assert/strict";
import { createServer } from "node:http";
import { after, before, test } from "node:test";
import queryProfiler from "../index.js";

/** @type {import("node:http").Server} */
let api;
let on = true;

before(async () => {
  api = createServer((request, response) => {
    response.statusCode = on && request.url === "/debug/sql/toolbar.js" ? 200 : 404;
    response.end();
  });
  await new Promise((resolve) => api.listen(0, "127.0.0.1", () => resolve(undefined)));
});

after(() => api.close());

const address = () => `http://127.0.0.1:${/** @type {import("node:net").AddressInfo} */ (api.address()).port}`;

/** @param {Partial<import("../index.js").QueryProfilerOptions>} options */
async function tags(options = {}) {
  const plugin = queryProfiler({ api: address(), basePath: "/debug/sql", ...options });
  const transform = /** @type {() => Promise<unknown>} */ (plugin.transformIndexHtml);
  return transform();
}

test("the bar comes through Vite's proxy, which the plugin sets up", async () => {
  const plugin = queryProfiler({ api: "http://localhost:5080/", basePath: "/debug/sql" });
  const config = /** @type {() => unknown} */ (plugin.config);

  assert.deepEqual(await tags(), [{ tag: "script", attrs: { src: "/debug/sql/toolbar.js" }, injectTo: "head-prepend" }]);
  assert.deepEqual(config(), { server: { proxy: { "/debug/sql": "http://localhost:5080" } } });
});

test("without the proxy the bar comes from the API's origin", async () => {
  const plugin = queryProfiler({ api: address(), proxy: false });
  const config = /** @type {() => unknown} */ (plugin.config);

  assert.deepEqual(await tags({ proxy: false }), [
    { tag: "script", attrs: { src: `${address()}/debug/sql/toolbar.js` }, injectTo: "head-prepend" },
  ]);
  assert.equal(config(), undefined);
});

test("only while developing", () => {
  assert.equal(queryProfiler({ api: address() }).apply, "serve");
});

test("nothing when the API does not profile: Production or switched off", async () => {
  on = false;
  try {
    assert.deepEqual(await tags(), []);
  } finally {
    on = true;
  }
});

test("nothing when the API is not running", async () => {
  assert.deepEqual(await tags({ api: "http://127.0.0.1:9" }), []);
});

test("nothing when switched off where Vite runs", async () => {
  process.env.EF_QUERY_PROFILER_DISABLED = "1";
  try {
    assert.deepEqual(await tags(), []);
  } finally {
    delete process.env.EF_QUERY_PROFILER_DISABLED;
  }
});
