using System.Globalization;
using JetQueries.Core.Connections;
using JetQueries.Sdk;

namespace JetQueries.Presentation.Tests;

/// <summary>What must not lose the user's work or send it to another server without a word.</summary>
public sealed class DataLossGuardTests
{
    public DataLossGuardTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task A_tab_whose_connection_closes_waits_for_it_and_never_moves_to_production()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards PROD", environment: ConnectionEnvironment.Production));
        var definition = TestEnvironment.Definition("Cards TEST");
        await env.OpenAsync(definition);
        var documents = env.Documents();
        var query = documents.Selected!;
        query.SelectSession(definition.Id);
        await Until(() => query.SelectedDatabase == "Cards");
        query.SelectedDatabase = "master";
        await Until(() => env.Provider.Executed.Count == 0 && query.SelectedDatabase == "master");

        await env.Manager.CloseAsync(definition.Id);
        Assert.Null(query.SelectedSession);
        Assert.Equal(definition.Id, query.PendingConnectionId);
        Assert.Equal(["Cards PROD"], query.Sessions.Select(static s => s.Name));
        Assert.Equal("Cards TEST is disconnected; the tab waits for it.", query.Status);
        Assert.False(query.RunCommand.CanExecute(null));

        // Open again: the tab is back on it, in the database it was in.
        await env.Manager.OpenAsync(definition, "pw", TestContext.Current.CancellationToken);
        Assert.Equal("Cards TEST", query.SelectedSession!.Name);
        await Until(() => query.SelectedDatabase == "master");
    }

    [Fact]
    public async Task Another_connection_opening_leaves_the_tab_and_its_transaction_alone()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        var documents = env.Documents();
        var query = documents.Selected!;
        await Until(() => query.SupportsTransactions);
        await query.ToggleAutoCommitCommand.ExecuteAsync(null);
        query.Text = "UPDATE dbo.Cards SET Balance = 0 WHERE Id = 1";
        await query.RunCommand.ExecuteAsync(null);
        var changes = 0;
        query.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(query.SelectedSession) ? 1 : 0;

        var other = TestEnvironment.Definition("Billing");
        await env.OpenAsync(other);
        await env.Manager.CloseAsync(other.Id);

        Assert.Equal(0, changes);
        Assert.Equal("Cards", query.SelectedSession!.Name);
        Assert.True(query.HasOpenTransaction);
    }

    [Theory]
    [InlineData(TransactionChoice.Cancel, true, "begin")]
    [InlineData(TransactionChoice.Commit, false, "commit")]
    [InlineData(TransactionChoice.Rollback, false, "rollback")]
    public async Task Disconnecting_asks_about_an_open_transaction(TransactionChoice choice, bool stays, string last)
    {
        await using var env = new TestEnvironment();
        var (connections, node) = await TestEnvironment.ConnectAsync(env);
        var documents = env.Documents();
        connections.ClosingConnections = documents.ResolveOpenTransactionsAsync;
        var query = documents.Selected!;
        await Until(() => query.SupportsTransactions);
        await query.ToggleAutoCommitCommand.ExecuteAsync(null);
        query.Text = "DELETE FROM dbo.Cards WHERE Id = 3";
        await query.RunCommand.ExecuteAsync(null);
        Assert.True(query.HasOpenTransaction);

        env.Dialogs.TransactionChoice = choice;
        await connections.ToggleConnectionCommand.ExecuteAsync(null);

        Assert.Single(env.Dialogs.Asked, static a => a.StartsWith("transaction:", StringComparison.Ordinal));
        Assert.Equal(stays, node.IsConnected);
        Assert.Equal(stays, query.HasOpenTransaction);
        Assert.Equal(last, env.Provider.TransactionLog[stays ? ^1 : 1]);
    }

    [Fact]
    public async Task Results_stay_when_the_production_question_is_answered_no()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards PROD", environment: ConnectionEnvironment.Production));
        var query = env.Query();
        query.Text = "SELECT * FROM dbo.Cards";
        await query.RunCommand.ExecuteAsync(null);
        var result = query.Tabs[0];

        env.Dialogs.Confirm = false;
        query.Text = "DELETE FROM dbo.Cards";
        await query.RunCommand.ExecuteAsync(null);
        Assert.Same(result, query.Tabs[0]);
        Assert.Equal(2, query.Tabs.Count);

        env.Dialogs.Confirm = true;
        await query.RunCommand.ExecuteAsync(null);
        Assert.DoesNotContain(result, query.Tabs);
    }

    [Fact]
    public async Task Results_stay_when_a_read_only_connection_refuses_the_text()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards") with { IsReadOnly = true });
        var query = env.Query();
        query.Text = "SELECT * FROM dbo.Cards";
        await query.RunCommand.ExecuteAsync(null);
        var result = query.Tabs[0];

        query.Text = "DELETE FROM dbo.Cards WHERE Id = 1";
        await query.RunCommand.ExecuteAsync(null);
        Assert.Same(result, query.Tabs[0]);
        Assert.Same(query.Messages, query.SelectedTab);
        Assert.Contains(query.Messages.Lines, static l => l.IsError);
    }

    [Fact]
    public async Task A_connection_set_to_manual_commit_starts_its_tabs_so()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards PROD", environment: ConnectionEnvironment.Production) with { ManualCommit = true });
        var query = env.Query();
        await Until(() => query.SupportsTransactions);
        Assert.False(query.AutoCommit);

        query.Text = "UPDATE dbo.Cards SET Balance = 0 WHERE Id = 1";
        await query.RunCommand.ExecuteAsync(null);
        Assert.Equal(["begin"], env.Provider.TransactionLog);
        Assert.True(query.HasOpenTransaction);
    }

    [Fact]
    public async Task A_lost_connection_is_said_and_opened_again_without_running_anything()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        var query = env.Query();
        await Until(() => query.SupportsTransactions && query.SelectedDatabase == "Cards");
        query.SelectedDatabase = "master";
        await query.ToggleAutoCommitCommand.ExecuteAsync(null);
        query.Text = "UPDATE dbo.Cards SET Balance = 0 WHERE Id = 1";
        await query.RunCommand.ExecuteAsync(null);
        Assert.True(query.HasOpenTransaction);

        // An ordinary error is not a lost connection.
        var run = env.Provider.Execute;
        env.Provider.Execute = static (_, _) => throw new InvalidOperationException("Invalid column name");
        await query.RunCommand.ExecuteAsync(null);
        Assert.False(query.IsConnectionLost);

        env.Provider.Execute = static (_, _) => throw new System.IO.IOException("network name is no longer available");
        await query.RunCommand.ExecuteAsync(null);
        Assert.True(query.IsConnectionLost);
        Assert.True(query.ReconnectCommand.CanExecute(null));
        Assert.Equal("The connection to Cards was lost.", query.Status);
        Assert.Contains(query.Messages.Lines, static l => l.Text.StartsWith("The open transaction is gone", StringComparison.Ordinal));

        env.Provider.TransactionOpen = false;
        env.Provider.Execute = run;
        var (executed, opened) = (env.Provider.Executed.Count, env.Provider.OpenCount);
        await query.ReconnectCommand.ExecuteAsync(null);
        Assert.False(query.IsConnectionLost);
        Assert.Equal(opened + 1, env.Provider.OpenCount);
        Assert.Equal(executed, env.Provider.Executed.Count);
        Assert.Equal("master", query.SelectedDatabase);

        query.Text = "SELECT 1";
        await query.RunCommand.ExecuteAsync(null);
        Assert.Equal(2, query.Tabs.Count);
    }

    [Fact]
    public async Task A_new_production_connection_starts_in_manual_commit_and_a_saved_one_keeps_its_setting()
    {
        await using var env = new TestEnvironment();
        var production = TestEnvironment.Definition("Cards PROD", environment: ConnectionEnvironment.Production);
        ConnectionEditorViewModel Editor(ConnectionDefinition? existing) =>
            new(existing, [env.Provider], env.Store, env.Credentials, env.Manager, env.Jobs);

        var created = Editor(null);
        Assert.False(created.ManualCommit);
        created.SelectedEnvironment = created.Environments.Single(static e => e.Value == ConnectionEnvironment.Production);
        Assert.True(created.BuildDefinition().ManualCommit);

        Assert.False(Editor(production).BuildDefinition().ManualCommit);
        Assert.True(Editor(production with { ManualCommit = true }).BuildDefinition().ManualCommit);
    }
}
