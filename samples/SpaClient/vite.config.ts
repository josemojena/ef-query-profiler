import react from "@vitejs/plugin-react";
import { defineConfig, type Plugin } from "vite";

const API = "http://localhost:5080";

// The default mode goes through Vite's proxy, so the browser sees one origin. `--mode direct`
// calls the API on its own origin, which needs CORS on both the API and the profiler.
export default defineConfig(({ mode }) => {
  const direct = mode === "direct";
  return {
    plugins: [react(), queryProfiler(direct ? API : "")],
    server: {
      port: 5180,
      strictPort: true,
      proxy: direct ? undefined : { "/lab": API, "/users": API, "/_profiler": API },
    },
  };
});

/** Puts the profiler's bar on the page while developing, and never in a build. */
function queryProfiler(origin: string): Plugin {
  return {
    name: "ef-query-profiler",
    apply: "serve",
    transformIndexHtml: () => [{ tag: "script", attrs: { src: `${origin}/_profiler/toolbar.js` }, injectTo: "head-prepend" }],
  };
}
