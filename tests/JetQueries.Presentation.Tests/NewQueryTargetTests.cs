using JetQueries.Core.Connections;

namespace JetQueries.Presentation.Tests;

/// <summary>"New query" opens on the connection selected in the explorer, whatever is selected under it.</summary>
public sealed class NewQueryTargetTests
{
    private static DocumentsViewModel Wire(TestEnvironment env, ConnectionsViewModel connections)
    {
        // As the main window does.
        var documents = env.Documents();
        connections.NewQueryRequested += (_, request) => _ = documents.OpenAsync(request);
        documents.OpenOnExplorerSelection = connections.OpenQueryOnSelection;
        return documents;
    }

    private static async Task<ConnectionsViewModel> TwoConnectionsAsync(TestEnvironment env)
    {
        foreach (var name in new[] { "Cards", "Logs" })
        {
            var definition = TestEnvironment.Definition(name);
            await env.Store.SaveAsync(definition, TestContext.Current.CancellationToken);
            await env.Credentials.SetPasswordAsync(definition.Id, "stored", TestContext.Current.CancellationToken);
        }

        var connections = env.Connections();
        await connections.LoadAsync();
        return connections;
    }

    private static ConnectionNodeViewModel Node(ConnectionsViewModel connections, string name) =>
        connections.Roots.OfType<ConnectionNodeViewModel>().Single(n => n.Name == name);

    [Fact]
    public async Task A_connection_opened_after_it_was_selected_gets_the_new_query()
    {
        await using var env = new TestEnvironment();
        var connections = await TwoConnectionsAsync(env);
        var documents = Wire(env, connections);

        // Cards is open and was used first; Logs is selected, then connected: the selection does not change any more.
        connections.Selected = Node(connections, "Cards");
        await connections.ToggleConnectionCommand.ExecuteAsync(null);
        connections.Selected = Node(connections, "Logs");
        await connections.ToggleConnectionCommand.ExecuteAsync(null);

        documents.NewQueryCommand.Execute(null);
        Assert.Equal("Logs", documents.Selected!.SelectedSession!.Name);
    }

    [Fact]
    public async Task A_closed_connection_is_opened_and_the_tab_waits_for_it()
    {
        await using var env = new TestEnvironment();
        var connections = await TwoConnectionsAsync(env);
        var documents = Wire(env, connections);
        connections.Selected = Node(connections, "Cards");
        await connections.ToggleConnectionCommand.ExecuteAsync(null);

        var logs = Node(connections, "Logs");
        connections.Selected = logs;
        documents.NewQueryCommand.Execute(null);
        var query = documents.Selected!;
        for (var i = 0; i < 500 && (!logs.IsConnected || query.SelectedSession is null); i++)
        {
            Assert.NotEqual("Cards", query.SelectedSession?.Name);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(logs.IsConnected, logs.Error);
        Assert.Equal("Logs", query.SelectedSession!.Name);
        Assert.Equal(2, documents.Documents.Count);
    }

    [Fact]
    public async Task A_column_gives_its_connection_and_database()
    {
        await using var env = new TestEnvironment();
        var (connections, node) = await TestEnvironment.ConnectAsync(env);
        NewQueryRequest? asked = null;
        connections.NewQueryRequested += (_, request) => asked = request;

        var database = (DatabaseObjectNodeViewModel)node.Children.First(static c => c.Name == "Cards");
        await TestEnvironment.ExpandAsync(database);
        var schema = (DatabaseObjectNodeViewModel)database.Children.First(static c => c.Name == "dbo");
        await TestEnvironment.ExpandAsync(schema);
        var tables = (LazyNodeViewModel)schema.Children.First();
        await TestEnvironment.ExpandAsync(tables);
        var table = (DatabaseObjectNodeViewModel)tables.Children.First();
        await TestEnvironment.ExpandAsync(table);
        connections.Selected = table.Children.OfType<ColumnNodeViewModel>().First();

        Assert.True(connections.OpenQueryOnSelection());
        Assert.Equal(new NewQueryRequest(node.Definition.Id, "Cards"), asked);

        // A folder or nothing has no connection: the caller's own choice applies.
        connections.Selected = null;
        Assert.False(connections.OpenQueryOnSelection());
        connections.Selected = new FolderNodeViewModel("Customer", "Customer");
        Assert.False(connections.OpenQueryOnSelection());
    }

    [Fact]
    public async Task A_past_run_waits_for_its_own_connection_instead_of_opening_on_another()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Logs"));
        var closed = Guid.NewGuid();
        await env.History.AddAsync(TestEnvironment.HistoryEntry("DELETE FROM cards") with { ConnectionId = closed }, TestContext.Current.CancellationToken);
        var documents = env.Documents();
        var panel = env.HistoryPanel(documents);
        await panel.LoadAsync();

        panel.Selected = panel.Entries[0];
        panel.OpenSelectedCommand.Execute(null);
        Assert.Equal("DELETE FROM cards", documents.Selected!.Text);
        Assert.Null(documents.Selected.SelectedSession);
        Assert.Equal(closed, documents.Selected.PendingConnectionId);
    }
}
