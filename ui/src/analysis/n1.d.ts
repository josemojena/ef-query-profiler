import type { Profile, StackFrame } from "../core/index.js";
import type { Schema } from "./schema.js";
/** A line of a fix's code; `added` marks what it adds to code the app already has. */
export interface FixLine {
    text: string;
    added?: true;
}
/** One way to replace a loop of queries. */
export interface FixOption {
    /** "In the query before", "One query for all of them". */
    title: string;
    /** What it uses, for a line in a terminal: "include", "groupBy", "createMany". */
    short: string;
    lines: FixLine[];
    /** The queries it takes, and the ones the loop took for the same work. */
    queries: number;
    instead: number;
    /** What to do with what it gives back. */
    note?: string;
}
/** What an N+1 repeats, and the code that replaces the loop. */
export interface N1Fix {
    /** The repeated call, "Post.count", or "raw SQL". */
    operation: string;
    times: number;
    origin?: StackFrame;
    /** The argument that changed each time, and its values (the first ones, when there are many). */
    varying?: {
        path: string;
        values: unknown[];
        count: number;
    };
    /** The earlier call those values came from, one call per row it returned. */
    source?: {
        operation: string;
        origin?: StackFrame;
        rows: number;
    };
    /** The relation behind it, from the schema: "Post.authorId points to User". */
    relation?: string;
    /** Best first; none when no single query replaces the loop. */
    options: FixOption[];
    /** Why no single query replaces the loop, or what to know first. */
    note?: string;
    /** How much of the fix rests on evidence: the model's relation, and the call the values came from. */
    confidence?: "high" | "medium" | "low";
}
/** For each N+1 of a profile, by the id of its first query: what repeats, and how to stop it. */
export declare function n1Fixes(profile: Profile, schema?: Schema): Record<string, N1Fix>;
//# sourceMappingURL=n1.d.ts.map