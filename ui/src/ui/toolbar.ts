import { installTracker, type Tracker } from "./tracker.js";

const TIMING_NAME = "ef-query-profiler";
const ACTION_HEADER = "X-Query-Profiler";

/**
 * What `<script src=".../_profiler/toolbar.js">` runs. A classic script, so it runs where it sits,
 * before the app's own scripts, and tags their first calls. The bar itself is only added once the
 * page has loaded, so a framework rendering the page never sees it.
 */
function start(script: HTMLScriptElement) {
  // Absolute, as a SPA served elsewhere loads this from the API's origin.
  const base = script.src.replace(/\/toolbar\.js(?:[?#].*)?$/, "");
  const navigation = performance.getEntriesByType("navigation")[0] as PerformanceNavigationTiming | undefined;
  const served = navigation?.serverTiming.find((entry) => entry.name === TIMING_NAME)?.description || undefined;
  const targets = [location.origin, new URL(base).origin, ...(script.dataset.targets?.split(/\s+/).filter(Boolean) ?? [])];
  const tracker = installTracker(base, served, targets);
  // Without a token the server did not render this page, as with a SPA's index.html: each navigation gets one made up.
  if (!served) followNavigations(tracker, base);

  const add = () =>
    setTimeout(async () => {
      await tracker.pending;
      await import(`${base}/ui.js`);
      const bar = document.createElement("query-profiler-toolbar");
      bar.dataset.base = base;
      if (tracker.page) bar.dataset.token = tracker.page;
      document.body.append(bar);
    }, 0);
  if (document.readyState === "complete") add();
  else addEventListener("load", add, { once: true });
}

function followNavigations(tracker: Tracker, base: string) {
  let shown = location.pathname;
  const open = () => {
    shown = location.pathname;
    tracker.pending = fetch(`${base}/api/pages`, {
      method: "POST",
      headers: { [ACTION_HEADER]: "1", "Content-Type": "application/json" },
      body: JSON.stringify({ url: shown }),
    })
      .then((response) => (response.ok ? (response.json() as Promise<{ token: string }>) : undefined))
      .then((page) => {
        tracker.page = page?.token;
        if (page) for (const listener of tracker.pageListeners) listener(page.token);
      })
      .catch(() => (tracker.page = undefined));
  };
  const moved = () => location.pathname !== shown && open();
  // Routers also call replaceState to keep scroll positions and the like: only pushState is a navigation.
  const push = history.pushState.bind(history);
  history.pushState = (...args: Parameters<History["pushState"]>) => {
    push(...args);
    moved();
  };
  addEventListener("popstate", moved);
  open();
}

if (document.currentScript instanceof HTMLScriptElement) start(document.currentScript);
