/** @param {import("./index.js").QueryProfilerOptions} options */
export default function queryProfiler({ api, basePath = "/_profiler", proxy = true }) {
  const target = api.replace(/\/$/, "");
  const script = `${basePath}/toolbar.js`;
  return {
    name: "ef-query-profiler",
    apply: "serve",
    config: () => (proxy ? { server: { proxy: { [basePath]: target } } } : undefined),
    // Asked on every page load: the API is the one that knows whether it is profiling, and it may restart.
    async transformIndexHtml() {
      if (process.env.EF_QUERY_PROFILER_DISABLED === "1" || !(await serves(target + script))) return [];
      return [{ tag: "script", attrs: { src: (proxy ? "" : target) + script }, injectTo: "head-prepend" }];
    },
  };
}

async function serves(url) {
  try {
    return (await fetch(url, { signal: AbortSignal.timeout(1000) })).ok;
  } catch {
    return false;
  }
}
