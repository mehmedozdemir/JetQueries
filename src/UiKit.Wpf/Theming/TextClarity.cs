using System.Windows;
using System.Windows.Media;

namespace UiKit.Theming;

/// <summary>
/// Crisp text in a window, whatever its frame and the monitor's scaling. Set <c>TextClarity.IsEnabled</c> on the window.
/// </summary>
/// <remarks>
/// A window with a <c>WindowChrome</c> glass frame has a transparent composition target, and WPF then draws all of its
/// text in greyscale; the ClearType hint brings ClearType back (the window paints an opaque background itself).
/// <see cref="TextFormattingMode.Display"/> keeps small text sharp at 100 %, but thins the letters on a scaled
/// monitor, so from 125 % on the text uses <see cref="TextFormattingMode.Ideal"/>. The mode follows the window to
/// another monitor.
/// </remarks>
public static class TextClarity
{
    /// <summary>The scaling from which text is laid out in Ideal mode.</summary>
    private const double IdealFromScale = 1.25;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(TextClarity), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    /// <summary>The text mode for a monitor's scaling (1.0 = 100 %).</summary>
    public static TextFormattingMode ModeFor(double scale) =>
        scale >= IdealFromScale - 0.001 ? TextFormattingMode.Ideal : TextFormattingMode.Display;

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window) return;

        window.SourceInitialized -= OnSourceInitialized;
        window.DpiChanged -= OnDpiChanged;
        if (e.NewValue is not true)
        {
            window.ClearValue(TextOptions.TextFormattingModeProperty);
            window.ClearValue(RenderOptions.ClearTypeHintProperty);
            return;
        }

        window.SourceInitialized += OnSourceInitialized;
        window.DpiChanged += OnDpiChanged;
        Apply(window, VisualTreeHelper.GetDpi(window));
    }

    // The monitor is known only once the window has its handle.
    private static void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (sender is Window window) Apply(window, VisualTreeHelper.GetDpi(window));
    }

    private static void OnDpiChanged(object sender, DpiChangedEventArgs e)
    {
        // Bubbles: a hosted child's change is not the window's.
        if (sender is Window window && ReferenceEquals(e.OriginalSource, window)) Apply(window, e.NewDpi);
    }

    private static void Apply(Window window, DpiScale dpi)
    {
        TextOptions.SetTextFormattingMode(window, ModeFor(dpi.DpiScaleX));

        // A layered window has nothing opaque behind its text: ClearType would leave coloured edges there.
        RenderOptions.SetClearTypeHint(window, window.AllowsTransparency ? ClearTypeHint.Auto : ClearTypeHint.Enabled);
    }
}
