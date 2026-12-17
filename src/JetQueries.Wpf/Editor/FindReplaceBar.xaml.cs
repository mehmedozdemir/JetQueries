using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UiKit.Controls;

namespace JetQueries.Wpf.Editor;

/// <summary>
/// The find and replace bar of <see cref="SqlEditor"/>: the boxes, the options and the buttons. It only says what
/// was asked; the editor searches, selects and replaces.
/// </summary>
public partial class FindReplaceBar : UserControl
{
    public FindReplaceBar()
    {
        InitializeComponent();
        FindBox.PreviewKeyDown += OnFindKeyDown;
        ReplaceBox.PreviewKeyDown += OnReplaceKeyDown;
        PreviewKeyDown += OnBarKeyDown;
    }

    /// <summary>The text or options changed: search again.</summary>
    public event EventHandler? QueryChanged;

    /// <summary>Go to the next match (true) or the previous one (false).</summary>
    public event EventHandler<bool>? MoveRequested;

    /// <summary>Replace the current match and go to the next one.</summary>
    public event EventHandler? ReplaceRequested;

    /// <summary>Replace every match.</summary>
    public event EventHandler? ReplaceAllRequested;

    /// <summary>Esc or the close button.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>What is looked for.</summary>
    public string FindText
    {
        get => FindBox.Text;
        set => FindBox.Text = value;
    }

    /// <summary>What a match is replaced with.</summary>
    public string ReplaceText => ReplaceBox.Text;

    public bool MatchCase => MatchCaseToggle.IsChecked == true;

    public bool WholeWord => WholeWordToggle.IsChecked == true;

    public bool UseRegex => RegexToggle.IsChecked == true;

    /// <summary>Whether the replace row shows.</summary>
    public bool IsReplaceShown
    {
        get => ReplaceRow.Visibility == Visibility.Visible;
        set
        {
            ReplaceRow.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            ReplaceToggle.IsChecked = value;
            Ui.SetIcon(ReplaceToggle, value ? "" : "");
        }
    }

    /// <summary>"3 of 12", "No results"; an invalid expression draws the find box in red.</summary>
    public void ShowCount(string text, bool invalid)
    {
        CountText.Text = text;
        FindFrame.SetResourceReference(Border.BorderBrushProperty, invalid ? "Brush.Danger" : "Brush.BorderStrong");
    }

    /// <summary>Puts the caret in the find box with its text selected.</summary>
    public void FocusFind()
    {
        FindBox.Focus();
        FindBox.SelectAll();
    }

    /// <summary>Puts the caret in the replace box.</summary>
    public void FocusReplace()
    {
        ReplaceBox.Focus();
        ReplaceBox.SelectAll();
    }

    private void OnFindTextChanged(object sender, TextChangedEventArgs e) => QueryChanged?.Invoke(this, EventArgs.Empty);

    private void OnOptionChanged(object sender, RoutedEventArgs e) => QueryChanged?.Invoke(this, EventArgs.Empty);

    private void OnReplaceToggle(object sender, RoutedEventArgs e)
    {
        IsReplaceShown = ReplaceToggle.IsChecked == true;
        if (IsReplaceShown)
        {
            FocusReplace();
        }
    }

    private void OnPrevious(object sender, RoutedEventArgs e) => MoveRequested?.Invoke(this, false);

    private void OnNext(object sender, RoutedEventArgs e) => MoveRequested?.Invoke(this, true);

    private void OnReplace(object sender, RoutedEventArgs e) => ReplaceRequested?.Invoke(this, EventArgs.Empty);

    private void OnReplaceAll(object sender, RoutedEventArgs e) => ReplaceAllRequested?.Invoke(this, EventArgs.Empty);

    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    // Enter: next, Shift+Enter: previous.
    private void OnFindKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            MoveRequested?.Invoke(this, Keyboard.Modifiers != ModifierKeys.Shift);
            e.Handled = true;
        }
    }

    // Enter: replace this one, Ctrl+Alt+Enter: all.
    private void OnReplaceKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            ReplaceRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    // Esc closes; Alt+C, Alt+W, Alt+R switch the options; Ctrl+Alt+Enter replaces all.
    private void OnBarKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
        else if (key == Key.Enter && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt))
        {
            ReplaceAllRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.C or Key.W or Key.R)
        {
            var toggle = key switch { Key.C => MatchCaseToggle, Key.W => WholeWordToggle, _ => RegexToggle };
            toggle.IsChecked = toggle.IsChecked != true;
            QueryChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }
}
