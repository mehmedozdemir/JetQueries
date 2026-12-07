using System.Diagnostics;
using JetQueries.Sdk;

namespace JetQueries.Provider.Sqlite.Tests;

/// <summary>Against real database files: SQLite needs no server, so these always run.</summary>
public sealed class SqliteDatabaseTests : IAsyncLifetime
{
    private const string Schema = """
        CREATE TABLE cards (
            id INTEGER PRIMARY KEY,
            card_no TEXT NOT NULL UNIQUE,
            balance NUMERIC(12,2),
            issued_at TEXT
        );
        CREATE TABLE "Müşteri İşlemleri" (id INTEGER PRIMARY KEY, card_id INTEGER REFERENCES cards(id), "Açıklama" TEXT, total REAL GENERATED ALWAYS AS (id * 2) VIRTUAL);
        CREATE INDEX ix_cards_issued ON cards (issued_at);
        CREATE VIEW card_summary AS SELECT card_no, balance FROM cards WHERE balance > 0;
        CREATE TRIGGER trg_cards AFTER INSERT ON cards BEGIN
            UPDATE cards SET balance = COALESCE(new.balance, 0) WHERE id = new.id;
        END;
        INSERT INTO cards (card_no, balance, issued_at) VALUES ('5200 0001', 1250.5, '2026-01-15'), ('5200 0002', NULL, '2026-02-03'), ('Müşteri', 0, NULL);
        """;

