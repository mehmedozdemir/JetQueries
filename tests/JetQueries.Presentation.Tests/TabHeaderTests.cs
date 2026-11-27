using System.Globalization;
using JetQueries.Core.Connections;
using JetQueries.Presentation.ViewModels;

namespace JetQueries.Presentation.Tests;

/// <summary>A query tab's name says its connection; its card says where the connection points.</summary>
public sealed class TabHeaderTests
{
    public TabHeaderTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
    }

    private static QueryDocumentViewModel Query(TestEnvironment env, string title = "Sorgu 3")
    {
        var query = new QueryDocumentViewModel(title, env.Manager, env.Metadata, env.History, env.Jobs, env.Dialogs, env.Ui);
        query.MarkClean();
        return query;
    }

    [Fact]
    public async Task An_unsaved_query_is_named_after_its_connection()
    {
        await using var env = new TestEnvironment();
        var query = Query(env);
        Assert.Equal("Sorgu 3", query.HeaderText);

        var definition = await env.OpenAsync(TestEnvironment.Definition("Kartlar"));
        query = Query(env);
        query.SelectSession(definition.Id);
        Assert.Equal("Kartlar · Sorgu 3", query.HeaderText);

        query.IsDirty = true;
        Assert.Equal("Kartlar · Sorgu 3 *", query.HeaderText);

        // A file or a named query keeps its own name.
        query.FilePath = @"C:\sql\kartlar.sql";
        query.Title = "kartlar.sql";
        Assert.Equal("kartlar.sql *", query.HeaderText);
        Assert.Equal("Aylık rapor", Query(env, "Aylık rapor").HeaderText);
        Assert.Equal(3, QueryDocumentViewModel.NumberOfTitle("Sorgu 3"));
        Assert.Equal(0, QueryDocumentViewModel.NumberOfTitle("Sorgu x"));
    }

    [Fact]
    public async Task The_card_lists_the_connection_without_secrets()
    {
        await using var env = new TestEnvironment();
        Assert.Equal([new TabDetail("Bağlantı", "Bağlı değil")], Query(env).Details);

        var definition = await env.OpenAsync(TestEnvironment.Definition("Kartlar", environment: ConnectionEnvironment.Production) with { IsReadOnly = true });
        var query = Query(env);
        query.SelectedSession = null;
        var changed = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        query.PropertyChanged += (_, e) => changed.Enqueue(e.PropertyName);
        query.SelectSession(definition.Id);

        Assert.Contains(nameof(QueryDocumentViewModel.Details), changed);
        Assert.Contains(nameof(QueryDocumentViewModel.HeaderText), changed);
        var rows = query.Details.ToDictionary(static r => r.Label, static r => r.Value);
        Assert.Equal("Kartlar", rows["Bağlantı"]);
        Assert.Equal("SQL Server", rows["Veritabanı türü"]);
        Assert.Equal("sql01", rows["Sunucu"]);
        Assert.Equal("app", rows["Kullanıcı"]);
        Assert.Equal("ÜRETİM", query.EnvironmentName);
        Assert.Equal("Salt okunur", rows["Erişim"]);

        // Choices (authentication) and the saved database setting are not repeated; nothing secret is listed.
        Assert.DoesNotContain("Kimlik doğrulama", rows.Keys);
        Assert.DoesNotContain("Veritabanı", rows.Keys);
        Assert.DoesNotContain(rows.Values, static v => v.Contains("password", StringComparison.OrdinalIgnoreCase));
    }
}
