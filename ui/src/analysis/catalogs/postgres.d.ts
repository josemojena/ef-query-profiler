import type { RunSql } from "../../core/index.js";
import { type Table, type TableName } from "../catalog.js";
/** Tables, their columns, indexes and foreign keys, from PostgreSQL's own catalog. */
export declare function readPostgresCatalog(run: RunSql, asked: TableName[]): Promise<Table[]>;
/** The key parts of CREATE INDEX … USING method (a, b DESC, c text_pattern_ops) …, as written. */
export declare function keyParts(definition: string): string[];
//# sourceMappingURL=postgres.d.ts.map