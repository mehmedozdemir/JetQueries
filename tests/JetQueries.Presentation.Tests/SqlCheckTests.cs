using System.Globalization;
using JetQueries.Provider.SqlServer;
using JetQueries.Sdk;

namespace JetQueries.Presentation.Tests;

/// <summary>"Check SQL" (SSMS's Parse, Ctrl+F5): the syntax here first, then the server, and nothing is run.</summary>
public sealed class SqlCheckTests
{
    public SqlCheckTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    }

    [Fact]
    public async Task A_valid_query_is_checked_on_the_server_and_never_run()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        env.Provider.LanguageService = new SqlServerProvider().LanguageService;
        var query = env.Query();
        query.Text = "SELECT Id FROM dbo.Cards WHERE Status = :status";

        await query.CheckCommand.ExecuteAsync(null);

        Assert.Empty(env.Provider.Executed);
        Assert.Equal(["SELECT Id FROM dbo.Cards WHERE Status = @status | status=NULL"], env.Provider.Validated);
        var line = Assert.Single(query.Messages.Lines);
        Assert.False(line.IsError);
        Assert.Equal("No errors: the server checked 1 statement(s) without running them.", line.Text);
        Assert.Equal("Check · no errors", query.Status);
        Assert.False(query.IsRunning);
    }

    [Fact]
    public async Task Server_errors_point_at_the_editor_lines_of_the_selection()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        env.Provider.Validation = static _ => new SqlValidationResult(true, [new SqlValidationIssue("Invalid column name 'Numara'.", 2)]);
        var query = env.Query();
        query.Text = "-- notes\nSELECT 1;\nSELECT Id\nFROM dbo.Cards WHERE Numara = 1";
        query.SelectedText = "SELECT Id\nFROM dbo.Cards WHERE Numara = 1";
        query.SelectionLine = 3;

        await query.CheckCommand.ExecuteAsync(null);

        Assert.Equal(["SELECT Id\nFROM dbo.Cards WHERE Numara = 1"], env.Provider.Validated);
        var line = Assert.Single(query.Messages.Lines);
        Assert.True(line.IsError);
        Assert.Equal("Line 4: Invalid column name 'Numara'.", line.Text);
        Assert.Equal("Check · 1 error(s)", query.Status);
    }

    [Fact]
    public async Task A_syntax_error_is_reported_without_asking_the_server()
    {
        await using var env = new TestEnvironment();
        await env.OpenAsync(TestEnvironment.Definition("Cards"));
        env.Provider.LanguageService = new SqlServerProvider().LanguageService;
        var query = env.Query();
        query.Text = "SELECT 1\nSELEC Id FROM dbo.Cards";

        await query.CheckCommand.ExecuteAsync(null);

        Assert.Empty(env.Provider.Validated);
        Assert.Empty(env.Provider.Executed);
        var line = Assert.Single(query.Messages.Lines);
        Assert.True(line.IsError);
        Assert.StartsWith("Line 2: ", line.Text, StringComparison.Ordinal);
    }
}
