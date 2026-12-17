using System.Windows.Controls;
using System.Windows.Input;
using JetQueries.Sdk;

namespace JetQueries.Wpf.Views;

public partial class QueryDocumentView : UserControl
{
    public QueryDocumentView()
    {
        InitializeComponent();
        Editor.SelectionChanged += (_, _) =>
        {
            if (DataContext is QueryDocumentViewModel viewModel)
            {
                viewModel.SelectedText = Editor.SelectedText;
                viewModel.SelectionLine = Editor.SelectionLine;
            }
        };

        // Line and column (and the selection's length) for the status bar.
        Editor.CaretMoved += (_, _) => ShowCaret();
        DataContextChanged += (_, _) => Dispatcher.BeginInvoke(ShowCaret, System.Windows.Threading.DispatcherPriority.Background);

        // The editor asks whichever query it is showing at that moment.
        Editor.CompletionSource = (text, offset, token) => DataContext is QueryDocumentViewModel viewModel
            ? viewModel.CompleteAsync(text, offset, token)
            : Task.FromResult<IReadOnlyList<CompletionItem>>([]);
        Editor.DiagnosticSource = (text, token) => DataContext is QueryDocumentViewModel viewModel
            ? viewModel.DiagnoseAsync(text, token)
            : Task.FromResult<IReadOnlyList<SqlDiagnostic>>([]);
        Editor.SignatureSource = (text, offset, token) => DataContext is QueryDocumentViewModel viewModel
            ? viewModel.SignatureHelpAsync(text, offset, token)
            : Task.FromResult<SignatureHelp?>(null);
        Editor.SnippetLookup = shortcut => (DataContext as QueryDocumentViewModel)?.Snippets?.Find(shortcut)?.Text;

        // Settings, SQL editor: a table's or column's card on hover, " = ''" after a text column in a condition.
        Editor.HoverSource = (text, offset, token) => Services.AppearanceService.HoverInfo && DataContext is QueryDocumentViewModel viewModel
            ? viewModel.HoverAsync(text, offset, token)
            : Task.FromResult<SqlHoverInfo?>(null);
        // A table after FROM or JOIN: its alias, and in a query the provider's no-lock hint (WITH (NOLOCK)).
        Editor.CompletionSuffix = (text, start, end, item) => item.Kind is CompletionItemKind.Table or CompletionItemKind.View
            ? TableSnippet.After(
                text, start, end, item, Services.AppearanceService.TableAliases,
                Services.AppearanceService.NoLockHint && DataContext is QueryDocumentViewModel { LanguageService: INoLockHintProvider hint } ? hint.NoLockHint : null)
            : Services.AppearanceService.ValueSnippets ? ValueSnippet.After(text, start, end, item) : null;
        Editor.NavigationRequested += (_, offset) =>
        {
            if (DataContext is QueryDocumentViewModel viewModel)
            {
                _ = viewModel.ShowDetailsAsync(Editor.Text, offset);
            }
        };

        // The card's pin: the table's structure goes to the panel on the right.
        Editor.HoverPinRequested += (_, card) =>
        {
            if (DataContext is QueryDocumentViewModel viewModel && card.Target is { } target)
            {
                _ = viewModel.PinStructureAsync(target, card.Columns);
            }
        };

        // Another query or another connection may mean another language: check the text again.
        DataContextChanged += (_, _) => _ = Editor.RefreshDiagnosticsAsync();
        Loaded += (_, _) => Editor.FocusText();

        // Preview: the text editor would otherwise turn Ctrl+Enter into a new line before the shortcut is seen.
        PreviewKeyDown += OnPreviewKeyDown;
        SetUpInfoAndStatus();
    }

    private System.ComponentModel.INotifyPropertyChanged? _statusSource;
    private readonly System.Windows.Threading.DispatcherTimer _elapsedTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    // The editor's info bar (issues, indentation), its change bar, and the connection status bar's icon and clock.
    private void SetUpInfoAndStatus()
    {
        IndentInfo.Text = Format(Strings.EditorSpaces, 4);
        Editor.DiagnosticsChanged += (_, _) => ShowIssues();
        ShowIssues();

        // Lines changed since the last save (yellow) and since opening (green), against the query's own texts.
        Editor.ChangeSource = text => DataContext is QueryDocumentViewModel viewModel
            ? LineChanges.Compute(viewModel.OriginalText, viewModel.SavedText, text)
            : null;

        DataContextChanged += (_, _) =>
        {
            if (_statusSource is not null)
            {
                _statusSource.PropertyChanged -= OnStatusSourceChanged;
            }

            _statusSource = DataContext as System.ComponentModel.INotifyPropertyChanged;
            if (_statusSource is not null)
            {
                _statusSource.PropertyChanged += OnStatusSourceChanged;
            }

            ShowConnectionState();
            ShowStructurePanel();
            Dispatcher.BeginInvoke(Editor.RefreshChanges, System.Windows.Threading.DispatcherPriority.Background);
        };

        _elapsedTimer.Tick += (_, _) => (DataContext as QueryDocumentViewModel)?.TickElapsed();
        Unloaded += (_, _) => _elapsedTimer.Stop();
        ShowConnectionState();
    }

