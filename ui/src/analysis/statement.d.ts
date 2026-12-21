import type { TableName } from "./catalog.js";
import type { Engine } from "./plan.js";
/** How a condition can use an index: by equality, by range, by pattern, or hardly at all. */
export type ConditionKind = "equality" | "range" | "pattern" | "negation" | "null" | "other";
export interface ColumnReference {
    /** The table the column belongs to, when the SQL makes it clear. */
    table?: TableName;
    column: string;
}
export type Operand = {
    kind: "param";
    positions: number[];
} | {
    kind: "literal";
    text: string;
} | {
    kind: "column";
    column: ColumnReference;
} | {
    kind: "list";
    size?: number;
    positions: number[];
    hasNull?: boolean;
} | {
    kind: "subquery";
} | {
    kind: "expression";
    text: string;
    positions: number[];
};
export interface Condition {
    column: ColumnReference;
    /** As written, in capitals: =, IN, LIKE, IS NOT NULL… A NOT in front makes it NOT IN, NOT =… */
    operator: string;
    kind: ConditionKind;
    /** What wraps the column, when something does: lower(), a cast (::text), COLLATE… */
    wrapper?: string;
    /** A function call around the column, with its other arguments and the column unqualified. */
    expression?: string;
    value: Operand;
    /** Joined to others with OR, so an index on its column alone may not serve. */
    alternative: boolean;
    clause: "where" | "join" | "having";
}
export interface SortKey {
    column?: ColumnReference;
    /** The key as written, when it is not a plain column. */
    expression?: string;
    descending: boolean;
}
/** A LIMIT or an OFFSET: a number written in the SQL, or a parameter's position. */
export interface Count {
    value?: number;
    position?: number;
}
/** One SELECT, or the rows an INSERT, UPDATE or DELETE writes. */
export interface Query {
    kind: "select" | "insert" | "update" | "delete";
    tables: {
        table: TableName;
        alias?: string;
    }[];
    conditions: Condition[];
    orderBy: SortKey[];
    groupBy: ColumnReference[];
    /** Some GROUP BY item is an expression or a position, not a plain column. */
    groupsByExpression?: boolean;
    limit?: Count;
    offset?: Count;
    distinct: boolean;
    /** SELECT * or t.* */
    everyColumn: boolean;
    /** The SELECT returns only one count(…). */
    countOnly?: boolean;
    subqueries: Query[];
}
export interface Statement {
    query: Query;
    /** Every query in the statement, its own first, then each subquery. */
    queries: Query[];
    /** Every table the SQL reads or writes. */
    tables: TableName[];
    /** The table behind a name a plan uses: an alias, or the table's own name. */
    tableOf(name: string): TableName | undefined;
    /** The most items of any IN list. */
    longestList: number;
}
/** The tables, conditions, sorting and limits of a statement, read from its SQL without the database. */
export declare function readStatement(sql: string, engine: Engine): Statement;
//# sourceMappingURL=statement.d.ts.map