using JetQueries.Core.Metadata;
using JetQueries.Sdk;

namespace JetQueries.Presentation.Tests;

/// <summary>Foreign keys reach completion through the session's metadata, read once and again after "Refresh".</summary>
public sealed class ForeignKeyCacheTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Foreign_keys_are_read_once_and_again_after_a_refresh()
    {
        await using var env = new TestEnvironment();
        var definition = await env.OpenAsync(TestEnvironment.Definition("Kartlar"));
        var session = env.Manager.Sessions.Single(s => s.Definition.Id == definition.Id);
        var service = env.Metadata;
        var metadata = Assert.IsAssignableFrom<IForeignKeyMetadataProvider>(new SessionMetadataProvider(session, service));
        var cards = new DatabaseObjectName(null, "dbo", "Cards");

        var first = await metadata.GetForeignKeysAsync(cards, Token);
        var second = await metadata.GetForeignKeysAsync(cards, Token);

        Assert.Equal("FK_Orders_Cards", Assert.Single(first).Name);
        Assert.Same(first, second);
        Assert.Equal(1, Reads());

        await service.GetObjectsAsync(session, null, DatabaseObjectKinds.Schema, refresh: true, Token);
        await metadata.GetForeignKeysAsync(cards, Token);
        Assert.Equal(2, Reads());

        int Reads()
        {
            lock (env.Provider.MetadataCalls)
            {
                return env.Provider.MetadataCalls.Count(static c => c == "foreignKeys:Cards");
            }
        }
    }
}
