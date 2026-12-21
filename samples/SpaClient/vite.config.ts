import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";
import queryProfiler from "vite-plugin-ef-query-profiler";

const API = "http://localhost:5080";

// The default mode goes through Vite's proxy, so the browser sees one origin. `--mode direct`
// calls the API on its own origin, which needs CORS on both the API and the profiler.
export default defineConfig(({ mode }) => {
  const direct = mode === "direct";
  return {
    plugins: [react(), queryProfiler({ api: API, proxy: !direct })],
    server: {
      port: 5180,
      strictPort: true,
      proxy: direct ? undefined : { "/lab": API, "/users": API },
    },
  };
});
