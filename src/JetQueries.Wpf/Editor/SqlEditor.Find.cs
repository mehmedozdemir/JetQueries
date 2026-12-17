using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace JetQueries.Wpf.Editor;

/// <summary>
/// Find and replace (Ctrl+F, Ctrl+H, F3, Shift+F3): a bar over the top right corner, every match tinted, the current
/// one selected. Searching runs in the background on a copy of the text. Case is compared culture-invariantly, so
/// that "select" finds SELECT on a Turkish system too.
/// </summary>
public partial class SqlEditor
{
    /// <summary>More matches than this are counted as "10000+" and not all tinted.</summary>
    private const int MaxMatches = 10000;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    private FindReplaceBar? _findBar;
    private Regex? _findRegex;
    private List<(int Offset, int Length)> _matches = [];
    private int _findVersion;
    private bool _tooManyMatches;
    private DispatcherTimer? _findTimer;

    /// <summary>Whether the find bar is showing.</summary>
    public bool IsFindOpen => _findBar is { Visibility: Visibility.Visible };

    /// <summary>The matches found (offset, length), at most 10 000.</summary>
    public IReadOnlyList<(int Offset, int Length)> FindMatches => _matches;

    /// <summary>The bar, for tests.</summary>
    internal FindReplaceBar? FindBar => _findBar;

    /// <summary>Where the last search ended: a task that completes when the matches are shown (for tests).</summary>
    internal Task FindCompletion { get; private set; } = Task.CompletedTask;

    private void SetUpFind()
    {
        PreviewKeyDown += OnFindKeys;
        _editor.TextArea.TextView.BackgroundRenderers.Add(new FindRenderer(this));

        // Typing while the bar is open finds again once typing pauses.
        _editor.Document.Changed += (_, _) =>
        {
            if (IsFindOpen)
            {
                _findTimer ??= NewFindTimer();
                _findTimer.Stop();
                _findTimer.Start();
            }
        };
    }

