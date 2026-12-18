using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>Ephemeral changes for one editable phrase. Held only by its voice preview.</summary>
internal sealed record VoiceDictation(string Original, List<WordEdit> Edits)
{
    public string Corrected => TextCorrections.Apply(Original, Edits);
}

internal static class TypingAssist
{
    // WPF's installed offline dictionaries handle vocabulary. Disable text undo and clear the input
    // after every lookup, including failures. No spelling service, document history or transcript.
    private static TextBox? _checker;
    private static string[]? Spelling(string word)
    {
        try
        {
            if (_checker == null)
            {
                _checker = new TextBox { IsUndoEnabled = false, Language = XmlLanguage.GetLanguage("en-GB") };
                SpellCheck.SetIsEnabled(_checker, true);
            }
            _checker.Text = word;
            return _checker.GetSpellingError(0)?.Suggestions.Take(2).ToArray();
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or
            System.Runtime.InteropServices.COMException) { return null; }
        finally { _checker?.Clear(); }
    }

    public static VoiceDictation Dictation(string title) =>
        new(title, TextCorrections.Review(title, AppState.Current.Settings, Spelling));

    public static string Correct(string title) => Dictation(title).Corrected;

    private static void Change(string word, bool remove = false)
    {
        var state = AppState.Current;
        state.UpdateSettings(s => s with
        {
            PersonalDictionary = PersonalDictionary.Change(s.PersonalDictionary, word, remove, state.Now)
        });
    }

    // The same inline strip is used by typed fields and the voice preview. No popup steals keyboard focus.
    private static FrameworkElement Suggestion(WordEdit edit, Action dismiss)
    {
        var owner = AppState.Current.Settings.CloudLinkedUid;
        var data = AppState.Current.Data;
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        void Add(FrameworkElement element)
        {
            element.Margin = new Thickness(0, 2, 8, 2);
            row.Children.Add(element);
        }
        if (edit.Replacement is string corrected)
        {
            Add(Ui.Text($"Corrected   {edit.Original} → {corrected}"));
            Add(WorkspaceUi.Identify(Ui.Btn("Undo correction", dismiss), "undo-correction", "Undo correction"));
        }
        else
        {
            Add(Ui.Text($"Keep “{edit.Original}”?"));
            Add(WorkspaceUi.Identify(Ui.Btn("Add to dictionary", () =>
            {
                dismiss();
                if (AppState.Current.Data == data && AppState.Current.Settings.CloudLinkedUid == owner)
                    Change(edit.Original);
            }), "add-to-dictionary", "Add to dictionary"));
            Add(Ui.Btn("Ignore", dismiss));
        }
        return new Border
        {
            Background = Ui.Res(edit.Replacement == null ? "AmberSoftBrush" : "SuccessSoftBrush"),
            Child = row, CornerRadius = new(6), Padding = new Thickness(9, 4, 4, 4), Margin = new Thickness(0, 4, 0, 2)
        };
    }

    public static FrameworkElement? Strip(VoiceDictation dict, Action<string> replace)
    {
        if (dict.Edits.Count == 0) return null;
        var lines = new StackPanel();
        foreach (var edit in dict.Edits.ToArray())
        {
            FrameworkElement? line = null;
            line = Suggestion(edit, () =>
            {
                lines.Children.Remove(line!);
                if (dict.Edits.Remove(edit) && edit.Replacement != null) replace(dict.Corrected);
            });
            lines.Children.Add(line);
        }
        return new ScrollViewer { MaxHeight = 126, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = lines };
    }

