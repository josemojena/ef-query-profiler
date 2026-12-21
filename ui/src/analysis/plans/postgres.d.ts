import { type Plan, type PlanStep } from "../plan.js";
/** Where a measured query's time went: planning, running, and compiling it with JIT. */
export declare function readPostgresTiming(output: unknown): Plan["timing"];
/** PostgreSQL's `EXPLAIN (FORMAT JSON)`, estimated or measured, as steps. */
export declare function readPostgresPlan(output: unknown): PlanStep[];
//# sourceMappingURL=postgres.d.ts.map