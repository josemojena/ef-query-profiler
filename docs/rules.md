# Rule inventory

Every rule of the Node query-profiler that applies to PostgreSQL, its common rules and its PostgreSQL ones, and where each stands here. A rule is checked in one of three ways:

- **15, static.** From the statement's SQL, its parameter values when the app shows them, the rows it returned and the EF Core model. It needs no connection to the database.
- **16, estimated plan.** It needs `EXPLAIN` or the database's catalog: indexes, statistics, collations, operator classes and row counts.
- **17, measured plan.** It needs `EXPLAIN ANALYZE`, which runs the statement.

The rules for MySQL, MariaDB and SQLite wait until those providers are supported (stage 20). Two common rules, `buried-column` and `buried-join`, are listed for MySQL, MariaDB and SQLite in common.ts, and PostgreSQL has its own versions of them. `tests/EFQueryProfiler.Tests/Analysis/RuleInventoryTests.cs` reads this table. It checks that every static rule is in `HintRules.All` with the same engine, and that the tests it names exist.

Engine: `*` is any database. `postgres@<18` and `postgres@18` are versions of PostgreSQL.

## Common rules

| Rule | Node | Here | Stage | Positive test | Negative test | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| `function-on-column` | `*` | `*` | 15 | `A_function_on_a_column_suggests_an_index_on_the_same_expression` | `A_bare_column_or_a_harmless_cast_keeps_its_index` | `::text`, `::varchar`, `::bpchar` and `::citext` keep the index usable. The expression index includes a trailing cast, as `date_part(…)::int`, or PostgreSQL would not match it. |
| `or-across-columns` | `postgres mysql mariadb` | `postgres` | 15 | `An_or_across_two_columns_asks_for_an_index_on_each` | `An_or_on_one_column_or_none_is_fine` | One finding per query block, naming the columns; Node gave one per column. EF Core's null check, `x = @p OR (x IS NULL AND @p IS NULL)`, is on one column. |
| `long-in-list` | `*` | `*` | 15 | `A_long_written_list_is_noted_and_a_short_one_is_not` | `A_long_written_list_is_noted_and_a_short_one_is_not` | Lists written in the SQL only. EF Core sends a list to PostgreSQL as one array, `= ANY (@ids)`, whose SQL text is the same for any length. |
| `huge-in-list` | `*` | `*` | 15 | `A_huge_array_is_noted_once_even_where_ef_core_writes_it_twice` | `A_huge_array_is_noted_once_even_where_ef_core_writes_it_twice` | An array's size is recorded at capture, never its items, so this works with values hidden. |
| `equals-null` | `*` | `*` | 15 | `Equals_null_is_never_true` | `Is_null_is_fine` | Raw SQL only: EF Core writes `IS NULL`. |
| `not-in-subquery` | `postgres mysql mariadb` | `postgres` | 15 | `Ef_cores_not_in_a_subquery_suggests_not_exists_through_any` | `An_in_subquery_is_fine` | EF Core guards against NULLs with `COALESCE(x IN (…), FALSE)`, so the finding is about speed only. |
| `deep-offset` | `*` | `*` | 15 | `A_deep_offset_suggests_keyset_paging_by_the_same_order_and_the_key` | `A_shallow_offset_is_fine_and_a_hidden_one_is_not_checked` | EF Core sends `Skip` as a parameter: with values hidden the finding says it was not checked. |
| `random-order` | `*` | `*` | 15 | `Random_order_with_a_limit_sorts_every_row` | `Random_order_of_every_row_reads_them_all_anyway` | Only with a `LIMIT`; Node flagged every `random()` order. |
| `write-every-row` | `*` | `*` | 15 | `A_write_without_where_changes_every_row` | `A_filtered_write_is_fine` | `ExecuteUpdate` or `ExecuteDelete` with no `Where`. |
| `paging-without-order` | `*` | `*` | 15 | `Paging_without_order_asks_for_the_key` | `An_ordered_page_or_a_first_row_needs_no_order` | An `OFFSET` with a hidden value counts as paging: EF Core sends one only for `Skip`. |
| `many-rows` | `*` | `*` | 15 | `Many_rows_without_a_limit_are_noted_and_unknown_rows_are_not_checked` | `Many_rows_without_a_limit_are_noted_and_unknown_rows_are_not_checked` | Needs the rows read to the end (stage 12c); otherwise not checked. |
| `unstable-order` | `*` | `*` | 15 | `An_order_rows_can_tie_on_asks_for_the_key_last` | `A_unique_order_or_one_completed_by_the_filter_is_stable` | Uniqueness comes from the EF Core model: the keys, and unique indexes without a filter on columns that cannot be NULL. Columns fixed with `=` count; Node read the catalog. |
| `full-scan-missing-index` | `*` | — | 16 | — | — | Needs the plan's full read and the table's indexes. |
| `full-scan-small-table` | `*` | — | 16 | — | — | Needs the plan and the table's row count. |
| `full-scan-index-skipped` | `postgres mysql mariadb` | — | 16 | — | — | Needs the plan and an index that serves the condition. |
| `full-scan-index-skipped-small` | `postgres mysql mariadb` | — | 16 | — | — | Needs the plan and the table's row count. |
| `join-without-index` | `*` | — | 16 | — | — | Needs the plan's join and the inner table's indexes. |
| `write-scan` | `*` | — | 16 | — | — | Needs the plan of the write. |
| `full-index-scan` | `*` | — | 16 | — | — | Needs the plan and the index's columns. |
| `sort-without-index` | `*` | — | 16 | — | — | Needs the plan's sort and the indexes. |
| `redundant-index` | `*` | — | 16 | — | — | Needs the table's indexes. |
| `duplicate-index` | `*` | — | 16 | — | — | Needs the table's indexes. |
| `full-scan-broad-filter` | `*` | — | 16 | — | — | Needs the plan's estimate of matching rows. |
| `many-loops` | `*` | — | 17 | — | — | Needs the loops of a measured plan. |
| `rows-thrown-away` | `*` | — | 17 | — | — | Needs the rows a measured plan removed. |
| `misestimated-rows` | `*` | — | 17 | — | — | Needs estimated and actual rows. |
| `sort-on-disk` | `*` | — | 17 | — | — | Needs the sort method of a measured plan. |
| `buried-column` | `mysql mariadb sqlite` | — | 20 | — | — | Not for PostgreSQL, which has its own versions below. |
| `buried-join` | `mysql mariadb sqlite` | — | 20 | — | — | Not for PostgreSQL, which has its own version below. |

