using System.Globalization;
using JetQueries.Sdk;

namespace JetQueries.Presentation.Tests;

/// <summary>The hover card's pin: a table's structure stays in the query's side panel, columns first.</summary>
public sealed class PinnedStructureTests
{
    public PinnedStructureTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    }

    private static readonly DatabaseObject Cards = new(new DatabaseObjectName(null, "dbo", "Cards"), DatabaseObjectKinds.Table);
    private static readonly DatabaseObject Orders = new(new DatabaseObjectName(null, "dbo", "Orders"), DatabaseObjectKinds.Table);

    [Fact]
    public async Task A_pinned_table_lists_all_its_columns_with_keys_and_their_targets()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        env.Provider.ForeignKeysOf = static table => table.Name == "Cards"
            ? [new ForeignKeyInfo("FK_Cards_Customers", new(null, "dbo", "Cards"), ["CardNo"], new(null, "dbo", "Customers"), ["No"])]
            : [];
        var query = env.Query();
        Assert.False(query.HasPinnedStructures);

        await query.PinStructureAsync(Cards);

        Assert.True(query.HasPinnedStructures);
        var pinned = Assert.Single(query.PinnedStructures);
        Assert.Equal("dbo.Cards", pinned.Title);
        Assert.Equal("Table", pinned.Kind);
        Assert.Equal("3 columns", pinned.CountText);
        Assert.Equal(
            [("Id", "bigint NOT NULL", true, null), ("CardNo", "varchar(19) NOT NULL", false, "dbo.Customers.No"), ("Balance", "decimal(12,2)", false, null)],
            pinned.Columns.Select(static c => (c.Name, c.TypeText, c.IsPrimaryKey, c.References)));

        pinned.Filter = "dec";
        Assert.Equal(["Balance"], pinned.VisibleColumns.Select(static c => c.Name));
        pinned.Filter = "card";
        Assert.Equal(["CardNo"], pinned.VisibleColumns.Select(static c => c.Name));
        pinned.Filter = string.Empty;
        Assert.Equal(3, pinned.VisibleColumns.Count);
    }

    [Fact]
    public async Task Pinning_again_brings_a_table_to_the_top_and_unpinning_closes_the_panel()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        var query = env.Query();
        await query.PinStructureAsync(Cards);
        await query.PinStructureAsync(Orders);
        Assert.Equal(["dbo.Orders", "dbo.Cards"], query.PinnedStructures.Select(static p => p.Title));

        query.PinnedStructures[1].IsExpanded = false;
        await query.PinStructureAsync(Cards);
        Assert.Equal(["dbo.Cards", "dbo.Orders"], query.PinnedStructures.Select(static p => p.Title));
        Assert.True(query.PinnedStructures[0].IsExpanded);

        query.UnpinStructureCommand.Execute(query.PinnedStructures[0]);
        Assert.Equal(["dbo.Orders"], query.PinnedStructures.Select(static p => p.Title));
        query.UnpinAllStructuresCommand.Execute(null);
        Assert.False(query.HasPinnedStructures);
    }

    [Fact]
    public async Task The_pin_opens_details_and_the_panel_is_let_go_with_its_connection()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        var query = env.Query();
        await query.PinStructureAsync(Cards);
        ObjectDetailsRequest? opened = null;
        query.DetailsRequested += (_, request) => opened = request;

        query.OpenStructureDetailsCommand.Execute(query.PinnedStructures[0]);
        Assert.Equal(Cards, opened?.Target);

        query.SelectedSession = null;
        Assert.False(query.HasPinnedStructures);
    }

    [Fact]
    public async Task The_panel_opens_at_once_with_the_cards_columns_while_the_database_is_busy()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        var query = env.Query();
        env.Provider.MetadataGate = new TaskCompletionSource();

        var pinning = query.PinStructureAsync(Cards, [new ColumnInfo("Id", "bigint", false, 1, true)]);

        // Shown before anything was read: the card's columns, marked as loading.
        var pinned = Assert.Single(query.PinnedStructures);
        Assert.True(query.HasPinnedStructures);
        Assert.True(pinned.IsLoading);
        Assert.Equal(["Id"], pinned.VisibleColumns.Select(static c => c.Name));

        env.Provider.MetadataGate.SetResult();
        await pinning;
        Assert.False(pinned.IsLoading);
        Assert.Null(pinned.Error);
        Assert.Equal(["Id", "CardNo", "Balance"], pinned.VisibleColumns.Select(static c => c.Name));
        Assert.Equal("3 columns", pinned.CountText);
    }

    [Fact]
    public async Task A_structure_that_cannot_be_read_says_why_in_the_panel()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        var query = env.Query();
        env.Provider.MetadataError = "The server is not reachable.";

        await query.PinStructureAsync(Cards);

        var pinned = Assert.Single(query.PinnedStructures);
        Assert.False(pinned.IsLoading);
        Assert.Contains("not reachable", pinned.Error, StringComparison.Ordinal);
    }
}
