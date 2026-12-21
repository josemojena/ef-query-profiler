import type { Database, RunSql } from "../core/index.js";
import { type Engine, type Plan } from "./plan.js";
export interface EngineInfo {
    engine: Engine;
    version: string;
}
/** Why a query has no plan, or no measured one, in words for the person looking at it. */
export interface NoPlan {
    problem: "not_explainable" | "not_measurable" | "not_triable";
    message: string;
}
/** The engine behind a connection and its version, asked once per connection. */
export declare function engineOf(database: Database): Promise<EngineInfo>;
/** Whether `version` is `minimum` or later: "16.4" is at least "16". */
export declare function atLeast(version: string, minimum: string): boolean;
/** A read (SELECT, VALUES, a WITH that changes nothing), a write, or neither (BEGIN, SET, DDL…). */
export declare function statementKind(sql: string): "read" | "write" | undefined;
/**
 * The database's plan for a recorded query: estimated, or, for a read, run and measured inside a
 * transaction that is rolled back. `run` asks inside a transaction already open.
 */
export declare function explain(database: Database, query: {
    sql: string;
    params: unknown[];
}, options?: {
    measure?: boolean;
    run?: RunSql;
}): Promise<Plan | NoPlan>;
//# sourceMappingURL=explain.d.ts.map