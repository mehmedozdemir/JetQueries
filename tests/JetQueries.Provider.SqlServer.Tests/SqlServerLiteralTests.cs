namespace JetQueries.Provider.SqlServer.Tests;

/// <summary>Values as literals of the dialect, for the script shown before saving rows.</summary>
public sealed class SqlServerLiteralTests
{
    [Fact]
    public void Values_are_written_as_literals_of_the_dialect()
    {
        var provider = new SqlServerProvider();

        Assert.Equal("NULL", provider.Literal(null));
        Assert.Equal("N'O''Brien'", provider.Literal("O'Brien"));
        Assert.Equal("1", provider.Literal(true));
        Assert.Equal("12.50", provider.Literal(12.50m));
        Assert.Equal("'2026-12-17T09:30:15'", provider.Literal(new DateTime(2026, 12, 17, 9, 30, 15, DateTimeKind.Unspecified)));
        Assert.Equal("'2026-12-17T09:30:15.120'", provider.Literal(new DateTime(2026, 12, 17, 9, 30, 15, 120, DateTimeKind.Unspecified)));
        Assert.Equal("'2026-12-17T09:30:15+03:00'", provider.Literal(new DateTimeOffset(2026, 12, 17, 9, 30, 15, TimeSpan.FromHours(3))));
        Assert.Equal("0xCAFE", provider.Literal(new byte[] { 0xCA, 0xFE }));
        Assert.Equal("N'6f9619ff-8b86-d011-b42d-00c04fc964ff'", provider.Literal(Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff")));
    }
}
