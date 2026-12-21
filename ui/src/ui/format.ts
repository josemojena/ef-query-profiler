import type { ProfileKind, ProfileListItem, QueryRecord, StackFrame } from "../core/index.js";

const ENTITIES: Record<string, string> = {
  "&": "&amp;",
  "<": "&lt;",
  ">": "&gt;",
  '"': "&quot;",
  "'": "&#39;",
};

export const escape = (value: unknown) =>
  String(value).replace(/[&<>"']/g, (char) => ENTITIES[char]!);

export const ms = (value: number | undefined) =>
  value === undefined ? "–" : `${value >= 100 ? Math.round(value) : value.toFixed(1)} ms`;

export function shortPath(file: string, root: string): string {
  const prefix = root.endsWith("/") ? root : `${root}/`;
  return file.startsWith(prefix) ? file.slice(prefix.length) : file;
}

export type Editor = "vscode" | "cursor" | "none";

/**
 * A link that opens the frame's line in the editor. The server sends paths relative to the project
 * root and the root apart; one that could leave the root, or without a root to join, gets no link.
 */
export function editorLink(frame: StackFrame, editor: Editor, root: string): string | undefined {
  const parts = frame.file.split("/");
  if (editor === "none" || !root || /^([a-z]:|\/|\\)/i.test(frame.file) || parts.some((part) => part === ".." || part === ""))
    return undefined;
  const absolute = `${root.replace(/\\/g, "/").replace(/\/$/, "")}/${frame.file}`;
  return `${editor}://file${absolute.startsWith("/") ? "" : "/"}${encodeURI(absolute)}:${frame.line}:${frame.column ?? 1}`;
}

/** The statement with its parameters in place, to paste into a SQL console. */
export function runnableSql(query: Pick<QueryRecord, "sql" | "params">): string {
  if (/\$\d+/.test(query.sql))
    return query.sql.replace(/\$(\d+)/g, (placeholder, index: string) => {
      const index0 = Number(index) - 1;
      return index0 < query.params.length ? literal(query.params[index0]) : placeholder;
    });
  // MySQL and SQLite bind with ?, in order; a ? inside a string is not one.
  let next = 0;
  return query.sql.replace(
    /('(?:[^']|'')*')|\?/g,
    (placeholder, quoted?: string) =>
      quoted ?? (next < query.params.length ? literal(query.params[next++]) : placeholder),
  );
}

function literal(value: unknown): string {
  if (value === null || value === undefined) return "NULL";
  if (typeof value === "number" || typeof value === "boolean") return String(value);
  const text = typeof value === "string" ? value : JSON.stringify(value);
  return `'${text.replaceAll("'", "''")}'`;
}

export const statusTone = (status: number | undefined) =>
  status === undefined ? "muted" : status >= 500 ? "bad" : status >= 400 ? "warn" : "ok";

const WORK_KINDS = new Set<ProfileKind>(["script", "startup", "task", "background"]);

/** Whether a request started the profile, rather than a script, a task or a server's own work. */
export const fromRequest = (item: { kind: ProfileKind }) => !WORK_KINDS.has(item.kind);

/** Where the panel lists a profile: what people asked for, the work the app was told to do, or what it did on its own. */
export type Group = "requests" | "tasks" | "between";

export const groupOf = (kind: ProfileKind): Group =>
  kind === "task" || kind === "script"
    ? "tasks"
    : kind === "startup" || kind === "background"
      ? "between"
      : "requests";

/**
 * A request's status; while it runs, "…". A finished one may have none: it failed before answering,
 * or it is a page the server did not render, which only the browser saw.
 */
export const statusText = (item: Pick<ProfileListItem, "response" | "outcome">) =>
  item.response?.status ?? (item.outcome === undefined ? "…" : item.outcome === "completed" ? "" : item.outcome);

/** What the profile is, in a pill: a request's method and status, in colour, or what ran, in grey. */
export const kindPill = (item: Pick<ProfileListItem, "kind" | "request" | "response" | "outcome">) =>
  fromRequest(item)
    ? `<span class="status tone-${statusTone(item.response?.status)}">${`${escape(item.request.method)} ${statusText(item)}`.trim()}</span>`
    : `<span class="status tone-muted">${item.kind}</span>`;
