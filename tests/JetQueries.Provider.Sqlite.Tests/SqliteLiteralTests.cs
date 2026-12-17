namespace JetQueries.Provider.Sqlite.Tests;

/// <summary>Values as literals of the dialect, for the script shown before saving rows.</summary>
public sealed class SqliteLiteralTests
{
    [Fact]
    public void Values_are_written_as_literals_of_the_dialect()
    {
        var provider = new SqliteProvider();

        Assert.Equal("NULL", provider.Literal(null));
        Assert.Equal("'O''Brien'", provider.Literal("O'Brien"));
        Assert.Equal("1", provider.Literal(true));
        Assert.Equal("'2026-12-17 09:30:15'", provider.Literal(new DateTime(2026, 12, 17, 9, 30, 15, DateTimeKind.Unspecified)));
        Assert.Equal("X'CAFE'", provider.Literal(new byte[] { 0xCA, 0xFE }));
    }
}
