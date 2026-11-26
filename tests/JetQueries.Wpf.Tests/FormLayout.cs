using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JetQueries.Wpf.Tests;

/// <summary>Where a form's inputs and their text start, to check that columns and text line up.</summary>
internal static class FormLayout
{
    /// <summary>An input on the form: its left edge and where its text starts, relative to <c>root</c>.</summary>
    internal sealed record Input(string Kind, string Name, double Left, double Top, double Width, double TextLeft);

    public static IReadOnlyList<Input> Inputs(FrameworkElement root)
    {
        var inputs = new List<Input>();
        Walk(root);
        return inputs;

        void Walk(DependencyObject node)
        {
            if (node is Control { IsVisible: true } control and (TextBox or ComboBox or PasswordBox))
            {
                var at = control.TranslatePoint(new Point(0, 0), root);
                inputs.Add(new(control.GetType().Name, control.Name, at.X, at.Y, control.ActualWidth, TextLeft(control, root)));
                return;
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                Walk(VisualTreeHelper.GetChild(node, i));
            }
        }
    }

    public static string Describe(FrameworkElement root) => string.Join(
        Environment.NewLine,
        Inputs(root).Select(static i => string.Create(CultureInfo.InvariantCulture, $"{i.Kind} {i.Name} x={i.Left:0.0} y={i.Top:0.0} w={i.Width:0.0} text={i.TextLeft:0.0}")));

    // Where the text is drawn: a text box's first character, a list's selection, an editable list's text box.
    private static double TextLeft(Control control, FrameworkElement root)
    {
        if (control.Template?.FindName("PART_EditableTextBox", control) is TextBox { IsVisible: true } edit)
        {
            return TextLeft(edit, root);
        }

        // A text box: where its first character is drawn.
        if (control is TextBox { Text.Length: > 0 } box)
        {
            return box.TranslatePoint(box.GetRectFromCharacterIndex(0).TopLeft, root).X;
        }

        var part = control.Template?.FindName("PART_ContentHost", control) as FrameworkElement
            ?? control.Template?.FindName("Selection", control) as FrameworkElement;
        // An empty text box or a password box: its content host applies the padding inside, and 2 more before the text.
        return part is null ? double.NaN : part.TranslatePoint(new Point(0, 0), root).X + (part is ScrollViewer ? control.Padding.Left + 2 : 0);
    }
}
