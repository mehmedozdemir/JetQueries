using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using JetQueries.Core.Connections;
using JetQueries.Presentation.ViewModels;
using JetQueries.Wpf.Views;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>Reconnect on the status bar, the question about changed rows and the manual commit setting, as drawn.</summary>
[Collection(WpfUi.Name)]
public sealed class DataLossGuardViewTests
{
    [Fact]
    public async Task Reconnect_shows_only_while_the_connection_is_lost()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        await WpfTestHost.RunAsync(async () =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr");
            await using var env = new TestEnvironment();
            await env.OpenAsync(TestEnvironment.Definition("Kartlar — canlı", environment: ConnectionEnvironment.Production));
            // The application's own dispatcher: what the jobs report must reach the view on its thread.
            await using var query = new QueryDocumentViewModel("Query 1", env.Manager, env.Metadata, env.History, env.Jobs, env.Dialogs, new Services.WpfUiDispatcher());
            query.Text = "UPDATE dbo.Cards SET Balance = 0 WHERE Id = 42";
            var view = new QueryDocumentView { DataContext = query };
            var window = new Window { Content = view, Width = 1100, Height = 460, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            await EditorActionsTests.Idle();
            var button = (Button)view.FindName("ReconnectButton");
            var bar = (Border)view.FindName("ConnectionStatusBar");
            var height = bar.ActualHeight;
            var connected = ((TextBlock)view.FindName("ConnectionStateIcon")).Text;
            Assert.False(button.IsVisible);

            var run = env.Provider.Execute;
            env.Provider.Execute = static (_, _) => throw new IOException("Ağ adı artık kullanılamıyor.");
            await query.RunCommand.ExecuteAsync(null);
            await EditorActionsTests.Idle();
            Assert.True(button.IsVisible);
            Assert.True(button.IsEnabled);
            Assert.NotEqual(connected, ((TextBlock)view.FindName("ConnectionStateIcon")).Text);
            Assert.Equal(height, bar.ActualHeight, 0.5);
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                ThemeManager.Apply(theme, save: false);
                await EditorActionsTests.Idle();
                ResultGridViewTests.Capture(window, Path.Combine(directory, $"wpf-connection-lost-{(theme == AppTheme.Dark ? "dark" : "light")}.png"));
            }

            ThemeManager.Apply(AppTheme.Dark, save: false);
            env.Provider.Execute = run;
            await query.ReconnectCommand.ExecuteAsync(null);
            await EditorActionsTests.Idle();
            Assert.False(button.IsVisible);
            window.Close();

            var rows = new SaveChangesDialog(3, "Cards") { Left = -20000, Top = 0, ShowActivated = false };
            rows.Show();
            await EditorActionsTests.Idle();
            Assert.Equal("Cards tablosunda kaydedilmemiş 3 satır değişikliği var. Tabloya kaydedilsin mi?", ((TextBlock)rows.FindName("Message")).Text);
            ResultGridViewTests.Capture(rows, Path.Combine(directory, "wpf-save-rows-dark.png"));
            rows.Close();

            var editor = new ConnectionEditorViewModel(null, [env.Provider], env.Store, env.Credentials, env.Manager, env.Jobs);
            editor.SelectedEnvironment = editor.Environments.Single(static e => e.Value == ConnectionEnvironment.Production);
            var dialog = new ConnectionDialog(editor) { Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            dialog.Show();
            await EditorActionsTests.Idle();
            Assert.True(((CheckBox)dialog.FindName("ManualCommitBox")).IsChecked);
            ResultGridViewTests.Capture(dialog, Path.Combine(directory, "wpf-connection-manual-commit-dark.png"));
            dialog.Close();
        });
    }
}
