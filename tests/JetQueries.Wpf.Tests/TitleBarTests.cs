using System.IO;
using System.Windows;
using System.Windows.Controls;
using JetQueries.Wpf.Services;
using JetQueries.Wpf.ViewModels;
using JetQueries.Wpf.Views;

namespace JetQueries.Wpf.Tests;

/// <summary>The title bar: the name in the middle, Windows-sized caption buttons in the corner.</summary>
[Collection(WpfUi.Name)]
public sealed class TitleBarTests
{
    [Fact]
    public async Task The_name_sits_in_the_middle_and_the_caption_buttons_in_the_corner()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "screenshots");
        Directory.CreateDirectory(directory);
        await WpfTestHost.RunAsync(async () =>
        {
            await using var env = new TestEnvironment();
            var ui = new WpfUiDispatcher();
            var documents = new DocumentsViewModel(env.Manager, env.Metadata, env.History, env.Jobs, env.Dialogs, ui);
            var shell = new MainWindowViewModel(new EditorActionsTests.NoTheme(), ui, env.Connections(), documents, new HistoryViewModel(env.History, env.Jobs, env.Dialogs, ui, documents));
            var window = new MainWindow(shell) { Width = 1600, Height = 500, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            await EditorActionsTests.Idle();

            var mark = (StackPanel)window.FindName("TitleMark");
            var logo = (Image)window.FindName("Logo");
            Assert.Equal(20, logo.Width);
            Assert.True(mark.IsVisible);
            AssertPlaced(window, mark);

            var close = (Button)window.FindName("CloseButton");
            var minimize = (Button)window.FindName("MinimizeButton");
            Assert.Equal((46d, 32d), (minimize.ActualWidth, minimize.ActualHeight));
            var corner = close.TranslatePoint(new Point(close.ActualWidth, 0), window);
            Assert.InRange(corner.X, window.ActualWidth - 1, window.ActualWidth + 1);
            Assert.InRange(corner.Y, -1, 1);
            ResultGridViewTests.Capture(window, Path.Combine(directory, "wpf-title-bar.png"));

            // Narrower: never over the menu, search box or the buttons; hidden when there is no room.
            window.Width = 1100;
            await EditorActionsTests.Idle();
            if (mark.IsVisible)
            {
                AssertPlaced(window, mark);
            }

            window.Width = 820;
            await EditorActionsTests.Idle();
            Assert.False(mark.IsVisible);
            window.Close();
            return 0;
        });
    }

    // The window's middle when the name fits there between the menu and the buttons (16 px apart), else inside the
    // free space between them. A window wider than the screen is cut to it (CI runners have small screens), so the
    // test decides from the widths it got.
    private static void AssertPlaced(Window window, FrameworkElement mark)
    {
        const double Gap = 16;
        var titleLeft = (FrameworkElement)window.FindName("TitleLeft");
        var left = titleLeft.TranslatePoint(default, window).X + titleLeft.ActualWidth + Gap;
        var right = ((FrameworkElement)window.FindName("SettingsButton")).TranslatePoint(default, window).X - Gap;
        var x = mark.TranslatePoint(default, window).X;
        var centred = (window.ActualWidth - mark.ActualWidth) / 2;
        if (centred >= left - 1 && centred + mark.ActualWidth <= right + 1)
        {
            Assert.InRange(x, centred - 2, centred + 2);
        }
        else
        {
            Assert.True(x >= left - 1 && x + mark.ActualWidth <= right + 1, $"the name ({x:0}) overlaps the bar's content ({left:0}..{right:0}).");
        }
    }
}
