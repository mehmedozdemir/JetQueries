namespace JetQueries.Provider.PostgreSql.Tests;

/// <summary>Values as literals of the dialect, for the script shown before saving rows.</summary>
public sealed class PostgreSqlLiteralTests
{
    [Fact]
    public void Values_are_written_as_literals_of_the_dialect()
    {
        var provider = new PostgreSqlProvider();

        Assert.Equal("NULL", provider.Literal(null));
        Assert.Equal("'O''Brien'", provider.Literal("O'Brien"));
        Assert.Equal("TRUE", provider.Literal(true));
        Assert.Equal("42", provider.Literal(42L));
        Assert.Equal("'2026-12-17T09:30:15'", provider.Literal(new DateTime(2026, 12, 17, 9, 30, 15, DateTimeKind.Unspecified)));
        Assert.Equal("'\\xCAFE'", provider.Literal(new byte[] { 0xCA, 0xFE }));
        Assert.Equal("'09:30:00'", provider.Literal(new TimeSpan(9, 30, 0)));
    }
}
