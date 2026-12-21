import { type Database, type KindCounts, type Profile, type QueryRecord } from "../core/index.js";
import { type Analysis, type Finding } from "./analyze.js";
import { type Engine } from "./plan.js";
import type { Severity } from "./rules/engine.js";
/** One statement shape of the session: every query with the same SQL but its values. */
export interface Shape {
    fingerprint: string;
    sql: string;
    runs: number;
    totalMs: number;
    routes: string[];
    /** The run the database was asked about, to open it: the median by duration, or the slowest. */
    example: {
        token: string;
        queryId: string;
    };
}
/** An index to add, with every statement shape it would serve. */
export interface IndexPick {
    table: string;
    columns: string[];
    name: string;
    prisma?: string;
    /** The EF Core code that adds it. */
    code?: string;
    sql?: string;
    shapes: Shape[];
    runs: number;
    totalMs: number;
    routes: string[];
    /** Smaller indexes suggested for other shapes, which this one serves too: no need for them. */
    covers: string[];
}
/** A rule across the session: how many shapes it found, how often they ran, and for how long. */
export interface RuleSum {
    rule: string;
    severity: Severity;
    /** What it said of the shape that took the longest. */
    message: string;
    shapes: number;
    runs: number;
    totalMs: number;
    example: Shape["example"];
}
export interface TableUse {
    table: string;
    shapes: number;
    runs: number;
    totalMs: number;
    /** Statement shapes that read every row of it. */
    fullReads: number;
}
export interface SessionAnalysis {
    /** The stored profiles it adds up: requests, scripts and tasks. */
    requests: number;
    /** How many of them there are of each kind. */
    kinds: KindCounts;
    /** Statement shapes in the session. */
    shapes: number;
    analyzed: number;
    /** Shapes the database could not be asked about: no connection, or no plan for them. */
    skipped: number;
    /** Shapes not asked about: only the ones with the most time are. */
    left?: number;
    /** Which run of each shape was planned. */
    sample?: "median" | "slowest";
    /** Shapes the database refused to plan, with what it said. */
    failed: {
        sql: string;
        message: string;
    }[];
    /** The databases that answered, once each. */
    databases: {
        engine: Engine;
        version: string;
    }[];
    indexes: IndexPick[];
    rules: RuleSum[];
    tables: TableUse[];
    /** What holds for a table whatever the query, once each. */
    notes: Finding[];
}
type Analyze = (database: Database, query: QueryRecord) => Promise<Analysis>;
/**
 * What the session's stored requests add up to: each statement shape analyzed once, through its
 * slowest run, and the indexes, rules and tables ranked by the time at stake.
 */
export declare function analyzeSession(profiles: Profile[], find: (query: QueryRecord) => Database | undefined, analyze?: Analyze): Promise<SessionAnalysis>;
export {};
//# sourceMappingURL=session.d.ts.map