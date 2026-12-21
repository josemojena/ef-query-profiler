import type { Database, Provider } from "../core/index.js";
import type { IndexAdvice } from "./advisor.js";
import { type Table } from "./catalog.js";
import { type NoPlan } from "./explain.js";
import { type Engine, type Plan } from "./plan.js";
import { type Rule, type Severity } from "./rules/engine.js";
import { type Fix } from "./rules/fixes.js";
import type { PrismaNames } from "./schema.js";
export interface Finding {
    rule: string;
    severity: Severity;
    /** About this query, or about a table it reads whatever the query: a key or an index. */
    about: "query" | "table";
    message: string;
    table?: string;
    column?: string;
    /** The plan step it is about, by its place among allSteps(plan.steps). */
    step?: number;
    fix?: Fix;
    /** The engine's manual on it. */
    docs?: string;
    /** The rule could not tell, because a value it needed was hidden: the message says what would show it. */
    unchecked?: boolean;
}
export interface Analysis {
    engine: Engine;
    version: string;
    plan?: Plan;
    /** Why there is no plan, when there is none. */
    noPlan?: NoPlan;
    tables: Table[];
    findings: Finding[];
}
/** What trying the suggested index in a rolled back transaction showed. */
export interface Trial {
    index: string;
    /** The database chose the index once it existed. */
    used: boolean;
    /** Why the trial cannot tell whether the database would use it, when it cannot. */
    inconclusive?: string;
    /** The plan's estimated cost without the index, and with it. */
    before?: number;
    after?: number;
    plan: Plan;
    /** The query as recorded, the CREATE INDEX tried, and the plan without the index. */
    query?: string;
    sql?: string;
    planBefore?: Plan;
    /** Unused on a small table: told to avoid reading every row, the database finds them through the index. */
    serves?: boolean;
    /** Execution times without the index and with it, after a run that warmed the cache. */
    runs?: { before: number[]; after: number[]; beforeMs?: number; afterMs?: number };
    /** Why the two sides were not run, when they were not. */
    unmeasured?: string;
    /** What keeping the index costs. */
    upkeep?: { indexBytes: number; writes?: number; rows?: number; tableBytes?: number };
    /** The row count building the index wrote to pg_class, which the rollback kept. */
    recounted?: { before?: number; after?: number };
}
/** Every rule the analysis knows, in the order they are checked. */
export declare const RULES: Rule[];
/** A query's plan, its tables in the catalog, and what the rules find in them. */
export declare function analyzeQuery(database: Database, query: {
    sql: string;
    params: unknown[];
    rows?: number;
}, options?: {
    measure?: boolean;
    names?: PrismaNames;
}): Promise<Analysis>;
/** What the rules find in a query's SQL and parameters alone, without asking the database. */
export declare function readFindings(query: {
    sql: string;
    params: unknown[];
    rows?: number;
}, provider: Provider, names?: PrismaNames): Finding[];
/**
 * The plan once the suggested index exists, created in a transaction that is rolled back. Only
 * PostgreSQL and SQLite can undo a CREATE INDEX; on a small table PostgreSQL is told to avoid full
 * reads, so the plan shows whether the index can serve rather than whether it is worth it yet.
 */
export declare function tryIndex(database: Database, query: {
    sql: string;
    params: unknown[];
}, advice: Pick<IndexAdvice, "name" | "sql">): Promise<Trial | NoPlan>;
//# sourceMappingURL=analyze.d.ts.map