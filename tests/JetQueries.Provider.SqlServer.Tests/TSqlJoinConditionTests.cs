using System.Runtime.CompilerServices;
using JetQueries.Provider.SqlServer;
using JetQueries.Sdk;

namespace JetQueries.Provider.SqlServer.Tests;

/// <summary>After a join's ON, completion offers the conditions that likely link the joined table to the ones before it.</summary>
public sealed class TSqlJoinConditionTests
{
    private static readonly ISqlLanguageService Service = new SqlServerProvider().LanguageService!;

    [Fact]
    public async Task After_on_the_links_come_first_keys_before_shared_names()
    {
        var items = await CompleteAsync("SELECT *\nFROM Persons p\n    INNER JOIN Cards c on |");

        var joins = items.TakeWhile(static i => i.Kind == CompletionItemKind.Snippet).Select(static i => i.Label).ToList();
        Assert.Equal(["c.PersonId = p.Id", "c.NationalId = p.NationalId", "c.Status = p.Status"], joins);
        Assert.Equal("c.PersonId = p.Id", items[0].InsertText);
        Assert.Equal("Cards ↔ Persons", items[0].Detail);

        // Dates and a bare Id are no links; the columns are still offered after the links.
        Assert.DoesNotContain(items, static i => i.Label.Contains("CreatedAt =", StringComparison.Ordinal));
        Assert.DoesNotContain(items, static i => i.Label == "c.Id = p.Id");
        Assert.Contains(items, static i => i.Kind == CompletionItemKind.Column && i.Label == "NationalId");
    }

    [Fact]
    public async Task Links_already_written_are_left_out_after_and()
    {
        var items = await CompleteAsync("SELECT * FROM Persons p JOIN Cards c ON c.PersonId = p.Id AND |");
        Assert.Equal(
            ["c.NationalId = p.NationalId", "c.Status = p.Status"],
            items.Where(static i => i.Kind == CompletionItemKind.Snippet).Select(static i => i.Label));
    }

    [Fact]
    public async Task A_table_hint_and_a_third_table_link_to_the_nearest_first()
    {
        var items = await CompleteAsync(
            "SELECT * FROM Persons p WITH (NOLOCK)\nJOIN Cards c WITH (NOLOCK) ON c.PersonId = p.Id\nLEFT JOIN Payments y WITH (NOLOCK) ON |");

        var joins = items.Where(static i => i.Kind == CompletionItemKind.Snippet).Select(static i => i.Label).ToList();
        Assert.Equal("y.CardId = c.Id", joins[0]);
        Assert.Contains("y.PersonId = p.Id", joins);
    }

    [Fact]
    public async Task A_table_without_alias_is_qualified_by_its_name_and_typing_filters()
    {
        var items = await CompleteAsync("SELECT * FROM Persons JOIN Cards ON Ca|");
        Assert.Equal("Cards.PersonId = Persons.Id", items[0].Label);
        Assert.Equal(new TextSpan(36, 2), items[0].ReplaceSpan);
    }

    [Theory]
    [InlineData("SELECT * FROM Persons p JOIN Cards c ON c.PersonId = p.Id WHERE |")]
    [InlineData("SELECT * FROM Persons p WHERE |")]
    [InlineData("SELECT * FROM Persons p JOIN Cards c ON c.PersonId = |")]
    [InlineData("SELECT * FROM Persons p JOIN (SELECT * FROM Cards) c ON |")]
    public async Task Nothing_is_offered_outside_a_join_condition(string sql)
    {
        Assert.DoesNotContain(await CompleteAsync(sql), static i => i.Kind == CompletionItemKind.Snippet);
    }

