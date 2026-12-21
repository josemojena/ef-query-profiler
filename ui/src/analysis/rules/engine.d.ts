import type { Engine } from "../plan.js";
export type Severity = "problem" | "warning" | "info";
/** What a rule looks at: a step of the plan, a condition, the whole query, a table's key or index. */
export type SubjectKind = "read" | "sort" | "group" | "condition" | "query" | "foreign-key" | "index";
/**
 * A rule, as one row: [id, subject, engines, when, severity, message, fix, docs].
 * - engines: "*", or engines with an optional version, "postgres@16 sqlite" or "postgres@<18".
 * - when: the subject's facts joined with & | ! and parentheses, "full & missing & !small".
 * - message: text with {placeholders} from the subject's values.
 */
export type Rule = readonly [
    id: string,
    subject: SubjectKind,
    engines: string,
    when: string,
    severity: Severity,
    message: string,
    fix?: string,
    docs?: string
];
export interface Subject {
    kind: SubjectKind;
    facts: Record<string, boolean>;
    values: Record<string, string | number | undefined>;
}
type Expression = {
    fact: string;
} | {
    not: Expression;
} | {
    and: [Expression, Expression];
} | {
    or: [Expression, Expression];
};
/** A rule's `when`, parsed once: facts, !, & (before |) and parentheses. */
export declare function parseWhen(when: string): Expression;
/** The facts an expression names, to check every rule only uses facts that exist. */
export declare function factsOf(expression: Expression): string[];
export declare function holds(expression: Expression, facts: Record<string, boolean>): boolean;
/** Whether a rule's engines include this engine at this version. */
export declare function appliesTo(engines: string, engine: Engine, version: string): boolean;
/** A message with each {placeholder} filled from the subject's values. */
export declare function fill(message: string, values: Subject["values"]): string;
export {};
//# sourceMappingURL=engine.d.ts.map