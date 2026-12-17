using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JetQueries.Presentation.Services;
using JetQueries.Presentation.Tests;
using JetQueries.Presentation.ViewModels;
using JetQueries.Sdk;
using JetQueries.Wpf.Editor;
using JetQueries.Wpf.Views;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>
/// NULL and the current time on a selection of cells, changed cells in the warning colour, the icon-only result
/// footer, the script shown before saving rows, and the editor's find and replace bar.
/// </summary>
[Collection(WpfUi.Name)]
public sealed class GridEditingAndFindTests
{
    private static readonly int[] Rows012 = [0, 1, 2];
    private static readonly int[] Rows12 = [1, 2];
    private static readonly string[] FooterButtons =
        ["RefreshButton", "FetchNextButton", "FetchAllButton", "CountButton", "ExportButton", "ValuePanelToggle", "AddRowButton", "DeleteRowButton", "RevertButton"];

    private static string Screenshots
    {
        get
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    [Fact]
    public async Task Null_and_now_fill_the_selected_cells_and_changed_cells_are_drawn_in_the_warning_colour()
    {
        var colours = await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            var set = new QueryResultSet(
                "Sonuç 1",
                [new ResultColumn("Id", "int", typeof(int)), new ResultColumn("CardNo", "nvarchar(20)", typeof(string)), new ResultColumn("Balance", "decimal(12,2)", typeof(decimal)),
                 new ResultColumn("UpdatedAt", "datetime2", typeof(DateTime))],
                null, null, new ImmediateDispatcher());
            set.AddRows([[1, "5200 0001", 10m, null], [2, "5200 0002", 20m, null], [3, "5200 0003", 30m, null], [4, "5200 0004", 40m, null]]);
            ColumnInfo[] columns =
            [
                new("Id", "int", false, 1, IsPrimaryKey: true), new("CardNo", "nvarchar(20)", false, 2), new("Balance", "decimal(12,2)", true, 3),
                new("UpdatedAt", "datetime2", true, 4),
            ];
            var editor = new ResultEditor(set, new DatabaseObjectName(null, "dbo", "Cards"), null, columns, [0], canInsert: true);
            set.Editor = editor;
            var view = new ResultGridView { DataContext = set };
            var window = new Window { Content = view, Width = 760, Height = 280, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            await EditorActionsTests.Idle();
            var grid = view.VirtualGrid;

            // Three rows of Balance: all NULL, not only the first.
            grid.Select(0, 2, 2, 2);
            Assert.Equal(3, view.SetNullSelected());
            Assert.All(Rows012, row => Assert.Null(set.GetValue(row, 2)));
            Assert.Equal(40m, set.GetValue(3, 2));

            // The current date and time on UpdatedAt and Balance: the date column takes it, the number one does not.
            var before = DateTime.Now.AddSeconds(-1);
            grid.Select(1, 2, 2, 3);
            Assert.Equal(2, view.SetNowSelected());
            Assert.All(Rows12, row => Assert.InRange(Assert.IsType<DateTime>(set.GetValue(row, 3)), before, DateTime.Now.AddSeconds(1)));
            Assert.Null(set.GetValue(1, 2));
            Assert.Equal(3, editor.ChangeCount);

            // A changed cell is tinted with the warning colour and has a bar on its left; an unchanged one is not.
            grid.MoveTo(3, 0);
            await EditorActionsTests.Idle();
            var path = Path.Combine(Screenshots, "wpf-result-modified-dark.png");
            var result = ResultGridViewTests.Capture(window, path);
            var warning = ((SolidColorBrush)Application.Current.FindResource("Brush.Warning")).Color;
            var bitmap = new BitmapImage(new Uri(path));
            // Five changed cells, each with a 3 px bar the height of a row in the solid colour.
            Assert.True(Count(bitmap, warning) >= 5 * 3 * 20, $"{Count(bitmap, warning)} pixels in the warning colour.");

            // The footer's buttons are icons; what they do is in their tooltips.
            foreach (var name in FooterButtons)
            {
                var button = (ButtonBase)view.FindName(name);
                Assert.Null(button.Content);
                Assert.False(string.IsNullOrWhiteSpace(button.ToolTip as string), name);
            }

            Assert.Contains("3", ((ButtonBase)view.FindName("SaveChangesButton")).ToolTip as string, StringComparison.Ordinal);
            window.Close();
            return result;
        });

        Assert.True(colours > 12, $"rendered only {colours} distinct colours.");
    }

