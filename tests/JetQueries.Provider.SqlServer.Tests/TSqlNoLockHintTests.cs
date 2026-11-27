using JetQueries.Sdk;

namespace JetQueries.Provider.SqlServer.Tests;

/// <summary>The no-lock hint the editor adds after a table chosen in a query.</summary>
public sealed class TSqlNoLockHintTests
{
    [Fact]
    public void Sql_server_offers_with_nolock() =>
        Assert.Equal("WITH (NOLOCK)", Assert.IsAssignableFrom<INoLockHintProvider>(new SqlServerProvider().LanguageService).NoLockHint);
}
