import { installTracker } from "./tracker.js";

const TIMING_NAME = "ef-query-profiler";

/**
 * What `<script src="/_profiler/toolbar.js">` in a layout runs. A classic script, so it runs where it
 * sits, before the app's own scripts, and tags their first calls. The bar itself is only added once
 * the page has loaded, so a framework hydrating the page never sees it.
 */
function start(script: HTMLScriptElement) {
  const base = new URL(script.src).pathname.replace(/\/toolbar\.js$/, "");
  const navigation = performance.getEntriesByType("navigation")[0] as PerformanceNavigationTiming | undefined;
  const token = navigation?.serverTiming.find((entry) => entry.name === TIMING_NAME)?.description || undefined;
  installTracker(base, token);

  const add = () =>
    setTimeout(() => {
      void import(`${base}/ui.js`).then(() => {
        const bar = document.createElement("query-profiler-toolbar");
        bar.dataset.base = base;
        if (token) bar.dataset.token = token;
        document.body.append(bar);
      });
    }, 0);
  if (document.readyState === "complete") add();
  else addEventListener("load", add, { once: true });
}

if (document.currentScript instanceof HTMLScriptElement) start(document.currentScript);
