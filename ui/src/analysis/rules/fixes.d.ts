import { type PrismaNames } from "../schema.js";
import type { Engine } from "../plan.js";
import type { Analyzed } from "./subjects.js";
/** What to change, in words, and when there is one, the line for schema.prisma and the SQL. */
export interface Fix {
    kind: string;
    text: string;
    /** The index it adds, by name: what a trial of it asks for. */
    index?: string;
    /**
     * The table and columns of the index it adds, in order: a descending one with " DESC", one with
     * an operator class or a collation with it.
     */
    on?: {
        table: string;
        columns: string[];
    };
    prisma?: string;
    /** The EF Core code that makes the change. */
    code?: string;
    sql?: string;
}
/** The fix a rule names, written for this subject and engine. */
export declare function fixFor(kind: string | undefined, subject: Analyzed, engine: Engine, version?: string, names?: PrismaNames): Fix | undefined;
//# sourceMappingURL=fixes.d.ts.map