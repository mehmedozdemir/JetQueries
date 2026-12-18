using System.Windows;
using System.Windows.Media;
using JetQueries.Wpf.Services;
using JetQueries.Wpf.ViewModels;
using JetQueries.Wpf.Views;
using UiKit.Controls;
using UiKit.Theming;

namespace JetQueries.Wpf.Tests;

/// <summary>Text is drawn with ClearType and in the mode that suits the monitor's scaling.</summary>
[Collection(WpfUi.Name)]
public sealed class TextClarityTests
{
    [Theory]
    [InlineData(1.0, TextFormattingMode.Display)]
    [InlineData(1.25, TextFormattingMode.Ideal)]
    [InlineData(1.5, TextFormattingMode.Ideal)]
    [InlineData(2.0, TextFormattingMode.Ideal)]
    public void The_text_mode_follows_the_scaling(double scale, TextFormattingMode expected) =>
        Assert.Equal(expected, TextClarity.ModeFor(scale));

    [Fact]
    public async Task The_main_window_and_the_grid_in_it_use_cleartype_and_the_monitors_mode()
    {
        await WpfTestHost.RunAsync(async () =>
        {
            await using var env = new TestEnvironment();
            var ui = new WpfUiDispatcher();
            var documents = new DocumentsViewModel(env.Manager, env.Metadata, env.History, env.Jobs, env.Dialogs, ui);
            var shell = new MainWindowViewModel(new EditorActionsTests.NoTheme(), ui, env.Connections(), documents, new HistoryViewModel(env.History, env.Jobs, env.Dialogs, ui, documents));
            var window = new MainWindow(shell) { Width = 1200, Height = 500, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            await EditorActionsTests.Idle();

            var mode = TextClarity.ModeFor(VisualTreeHelper.GetDpi(window).DpiScaleX);
            Assert.Equal(ClearTypeHint.Enabled, RenderOptions.GetClearTypeHint(window));
            Assert.Equal(mode, TextOptions.GetTextFormattingMode(window));
            Assert.Equal(mode, TextOptions.GetTextFormattingMode((DependencyObject)window.FindName("TitleMark")));

            var grid = new VirtualGrid();
            window.Content = grid;
            Assert.Equal(mode, TextOptions.GetTextFormattingMode(grid));
            window.Close();
            return 0;
        });
    }

    [Fact]
    public async Task A_layered_window_keeps_greyscale_text()
    {
        await WpfTestHost.RunAsync(async () =>
        {
            var window = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Width = 100, Height = 50, Left = -20000, ShowActivated = false, ShowInTaskbar = false };
            TextClarity.SetIsEnabled(window, true);
            window.Show();
            await EditorActionsTests.Idle();
            Assert.Equal(ClearTypeHint.Auto, RenderOptions.GetClearTypeHint(window));
            window.Close();
            return 0;
        });
    }
}
