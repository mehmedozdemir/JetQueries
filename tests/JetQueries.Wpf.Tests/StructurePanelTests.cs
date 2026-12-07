using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using JetQueries.Presentation.ViewModels;
using JetQueries.Sdk;
using JetQueries.Wpf.Editor;
using JetQueries.Wpf.Services;
using JetQueries.Wpf.ViewModels;
using JetQueries.Wpf.Views;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>The hover card's pin and the table structure panel it fills on the right of the query.</summary>
[Collection(WpfUi.Name)]
public sealed class StructurePanelTests
{
    private static readonly DatabaseObject Cards = new(new DatabaseObjectName(null, "dbo", "Cards"), DatabaseObjectKinds.Table);

    [Fact]
    public async Task The_card_pins_a_table_and_the_panel_lists_its_columns()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        var colours = await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");

            // The card shows a pin when it is about a table; clicking it asks to pin that table.
            var info = new SqlHoverInfo("dbo.Cards", "Tablo", "3 sütun") { Columns = [new ColumnInfo("Id", "bigint", false, 1, true)], Target = Cards };
            DatabaseObject? pinned = null;
            var card = SqlEditor.HoverCard(info, static () => { }, () => pinned = Cards);
            var cardHost = new Window { Content = card, SizeToContent = SizeToContent.WidthAndHeight, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            cardHost.Show();
            await EditorActionsTests.Idle();
            var pin = Assert.Single(EditorActionsTests.All<Button>(card), static b => Equals(b.ToolTip, "Sabitle: yapıyı sağdaki panelde tut"));
            ((IInvokeProvider)new ButtonAutomationPeer(pin).GetPattern(PatternInterface.Invoke)).Invoke();
            await EditorActionsTests.Idle();
            Assert.Equal(Cards, pinned);
            Assert.Empty(EditorActionsTests.All<Button>(SqlEditor.HoverCard(info with { Target = null }, null)));
            cardHost.Close();

            await using var env = new TestEnvironment();
            await env.OpenAsync(TestEnvironment.Definition("Kartlar"));
            env.Provider.ForeignKeysOf = static table => table.Name == "Cards"
                ? [new ForeignKeyInfo("FK_Cards_Customers", new(null, "dbo", "Cards"), ["CardNo"], new(null, "dbo", "Customers"), ["No"])]
                : [];
            var ui = new WpfUiDispatcher();
            var documents = new DocumentsViewModel(env.Manager, env.Metadata, env.History, env.Jobs, env.Dialogs, ui);
            var query = documents.Selected!;
            query.Text = "SELECT c.Id, c.CardNo, c.Balance\nFROM dbo.Cards c\nWHERE c.Balance > 0";
            var shell = new MainWindowViewModel(new EditorActionsTests.NoTheme(), ui, env.Connections(), documents, new HistoryViewModel(env.History, env.Jobs, env.Dialogs, ui, documents));
            var window = new MainWindow(shell) { Width = 1300, Height = 620, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            await EditorActionsTests.Idle();
            var panel = (Border)EditorActionsTests.All<Border>(window).Single(static b => b.Name == "StructurePanel");
            Assert.False(panel.IsVisible);

            await query.PinStructureAsync(Cards);
            await EditorActionsTests.Idle();
            Assert.True(panel.IsVisible);
            Assert.InRange(panel.ActualWidth, 250, 350);
            var texts = EditorActionsTests.All<TextBlock>(panel).Where(static t => t.IsVisible).Select(static t => t.Text).ToList();
            Assert.Contains("Tablo yapısı", texts);
            Assert.Contains("dbo.Cards", texts);
            Assert.Contains("varchar(19) NOT NULL", texts);

            var result = 0;
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                ThemeManager.Apply(theme, save: false);
                await EditorActionsTests.Idle();
                result = Math.Max(result, ResultGridViewTests.Capture(window, Path.Combine(directory, $"wpf-structure-panel-{theme.ToString().ToLowerInvariant()}.png")));
            }

            ThemeManager.Apply(AppTheme.Light, save: false);

            // Closing the panel lets every table go and gives the editor its width back.
            query.UnpinAllStructuresCommand.Execute(null);
            await EditorActionsTests.Idle();
            Assert.False(panel.IsVisible);
            window.Close();
            return result;
        });

        Assert.True(colours > 20, $"rendered only {colours} distinct colours.");
    }
}
