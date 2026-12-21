/** A field of a model in `schema.prisma`. */
export interface SchemaField {
    name: string;
    /** A scalar type (Int, String…), an enum, or another model's name. */
    type: string;
    list: boolean;
    optional: boolean;
    /** The column it is stored in, from @map, when it has another name. */
    column?: string;
    /** On a relation field: its @relation name, and on the side that holds the key, its fields. */
    relation?: {
        name?: string;
        fields: string[];
        references: string[];
    };
}
export interface SchemaModel {
    name: string;
    /** The table it is stored in, from @@map, when it has another name. */
    table?: string;
    fields: SchemaField[];
}
export interface Schema {
    /** The file, or the folder of files, it was read from. */
    path: string;
    /** When its files last changed, as milliseconds since the epoch. */
    changed?: number;
    models: SchemaModel[];
}
/** How the database's names read in the schema: a table's model, a column's field. */
export interface PrismaNames {
    model(table: string): string;
    field(table: string, column: string): string;
}
/** The database's own names, for when there is no schema to read. */
export declare const DATABASE_NAMES: PrismaNames;
/** The names a schema gives the database's tables and columns, through @@map and @map. */
export declare function prismaNames(schema: Schema | undefined): PrismaNames;
/** The models of a Prisma schema, with their fields and relations. */
export declare function readSchema(text: string, path?: string): Schema;
/**
 * The app's schema, for the `models` a profile uses: where `prisma.config.ts` says, or in
 * `prisma/schema.prisma` or `prisma/schema/`, from `from` up to the repository root, then in the
 * repository's folders (a monorepo's package). Among several, the one that has those models.
 */
export declare function findSchema(models: string[], from?: string): Schema | undefined;
//# sourceMappingURL=schema.d.ts.map