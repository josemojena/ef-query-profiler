# Rule inventory

Every rule of the Node query-profiler that applies to PostgreSQL, its common rules and its PostgreSQL ones, and where each stands here. A rule is checked in one of three ways:

- **15, static.** From the statement's SQL, its parameter values when the app shows them, the rows it returned and the EF Core model. It needs no connection to the database.
- **16, estimated plan.** It needs `EXPLAIN` or the database's catalog: indexes, statistics, collations, operator classes and row counts.
- **17, measured plan.** It needs `EXPLAIN ANALYZE`, which runs the statement: only with `MeasurePlans` on, and only for a read with the values the app sent.

The rules for MySQL, MariaDB and SQLite wait until those providers are supported (stage 20). Two common rules, `buried-column` and `buried-join`, are listed for MySQL, MariaDB and SQLite in common.ts, and PostgreSQL has its own versions of them. `tests/EFQueryProfiler.Tests/Analysis/RuleInventoryTests.cs` reads this table. It checks that every rule of stage 15 is in `HintRules.All`, and every rule of stages 16 and 17 in `PlanRules.All`, with the same engine, and that the tests it names exist. An index fix gives the SQL, and the EF Core `HasIndex` when the model maps the table to one entity, in the same schema, and every column to one of its properties. When the model already declares the index, the fix says a migration is pending.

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
| `full-scan-missing-index` | `*` | `*` | 16 | `A_full_read_without_an_index_is_a_problem_on_a_big_table_and_a_note_on_a_small_one` | `An_index_is_never_asked_for_only_because_every_row_is_read` | 1,000 rows or more, by the catalog's estimate. The index it asks for lists the equality columns, then the sort, then one range. Unlike Node, only when a condition could narrow the read, not for an ORDER BY alone, and not when most rows match. |
| `full-scan-small-table` | `*` | `*` | 16 | `A_full_read_without_an_index_is_a_problem_on_a_big_table_and_a_note_on_a_small_one` | `A_full_read_without_an_index_is_a_problem_on_a_big_table_and_a_note_on_a_small_one` | Under 1,000 rows. Like `full-scan-missing-index`, only when a condition narrows the read and most rows do not match. |
| `full-scan-index-skipped` | `postgres mysql mariadb` | `postgres` | 16 | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | Not when the table has no statistics, stale ones, or most rows match: other rules say why. |
| `full-scan-index-skipped-small` | `postgres mysql mariadb` | `postgres` | 16 | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | Unlike Node, not when most rows match: a read of most of a table never moves to the index as it grows. |
| `join-without-index` | `*` | `*` | 16 | `The_inner_side_of_a_nested_loop_without_an_index_is_read_again_for_every_row` | `The_inner_side_of_a_nested_loop_without_an_index_is_read_again_for_every_row` | Only the inner side of a nested loop. Under a Hash or a Materialize the table is read once. |
| `write-scan` | `*` | `*` | 16 | `A_write_that_reads_every_row_to_find_its_rows_is_a_problem` | `A_write_that_reads_every_row_to_find_its_rows_is_a_problem` | An UPDATE or DELETE, such as ExecuteUpdate, ExecuteDelete or SaveChanges by a column without an index. Not when it changes most rows. |
| `full-index-scan` | `*` | `*` | 16 | `Reading_a_whole_index_to_filter_is_noted_unless_a_limit_stops_it` | `Reading_a_whole_index_to_filter_is_noted_unless_a_limit_stops_it` | Not under a LIMIT: reading in the index's order until it is cheap. |
| `sort-without-index` | `*` | `*` | 16 | `Sorting_every_row_for_the_first_few_asks_for_an_index_in_that_order` | `Sorting_every_row_for_the_first_few_asks_for_an_index_in_that_order` | Only with a LIMIT, when every ORDER BY key is a column of one table. |
| `redundant-index` | `*` | `*` | 16 | `An_index_that_begins_another_or_repeats_it_is_one_more_to_update` | `Indexes_in_another_order_or_unique_ones_are_neither_duplicate_nor_redundant` | Key parts compared as PostgreSQL writes them, with direction, collation and operator class. A unique index is never one to drop: it enforces something. |
| `duplicate-index` | `*` | `*` | 16 | `An_index_that_begins_another_or_repeats_it_is_one_more_to_update` | `Indexes_in_another_order_or_unique_ones_are_neither_duplicate_nor_redundant` | The one to drop is the plain one, or the later name of two plain ones. |
| `full-scan-broad-filter` | `*` | `*` | 16 | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | A fifth of the table or more, by the plan's estimate. |
| `many-loops` | `*` | `*` | 17 | `A_read_repeated_for_every_joined_row_without_an_index_is_counted_in_loops` | `A_read_repeated_for_every_joined_row_without_an_index_is_counted_in_loops` | 100 loops or more, on a read that uses no index. The index it asks for has the join's columns. |
| `rows-thrown-away` | `*` | `*` | 17 | `A_measured_read_that_throws_away_most_of_what_it_reads_is_noted` | `A_measured_read_that_throws_away_most_of_what_it_reads_is_noted` | 1,000 rows thrown away or more, and ten times the rows kept. With an index, `index-then-filter` says it instead. |
| `misestimated-rows` | `*` | `*` | 17 | `Estimates_far_from_the_measured_rows_say_why_the_count_was_wrong` | `Estimates_far_from_the_measured_rows_say_why_the_count_was_wrong` | Ten times apart or more, per loop, on 100 rows or more. Not under a LIMIT, a semi or anti join or the second side of a merge join, which stop the read early. Unlike Node, the rows found are per loop too. |
| `sort-on-disk` | `*` | `*` | 17 | `Sorts_hashes_and_groups_that_outgrow_their_memory_are_noted` | `Sorts_hashes_and_groups_that_outgrow_their_memory_are_noted` | The sort's own report: an external sort or Sort Space Type Disk. |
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
| `never-analyzed` | `postgres` | `postgres` | 16 | `A_table_without_statistics_says_so_once_it_is_known_to_the_catalog` | `A_table_without_statistics_says_so_once_it_is_known_to_the_catalog` | No ANALYZE, no autoanalyze and nothing in pg_stats. Common on a development database: autovacuum analyzes a table only after 50 rows changed. Not in a measured plan whose count is far off: `misestimated-unanalyzed` says it with numbers. |
| `full-scan-unanalyzed` | `postgres` | `postgres` | 16 | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | — |
| `stale-statistics-scan` | `postgres` | `postgres` | 16 | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | Rows changed since the last ANALYZE reach autovacuum's threshold: autovacuum_analyze_threshold + autovacuum_analyze_scale_factor × rows. |
| `buried-column` | `postgres@<18` | `postgres@<18` | 16 | `A_column_second_in_an_index_is_said_by_what_the_server_s_version_can_do` | `A_column_second_in_an_index_is_said_by_what_the_server_s_version_can_do` | The server's version comes from SHOW server_version. |
| `buried-column` | `postgres@18` | `postgres@18` | 16 | `A_column_second_in_an_index_is_said_by_what_the_server_s_version_can_do` | `A_column_second_in_an_index_is_said_by_what_the_server_s_version_can_do` | PostgreSQL 18 can skip through the leading column. |
| `buried-join` | `postgres` | `postgres` | 16 | `An_index_that_has_the_join_column_second_cannot_look_it_up` | `An_index_that_has_the_join_column_second_cannot_look_it_up` | — |
| `planned-without-values` | `postgres` | `postgres` | 16 | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | `A_full_read_despite_an_index_is_explained_by_what_the_planner_knew` | A generic plan: PostgreSQL's own for any value, from PREPARE with plan_cache_mode = force_generic_plan. |
| `prefix-needs-pattern-ops` | `postgres` | `postgres` | 16 | `A_fixed_start_on_a_column_that_sorts_by_language_needs_a_pattern_index` | `A_fixed_start_on_a_column_that_sorts_by_language_needs_a_pattern_index` | Needs the pattern: a literal, or the value with EnableSensitiveDataLogging(). StartsWith sends LIKE 'abc%'. |
| `full-scan-needs-pattern-ops` | `postgres` | `postgres` | 16 | `A_fixed_start_on_a_column_that_sorts_by_language_needs_a_pattern_index` | `A_fixed_start_on_a_column_that_sorts_by_language_needs_a_pattern_index` | A column of type varchar or char gets varchar_pattern_ops or bpchar_pattern_ops. |
| `full-scan-pattern-ops-index` | `postgres` | `postgres` | 16 | `A_pattern_index_serves_equality_and_like_but_not_a_range` | `A_pattern_index_serves_equality_and_like_but_not_a_range` | — |
| `full-scan-collation-index` | `postgres` | `postgres` | 16 | `An_index_in_another_collation_than_the_column_s_does_not_serve_equality` | `An_index_in_another_collation_than_the_column_s_does_not_serve_equality` | — |
| `sort-pattern-ops-index` | `postgres` | `postgres` | 16 | `An_index_that_holds_the_column_otherwise_cannot_give_the_rows_in_order` | `An_index_that_holds_the_column_otherwise_cannot_give_the_rows_in_order` | — |
| `sort-collation-index` | `postgres` | `postgres` | 16 | `An_index_that_holds_the_column_otherwise_cannot_give_the_rows_in_order` | `An_index_that_holds_the_column_otherwise_cannot_give_the_rows_in_order` | — |
| `partial-index-parameter` | `postgres` | `postgres` | 16 | `A_partial_index_on_a_parameter_matters_only_when_the_connection_prepares_statements` | `A_partial_index_on_a_parameter_matters_only_when_the_connection_prepares_statements` | Only when the connection string sets Max Auto Prepare. Npgsql does not prepare by default, so PostgreSQL plans each run with its values and the partial index applies. Node always said it: Prisma prepares. |
| `count-every-row` | `postgres` | `postgres` | 16 | `Counting_every_row_of_a_big_table_is_noted_and_a_filtered_or_small_count_is_not` | `Counting_every_row_of_a_big_table_is_noted_and_a_filtered_or_small_count_is_not` | Count() and LongCount() without Where, on 1,000 rows or more. |
| `foreign-key-without-index` | `postgres` | `postgres` | 16 | `A_foreign_key_without_an_index_is_noted_about_its_table` | `A_foreign_key_without_an_index_is_noted_about_its_table` | EF Core creates an index for each foreign key by convention: this finds the ones a hand-written migration or another tool left out. About the table, whatever the query. |
| `invalid-index` | `postgres` | `postgres` | 16 | `An_invalid_index_is_a_problem_to_build_again_and_a_valid_one_is_not` | `An_invalid_index_is_a_problem_to_build_again_and_a_valid_one_is_not` | What a failed CREATE INDEX CONCURRENTLY leaves. |
| `misestimated-unanalyzed` | `postgres` | `postgres` | 17 | `Estimates_far_from_the_measured_rows_say_why_the_count_was_wrong` | `Estimates_far_from_the_measured_rows_say_why_the_count_was_wrong` | Like `misestimated-rows`, on a table with no statistics. |
| `stale-statistics` | `postgres` | `postgres` | 17 | `Estimates_far_from_the_measured_rows_say_why_the_count_was_wrong` | `Estimates_far_from_the_measured_rows_say_why_the_count_was_wrong` | Like `misestimated-rows`, when more rows changed since the last ANALYZE than autovacuum waits for. |
| `correlated-columns` | `postgres` | `postgres` | 17 | `Estimates_far_from_the_measured_rows_say_why_the_count_was_wrong` | `Estimates_far_from_the_measured_rows_say_why_the_count_was_wrong` | Two or more `=` filters on the table that no extended statistics tie together. The fix is `CREATE STATISTICS`, which the EF Core model cannot declare: it comes as `migrationBuilder.Sql`. |
| `index-then-filter` | `postgres` | `postgres` | 17 | `An_index_that_holds_part_of_the_condition_finds_rows_then_throws_them_away` | `An_index_that_holds_part_of_the_condition_finds_rows_then_throws_them_away` | Unlike Node, it asks for the index with every column of the condition when the one used lacks some. |
| `index-only-heap-visits` | `postgres` | `postgres` | 17 | `An_index_only_read_that_still_visits_the_table_asks_for_vacuum` | `An_index_only_read_that_still_visits_the_table_asks_for_vacuum` | 1,000 visits or more, and a tenth of the rows returned. |
| `hash-on-disk` | `postgres` | `postgres` | 17 | `Sorts_hashes_and_groups_that_outgrow_their_memory_are_noted` | `Sorts_hashes_and_groups_that_outgrow_their_memory_are_noted` | The batches of the Hash a read feeds, before any join. |
| `jit-on-short-query` | `postgres` | `postgres` | 17 | `Jit_or_planning_that_outweighs_the_run_is_noted` | `Jit_or_planning_that_outweighs_the_run_is_noted` | JIT a fifth of the execution time or more. The fix turns it off for the app's connections, `Options=-c jit=off`. |
| `planning-heavy` | `postgres` | `postgres` | 17 | `Jit_or_planning_that_outweighs_the_run_is_noted` | `Jit_or_planning_that_outweighs_the_run_is_noted` | 5 ms of planning or more, and twice the execution. The fix, when the connection does not prepare yet, is Npgsql's Max Auto Prepare. |
| `group-on-disk` | `postgres` | `postgres` | 17 | `Sorts_hashes_and_groups_that_outgrow_their_memory_are_noted` | `Sorts_hashes_and_groups_that_outgrow_their_memory_are_noted` | HashAggregate in more than one batch. |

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

## Rules of its own

Not in the Node version: they come from how EF Core loads related data.

| Rule | Node | Here | Stage | Positive test | Negative test | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| `multiplied-rows` | — | `*` | 15 | `Collections_loaded_side_by_side_multiply_and_suggest_a_split_query` | `One_collection_a_chain_or_the_apps_own_joins_multiply_nothing` | Two or more `Include`s of collections, or lists in a projection, neither inside the other. The model tells a collection from a reference by its foreign key. A note under 1,000 rows and a warning from there on, instead of `many-rows`. Joins the app wrote itself are left alone. |