## PostgreSQL rules

| Rule | Node | Here | Stage | Positive test | Negative test | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| `leading-wildcard` | `postgres` | `postgres` | 15 | `Contains_is_a_leading_wildcard_even_with_values_hidden` | `A_pattern_is_read_from_its_value_or_its_literal_and_otherwise_not_checked` | EF Core names the pattern of `Contains` and `EndsWith` `@x_contains` and `@x_endswith`, so the wildcard is known with values hidden. Another hidden pattern is not checked. |
| `insensitive-match` | `postgres` | `postgres` | 15 | `Ilike_reads_every_row_whatever_its_pattern_starts_with` | `A_fixed_start_with_like_is_not_insensitive` | `EF.Functions.ILike`. Regular expressions (`~*`) are not read yet. |
| `short-pattern` | `postgres` | `postgres` | 15 | `A_pattern_without_three_characters_in_a_row_is_short` | `A_long_enough_fixed_or_hidden_pattern_is_not_short` | Needs the pattern's value: `Contains("a")` sends `%a%`. |
| `not-equal` | `postgres` | `postgres` | 15 | `A_lone_negation_does_not_narrow_the_read` | `A_negation_beside_a_narrowing_condition_or_a_subquery_is_not_flagged` | Only when no other condition narrows the read; Node flagged every negation. |
| `not-in-null` | `postgres` | `*` | 15 | `Not_in_with_a_null_is_a_problem_and_in_with_one_is_not` | `Not_in_with_a_null_is_a_problem_and_in_with_one_is_not` | Standard SQL, so for any database. Raw SQL only: EF Core guards a list with `array_position`. |
| `never-analyzed` | `postgres` | — | 16 | — | — | Needs the table's statistics. |
| `full-scan-unanalyzed` | `postgres` | — | 16 | — | — | Needs the plan and the table's statistics. |
| `stale-statistics-scan` | `postgres` | — | 16 | — | — | Needs the plan and the rows changed since the last `ANALYZE`. |
| `buried-column` | `postgres@<18` | — | 16 | — | — | Needs the plan and the index's column order. |
| `buried-column` | `postgres@18` | — | 16 | — | — | Needs the server's version and the column's distinct values. |
| `buried-join` | `postgres` | — | 16 | — | — | Needs the plan's join and the index's column order. |
| `planned-without-values` | `postgres` | — | 16 | — | — | Needs a plan made without the parameters' values. |
| `prefix-needs-pattern-ops` | `postgres` | — | 16 | — | — | Needs the column's collation and its indexes. |
| `full-scan-needs-pattern-ops` | `postgres` | — | 16 | — | — | Needs the plan, the collation and the indexes. |
| `full-scan-pattern-ops-index` | `postgres` | — | 16 | — | — | Needs the index's operator class. |
| `full-scan-collation-index` | `postgres` | — | 16 | — | — | Needs the index's collation. |
| `sort-pattern-ops-index` | `postgres` | — | 16 | — | — | Needs the plan's sort and the index's operator class. |
| `sort-collation-index` | `postgres` | — | 16 | — | — | Needs the plan's sort and the index's collation. |
| `partial-index-parameter` | `postgres` | — | 16 | — | — | Needs the table's partial indexes. |
| `count-every-row` | `postgres` | — | 16 | — | — | A `count(*)` without `WHERE` is in the SQL, but whether the table is big is in the catalog. |
| `foreign-key-without-index` | `postgres` | — | 16 | — | — | Needs the table's foreign keys and indexes. |
| `invalid-index` | `postgres` | — | 16 | — | — | Needs the index's state. |
| `misestimated-unanalyzed` | `postgres` | — | 17 | — | — | Needs estimated and actual rows. |
| `stale-statistics` | `postgres` | — | 17 | — | — | Needs estimated and actual rows, and the table's statistics. |
| `correlated-columns` | `postgres` | — | 17 | — | — | Needs estimated and actual rows, and extended statistics. |
| `index-then-filter` | `postgres` | — | 17 | — | — | Needs the rows a measured index read removed. |
| `index-only-heap-visits` | `postgres` | — | 17 | — | — | Needs the heap fetches of a measured plan. |
| `hash-on-disk` | `postgres` | — | 17 | — | — | Needs the hash batches of a measured plan. |
| `jit-on-short-query` | `postgres` | — | 17 | — | — | Needs the JIT and execution times. |
| `planning-heavy` | `postgres` | — | 17 | — | — | Needs the planning and execution times. |
| `group-on-disk` | `postgres` | — | 17 | — | — | Needs the grouping of a measured plan. |