    [Fact]
    public async Task The_script_to_save_is_shown_with_a_production_warning()
    {
        var colours = await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            var provider = new JetQueries.Provider.SqlServer.SqlServerProvider();
            var table = new DatabaseObjectName(null, "dbo", "Cards");
            var script = ResultEditor.Script(provider, table,
            [
                new RowChange(RowChangeKind.Update, ["CardNo", "UpdatedAt"], ["Müşteri İşlemleri", new DateTime(2026, 12, 17, 9, 30, 15, 120)], ["Id"], [1]),
                new RowChange(RowChangeKind.Update, ["Balance"], [null], ["Id"], [2]),
                new RowChange(RowChangeKind.Delete, [], [], ["Id"], [3]),
            ]);
            Assert.Equal(
                "UPDATE [dbo].[Cards]\nSET [CardNo] = N'Müşteri İşlemleri', [UpdatedAt] = '2026-12-17T09:30:15.120'\nWHERE [Id] = 1;\n" +
                "UPDATE [dbo].[Cards]\nSET [Balance] = NULL\nWHERE [Id] = 2;\n" +
                "DELETE FROM [dbo].[Cards]\nWHERE [Id] = 3;\n",
                script);

            var window = new RowChangesWindow(new RowChangesReview("Cards", "Kartlar — canlı", 3, script, IsProduction: true) { Language = provider.LanguageService })
            {
                Left = -20000,
                Top = 0,
                ShowActivated = false,
            };
            window.Show();
            await EditorActionsTests.Idle();
            Assert.Equal(script, window.Script);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)window.FindName("ProductionBanner")).Visibility);
            Assert.Equal("Kartlar — canlı bağlantısında Cards tablosuna 3 değişiklik yazılacak. Bu komutlar tek bir transaction içinde çalışır:",
                ((TextBlock)window.FindName("Message")).Text);
            var result = ResultGridViewTests.Capture(window, Path.Combine(Screenshots, "wpf-row-changes-dark.png"));
            window.Close();
            return result;
        });

        Assert.True(colours > 12, $"rendered only {colours} distinct colours.");
    }

    [Fact]
    public async Task Find_counts_and_selects_matches_and_replace_all_is_one_undo()
    {
        var colours = await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            var editor = new SqlEditor { LanguageService = new JetQueries.Provider.SqlServer.SqlServerProvider().LanguageService };
            var window = new Window { Content = editor, Width = 900, Height = 320, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            const string Text = "SELECT id FROM cards;\nselect Id, card_no FROM Cards WHERE id_old = 1;\n-- SELECT ID\n";
            editor.Text = Text;
            await EditorActionsTests.Idle();

            // Ctrl+F: "select" finds every one, whatever the case.
            editor.OpenFind(replace: false);
            var bar = editor.FindBar!;
            bar.FindText = "select";
            await editor.FindCompletion;
            await EditorActionsTests.Idle();
            Assert.True(editor.IsFindOpen);
            Assert.Equal(3, editor.FindMatches.Count);
            Assert.Equal("SELECT", editor.SelectedText);
            Assert.Equal("1 / 3", ((TextBlock)bar.FindName("CountText")).Text);

            Assert.True(editor.FindNext(forward: true));
            Assert.Equal("select", editor.SelectedText);
            Assert.Equal("2 / 3", ((TextBlock)bar.FindName("CountText")).Text);
            Assert.True(editor.FindNext(forward: false));
            Assert.True(editor.FindNext(forward: false));
            Assert.Equal("3 / 3", ((TextBlock)bar.FindName("CountText")).Text);

            // "id" finds Id and ID on a Turkish system too (where i and I are not the same letter), but not id_old as a
            // whole word; with match case only ID itself.
            ((ToggleButton)bar.FindName("WholeWordToggle")).IsChecked = true;
            bar.FindText = "id";
            await editor.FindCompletion;
            Assert.Equal(3, editor.FindMatches.Count);
            ((ToggleButton)bar.FindName("MatchCaseToggle")).IsChecked = true;
            bar.FindText = "ID";
            await editor.FindCompletion;
            Assert.Single(editor.FindMatches);
            bar.FindText = "XYZ";
            await editor.FindCompletion;
            Assert.Empty(editor.FindMatches);
            Assert.Equal("Sonuç yok", ((TextBlock)bar.FindName("CountText")).Text);

            // A bad expression says so.
            ((ToggleButton)bar.FindName("MatchCaseToggle")).IsChecked = false;
            ((ToggleButton)bar.FindName("WholeWordToggle")).IsChecked = false;
            ((ToggleButton)bar.FindName("RegexToggle")).IsChecked = true;
            bar.FindText = "card(";
            await editor.FindCompletion;
            Assert.Equal("Geçersiz ifade", ((TextBlock)bar.FindName("CountText")).Text);

            // Replace all with a group: every match in one step; one undo puts the text back.
            editor.OpenFind(replace: true);
            Assert.True(bar.IsReplaceShown);
            bar.FindText = @"\bcards\b";
            ((TextBox)bar.FindName("ReplaceBox")).Text = "dbo.$0";
            await editor.FindCompletion;
            await EditorActionsTests.Idle();
            var shot = ResultGridViewTests.Capture(window, Path.Combine(Screenshots, "wpf-find-replace-dark.png"));
            Assert.Equal(2, await editor.ReplaceAllAsync());
            Assert.Equal("SELECT id FROM dbo.cards;\nselect Id, card_no FROM dbo.Cards WHERE id_old = 1;\n-- SELECT ID\n", editor.Text);
            editor.Undo();
            Assert.Equal(Text, editor.Text);

            // Replace one: the selected match goes, the next one is selected.
            ((ToggleButton)bar.FindName("RegexToggle")).IsChecked = false;
            bar.FindText = "FROM";
            ((TextBox)bar.FindName("ReplaceBox")).Text = "from";
            await editor.FindCompletion;
            editor.MoveCaret(0);
            Assert.True(editor.FindNext(forward: true));
            editor.ReplaceCurrent();
            await editor.FindCompletion;
            await EditorActionsTests.Idle();
            Assert.StartsWith("SELECT id from cards;", editor.Text, StringComparison.Ordinal);
            Assert.Equal("FROM", editor.SelectedText);

            editor.CloseFind();
            Assert.False(editor.IsFindOpen);
            window.Close();
            return shot;
        });

        Assert.True(colours > 12, $"rendered only {colours} distinct colours.");
    }

    private static int Count(BitmapSource bitmap, Color color)
    {
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] == color.B && pixels[i + 1] == color.G && pixels[i + 2] == color.R)
            {
                count++;
            }
        }

        return count;
    }
}