    private DispatcherTimer NewFindTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Search();
        };
        return timer;
    }

    /// <summary>Opens the bar with the selected word (or the last search), and the replace row when asked.</summary>
    public void OpenFind(bool replace)
    {
        if (IsSingleLine)
        {
            return;
        }

        var bar = EnsureFindBar();
        var selected = _editor.SelectedText;
        if (selected.Length > 0 && !selected.Contains('\n', StringComparison.Ordinal))
        {
            bar.FindText = selected;
        }

        bar.IsReplaceShown = replace && !IsReadOnly;
        bar.Visibility = Visibility.Visible;
        Search();
        Dispatcher.BeginInvoke(() =>
        {
            if (replace && bar.IsReplaceShown && bar.FindText.Length > 0)
            {
                bar.FocusReplace();
            }
            else
            {
                bar.FocusFind();
            }
        }, DispatcherPriority.Input);
    }

    /// <summary>Closes the bar; the caret goes back to the text, the matches are no longer tinted.</summary>
    public void CloseFind()
    {
        if (_findBar is null || !IsFindOpen)
        {
            return;
        }

        _findBar.Visibility = Visibility.Collapsed;
        _findVersion++;
        _matches = [];
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        _editor.TextArea.Focus();
    }

    /// <summary>Selects the next match after the selection (or the previous one before it), wrapping at the ends.</summary>
    /// <returns>False when there is none.</returns>
    public bool FindNext(bool forward)
    {
        if (_matches.Count == 0)
        {
            return false;
        }

        var start = _editor.SelectionLength > 0 ? _editor.SelectionStart : _editor.CaretOffset;
        var end = start + _editor.SelectionLength;
        var index = forward
            ? _matches.FindIndex(m => m.Offset >= end && !(m.Offset == start && m.Length == _editor.SelectionLength))
            : _matches.FindLastIndex(m => m.Offset < start);
        if (index < 0)
        {
            index = forward ? 0 : _matches.Count - 1;
        }

        Select(_matches[index]);
        UpdateFindCount();
        return true;
    }

    /// <summary>Replaces the selected match (when the selection is one) and goes to the next one.</summary>
    public void ReplaceCurrent()
    {
        if (_findBar is null || _findRegex is null || IsReadOnly)
        {
            return;
        }

        var selection = (_editor.SelectionStart, _editor.SelectionLength);
        if (_matches.Contains(selection) && _findRegex.Match(_editor.Document.Text, selection.SelectionStart) is { Success: true } match &&
            match.Index == selection.SelectionStart && match.Length == selection.SelectionLength)
        {
            var replacement = Replacement(match, _findBar.ReplaceText);
            _editor.Document.Replace(selection.SelectionStart, selection.SelectionLength, replacement);
            _editor.Select(selection.SelectionStart + replacement.Length, 0);
            Search(then: () => FindNext(forward: true));
            return;
        }

        FindNext(forward: true);
    }

    /// <summary>Replaces every match in one step (one undo puts them all back); how many were replaced.</summary>
    public async Task<int> ReplaceAllAsync()
    {
        if (_findBar is null || _findRegex is not { } regex || IsReadOnly)
        {
            return 0;
        }

        var document = _editor.Document;
        var version = document.Version;
        var text = document.Text;
        var replace = _findBar.ReplaceText;
        var useRegex = _findBar.UseRegex;
        var edits = await Task.Run(() => regex.Matches(text).Where(static m => m.Length > 0)
            .Select(m => (m.Index, m.Length, Text: useRegex ? m.Result(replace) : replace)).ToList()).ConfigureAwait(true);

        // The text changed meanwhile: nothing is replaced rather than the wrong places.
        if (edits.Count == 0 || !ReferenceEquals(document, _editor.Document) || version is null || document.Version is not { } now || version.CompareAge(now) != 0)
        {
            return 0;
        }

        document.BeginUpdate();
        try
        {
            for (var i = edits.Count - 1; i >= 0; i--)
            {
                document.Replace(edits[i].Index, edits[i].Length, edits[i].Text);
            }
        }
        finally
        {
            document.EndUpdate();
        }

        Search(then: () => _findBar.ShowCount(Format(Strings.FindReplaced, edits.Count), invalid: false));
        return edits.Count;
    }

    private string Replacement(Match match, string replace) => _findBar!.UseRegex ? match.Result(replace) : replace;

    private FindReplaceBar EnsureFindBar()
    {
        if (_findBar is not null)
        {
            return _findBar;
        }

        var bar = new FindReplaceBar { Visibility = Visibility.Collapsed };
        bar.QueryChanged += (_, _) => Search(then: SelectFirstFromCaret);
        bar.MoveRequested += (_, forward) => FindNext(forward);
        bar.ReplaceRequested += (_, _) => ReplaceCurrent();
        bar.ReplaceAllRequested += (_, _) => _ = ReplaceAllAsync();
        bar.CloseRequested += (_, _) => CloseFind();
        if (Content is Grid grid)
        {
            grid.Children.Add(bar);
        }

        _findBar = bar;
        return bar;
    }

    // Typing in the find box shows the first match from where the caret was, as editors do.
    private void SelectFirstFromCaret()
    {
        if (_matches.Count > 0)
        {
            var caret = _editor.SelectionLength > 0 ? _editor.SelectionStart : _editor.CaretOffset;
            var index = _matches.FindIndex(m => m.Offset >= caret);
            Select(_matches[index < 0 ? 0 : index]);
            UpdateFindCount();
        }
    }

    /// <summary>Finds the matches of the bar's text in the background; <paramref name="then"/> runs once they are shown.</summary>
    private void Search(Action? then = null)
    {
        var version = ++_findVersion;
        if (_findBar is not { } bar || bar.FindText.Length == 0)
        {
            _findRegex = null;
            _matches = [];
            _findBar?.ShowCount(string.Empty, invalid: false);
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
            FindCompletion = Task.CompletedTask;
            return;
        }

        try
        {
            _findRegex = BuildRegex(bar.FindText, bar.MatchCase, bar.WholeWord, bar.UseRegex);
        }
        catch (ArgumentException)
        {
            _findRegex = null;
            _matches = [];
            bar.ShowCount(Strings.FindBadPattern, invalid: true);
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
            FindCompletion = Task.CompletedTask;
            return;
        }

        var regex = _findRegex;
        var snapshot = _editor.Document.CreateSnapshot();
        FindCompletion = SearchAsync();

        async Task SearchAsync()
        {
            List<(int, int)> found;
            bool more;
            try
            {
                (found, more) = await Task.Run(() => FindAll(regex, snapshot.Text)).ConfigureAwait(true);
            }
            catch (RegexMatchTimeoutException)
            {
                (found, more) = ([], false);
            }

            if (version != _findVersion)
            {
                return;
            }

            _matches = found;
            _tooManyMatches = more;
            UpdateFindCount();
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
            then?.Invoke();
        }
    }

    private static (List<(int, int)> Matches, bool More) FindAll(Regex regex, string text)
    {
        var matches = new List<(int, int)>();
        for (var match = regex.Match(text); match.Success; match = match.NextMatch())
        {
            if (match.Length == 0)
            {
                continue;
            }

            if (matches.Count == MaxMatches)
            {
                return (matches, true);
            }

            matches.Add((match.Index, match.Length));
        }

        return (matches, false);
    }

    /// <summary>The expression for a search: the text as it is unless it is a regular expression; invariant case.</summary>
    internal static Regex BuildRegex(string text, bool matchCase, bool wholeWord, bool useRegex)
    {
        var pattern = useRegex ? text : Regex.Escape(text);
        if (wholeWord)
        {
            pattern = @"(?<![\w])(?:" + pattern + @")(?![\w])";
        }

        var options = RegexOptions.Multiline | RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        return new Regex(pattern, options, MatchTimeout);
    }

    private void Select((int Offset, int Length) match)
    {
        _editor.Select(match.Offset, match.Length);
        var location = _editor.Document.GetLocation(match.Offset);
        _editor.ScrollTo(location.Line, location.Column);
    }

    private void UpdateFindCount()
    {
        if (_findBar is null)
        {
            return;
        }

        var total = _tooManyMatches ? MaxMatches.ToString(CultureInfo.CurrentCulture) + "+" : _matches.Count.ToString(CultureInfo.CurrentCulture);
        var current = _matches.FindIndex(m => m.Offset == _editor.SelectionStart && m.Length == _editor.SelectionLength);
        _findBar.ShowCount(
            _matches.Count == 0 ? Strings.FindNoResults
            : current >= 0 ? Format(Strings.FindPosition, current + 1, total)
            : Format(Strings.FindCount, total),
            invalid: false);
    }

    private static string Format(string format, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(format), values);

    // Ctrl+F and Ctrl+H open the bar; F3 and Shift+F3 go on with the last search even when it is closed; Esc closes it.
    private void OnFindKeys(object sender, KeyEventArgs e)
    {
        if (IsSingleLine)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Control && e.Key is Key.F or Key.H)
        {
            OpenFind(replace: e.Key == Key.H);
            e.Handled = true;
        }
        else if (e.Key == Key.F3 && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            if (_findBar is { } bar && bar.FindText.Length > 0)
            {
                if (_matches.Count == 0 || !IsFindOpen)
                {
                    bar.Visibility = Visibility.Visible;
                    Search(then: () => FindNext(modifiers == ModifierKeys.None));
                }
                else
                {
                    FindNext(modifiers == ModifierKeys.None);
                }
            }
            else
            {
                OpenFind(replace: false);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape && modifiers == ModifierKeys.None && IsFindOpen && !IsCompletionOpen && _editor.TextArea.IsKeyboardFocusWithin)
        {
            CloseFind();
            e.Handled = true;
        }
    }

    /// <summary>Tints every match on screen; the current one is the selection.</summary>
    private sealed class FindRenderer(SqlEditor owner) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!owner.IsFindOpen || owner._matches.Count == 0 || !textView.VisualLinesValid || textView.VisualLines.Count == 0 ||
                owner.TryFindResource("Brush.Warning") is not SolidColorBrush { Color: var color })
            {
                return;
            }

            var brush = new SolidColorBrush(Color.FromArgb(0x48, color.R, color.G, color.B));
            brush.Freeze();
            var first = textView.VisualLines[0].FirstDocumentLine.Offset;
            var last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
            var length = owner._editor.Document.TextLength;
            var start = owner._matches.FindIndex(m => m.Offset + m.Length >= first);
            if (start < 0)
            {
                return;
            }

            var builder = new BackgroundGeometryBuilder { CornerRadius = 2, AlignToWholePixels = true };
            for (var i = start; i < owner._matches.Count && owner._matches[i].Offset <= last; i++)
            {
                var (offset, matchLength) = owner._matches[i];
                if (offset + matchLength <= length)
                {
                    builder.AddSegment(textView, new TextSegment { StartOffset = offset, Length = matchLength });
                }
            }

            if (builder.CreateGeometry() is { } geometry)
            {
                drawingContext.DrawGeometry(brush, null, geometry);
            }
        }
    }
}
