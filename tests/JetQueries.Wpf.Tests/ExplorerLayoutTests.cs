using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using JetQueries.Presentation.ViewModels;
using JetQueries.Wpf.Views;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>The object explorer in SSMS's layout: a database's folders, "schema.name" objects, Programmability.</summary>
[Collection(WpfUi.Name)]
public sealed class ExplorerLayoutTests
{
    [Fact]
    public async Task The_explorer_renders_the_ssms_layout()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        var colours = await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            await using var env = new TestEnvironment();
            var (connections, node) = await TestEnvironment.ConnectAsync(env, schemaFolders: false);
            var cards = (DatabaseObjectNodeViewModel)node.Children[0];
            await TestEnvironment.ExpandAsync(cards);
            var tables = (CategoryNodeViewModel)cards.Children[0];
            await TestEnvironment.ExpandAsync(tables);
            var code = (ProgrammabilityNodeViewModel)cards.Children[^1];
            code.IsExpanded = true;

            var view = new ConnectionsView { DataContext = connections };
            var window = new Window { Content = view, Width = 320, Height = 520, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.SetResourceReference(Control.BackgroundProperty, "Brush.Surface");
            window.Show();

            // A folder not opened yet shows no count, not "()".
            var views = (CategoryNodeViewModel)cards.Children[1];
            Assert.Null(views.LoadedCount);
            await EditorActionsTests.Idle();

            // "Connect ▾" leads the explorer's toolbar; "Group by schema" is in its menu.
            Assert.True(((FrameworkElement)view.FindName("ConnectButton")).IsVisible);
            Assert.NotNull(view.FindName("SchemaFoldersItem"));
            Assert.Equal("dbo.Cards", tables.Children[0].Name);
            Assert.Equal("Programlanabilirlik", code.Name);

            var result = 0;
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                ThemeManager.Apply(theme, save: false);
                await EditorActionsTests.Idle();
                result = Math.Max(result, ResultGridViewTests.Capture(window, Path.Combine(directory, $"wpf-explorer-ssms-{theme.ToString().ToLowerInvariant()}.png")));
            }

            ThemeManager.Apply(AppTheme.Dark, save: false);
            window.Close();
            return result;
        });

        Assert.True(colours > 10, $"rendered only {colours} distinct colours.");
    }
}
