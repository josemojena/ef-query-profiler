import { type IndexAdvice } from "../advisor.js";
import type { Table, TableName } from "../catalog.js";
import { type Engine, type Plan } from "../plan.js";
import type { Statement } from "../statement.js";
import type { Subject } from "./engine.js";
/** Fewer rows than this, and reading them all is often what the database should do. */
export declare const SMALL_TABLE = 1000;
export declare const DEEP_OFFSET = 1000;
/** A read with no limit that returned this many rows or more is likely loading more than it shows. */
export declare const MANY_ROWS = 1000;
export declare const LONG_LIST = 200;
export declare const HUGE_LIST = 1000;
export declare const MANY_LOOPS = 100;
/** Estimated and measured rows this many times apart. */
export declare const MISESTIMATE = 10;
export interface Analyzed extends Subject {
    advice?: IndexAdvice;
    /** The plan step it is about, by its place among allSteps(plan.steps). */
    step?: number;
    table?: TableName;
    column?: string;
}
export interface Context {
    engine: Engine;
    /** The engine's version, when the database was asked. */
    version?: string;
    statement: Statement;
    plan?: Plan;
    tables: Table[];
    params: unknown[];
    /** The rows the query returned, when it ran. */
    returned?: number;
    /** A table of the query whose foreign keys the connection does not enforce (SQLite). */
    unenforced?: TableName;
}
/** Everything the rules look at in one query, each with its facts and values. */
export declare function subjects(context: Context): Analyzed[];
//# sourceMappingURL=subjects.d.ts.map