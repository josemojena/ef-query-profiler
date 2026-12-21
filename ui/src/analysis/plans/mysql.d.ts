import { type PlanStep } from "../plan.js";
/**
 * MySQL's `EXPLAIN FORMAT=JSON`, as steps: format version 1 (query_block), the default up to 9.4,
 * or version 2 (a tree of iterators), the default from 9.5. Told apart by shape, since a server can
 * set either.
 */
export declare function readMysqlPlan(output: unknown): PlanStep[];
/** MySQL's `EXPLAIN ANALYZE`: the query run and measured, as a tree of text lines. */
export declare function readMysqlTree(text: string): PlanStep[];
//# sourceMappingURL=mysql.d.ts.map