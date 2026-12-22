# vite-plugin-ef-query-profiler

Puts the [EF Query Profiler](https://www.nuget.org/packages/EFQueryProfiler) bar on a Vite app's
pages while you develop against an ASP.NET Core API.

```js
import { defineConfig } from "vite";
import queryProfiler from "vite-plugin-ef-query-profiler";

export default defineConfig({
  plugins: [queryProfiler({ api: "http://localhost:5080" })],
  server: { proxy: { "/api": "http://localhost:5080" } },
});
```

| Option     | Default      | What it does |
| ---------- | ------------ | ------------ |
| `api`      | —            | Where the API listens |
| `basePath` | `/_profiler` | The API's `QueryProfilerOptions.BasePath` |
| `proxy`    | `true`       | Loads the bar through Vite's proxy. `false` loads it from the API's own origin, which needs CORS with `WithQueryProfilerHeaders()` |

It works only under `vite serve`: a build never has the bar. If the API is down, is not profiling
or `EF_QUERY_PROFILER_DISABLED=1` is set for Vite, the page simply has no bar.

MIT
