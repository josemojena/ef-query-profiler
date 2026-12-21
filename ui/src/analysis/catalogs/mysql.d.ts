import type { RunSql } from "../../core/index.js";
import { type Table, type TableName } from "../catalog.js";
/** Tables, their columns, indexes and foreign keys, from MySQL's or MariaDB's information_schema. */
export declare function readMysqlCatalog(run: RunSql, asked: TableName[]): Promise<Table[]>;
//# sourceMappingURL=mysql.d.ts.map