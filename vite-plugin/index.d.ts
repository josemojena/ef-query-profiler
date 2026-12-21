import type { Plugin } from "vite";

export interface QueryProfilerOptions {
  /** Where the ASP.NET Core API listens, as in http://localhost:5080. */
  api: string;
  /** The API's QueryProfilerOptions.BasePath. */
  basePath?: string;
  /**
   * true: the page loads the bar through Vite's proxy, so the browser sees one origin.
   * false: from the API's own origin, which then needs CORS with WithQueryProfilerHeaders().
   */
  proxy?: boolean;
}

/** Adds the profiler's bar to the page under `vite serve`, never to a build. */
export default function queryProfiler(options: QueryProfilerOptions): Plugin;