    // The structure panel's width while it shows; the splitter changes it, and it is kept while the panel is closed.
    private double _structureWidth = 300;

    /// <summary>Opens the structure column while the query has pinned tables, and closes it (keeping its width) when not.</summary>
    private void ShowStructurePanel()
    {
        var show = DataContext is QueryDocumentViewModel { HasPinnedStructures: true };
        if (!show && StructureColumn.ActualWidth > 0)
        {
            _structureWidth = StructureColumn.ActualWidth;
        }

        StructureSplitterColumn.Width = new System.Windows.GridLength(show ? 5 : 0);
        StructureColumn.MinWidth = show ? 180 : 0;
        StructureColumn.Width = new System.Windows.GridLength(show ? _structureWidth : 0);
    }

    private void OnStatusSourceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(QueryDocumentViewModel.SavedText):
                Editor.RefreshChanges();
                break;
            case nameof(QueryDocumentViewModel.IsRunning) or nameof(QueryDocumentViewModel.SelectedSession) or nameof(QueryDocumentViewModel.IsConnectionLost):
                ShowConnectionState();
                break;
            case nameof(QueryDocumentViewModel.HasPinnedStructures):
                ShowStructurePanel();
                break;
            default:
                break;
        }
    }

    // Running: a clock that ticks; connected: a check; no connection: a warning.
    private void ShowConnectionState()
    {
        var viewModel = DataContext as QueryDocumentViewModel;
        var running = viewModel?.IsRunning == true;
        ConnectionStateIcon.Text = running ? "" : viewModel?.SelectedSession is null || viewModel.IsConnectionLost ? "" : "";
        if (running)
        {
            _elapsedTimer.Start();
        }
        else
        {
            _elapsedTimer.Stop();
        }
    }

    private void ShowIssues()
    {
        var count = Editor.Diagnostics.Count;
        IssuesIcon.Text = count == 0 ? "" : "";
        IssuesIcon.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, count == 0 ? "Brush.Success" : "Brush.Warning");
        IssuesInfo.Text = count == 0 ? Strings.EditorNoIssues : Format(Strings.EditorIssues, count);
    }

    private static string Format(string format, object argument) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, System.Text.CompositeFormat.Parse(format), argument);

    /// <summary>The editor shortcut for a key: Ctrl+Shift+F format, Ctrl+/ comment, Ctrl+Shift+U / Ctrl+U case.</summary>
    private static string? EditorAction(Key key, ModifierKeys modifiers) => (key, modifiers) switch
    {
        (Key.F, ModifierKeys.Control | ModifierKeys.Shift) => "Format",
        (Key.Oem2 or Key.Divide, ModifierKeys.Control) => "Comment",
        (Key.U, ModifierKeys.Control | ModifierKeys.Shift) => "Upper",
        (Key.U, ModifierKeys.Control) => "Lower",
        _ => null,
    };

    private void OnEditorMenuOpened(object sender, System.Windows.RoutedEventArgs e)
    {
        // Insert snippet: the snippets of now, each with its shortcut.
        SnippetItem.Items.Clear();
        foreach (var snippet in (DataContext as QueryDocumentViewModel)?.Snippets?.Current ?? [])
        {
            var item = new MenuItem { Header = snippet.Description, InputGestureText = snippet.Shortcut + " + Tab" };
            item.Click += (_, _) =>
            {
                Editor.InsertSnippet(snippet.Text);
                Editor.FocusText();
            };
            SnippetItem.Items.Add(item);
        }

        SnippetItem.IsEnabled = SnippetItem.Items.Count > 0;
        CutItem.IsEnabled = CopyItem.IsEnabled = Editor.HasSelection;
        UndoItem.IsEnabled = Editor.CanUndo;
        RedoItem.IsEnabled = Editor.CanRedo;
    }

    /// <summary>Runs the selection, or the statement at the caret, which flashes so it is clear what ran.</summary>
    private void RunStatement(QueryDocumentViewModel viewModel)
    {
        viewModel.SelectedText = Editor.SelectedText;
        var caret = Editor.CaretOffset;
        if (!Editor.HasSelection && viewModel.StatementAt(caret) is { } span)
        {
            Editor.Flash(span.Start, span.Length);
        }

        if (viewModel.RunStatementCommand.CanExecute(caret))
        {
            viewModel.RunStatementCommand.Execute(caret);
        }
    }

    private void OnMenuRun(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is not QueryDocumentViewModel viewModel || sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        if (tag == "Statement")
        {
            RunStatement(viewModel);
            return;
        }

        viewModel.SelectedText = Editor.SelectedText;
        var command = tag == "NewTab" ? viewModel.RunInNewTabCommand : viewModel.RunCommand;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    private void OnMenuEdit(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag })
        {
            Perform(tag);
        }
    }

    /// <summary>Runs an editor action from the menu or a shortcut.</summary>
    internal void Perform(string action)
    {
        switch (action)
        {
            case "Cut":
                Editor.Cut();
                break;
            case "Copy":
                Editor.Copy();
                break;
            case "Paste":
                Editor.Paste();
                break;
            case "SelectAll":
                Editor.SelectAll();
                break;
            case "Find":
                Editor.OpenFind(replace: false);
                break;
            case "Replace":
                Editor.OpenFind(replace: true);
                break;
            case "Undo":
                Editor.Undo();
                break;
            case "Redo":
                Editor.Redo();
                break;
            case "Format":
                _ = FormatAsync();
                break;
            case "Comment":
                Editor.ToggleLineComment();
                break;
            case "Upper":
                Editor.ChangeCase(upper: true);
                break;
            case "Lower":
                Editor.ChangeCase(upper: false);
                break;
            case "Details":
                if (DataContext is QueryDocumentViewModel detailsOf)
                {
                    _ = detailsOf.ShowDetailsAsync(Editor.Text, Editor.CaretOffset);
                }

                break;
            case "Definition":
                if (DataContext is QueryDocumentViewModel viewModel)
                {
                    _ = viewModel.GoToDefinitionAsync(Editor.Text, Editor.CaretOffset);
                }

                break;
            case "Completion":
                _ = Editor.ShowCompletionAsync();
                break;
            case "Signature":
                _ = Editor.ShowSignatureHelpAsync();
                break;
            default:
                break;
        }

        Editor.FocusText();
    }

    /// <summary>Formats the selection, or the whole text; Ctrl+Z takes it back.</summary>
    internal Task<bool> FormatAsync() =>
        DataContext is QueryDocumentViewModel viewModel ? Editor.TransformAsync(viewModel.FormatAsync) : Task.FromResult(false);

    private void OnResultTabMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && sender is TabItem { DataContext: QueryResultSet set } && DataContext is QueryDocumentViewModel viewModel &&
            viewModel.CloseResultCommand.CanExecute(set))
        {
            viewModel.CloseResultCommand.Execute(set);
            e.Handled = true;
        }
    }

    private void OnZoomReset(object sender, System.Windows.RoutedEventArgs e)
    {
        Editor.Zoom = 1;
        Editor.FocusText();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not QueryDocumentViewModel viewModel)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var run = e.Key == Key.F5 && modifiers == ModifierKeys.None;

        // Check without running, as SSMS's Parse.
        if (e.Key == Key.F5 && modifiers == ModifierKeys.Control)
        {
            viewModel.SelectedText = Editor.SelectedText;
            viewModel.SelectionLine = Editor.SelectionLine;
            if (viewModel.CheckCommand.CanExecute(null))
            {
                viewModel.CheckCommand.Execute(null);
            }

            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && modifiers == ModifierKeys.Control)
        {
            RunStatement(viewModel);
            e.Handled = true;
            return;
        }


        // DBeaver's "Execute in new tab" is Ctrl+\; Ctrl+Shift+Enter is easier on keyboards where \ needs AltGr.
        var runInNewTab = (e.Key == Key.Enter && modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) ||
            (e.Key is Key.Oem5 or Key.OemBackslash && modifiers == ModifierKeys.Control);
        if (run || runInNewTab)
        {
            viewModel.SelectedText = Editor.SelectedText;
            var command = run ? viewModel.RunCommand : viewModel.RunInNewTabCommand;
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }

            e.Handled = true;
        }
        else if (EditorAction(e.Key, modifiers) is { } action && Editor.IsKeyboardFocusWithin && !InFindBar)
        {
            Perform(action);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && !Editor.IsCompletionOpen && !InFindBar && viewModel.CancelCommand.CanExecute(null))
        {
            viewModel.CancelCommand.Execute(null);
            e.Handled = true;
        }
    }

    // The keyboard is in the editor's find bar: its keys are the bar's.
    private bool InFindBar => Editor.FindBar is { IsKeyboardFocusWithin: true };

    /// <summary>Puts the keyboard back in the editor (after the toolbar's database picker, for one).</summary>
    internal void FocusEditor() => Editor.FocusText();

    private void ShowCaret()
    {
        if (DataContext is QueryDocumentViewModel viewModel)
        {
            viewModel.SetCaret(Editor.CaretLine, Editor.CaretColumn, Editor.SelectionLength);
        }
    }
}

/// <summary>True for a result set tab (which can be closed), false for the messages tab.</summary>
public sealed class IsResultSetConverter : System.Windows.Data.IValueConverter
{
    public static IsResultSetConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => value is QueryResultSet;

    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}
