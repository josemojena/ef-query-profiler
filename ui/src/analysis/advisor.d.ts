import type { Collation, Column, Index, Table, TableName } from "./catalog.js";
import type { Engine } from "./plan.js";
import { type PrismaNames } from "./schema.js";
import type { Condition, Operand, SortKey } from "./statement.js";
export interface IndexColumn {
    name: string;
    descending?: boolean;
}
/** An index to add: the columns, in order, and how to write it in SQL; prismaIndex() writes its schema line. */
export interface IndexAdvice {
    table: TableName;
    columns: IndexColumn[];
    /** Prisma's own name for it: Table_column_column_idx. */
    name: string;
    sql: string;
}
/** The index's line for its model in schema.prisma, with the schema's names for the columns. */
export declare function prismaIndex(advice: Pick<IndexAdvice, "table" | "columns">, names?: PrismaNames): string;
export interface AdviceInput {
    engine: Engine;
    /** The engine's version, for what its indexes can do: DESC key parts only matter from MySQL 8.0 and MariaDB 10.8. */
    version?: string;
    table: TableName;
    /** Every condition of the query, on any table: the ones on this table are picked out. */
    conditions: Condition[];
    orderBy: SortKey[];
    /** The recorded parameters, to tell LIKE 'abc%' from LIKE '%abc'. */
    params: unknown[];
    existing: Index[];
    /** The table's columns, for how each sorts: LIKE reads a range only of an index in a fitting order. */
    columns?: Column[];
    /**
     * Count a join's columns too: when another table is filtered, or this one is read again for
     * each joined row, the rows of this table are found through the join.
     */
    joins?: boolean;
}
/** How a PostgreSQL index key holds its column otherwise than the query compares it. */
export interface KeyMisfit {
    column: string;
    /** A *_pattern_ops class: it serves = and LIKE, not <, <=, >, >= or ORDER BY. */
    operatorClass?: string;
    /** A collation other than the column's: the key serves no =, range or ORDER BY in the column's. */
    collation?: string;
    columnCollation?: string;
}
/** Whether an index on the column can serve a condition that wraps it this way. */
export declare const usableWrapper: (wrapper: string | undefined) => boolean;
/**
 * The index this query wants on one table: equality columns first, then the sort, then one range,
 * the order that lets a B-tree index find the rows and give them sorted. Undefined when no
 * condition or sort can use one, or when an index already leads with a column it would use.
 */
export declare function adviseIndex(input: AdviceInput): IndexAdvice | undefined;
/**
 * The index that would find the query's rows but for how its first key holds the column: in
 * another collation, or with a *_pattern_ops class (PostgreSQL). Undefined when an index serves.
 */
export declare function misfitLookup(input: AdviceInput): {
    index: Index;
    key: KeyMisfit;
} | undefined;
/**
 * The index that would give this query's rows already sorted, when ORDER BY is on this table's
 * columns and no index starts with the query's equality columns followed by the sort.
 */
export declare function adviseSortIndex(input: AdviceInput): IndexAdvice | undefined;
/**
 * The index that would give this query's rows already sorted but for how a key holds its column: in
 * another collation, or with a *_pattern_ops class (PostgreSQL). Undefined when an index serves.
 */
export declare function misfitSort(input: AdviceInput): {
    index: Index;
    key: KeyMisfit;
} | undefined;
/**
 * The index that would give this query's rows already grouped: the columns an equality fixes, then
 * the GROUP BY columns in their order. Undefined when an index already starts that way.
 */
export declare function adviseGroupIndex(input: AdviceInput & {
    groupBy: string[];
}): IndexAdvice | undefined;
/**
 * The index that looks up every column an equality fixes before the one range, when the index a
 * read uses stops at a range before such a column. Undefined when an index already starts with
 * all of them.
 */
export declare function adviseKeyOrder(input: AdviceInput): IndexAdvice | undefined;
/** The columns an index on this table would use for the query, in the order it should list them. */
export declare function wantedColumns(input: AdviceInput): IndexColumn[];
/** LIKE 'abc%', which an index can read as a range, unlike LIKE '%abc'. */
export declare function prefixPattern(condition: Condition, params: unknown[]): boolean;
/** The pattern a LIKE compares with, as far as the SQL and the recorded values tell. */
export declare function patternText(value: Operand, params: unknown[]): string | undefined;
/**
 * Whether text in this collation sorts by a language's rules: PostgreSQL's ICU, or libc in a locale
 * other than C and POSIX. False when unknown, and for the builtin provider, which sorts by code point.
 */
export declare function sortsByLanguage(collation: Collation | undefined): boolean;
/**
 * A LIKE 'abc%' that a plain index cannot read as a range, and no index of its table serves: with
 * the column's type and the index that leads with the column, when one does. Undefined for any
 * other condition.
 */
export declare function unservedPrefix(engine: Engine, condition: Condition, params: unknown[], table: Pick<Table, "columns" | "indexes">): {
    column: string;
    type?: string;
    leading?: Index;
} | undefined;
/** The operator class that lets a PostgreSQL B-tree serve LIKE on a column of this type. */
export declare function patternClass(type?: string): string;
export declare function writeAdvice(engine: Engine, table: TableName, wanted: IndexColumn[], version?: string): IndexAdvice;
/** Whether two names are the same table: PostgreSQL compares names exactly, the others in any case. */
export declare function sameTable(engine: Engine, a: TableName, b: TableName): boolean;
//# sourceMappingURL=advisor.d.ts.map