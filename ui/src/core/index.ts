// The JSON the .NET profiler serves, written to match src/EFQueryProfiler/Storage/Profile.cs and
// Api/ApiModels.cs. It stands where query-profiler's Node core was, so the UI compiles against it.

/** .NET sends all but "data" and "action", which only React Router's server code makes. */
export type ProfileKind =
  | "document"
  | "data"
  | "action"
  | "api"
  | "script"
  | "startup"
  | "task"
  | "background";

export interface StackFrame {
  /** Relative to the project root that /api/meta gives, with forward slashes. */
  file: string;
  line: number;
  column?: number;
  fn?: string;
}

export interface RequestMeta {
  method: string;
  /** The path, without the query string. */
  url: string;
  /** The route template, such as /users/{id:int}. */
  route?: string;
  /** The controller action, such as UsersController.Get. */
  handler?: string;
}

export interface ResponseMeta {
  status: number;
}

export interface RecordError {
  /** The exception's type, never its message. */
  message: string;
  /** PostgreSQL's SQLSTATE, when the database raised it. */
  code?: string;
}

export interface OperationRecord {
  id: string;
  model?: string;
  action: string;
  args?: unknown;
  startMs: number;
  durationMs?: number;
  error?: RecordError;
  origin?: StackFrame[];
  queryIds: string[];
}

export type Provider = "postgres" | "mysql" | "sqlite";

export interface DatabaseReference {
  id: string;
  provider: Provider;
  /** False when the server will not run the query to measure it. */
  measurable?: boolean;
}

export type Outcome = "completed" | "failed" | "cancelled" | "running";

export interface QueryRecord {
  id: string;
  opId?: string;
  txId?: string;
  database?: DatabaseReference;
  sql: string;
  /** Empty unless the app enables EnableSensitiveDataLogging(). */
  params: unknown[];
  fingerprint: string;
  startMs: number;
  /** Missing while the command had not finished when the request did. */
  durationMs?: number;
  /** From the first row to the reader's disposal, including the app's own work between rows. */
  readMs?: number;
  rows?: number;
  changedRows?: number;
  outcome?: Outcome | "incomplete";
  error?: RecordError;
  origin?: StackFrame[];
}

export type WarningKind = "n+1" | "slow" | "duplicate" | "truncated";

export interface Warning {
  kind: WarningKind;
  queryIds: string[];
  fingerprint?: string;
}

export interface ProfileSummary {
  queryCount: number;
  dbTimeMs: number;
  operationCount: number;
  errorCount: number;
  unrecordedQueries?: number;
}

export interface Profile {
  schemaVersion: 1;
  token: string;
  parentToken?: string;
  kind: ProfileKind;
  request: RequestMeta;
  response?: ResponseMeta;
  outcome?: Outcome;
  startedAt: number;
  durationMs?: number;
  framework: { name: string; version?: string };
  operations: OperationRecord[];
  queries: QueryRecord[];
  warnings: Warning[];
  summary: ProfileSummary;
  /** Sent by another process: this panel cannot ask the database about its queries. */
  received?: true;
}

export type ProfileListItem = Omit<Profile, "operations" | "queries" | "warnings"> & {
  warningCount: number;
};

export type KindCounts = Partial<Record<ProfileKind, number>>;

export interface StatementStat {
  fingerprint: string;
  sql: string;
  count: number;
  totalMs: number;
  maxMs: number;
  token: string;
}

export interface Stats {
  profiles: number;
  kinds: KindCounts;
  slowest: StatementStat[];
  repeated: StatementStat[];
  models: { model: string; operations: number; totalMs: number }[];
  routes: { path: string; requests: number; queries: number; dbTimeMs: number; warnings: number }[];
}

// The analysis types from the Node version name these; here the .NET server asks the database instead.
export interface Rows {
  columns: string[];
  rows: unknown[][];
}

export type RunSql = (sql: string, params?: unknown[]) => Promise<Rows>;

export interface Database {
  readonly id: string;
  readonly provider: Provider;
  readonly run: RunSql;
  rolledBack<T>(fn: (run: RunSql) => Promise<T>): Promise<T>;
}
