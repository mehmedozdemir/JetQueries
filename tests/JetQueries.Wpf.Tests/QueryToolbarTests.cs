using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using JetQueries.Wpf.Views;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>
/// On a narrow tab the query toolbar gets compact instead of cutting off its right end: Commit and Rollback are
/// always whole.
/// </summary>
[Collection(WpfUi.Name)]
public sealed class QueryToolbarTests
{
    private static readonly int[] Widths = [1600, 1150, 1000, 850, 700];

    [Fact]
    public async Task A_narrow_tab_keeps_commit_and_rollback_in_sight()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(directory);

        await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            await using var env = new TestEnvironment();
            var definition = await env.OpenAsync(TestEnvironment.Definition("Kartlar — test", environment: Core.Connections.ConnectionEnvironment.Test));
            var query = env.Query();
            query.RefreshSessions();
            query.SelectSession(definition.Id);
            await query.ToggleAutoCommitCommand.ExecuteAsync(null);
            env.Provider.TransactionOpen = true;
            await query.RefreshTransactionAsync();
            query.Text = "UPDATE dbo.Cards SET Balance = 0 WHERE Id = 42";

            var view = new QueryDocumentView { DataContext = query };
            var window = new Window { Content = view, Width = 1600, Height = 300, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            await EditorActionsTests.Idle();
            Assert.True(query.ShowTransactionButtons);

            var toolbar = (DockPanel)view.FindName("QueryToolbar");
            var rollback = (Button)view.FindName("RollbackButton");
            var steps = new List<int>();
            foreach (var width in Widths)
            {
                window.Width = width;
                await EditorActionsTests.Idle();
                steps.Add(view.ToolbarStep);
                var right = rollback.TranslatePoint(new Point(rollback.ActualWidth, 0), toolbar).X;
                Assert.True(right <= toolbar.ActualWidth + 0.5, $"At {width}: Rollback ends at {right:0} of {toolbar.ActualWidth:0} (step {view.ToolbarStep})");
                Assert.True(rollback.IsVisible);
                if (width == 1000)
                {
                    foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                    {
                        ThemeManager.Apply(theme, save: false);
                        await EditorActionsTests.Idle();
                        ResultGridViewTests.Capture(window, Path.Combine(directory, $"wpf-query-toolbar-narrow-{(theme == AppTheme.Dark ? "dark" : "light")}.png"));
                    }

                    ThemeManager.Apply(AppTheme.Dark, save: false);
                }
            }

            // Full when there is room, then more compact as the tab narrows, never back and forth.
            Assert.Equal(QueryDocumentView.FullToolbar, steps[0]);
            Assert.True(steps[^1] >= QueryDocumentView.EditToolsInMenu, string.Join(",", steps));
            Assert.Equal(steps.Order(), steps);

            // The editing tools are then in the "more" menu; widening brings them back.
            Assert.Equal(Visibility.Visible, ((FrameworkElement)view.FindName("EditToolsMore")).Visibility);
            window.Width = 1600;
            await EditorActionsTests.Idle();
            Assert.Equal(QueryDocumentView.FullToolbar, view.ToolbarStep);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("EditToolsMore")).Visibility);
            Assert.True(((FrameworkElement)view.FindName("CommitLabel")).IsVisible);
            window.Close();
        });
    }
}
