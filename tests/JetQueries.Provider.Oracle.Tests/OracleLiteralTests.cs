namespace JetQueries.Provider.Oracle.Tests;

/// <summary>Values as literals of the dialect, for the script shown before saving rows.</summary>
public sealed class OracleLiteralTests
{
    [Fact]
    public void Values_are_written_as_literals_of_the_dialect()
    {
        var provider = new OracleProvider();

        Assert.Equal("NULL", provider.Literal(null));
        Assert.Equal("'O''Brien'", provider.Literal("O'Brien"));
        Assert.Equal("0", provider.Literal(false));
        Assert.Equal("1.5", provider.Literal(1.5d));
        Assert.Equal("TIMESTAMP '2026-12-17 09:30:15'", provider.Literal(new DateTime(2026, 12, 17, 9, 30, 15, DateTimeKind.Unspecified)));
        Assert.Equal("TIMESTAMP '2026-12-17 09:30:15 +03:00'", provider.Literal(new DateTimeOffset(2026, 12, 17, 9, 30, 15, TimeSpan.FromHours(3))));
        Assert.Equal("DATE '2026-12-17'", provider.Literal(new DateOnly(2026, 12, 17)));
        Assert.Equal("HEXTORAW('CAFE')", provider.Literal(new byte[] { 0xCA, 0xFE }));
    }
}
