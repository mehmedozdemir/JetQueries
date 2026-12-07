using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using JetQueries.Core.Connections;
using JetQueries.Presentation.ViewModels;
using JetQueries.Wpf.Services;
using JetQueries.Wpf.ViewModels;
using JetQueries.Wpf.Views;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>Tabs in their connection's environment colour, joined to the query's frame; a pinned tab shows its pin.</summary>
[Collection(WpfUi.Name)]
public sealed class DocumentTabsViewTests
{
    private const string QueryNumberOne = "Sorgu 1";

    [Fact]
    public async Task Tabs_take_the_environment_colour_and_a_pinned_tab_shows_its_pin()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        var colours = await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            await using var env = new TestEnvironment();
            var production = await env.OpenAsync(TestEnvironment.Definition("Kartlar — üretim", environment: ConnectionEnvironment.Production));
            var test = await env.OpenAsync(TestEnvironment.Definition("Kartlar — test", environment: ConnectionEnvironment.Test));
            var ui = new WpfUiDispatcher();
            var documents = new DocumentsViewModel(env.Manager, env.Metadata, env.History, env.Jobs, env.Dialogs, ui);
            var first = documents.Selected!;
            var onTest = documents.Open("Rapor", "SELECT 1", test.Id);
            var onProduction = documents.Open("Düzeltme", "UPDATE Cards SET Balance = 0 WHERE Id = 1", production.Id);
            documents.Pin(onTest, true);
            documents.SelectedTab = onProduction;
            var shell = new MainWindowViewModel(new EditorActionsTests.NoTheme(), ui, env.Connections(), documents, new HistoryViewModel(env.History, env.Jobs, env.Dialogs, ui, documents));
            var window = new MainWindow(shell) { Width = 1100, Height = 560, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            for (var i = 0; i < 50 && onProduction.Environment is null; i++)
            {
                await EditorActionsTests.Idle();
            }

            await EditorActionsTests.Idle();
            Assert.Equal([onTest, first, onProduction], documents.Tabs);
            var pins = EditorActionsTests.All<Button>(window).Where(static b => b.Name == "PinButton" && b.IsVisible).ToList();
            Assert.Same(onTest, Assert.Single(pins).DataContext);

            // The tab of the unsaved query on production says its connection; its card renders the connection's details.
            Assert.Equal(first.SelectedSession is { } session ? session.Name + " · " + QueryNumberOne : QueryNumberOne, first.HeaderText);
            Assert.Equal("Düzeltme", onProduction.HeaderText);
            var header = EditorActionsTests.All<StackPanel>(window).First(p => p.ToolTip is ToolTip && ReferenceEquals(p.DataContext, onProduction));
            var tip = (ToolTip)header.ToolTip;
            var card = new ContentControl { Content = onProduction, ContentTemplate = tip.ContentTemplateSelector.SelectTemplate(onProduction, header) };
            var host = new Border { Child = card, Padding = new Thickness(10), Background = (System.Windows.Media.Brush)Application.Current.FindResource("Brush.Card") };
            var cardWindow = new Window { Content = host, SizeToContent = SizeToContent.WidthAndHeight, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            cardWindow.Show();
            await EditorActionsTests.Idle();
            var text = string.Join(" | ", EditorActionsTests.All<TextBlock>(host).Where(static b => b.IsVisible).Select(static b => b.Text));
            Assert.Contains("Sunucu", text, StringComparison.Ordinal);
            Assert.Contains("sql01", text, StringComparison.Ordinal);
            Assert.Contains("ÜRETİM", text, StringComparison.Ordinal);
            ResultGridViewTests.Capture(host, Path.Combine(directory, "wpf-tab-card.png"));
            cardWindow.Close();

            var result = 0;
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                ThemeManager.Apply(theme, save: false);
                await EditorActionsTests.Idle();
                result = Math.Max(result, ResultGridViewTests.Capture(window, Path.Combine(directory, $"wpf-tabs-environment-{theme.ToString().ToLowerInvariant()}.png")));
            }

            ThemeManager.Apply(AppTheme.Light, save: false);
            window.Close();
            return result;
        });

        Assert.True(colours > 20, $"rendered only {colours} distinct colours.");
    }

    [Fact]
    public async Task Tabs_that_wrap_keep_their_own_width()
    {
        var widths = await WpfTestHost.RunAsync(async () =>
        {
            await using var env = new TestEnvironment();
            var ui = new WpfUiDispatcher();
            var documents = new DocumentsViewModel(env.Manager, env.Metadata, env.History, env.Jobs, env.Dialogs, ui);
            for (var i = 0; i < 14; i++)
            {
                documents.Open("Q" + i.ToString(CultureInfo.InvariantCulture), "SELECT 1", null);
            }

            var shell = new MainWindowViewModel(new EditorActionsTests.NoTheme(), ui, env.Connections(), documents, new HistoryViewModel(env.History, env.Jobs, env.Dialogs, ui, documents));
            var window = new MainWindow(shell) { Width = 900, Height = 560, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            await EditorActionsTests.Idle();
            var tabs = EditorActionsTests.All<TabItem>(window).Where(static t => t.DataContext is QueryDocumentViewModel).ToList();
            Assert.True(tabs.Select(t => Math.Round(t.TranslatePoint(default, window).Y)).Distinct().Count() > 1, "the tabs did not wrap");
            var result = tabs.Max(static t => t.ActualWidth);
            window.Close();
            return result;
        });

        Assert.True(widths < 200, $"a short tab is {widths} px wide: the row stretched it.");
    }
}