    private readonly string _path = Path.Combine(SqliteProviderTests.NewDirectory(), "cards.db");
    private IDatabaseConnection _connection = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _connection = await new SqliteProvider().OpenConnectionAsync(SqliteProviderTests.Profile(new() { ["file"] = _path, ["mode"] = "create" }), null, Token);
        await RunScriptAsync(Schema);
    }

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task A_query_streams_columns_and_rows_with_sqlite_values()
    {
        var events = await RunAsync("SELECT id, card_no, balance, issued_at, x'0A0B' AS raw, 1.5 * 2 AS n FROM cards ORDER BY id");

        var started = Assert.Single(events.OfType<ResultSetStarted>());
        Assert.Equal(["id", "card_no", "balance", "issued_at", "raw", "n"], started.Columns.Select(static c => c.Name));
        Assert.Equal("INTEGER", started.Columns[0].DataType);
        // Microsoft.Data.Sqlite gives the declared type without its size.
        Assert.Equal("NUMERIC", started.Columns[2].DataType);

        var rows = events.OfType<RowBatch>().SelectMany(static b => b.Rows).ToList();
        Assert.Equal(3, rows.Count);
        Assert.Equal(1L, rows[0][0]);
        Assert.Equal(1250.5, rows[0][2]);
        Assert.Equal(0L, rows[1][2]);
        Assert.Null(rows[2][3]);
        Assert.Equal("Müşteri", rows[2][1]);
        Assert.Equal(new byte[] { 10, 11 }, rows[0][4]);
        Assert.Equal(3.0, rows[0][5]);
        Assert.Equal(3, events.OfType<ResultSetCompleted>().Single().RowCount);
    }

    [Fact]
    public async Task Data_changes_report_their_row_count_and_ddl_none()
    {
        Assert.Equal(1, Assert.Single((await RunAsync("UPDATE cards SET balance = balance + 1 WHERE balance > 0")).OfType<StatementCompleted>()).RowsAffected);
        Assert.Null(Assert.Single((await RunAsync("CREATE TABLE logs (id INTEGER)")).OfType<StatementCompleted>()).RowsAffected);
    }

    [Fact]
    public async Task Max_rows_cuts_a_result_and_says_so()
    {
        var events = await RunAsync("WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM n WHERE x < 1000) SELECT x FROM n", maxRows: 10);

        Assert.Equal(10, events.OfType<RowBatch>().Sum(static b => b.Rows.Count));
        var completed = events.OfType<ResultSetCompleted>().Single();
        Assert.True(completed.Truncated);
        Assert.Equal(10, completed.RowCount);
    }

    [Fact]
    public async Task An_error_carries_sqlites_message()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => RunAsync("SELECT * FROM cardz"));
        Assert.Contains("no such table: cardz", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancel_interrupts_a_long_query()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            // Never returns a row: the whole time is spent inside one step of the statement.
            await foreach (var _ in _connection.Executor.ExecuteAsync(
                               new QueryRequest("WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM n) SELECT count(*) FROM n"), cancel.Token))
            {
            }
        });

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"cancel took {watch.Elapsed}");

        // The connection is still usable.
        Assert.Single((await RunAsync("SELECT 1")).OfType<RowBatch>());
    }

    [Fact]
    public async Task The_explorer_sees_tables_views_and_columns()
    {
        var metadata = _connection.Metadata;
        var objects = await ListAsync(metadata.GetObjectsAsync(null, DatabaseObjectKinds.Table | DatabaseObjectKinds.View, Token));

        Assert.Equal(["card_summary", "cards", "Müşteri İşlemleri"], objects.Select(static o => o.Name.Name));
        Assert.Equal([DatabaseObjectKinds.View, DatabaseObjectKinds.Table, DatabaseObjectKinds.Table], objects.Select(static o => o.Kind));
        Assert.All(objects, static o => Assert.Equal("main", o.Name.Schema));

        var schemas = await ListAsync(metadata.GetObjectsAsync(null, DatabaseObjectKinds.Schema, Token));
        Assert.Contains(schemas, static s => s.Name.Name == "main");

        var columns = await metadata.GetColumnsAsync(new DatabaseObjectName(null, null, "CARDS"), Token);
        Assert.Equal(["id", "card_no", "balance", "issued_at"], columns.Select(static c => c.Name));
        Assert.True(columns[0].IsPrimaryKey);
        Assert.False(columns[1].IsNullable);
        Assert.Equal("NUMERIC(12,2)", columns[2].DataType);
        Assert.Equal(4, columns[3].Ordinal);

        var generated = await metadata.GetColumnsAsync(new DatabaseObjectName(null, "main", "Müşteri İşlemleri"), Token);
        Assert.Equal(["id", "card_id", "Açıklama", "total"], generated.Select(static c => c.Name));
    }

    [Fact]
    public async Task Definitions_are_the_stored_create_statements_with_a_tables_indexes_and_triggers()
    {
        var table = await _connection.Metadata.GetDefinitionAsync(new DatabaseObject(new DatabaseObjectName(null, null, "Cards"), DatabaseObjectKinds.Table), Token);
        Assert.NotNull(table);
        Assert.StartsWith("CREATE TABLE cards (", table, StringComparison.Ordinal);
        Assert.Contains("CREATE INDEX ix_cards_issued ON cards (issued_at);", table, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER trg_cards AFTER INSERT ON cards", table, StringComparison.Ordinal);

        var view = await _connection.Metadata.GetDefinitionAsync(new DatabaseObject(new DatabaseObjectName(null, "main", "card_summary"), DatabaseObjectKinds.View), Token);
        Assert.Equal("CREATE VIEW card_summary AS SELECT card_no, balance FROM cards WHERE balance > 0;\n", view);

        Assert.Null(await _connection.Metadata.GetDefinitionAsync(new DatabaseObject(new DatabaseObjectName(null, null, "nothing"), DatabaseObjectKinds.Table), Token));
        Assert.Null(await _connection.Metadata.GetDefinitionAsync(new DatabaseObject(new DatabaseObjectName(null, "nowhere", "cards"), DatabaseObjectKinds.Table), Token));
    }

    [Fact]
    public async Task Completion_and_go_to_definition_work_on_the_real_schema()
    {
        var service = new SqliteProvider().LanguageService!;

        var tables = await CompleteAsync(service, "SELECT * FROM |");
        Assert.Contains(tables, static i => i.Label == "cards" && i.Kind == CompletionItemKind.Table);
        Assert.Contains(tables, static i => i.Label == "Müşteri İşlemleri" && i.InsertText == "\"Müşteri İşlemleri\"");
        Assert.Contains(tables, static i => i.Label == "card_summary" && i.Kind == CompletionItemKind.View);

        var columns = await CompleteAsync(service, "SELECT c.| FROM cards c");
        Assert.Equal(["id", "card_no", "balance", "issued_at"], columns.Where(static i => i.Kind == CompletionItemKind.Column).Select(static i => i.Label));

        var quoted = await CompleteAsync(service, "SELECT m.| FROM [Müşteri İşlemleri] m");
        // SQLite accepts any letter unquoted.
        Assert.Contains(quoted, static i => i.Label == "Açıklama" && i.InsertText is null or "Açıklama");

        const string Sql = "SELECT * FROM card_summary";
        var definition = await service.GetDefinitionAsync(new SqlDocument(Sql, _connection.Metadata), Sql.Length - 3, Token);
        Assert.NotNull(definition?.Target);
        Assert.Equal(DatabaseObjectKinds.View, definition.Target.Kind);
        Assert.Equal("card_summary", definition.Target.Name.Name);
    }

    [Fact]
    public async Task Row_counts_are_computed_without_fetching()
    {
        var provider = new SqliteProvider();
        var count = provider.BuildCountQuery("-- all cards\nSELECT * FROM cards ORDER BY id;");
        Assert.NotNull(count);
        Assert.Equal(3L, (await RunAsync(count)).OfType<RowBatch>().Single().Rows[0][0]);
        // The insert trigger turned the NULL balance into 0: one card has a positive balance.
        Assert.Equal(1L, (await RunAsync(provider.BuildCountQuery("WITH c AS (SELECT * FROM cards) SELECT * FROM c WHERE balance > 0")!)).OfType<RowBatch>().Single().Rows[0][0]);
        Assert.Null(provider.BuildCountQuery("UPDATE cards SET balance = 0"));
        Assert.Null(provider.BuildCountQuery("SELECT 1; SELECT 2"));
    }

    private const string Numbers = "WITH RECURSIVE v(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM v WHERE n < 9) SELECT v.n, v.n % 3 AS m FROM v";

    [Theory]
    [InlineData(Numbers + " ORDER BY n DESC", "m = 0", "9,6,3")]
    [InlineData(Numbers + " ORDER BY v.n DESC;", "m = 0", "9,6,3")]
    [InlineData(Numbers + " ORDER BY m, n DESC", "n > 6", "9,7,8")]
    [InlineData(Numbers + " ORDER BY n LIMIT 4", "n % 2 = 0", "2,4")]
    [InlineData("SELECT id, card_no, balance FROM cards ORDER BY id", "card_no LIKE 'Müş%' OR balance > 1000", "1,3")]
    [InlineData(Numbers + " ORDER BY n", "m = 0; DROP TABLE x", null)]
    [InlineData(Numbers + " ORDER BY n", "m = 0 -- the rest", null)]
    [InlineData(Numbers + " ORDER BY n", "(m = 0", null)]
    [InlineData(Numbers + " ORDER BY n", "m = 'never ends", null)]
    public async Task A_sql_filter_narrows_the_query_on_the_server_and_keeps_its_order(string sql, string condition, string? expected)
    {
        var filtered = new SqliteProvider().BuildFilterQuery(sql, condition);
        if (expected is null)
        {
            Assert.Null(filtered);
            return;
        }

        Assert.NotNull(filtered);
        var events = await RunAsync(filtered);
        Assert.Equal(expected, string.Join(",", events.OfType<RowBatch>().SelectMany(static b => b.Rows).Select(static r => Convert.ToInt64(r[0], System.Globalization.CultureInfo.InvariantCulture))));
    }

    [Fact]
    public async Task A_formatted_query_returns_the_same_rows()
    {
        const string Sql = "with c as (select id, card_no, balance from cards) select id, case when balance > 100 then 'high' else 'low' end band " +
            "from c where card_no like '52%' or id in (select id from cards where balance is null) order by id desc";
        var formatted = ((ISqlFormatter)new SqliteProvider().LanguageService!).Format(Sql, SqlFormatOptions.Default);

        Assert.Contains("\n", formatted, StringComparison.Ordinal);
        Assert.Equal(Rows(await RunAsync(Sql)), Rows(await RunAsync(formatted)));

        static string Rows(List<QueryEvent> events) =>
            string.Join("|", events.OfType<RowBatch>().SelectMany(static b => b.Rows).Select(static r => string.Join(",", r)));
    }

    [Fact]
    public async Task A_transaction_is_begun_committed_and_rolled_back_on_request()
    {
        var connection = _connection;
        var control = Assert.IsAssignableFrom<ITransactionControl>(connection);
        await RunTx(connection, "CREATE TABLE tx (id INTEGER)");
        Assert.False(await control.HasOpenTransactionAsync(Token));

        // Rolled back: the row is gone.
        await control.BeginAsync(Token);
        await RunTx(connection, "INSERT INTO tx VALUES (1)");
        Assert.True(await control.HasOpenTransactionAsync(Token));
        await control.BeginAsync(Token);
        await control.RollbackAsync(Token);
        Assert.False(await control.HasOpenTransactionAsync(Token));
        Assert.Equal(0L, await CountTx(connection));

        // Committed: the row stays.
        await control.BeginAsync(Token);
        await RunTx(connection, "INSERT INTO tx VALUES (1)");
        await control.CommitAsync(Token);
        Assert.False(await control.HasOpenTransactionAsync(Token));
        Assert.Equal(1L, await CountTx(connection));

        // A BEGIN typed by the user is seen too, and rolled back.
        await RunTx(connection, "BEGIN; INSERT INTO tx VALUES (2)");
        Assert.True(await control.HasOpenTransactionAsync(Token));
        await control.RollbackAsync(Token);
        Assert.False(await control.HasOpenTransactionAsync(Token));
    }

    private static async Task RunTx(IDatabaseConnection connection, string sql)
    {
        await foreach (var _ in connection.Executor.ExecuteAsync(new QueryRequest(sql), Token))
        {
        }
    }

    private static async Task<long> CountTx(IDatabaseConnection connection)
    {
        await foreach (var item in connection.Executor.ExecuteAsync(new QueryRequest("SELECT count(*) FROM tx"), Token))
        {
            if (item is RowBatch { Rows: [var row, ..] })
            {
                return Convert.ToInt64(row[0], System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return -1;
    }

    [Fact]
    public async Task The_first_rows_select_runs_in_the_dialect()
    {
        await Task.CompletedTask;
        var provider = new SqliteProvider();
        var sql = provider.SelectRows("cards", ["id", "card_no"], 2);
        var events = await RunAsync(sql);
        Assert.Equal(2, events.OfType<RowBatch>().Sum(static b => b.Rows.Count));
    }

    [Fact]
    public async Task A_read_only_connection_cannot_write()
    {
        await using var readOnly = await new SqliteProvider().OpenConnectionAsync(
            SqliteProviderTests.Profile(new() { ["file"] = _path, ["mode"] = "readOnly" }), null, Token);

        Assert.Single((await Collect(readOnly.Executor.ExecuteAsync(new QueryRequest("SELECT count(*) FROM cards"), Token))).OfType<RowBatch>());
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Collect(readOnly.Executor.ExecuteAsync(new QueryRequest("DELETE FROM cards"), Token)));
        Assert.Contains("readonly", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Details_show_check_constraints_from_the_table_text()
    {
        await Collect(_connection.Executor.ExecuteAsync(
            new QueryRequest("CREATE TABLE limits (id INTEGER PRIMARY KEY, amount NUMERIC CONSTRAINT ck_amount CHECK (amount >= 0), CONSTRAINT ck_cap CHECK (amount < 1000))"),
            Token));
        var details = await ((IObjectDetailsProvider)_connection.Metadata).GetDetailsAsync(new DatabaseObject(new DatabaseObjectName(null, null, "limits"), DatabaseObjectKinds.Table), Token);

        var constraints = Section(details!, ObjectDetailKeys.Constraints);
        Assert.Equal(["ck_amount", "CHECK", "amount", "amount >= 0"], constraints.Rows[1].Cells);
        Assert.Equal(["ck_cap", "CHECK", null, "amount < 1000"], constraints.Rows[2].Cells);
        Assert.Equal("amount >= 0", constraints.Rows[1].Source);
        await Collect(_connection.Executor.ExecuteAsync(new QueryRequest("DROP TABLE limits"), Token));
    }

    [Fact]
    public async Task Details_show_columns_keys_indexes_references_and_triggers()
    {
        var details = Assert.IsAssignableFrom<IObjectDetailsProvider>(_connection.Metadata);

        var cards = await details.GetDetailsAsync(new DatabaseObject(new DatabaseObjectName(null, null, "CARDS"), DatabaseObjectKinds.Table), Token);
        Assert.NotNull(cards);
        Assert.Equal(new DatabaseObject(new DatabaseObjectName(null, "main", "cards"), DatabaseObjectKinds.Table), cards.Target);
        Assert.Contains(cards.Properties, static p => p is { Key: ObjectDetailKeys.ObjectType, Value: "TABLE" });
        Assert.Equal(
            [ObjectDetailKeys.Columns, ObjectDetailKeys.Constraints, ObjectDetailKeys.References, ObjectDetailKeys.Indexes, ObjectDetailKeys.Triggers],
            cards.Sections.Select(static s => s.Key));

        var columns = Section(cards, ObjectDetailKeys.Columns);
        Assert.Equal(["1", "id", "INTEGER", null, null, "ROWID", "PK"], columns.Rows[0].Cells);
        Assert.Equal(["2", "card_no", "TEXT", null, null, null, null], columns.Rows[1].Cells);
        Assert.Equal("NUMERIC(12,2)", Cell(columns, 2, ObjectDetailKeys.DataType));
        Assert.NotNull(Cell(columns, 2, ObjectDetailKeys.Nullable));

        var constraints = Section(cards, ObjectDetailKeys.Constraints);
        Assert.Equal([null, "PRIMARY KEY", "id", null], constraints.Rows[0].Cells);
        Assert.Equal(["UNIQUE", "card_no", null], constraints.Rows[1].Cells.Skip(1));

        var reference = Assert.Single(Section(cards, ObjectDetailKeys.References).Rows);
        Assert.Equal(["Müşteri İşlemleri", "card_id", "id", "NO ACTION", "NO ACTION"], reference.Cells);
        Assert.Equal(new DatabaseObject(new DatabaseObjectName(null, "main", "Müşteri İşlemleri"), DatabaseObjectKinds.Table), reference.Target);

        var indexes = Section(cards, ObjectDetailKeys.Indexes);
        Assert.Equal(["ix_cards_issued", "INDEX", null, "issued_at", null], indexes.Rows[0].Cells);
        Assert.Equal(["UNIQUE CONSTRAINT", "✓", "card_no"], indexes.Rows[1].Cells.Skip(1).Take(3));

        var trigger = Assert.Single(Section(cards, ObjectDetailKeys.Triggers).Rows);
        Assert.Equal(["trg_cards", "INSERT", "AFTER"], trigger.Cells);
        Assert.Contains("UPDATE cards SET balance", trigger.Source, StringComparison.Ordinal);

        var operations = await details.GetDetailsAsync(new DatabaseObject(new DatabaseObjectName(null, "main", "Müşteri İşlemleri"), DatabaseObjectKinds.Table), Token);
        Assert.NotNull(operations);
        var foreignKey = Assert.Single(Section(operations, ObjectDetailKeys.ForeignKeys).Rows);
        Assert.Equal(["card_id", "cards", "id", "NO ACTION", "NO ACTION"], foreignKey.Cells);
        Assert.Equal(new DatabaseObject(new DatabaseObjectName(null, "main", "cards"), DatabaseObjectKinds.Table), foreignKey.Target);
        var operationColumns = Section(operations, ObjectDetailKeys.Columns);
        Assert.Equal("FK", Cell(operationColumns, 1, ObjectDetailKeys.Key));
        Assert.Equal("GENERATED (VIRTUAL)", Cell(operationColumns, 3, ObjectDetailKeys.Identity));

        var view = await details.GetDetailsAsync(new DatabaseObject(new DatabaseObjectName(null, "main", "card_summary"), DatabaseObjectKinds.View), Token);
        Assert.NotNull(view);
        Assert.Equal(["card_no", "balance"], Section(view, ObjectDetailKeys.Columns).Rows.Select(static r => r.Cells[1]));

        var triggerDetails = await details.GetDetailsAsync(new DatabaseObject(new DatabaseObjectName(null, null, "trg_cards"), DatabaseObjectKinds.Trigger), Token);
        Assert.Contains(triggerDetails!.Properties, static p => p is { Key: ObjectDetailKeys.Table, Value: "cards" });

        Assert.Null(await details.GetDetailsAsync(new DatabaseObject(new DatabaseObjectName(null, "main", "nothing"), DatabaseObjectKinds.Table), Token));
        Assert.Null(await details.GetDetailsAsync(new DatabaseObject(new DatabaseObjectName(null, "main", "card_summary"), DatabaseObjectKinds.Table), Token));
        Assert.Null(await details.GetDetailsAsync(new DatabaseObject(new DatabaseObjectName(null, "nowhere", "cards"), DatabaseObjectKinds.Table), Token));
    }

    private static ObjectDetailSection Section(ObjectDetails details, string key) => Assert.Single(details.Sections, s => s.Key == key);

    private static string? Cell(ObjectDetailSection section, int row, string key) =>
        section.Rows[row].Cells[section.Columns.Select(static c => c.Key).ToList().IndexOf(key)];

    [Fact]
    public async Task Sql_is_checked_without_running_it()
    {
        var validation = Assert.IsAssignableFrom<ISqlValidation>(_connection);

        Assert.Equal(SqlValidationResult.Valid, await validation.ValidateAsync("SELECT card_no FROM cards WHERE id = @id", [new QueryParameter("id", null)], Token));
        var wrong = await validation.ValidateAsync("SELECT card_numara FROM cards", [], Token);
        Assert.True(wrong.Checked);
        Assert.Contains("card_numara", Assert.Single(wrong.Issues).Message, StringComparison.Ordinal);
        Assert.Contains("syntax", Assert.Single((await validation.ValidateAsync("SELEC 1", [], Token)).Issues).Message, StringComparison.OrdinalIgnoreCase);

        // Nothing runs: not the DML, not the DDL.
        Assert.Equal(SqlValidationResult.Valid, await validation.ValidateAsync("DELETE FROM cards", [], Token));
        Assert.Equal(SqlValidationResult.Valid, await validation.ValidateAsync("CREATE TABLE checked_only (id INTEGER)", [], Token));
        Assert.Equal(SqlValidationResult.Valid, await validation.ValidateAsync("EXPLAIN QUERY PLAN SELECT * FROM cards", [], Token));
        var rows = await Collect(_connection.Executor.ExecuteAsync(new QueryRequest("SELECT COUNT(*) FROM cards UNION ALL SELECT COUNT(*) FROM sqlite_master WHERE name = 'checked_only'"), Token));
        Assert.Equal([3L, 0L], rows.OfType<RowBatch>().SelectMany(static b => b.Rows).Select(static r => Convert.ToInt64(r[0], System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task Foreign_keys_are_read_both_ways_and_offered_as_join_conditions()
    {
        // A key without parent columns refers to the parent's primary key.
        await Collect(_connection.Executor.ExecuteAsync(new QueryRequest("CREATE TABLE holds (id INTEGER PRIMARY KEY, kart INTEGER REFERENCES cards)"), Token));
        var foreign = Assert.IsAssignableFrom<IForeignKeyMetadataProvider>(_connection.Metadata);

        var keys = await foreign.GetForeignKeysAsync(new DatabaseObjectName(null, null, "Cards"), Token);

        Assert.Equal(
            [("Müşteri İşlemleri", "card_id", "cards", "id"), ("holds", "kart", "cards", "id")],
            keys.Select(static k => (k.Table.Name, k.Columns.Single(), k.ReferencedTable.Name, k.ReferencedColumns.Single())));
        Assert.Equal(["card_id"], Assert.Single(await foreign.GetForeignKeysAsync(new DatabaseObjectName(null, "main", "Müşteri İşlemleri"), Token)).Columns);
        Assert.Empty(await foreign.GetForeignKeysAsync(new DatabaseObjectName(null, "nowhere", "cards"), Token));

        // "kart" is no name a guess would link: the declared key is.
        var items = await CompleteAsync(new SqliteProvider().LanguageService!, "SELECT * FROM cards c JOIN holds h ON |");
        Assert.Equal("h.kart = c.id", items[0].Label);
        Assert.StartsWith("FK ", items[0].Detail, StringComparison.Ordinal);
    }

    private async Task<List<CompletionItem>> CompleteAsync(ISqlLanguageService service, string sqlWithCaret)
    {
        var offset = sqlWithCaret.IndexOf('|', StringComparison.Ordinal);
        return [.. await service.GetCompletionsAsync(new SqlDocument(sqlWithCaret.Remove(offset, 1), _connection.Metadata), offset, Token)];
    }

    private async Task RunScriptAsync(string script)
    {
        foreach (var batch in new SqliteProvider().SplitBatches(script))
        {
            await RunAsync(batch.Text);
        }
    }

    private Task<List<QueryEvent>> RunAsync(string sql, int? maxRows = null) =>
        Collect(_connection.Executor.ExecuteAsync(new QueryRequest(sql) { MaxRows = maxRows }, Token));

    private static async Task<List<QueryEvent>> Collect(IAsyncEnumerable<QueryEvent> events)
    {
        var list = new List<QueryEvent>();
        await foreach (var item in events)
        {
            list.Add(item);
        }

        return list;
    }

    private static async Task<List<DatabaseObject>> ListAsync(IAsyncEnumerable<DatabaseObject> objects)
    {
        var list = new List<DatabaseObject>();
        await foreach (var item in objects)
        {
            list.Add(item);
        }

        return list;
    }
}
