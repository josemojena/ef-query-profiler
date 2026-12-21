import assert from "node:assert/strict";
import { beforeEach, describe, it } from "node:test";
import { installTracker, type Call } from "../src/ui/tracker.js";

const ORIGIN = "http://localhost:5081";
const sent: Request[] = [];
const global = globalThis as unknown as Record<string | symbol, unknown>;

beforeEach(() => {
  sent.length = 0;
  delete global[Symbol.for("ef-query-profiler.tracker")];
  global.window = globalThis;
  global.location = new URL(`${ORIGIN}/`);
  global.fetch = async (input: RequestInfo | URL, init?: RequestInit) => {
    const request = new Request(input, init);
    sent.push(request);
    return new Response("[]", { headers: { "X-Debug-Token": "c0ffee" } });
  };
});

describe("the tracker", () => {
  it("hangs the page's calls under it and reports the token each one gets", async () => {
    const tracker = installTracker("/_profiler", "a1b2c3");
    const calls: Call[] = [];
    tracker.listeners.add((call) => calls.push(call));

    await fetch(`${ORIGIN}/lab/nplus1`, { headers: { Accept: "application/json" } });

    assert.equal(sent[0]!.headers.get("X-Debug-Parent"), "a1b2c3");
    assert.equal(sent[0]!.headers.get("Accept"), "application/json");
    assert.deepEqual(calls, [{ token: "c0ffee", path: "/lab/nplus1" }]);
  });

  it("leaves alone other origins and the profiler's own calls", async () => {
    installTracker("/_profiler", "a1b2c3");
    await fetch("https://api.example.com/users");
    await fetch(`${ORIGIN}/_profiler/api/profiles`);

    assert.deepEqual(sent.map((r) => r.headers.get("X-Debug-Parent")), [null, null]);
  });

  it("tags nothing on a page that has no token", async () => {
    installTracker("/_profiler");
    await fetch(`${ORIGIN}/lab/fixed`);

    assert.equal(sent[0]!.headers.get("X-Debug-Parent"), null);
  });

  it("is installed once, so the bar and the early script share it", () => {
    const first = installTracker("/_profiler", "a1b2c3");
    const second = installTracker("/_profiler");

    assert.equal(second, first);
    assert.equal(second.page, "a1b2c3");
  });
});