## Common and PostgreSQL rules compared

Before other databases, the comparison that decides how they will fit:

- **The same idea, two scopes.** Node lists `or-across-columns` and `not-in-subquery` for PostgreSQL, MySQL and MariaDB, and `not-in-null` for PostgreSQL alone. Here the first two are `postgres` until the other providers are tested. `not-in-null` is `*`, because what it finds is standard SQL.
- **One condition, one rule.** On PostgreSQL, `leading-wildcard`, `insensitive-match` and `short-pattern` split the patterns between them: `LIKE` with a wildcard first, `ILIKE`, and a pattern too short for a trigram index. MySQL, MariaDB and SQLite have only `leading-wildcard`, with their own fixes, so a provider brings its own variant of a rule rather than a branch in a common one.
- **What EF Core changes.** Four common rules look at SQL that EF Core never writes, or writes differently than Prisma:
  - `equals-null`, and `not-in-null` for lists, only fire on raw SQL.
  - `not-in-subquery` is about speed, since EF Core already guards against NULLs.
  - `long-in-list` only fires for written lists, since EF Core sends an array.

  The rules stay common; their messages and fixes say what EF Core does.
- **The model instead of the catalog.** `unstable-order` reads uniqueness from the EF Core model, so it needs no connection. In stage 16 the catalog can confirm it, as with an index created outside migrations.