    [Fact]
    public async Task Declared_foreign_keys_come_first_whatever_the_column_names()
    {
        var items = await CompleteAsync("SELECT * FROM Customers c JOIN Orders o ON |", new KeyCatalog());
        var joins = items.Where(static i => i.Kind == CompletionItemKind.Snippet).ToList();
        Assert.Equal("o.BuyerRef = c.Id", joins[0].Label);
        Assert.Equal("FK FK_Orders_Customers", joins[0].Detail);

        // The other direction, and a key of two columns written whole.
        items = await CompleteAsync("SELECT * FROM Orders o JOIN OrderLines l ON |", new KeyCatalog());
        Assert.Equal("l.OrderId = o.Id AND l.Region = o.Region", items[0].Label);

        // A guessed link to the same columns as a key is not offered twice.
        Assert.Single(items, static i => i.Label.StartsWith("l.OrderId = o.Id", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_self_join_offers_both_directions_of_its_key()
    {
        var items = await CompleteAsync("SELECT * FROM Employees e JOIN Employees m ON |", new KeyCatalog());
        var joins = items.Where(static i => i.Kind == CompletionItemKind.Snippet).Select(static i => i.Label).ToList();
        Assert.Contains("m.ManagerId = e.Id", joins);
        Assert.Contains("m.Id = e.ManagerId", joins);
    }

    [Fact]
    public async Task Without_readable_keys_the_guesses_remain()
    {
        var items = await CompleteAsync("SELECT *\nFROM Persons p\n    INNER JOIN Cards c on |", new KeyCatalog { Fails = true });
        Assert.Equal("c.PersonId = p.Id", items[0].Label);
    }

    private static async Task<List<CompletionItem>> CompleteAsync(string sqlWithCaret, IMetadataProvider? catalog = null)
    {
        var offset = sqlWithCaret.IndexOf('|', StringComparison.Ordinal);
        var sql = sqlWithCaret.Remove(offset, 1);
        return [.. await Service.GetCompletionsAsync(new SqlDocument(sql, catalog ?? new JoinCatalog()), offset, TestContext.Current.CancellationToken)];
    }

    /// <summary>The join catalog plus Customers, Orders, OrderLines and Employees, with the foreign keys declared between them.</summary>
    private sealed class KeyCatalog : IMetadataProvider, IForeignKeyMetadataProvider
    {
        private static readonly ForeignKeyInfo[] Keys =
        [
            new("FK_Orders_Customers", new(null, "dbo", "Orders"), ["BuyerRef"], new(null, "dbo", "Customers"), ["Id"]),
            new("FK_Lines_Orders", new(null, "dbo", "OrderLines"), ["OrderId", "Region"], new(null, "dbo", "Orders"), ["Id", "Region"]),
            new("FK_Employees_Manager", new(null, "dbo", "Employees"), ["ManagerId"], new(null, "dbo", "Employees"), ["Id"]),
        ];

        private readonly JoinCatalog _inner = new();

        public bool Fails { get; init; }

        public IAsyncEnumerable<DatabaseObject> GetObjectsAsync(DatabaseObject? parent, DatabaseObjectKinds kinds, CancellationToken cancellationToken) =>
            _inner.GetObjectsAsync(parent, kinds, cancellationToken);

        public Task<IReadOnlyList<ColumnInfo>> GetColumnsAsync(DatabaseObjectName tableOrView, CancellationToken cancellationToken) =>
            tableOrView.Name.ToUpperInvariant() switch
            {
                "CUSTOMERS" => Task.FromResult<IReadOnlyList<ColumnInfo>>([new("Id", "int", false, 1, true), new("Name", "nvarchar(80)", false, 2)]),
                "ORDERS" => Task.FromResult<IReadOnlyList<ColumnInfo>>(
                    [new("Id", "int", false, 1, true), new("Region", "char(2)", false, 2, true), new("BuyerRef", "int", false, 3)]),
                "ORDERLINES" => Task.FromResult<IReadOnlyList<ColumnInfo>>(
                    [new("LineNo", "int", false, 1, true), new("OrderId", "int", false, 2), new("Region", "char(2)", false, 3)]),
                "EMPLOYEES" => Task.FromResult<IReadOnlyList<ColumnInfo>>([new("Id", "int", false, 1, true), new("ManagerId", "int", true, 2)]),
                _ => _inner.GetColumnsAsync(tableOrView, cancellationToken),
            };

        public Task<string?> GetDefinitionAsync(DatabaseObject target, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<IReadOnlyList<ForeignKeyInfo>> GetForeignKeysAsync(DatabaseObjectName table, CancellationToken cancellationToken) =>
            Fails
                ? throw new InvalidOperationException("permission denied")
                : Task.FromResult<IReadOnlyList<ForeignKeyInfo>>(
                    [.. Keys.Where(k => k.Table.Name.Equals(table.Name, StringComparison.OrdinalIgnoreCase) || k.ReferencedTable.Name.Equals(table.Name, StringComparison.OrdinalIgnoreCase))]);
    }

    /// <summary>dbo: Persons, Cards (a person's cards), Payments (of a card and a person).</summary>
    private sealed class JoinCatalog : IMetadataProvider
    {
        public async IAsyncEnumerable<DatabaseObject> GetObjectsAsync(
            DatabaseObject? parent, DatabaseObjectKinds kinds, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            if (parent is { Kind: DatabaseObjectKinds.Schema } && kinds.HasFlag(DatabaseObjectKinds.Table))
            {
                foreach (var name in (string[])["Persons", "Cards", "Payments"])
                {
                    yield return new(new(null, "dbo", name), DatabaseObjectKinds.Table);
                }
            }
        }

        public Task<IReadOnlyList<ColumnInfo>> GetColumnsAsync(DatabaseObjectName tableOrView, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ColumnInfo>>(tableOrView.Name.ToUpperInvariant() switch
            {
                "PERSONS" =>
                [
                    new("Id", "int", false, 1, true), new("NationalId", "nvarchar(11)", false, 2), new("Status", "char(1)", false, 3),
                    new("CreatedAt", "datetime2(7)", false, 4),
                ],
                "CARDS" =>
                [
                    new("Id", "int", false, 1, true), new("PersonId", "int", false, 2), new("NationalId", "nvarchar(11)", false, 3),
                    new("Status", "char(1)", false, 4), new("CreatedAt", "datetime2(7)", false, 5),
                ],
                "PAYMENTS" =>
                [
                    new("Id", "bigint", false, 1, true), new("CardId", "int", false, 2), new("PersonId", "int", false, 3),
                    new("Amount", "decimal(12,2)", false, 4),
                ],
                _ => [],
            });

        public Task<string?> GetDefinitionAsync(DatabaseObject target, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }
}
