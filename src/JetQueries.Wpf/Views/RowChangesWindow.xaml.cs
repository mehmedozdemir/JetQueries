using System.Globalization;
using System.Text;
using System.Windows;
using UiKit.Theming;

namespace JetQueries.Wpf.Views;

/// <summary>The statements saving a result's rows runs, with their values: Save (Enter), Cancel (Esc) and Copy.</summary>
public partial class RowChangesWindow : Window
{
    public RowChangesWindow(RowChangesReview review)
    {
        ArgumentNullException.ThrowIfNull(review);
        InitializeComponent();
        Message.Text = string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(Strings.RowChangesMessage), review.Changes, review.Table, review.Connection);
        ProductionBanner.Visibility = review.IsProduction ? Visibility.Visible : Visibility.Collapsed;
        ScriptView.LanguageService = review.Language;
        ScriptView.Text = review.Script;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += (_, _) => SaveButton.Focus();
    }

    /// <summary>The script as shown, for tests.</summary>
    internal string Script => ScriptView.Text;

    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetDataObject(ScriptView.Text, true);
            CopyButton.Content = Strings.RowChangesCopied;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
        }
    }
}
