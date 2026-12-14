using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using JetQueries.Wpf.Views;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>
/// The SQL toolbar of the main window acts on the selected query's editor; on a narrow window it gets compact
/// instead of cutting off its right end: Commit and Rollback are always whole.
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

            var view = new QueryToolbarView { DataContext = query };
            var editor = new QueryDocumentView { DataContext = query, Height = 200 };
            // The content is sized, not the window: a window wider than the screen is cut to it (CI runners have small screens).
            var panel = new DockPanel { Width = 1600, HorizontalAlignment = HorizontalAlignment.Left };
            DockPanel.SetDock(view, Dock.Top);
            panel.Children.Add(view);
            panel.Children.Add(editor);
            var window = new Window { Content = panel, Width = 1600, Height = 300, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            await EditorActionsTests.Idle();
            Assert.True(query.ShowTransactionButtons);

            // Its editing buttons act on the query's editor: "--" comments the line out.
            query.MarkClean(); // as a tab is when opened
            var comment = EditorActionsTests.All<Button>(view).First(static b => b.Tag as string == "Comment");
            comment.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await EditorActionsTests.Idle();
            Assert.StartsWith("--", query.Text, StringComparison.Ordinal);
            Assert.Same(editor, QueryToolbarView.ViewOf(window, query));

            // The change bar: the edited line is yellow, green once saved. The info bar names
            // the line endings and the encoding; the status bar the connection.
            editor.Editor.RefreshChanges();
            Assert.Equal(Presentation.ViewModels.LineChange.Unsaved, editor.Editor.ChangeOf(1));
            query.MarkClean();
            Assert.Equal(Presentation.ViewModels.LineChange.Saved, editor.Editor.ChangeOf(1));
            Assert.Equal("CRLF", ((TextBlock)editor.FindName("LineEndingInfo")).Text);
            Assert.Equal("UTF-8", ((TextBlock)editor.FindName("EncodingInfo")).Text);
            Assert.Equal("Kartlar — test", query.SelectedSession!.Name);
            Assert.Equal("sql01", ((TextBlock)editor.FindName("ServerInfo")).Text);

            var toolbar = (DockPanel)view.FindName("QueryToolbar");
            var rollback = (Button)view.FindName("RollbackButton");
            var steps = new List<int>();
            foreach (var width in Widths)
            {
                panel.Width = width;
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
            Assert.Equal(QueryToolbarView.FullToolbar, steps[0]);
            Assert.True(steps[^1] >= QueryToolbarView.EditToolsInMenu, string.Join(",", steps));
            Assert.Equal(steps.Order(), steps);

            // The editing tools are then in the "more" menu; widening brings them back.
            Assert.Equal(Visibility.Visible, ((FrameworkElement)view.FindName("EditToolsMore")).Visibility);
            panel.Width = 1600;
            await EditorActionsTests.Idle();
            Assert.Equal(QueryToolbarView.FullToolbar, view.ToolbarStep);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("EditToolsMore")).Visibility);
            Assert.True(((FrameworkElement)view.FindName("CommitLabel")).IsVisible);
            window.Close();
        });
    }
}
