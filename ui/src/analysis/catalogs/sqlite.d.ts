import type { RunSql } from "../../core/index.js";
import { type Table, type TableName } from "../catalog.js";
/** Tables, their columns, indexes and foreign keys, from SQLite's schema and pragmas. */
export declare function readSqliteCatalog(run: RunSql, asked: TableName[]): Promise<Table[]>;
/**
 * The first of these tables that a foreign key leaves or reaches, when the connection does not
 * enforce foreign keys (PRAGMA foreign_keys is off). Undefined while it does.
 */
export declare function readSqliteUnenforced(run: RunSql, asked: TableName[]): Promise<TableName | undefined>;
//# sourceMappingURL=sqlite.d.ts.map