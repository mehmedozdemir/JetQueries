using JetQueries.Sdk;

namespace JetQueries.Presentation.Tests;

/// <summary>An alias, and in a query WITH (NOLOCK), after a table chosen in FROM or JOIN.</summary>
public sealed class TableSnippetTests
{
    private const string NoLock = "WITH (NOLOCK)";

    // "|" marks where the chosen table's name starts; the table ends the text unless "^" marks its end.
    private static (string? Text, string Result) Apply(string sql, string table, bool alias = true, string? hint = NoLock, CompletionItemKind kind = CompletionItemKind.Table)
    {
        var start = sql.IndexOf('|', StringComparison.Ordinal);
        var text = sql.Remove(start, 1);
        var end = text.IndexOf('^', StringComparison.Ordinal);
        text = end < 0 ? text : text.Remove(end, 1);
        end = end < 0 ? text.Length : end;
        var suffix = TableSnippet.After(text, start, end, new CompletionItem(table, kind, new TextSpan(start, end - start)), alias, hint);
        if (suffix is { } s)
        {
            Assert.Equal(s.Text.Length, s.Caret);
        }

        return (suffix?.Text, suffix is { } x ? text.Insert(end, x.Text) : text);
    }

    [Theory]
    [InlineData("SELECT * FROM |SalesOrderHeader", "SalesOrderHeader", " soh WITH (NOLOCK)")]
    [InlineData("SELECT * FROM dbo.|Customers", "Customers", " c WITH (NOLOCK)")]
    [InlineData("SELECT * FROM Sales.dbo.|order_items", "order_items", " oi WITH (NOLOCK)")]
    [InlineData("SELECT * FROM Cards c\nINNER JOIN |CardTransactions", "CardTransactions", " ct WITH (NOLOCK)")]
    [InlineData("SELECT * FROM Cards c LEFT JOIN |Customers", "Customers", " c1 WITH (NOLOCK)")]
    [InlineData("SELECT * FROM A a, |B_Table", "B_Table", " bt WITH (NOLOCK)")]
    [InlineData("SELECT * FROM |XMLDocuments", "XMLDocuments", " xd WITH (NOLOCK)")]
    [InlineData("SELECT * FROM |Order_Number", "Order_Number", " orn WITH (NOLOCK)")]
    [InlineData("INSERT INTO T (a) SELECT a FROM |Source", "Source", " s WITH (NOLOCK)")]
    [InlineData("UPDATE t SET x = (SELECT MAX(y) FROM |Prices", "Prices", " p WITH (NOLOCK)")]
    [InlineData("select * from |[Customer Accounts]", "Customer Accounts", " ca WITH (NOLOCK)")]
    public void A_table_in_a_query_gets_an_alias_and_the_hint(string sql, string table, string expected) =>
        Assert.Equal(expected, Apply(sql, table).Text);

    [Theory]
    [InlineData("UPDATE c SET Name = 'x' FROM |Customers", " c1")]
    [InlineData("DELETE x FROM |Orders", " o")]
    public void Update_and_delete_sources_get_an_alias_but_no_hint(string sql, string expected) =>
        Assert.Equal(expected, Apply(sql, sql[(sql.IndexOf('|', StringComparison.Ordinal) + 1)..]).Text);

    [Theory]
    [InlineData("INSERT INTO |Orders")]
    [InlineData("UPDATE |Orders")]
    [InlineData("DELETE FROM |Orders")]
    [InlineData("SELECT * FROM Orders WHERE Id IN |Orders")]
    [InlineData("EXEC |Orders")]
    [InlineData("SELECT * FROM |Ord^ o WHERE 1 = 1")]
    [InlineData("SELECT * FROM |Ord^ WITH (NOLOCK)")]
    public void Elsewhere_nothing_is_added(string sql) =>
        Assert.Null(Apply(sql, "Orders").Text);

    [Fact]
    public void A_table_replaced_before_the_end_of_the_line_keeps_the_rest()
    {
        var (text, result) = Apply("SELECT * FROM |Ord^\nWHERE 1 = 1", "Orders");
        Assert.Equal(" o WITH (NOLOCK)", text);
        Assert.Equal("SELECT * FROM Orders o WITH (NOLOCK)\nWHERE 1 = 1", result.Replace("Ord o", "Orders o", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_part_can_be_turned_off()
    {
        Assert.Equal(" c", Apply("SELECT * FROM |Customers", "Customers", hint: null).Text);
        Assert.Equal(" WITH (NOLOCK)", Apply("SELECT * FROM |Customers", "Customers", alias: false).Text);
        Assert.Null(Apply("SELECT * FROM |Customers", "Customers", alias: false, hint: null).Text);
    }

    [Fact]
    public void Views_get_one_too_but_not_columns()
    {
        Assert.Equal(" vac WITH (NOLOCK)", Apply("SELECT * FROM |vActiveCards", "vActiveCards", kind: CompletionItemKind.View).Text);
        Assert.Null(Apply("SELECT * FROM |Customers", "Customers", kind: CompletionItemKind.Column).Text);
    }

    [Fact]
    public void Aliases_used_in_another_statement_do_not_count()
    {
        Assert.Equal(" c WITH (NOLOCK)", Apply("SELECT * FROM Cards c;\nSELECT * FROM |Customers", "Customers").Text);
        Assert.Equal(" c WITH (NOLOCK)", Apply("SELECT * FROM Cards c\n\nSELECT * FROM |Customers", "Customers").Text);
    }

    [Fact]
    public void An_alias_taken_later_in_the_statement_is_avoided() =>
        Assert.Equal(" c1 WITH (NOLOCK)", Apply("SELECT c.Id FROM |^\nJOIN Cards c ON 1 = 1", "Customers").Text);

    [Theory]
    [InlineData("Customers", "c")]
    [InlineData("CUSTOMERS", "c")]
    [InlineData("ORDER_ITEMS", "oi")]
    [InlineData("SalesOrderHeader", "soh")]
    [InlineData("tbl2Orders", "tbo")]
    [InlineData("Müşteri_Hesap", "mh")]
    [InlineData("123", "t")]
    [InlineData("On", "o")]
    [InlineData("Order_Number", "orn")]
    public void Alias_of_a_name(string name, string expected) =>
        Assert.Equal(expected, TableSnippet.AliasFor(name, new HashSet<string>()));
}