    /// <summary>Opt-in only. Queries, commands, URLs, secrets and settings entry fields never attach.</summary>
    public static FrameworkElement Field(TextBox input, UIElement? row = null)
    {
        var strip = new StackPanel();
        var edits = new List<WordEdit>();
        // Tabbing through an editor must not change an existing title, list name or note.
        bool busy = false, finalWordReviewed = true;
        void Render()
        {
            strip.Children.Clear();
            foreach (var edit in edits.TakeLast(4))
                strip.Children.Add(Suggestion(edit, () =>
                {
                    if (!edits.Remove(edit)) return;
                    if (edit.Replacement is string value && edit.Start + value.Length <= input.Text.Length &&
                        input.Text.AsSpan(edit.Start, value.Length).SequenceEqual(value))
                    {
                        Replace(edit.Start, value, edit.Original);
                        input.Focus();
                    }
                    Render();
                }));
        }
        void Replace(int start, string old, string value)
        {
            int caret = input.CaretIndex;
            busy = true;
            try
            {
                input.Select(start, old.Length);
                input.SelectedText = value;
                input.CaretIndex = Math.Clamp(caret >= start + old.Length ? caret + value.Length - old.Length : caret,
                    0, input.Text.Length);
                for (int i = 0; i < edits.Count; i++)
                    if (edits[i].Start > start) edits[i] = edits[i] with { Start = edits[i].Start + value.Length - old.Length };
            }
            finally { busy = false; }
        }
        void Complete(int end, int from)
        {
            if (busy || end == 0 || input.IsReadOnly) return;
            var text = input.Text[..end];
            var changes = TextCorrections.Review(text, AppState.Current.Settings, Spelling, from);
            foreach (var edit in changes.AsEnumerable().Reverse())
            {
                if (edits.Any(e => e.Start == edit.Start)) continue;
                if (edit.Replacement is string fix) Replace(edit.Start, edit.Original, fix);
                edits.Add(edit);
            }
            if (changes.Count == 0) return;
            edits.Sort((a, b) => a.Start.CompareTo(b.Start));
            if (edits.Count > 4) edits.RemoveRange(0, edits.Count - 4);
            Render();
        }
        input.TextChanged += (_, args) =>
        {
            if (busy) return;
            finalWordReviewed = !input.IsLoaded;
            var change = args.Changes.Count == 1 ? args.Changes.First() : null;
            if (change == null || !input.IsKeyboardFocused || input.Text.Length == 0)
            {
                edits.Clear();
                strip.Children.Clear();
                return;
            }
            // Once an edited word is changed directly the old Undo must never replace it.
            if (edits.RemoveAll(e =>
            {
                int end = e.Start + (e.Replacement ?? e.Original).Length;
                return change.Offset < end || change.Offset == end && end < input.Text.Length &&
                    !char.IsWhiteSpace(input.Text[end]) && !char.IsPunctuation(input.Text[end]);
            }) > 0) Render();
            if (change.AddedLength <= 0 || args.UndoAction is UndoAction.Undo or UndoAction.Redo) return;
            int end = Math.Min(input.Text.Length, change.Offset + change.AddedLength);
            while (end > change.Offset && !char.IsWhiteSpace(input.Text[end - 1])) end--;
            if (end > change.Offset) Complete(end, Math.Max(0, change.Offset - 1));
        };
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Tab or Key.Enter) || finalWordReviewed ||
                input.Text.Length == 0 || char.IsWhiteSpace(input.Text[^1])) return;
            string before = input.Text;
            Complete(before.Length, before.Length - 1);
            finalWordReviewed = true;
            // Do not silently save a quick add on the same Enter that changed its last word.
            // A second Enter accepts the visible result (including any one-click Undo).
            if (e.Key == Key.Enter && !input.AcceptsReturn && input.Text != before) e.Handled = true;
        };
        return Ui.Stack(row ?? input, new ScrollViewer
        {
            Content = strip, MaxHeight = 116, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
    }

    public static FrameworkElement Settings()
    {
        var state = AppState.Current;
        var settings = state.Settings;
        var panel = Ui.Stack(Ui.H2("Typing and dictation"));
        void Toggle(string id, string label, bool enabled, Action<bool> update)
        {
            panel.Children.Add(WorkspaceUi.Identify(Ui.Setting(label, enabled, update), id, label));
        }
        Toggle("typing-spelling", "Correct spelling", settings.CorrectSpelling,
            on => state.UpdateSettings(s => s with { CorrectSpelling = on }));
        Toggle("typing-grammar", "Fix simple grammar", settings.CorrectGrammar,
            on => state.UpdateSettings(s => s with { CorrectGrammar = on }));
        panel.Children.Add(Ui.Sub("Corrections stay on this PC. Choose Undo correction to restore the original text."));
        panel.Children.Add(Ui.H2("Personal dictionary"));
        panel.Children.Add(Ui.Sub(settings.CloudSyncEnabled && App.Cloud?.LinkedToSignedIn == true
            ? "Sync enabled · Words sync with this account’s phone when available."
            : "Saved in this profile. Enable sync with the same account to share words with your phone."));
        var box = WorkspaceUi.Identify(new TextBox { MaxLength = 64, MinWidth = 100 }, "dictionary-word", "Dictionary word");
        var message = Ui.Sub("");
        void AddWord()
        {
            string word = box.Text.Trim();
            if (!PersonalDictionary.Valid(word)) { message.Text = "Enter a single word, up to 64 letters."; return; }
            if (state.Settings.PersonalDictionary.Any(w => !w.Removed &&
                word.Normalize().Equals(w.Word.Normalize(), StringComparison.OrdinalIgnoreCase)))
            { message.Text = "This word is already in your dictionary."; return; }
            box.Clear();
            Change(word);
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddWord(); } };
        var add = WorkspaceUi.Identify(Ui.Primary("Add word", AddWord), "dictionary-add", "Add word");
        panel.Children.Add(Ui.Columns("*,10,Auto", box, new Border(), add));
        panel.Children.Add(message);
        foreach (var word in settings.PersonalDictionary.Where(w => !w.Removed))
            panel.Children.Add(Ui.Columns("*,Auto", Ui.Text(word.Word),
                WorkspaceUi.Identify(Ui.Btn("Remove", () => Change(word.Word, true)), "dictionary-remove", $"Remove {word.Word} from dictionary")));
        return panel;
    }
}
