using System.Globalization;
using System.Text;
using JetQueries.Core.Connections;
using JetQueries.Presentation.ViewModels;

namespace JetQueries.Presentation.Tests;

/// <summary>The change bar (yellow unsaved, green saved) and the editor's info and connection status bars.</summary>
public sealed class LineChangesTests
{
    private const LineChange N = LineChange.None, S = LineChange.Saved, U = LineChange.Unsaved;

    public LineChangesTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
    }

    [Fact]
    public void Lines_changed_since_the_save_are_unsaved_and_since_opening_saved()
    {
        const string Opened = "SELECT *\nFROM Cards\nWHERE Id = 1";

        // Nothing changed.
        Assert.Equal([N, N, N], LineChanges.Compute(Opened, Opened, Opened));

        // One line edited, one inserted: only they are marked.
        var edited = "SELECT *\nFROM Cards c\nJOIN Limits l ON l.CardId = c.Id\nWHERE Id = 1";
        Assert.Equal([N, U, U, N], LineChanges.Compute(Opened, Opened, edited));

        // Saved: the same lines turn green; a later edit is yellow again.
        Assert.Equal([N, S, S, N], LineChanges.Compute(Opened, edited, edited));
        Assert.Equal([N, S, S, U], LineChanges.Compute(Opened, edited, edited.Replace("Id = 1", "Id = 2", StringComparison.Ordinal)));

        // A new query: every typed line is unsaved, then saved; line endings do not matter.
        Assert.Equal([U, U], LineChanges.Compute(null, string.Empty, "SELECT 1\r\nGO"));
        Assert.Equal([S, S], LineChanges.Compute(null, "SELECT 1\nGO", "SELECT 1\r\nGO"));

        // Deleting lines marks nothing that is still there; separate edits stay separate.
        Assert.Equal([N, N], LineChanges.Compute(Opened, Opened, "SELECT *\nWHERE Id = 1"));
        Assert.Equal([U, N, U], LineChanges.Compute(Opened, Opened, "SELECT Id\nFROM Cards\nWHERE Id = 3"));
    }

    [Fact]
    public void A_middle_too_large_to_compare_counts_as_changed()
    {
        var before = string.Join('\n', Enumerable.Range(0, 1200).Select(static i => "a" + i.ToString(CultureInfo.InvariantCulture)));
        var after = string.Join('\n', Enumerable.Range(0, 1200).Select(static i => "b" + i.ToString(CultureInfo.InvariantCulture)));
        Assert.All(LineChanges.Compute(before, before, after), static c => Assert.Equal(U, c));
    }

    [Fact]
    public async Task The_query_tells_its_bars_what_to_show()
    {
        await using var env = new TestEnvironment();
        var query = env.Query();
        Assert.Equal("Açık bağlantı yok", query.ConnectionStatusText);
        Assert.Equal("UTF-8", query.EncodingText);
        Assert.Equal("CRLF", query.LineEndingText);
        Assert.Equal("00:00:00", query.ElapsedText);

        query.Text = "SELECT 1\nGO";
        Assert.Equal("LF", query.LineEndingText);
        query.FileEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        Assert.Equal("UTF-8 BOM", query.EncodingText);
        query.FileEncoding = Encoding.Unicode;
        Assert.Equal("UTF-16 LE", query.EncodingText);

        // Opened once, saved many times.
        query.MarkClean();
        query.Text = "SELECT 2";
        query.MarkClean();
        Assert.Equal("SELECT 1\nGO", query.OriginalText);
        Assert.Equal("SELECT 2", query.SavedText);

        var definition = await env.OpenAsync(TestEnvironment.Definition("Kartlar", environment: ConnectionEnvironment.Production));
        query.RefreshSessions();
        query.SelectSession(definition.Id);
        query.Status = string.Empty;
        Assert.Equal("Bağlandı.", query.ConnectionStatusText);
        Assert.Equal("sql01", query.ServerText);
        Assert.Equal("app", query.UserText);
        query.Status = "3 satır · 12 ms";
        Assert.Equal("3 satır · 12 ms", query.ConnectionStatusText);
    }
}
