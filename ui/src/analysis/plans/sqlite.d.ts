import { type PlanStep } from "../plan.js";
/** SQLite's `EXPLAIN QUERY PLAN` rows (id, parent, notused, detail), as steps. */
export declare function readSqlitePlan(rows: unknown[][]): PlanStep[];
/** The rows drawn as a tree, the way the sqlite3 shell prints them. */
export declare function sqlitePlanText(rows: unknown[][]): string;
//# sourceMappingURL=sqlite.d.ts.map