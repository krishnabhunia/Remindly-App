using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>Opt-in assistance for quick-add, editor titles and notes; never account or configuration fields.</summary>
internal sealed class TypingAssist
{
    private static readonly ConditionalWeakTable<TextBox, TypingAssist> Attached = new();
    private static readonly List<WeakReference<TypingAssist>> Active = new();
    private static readonly Regex Words = new(@"[\p{L}\p{M}][\p{L}\p{M}\p{Nd}'’\-]*", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static bool _installed;
    private readonly TextBox _box;
    private readonly Popup _popup;
    private readonly TextBlock _message = Ui.Sub("");
    private readonly Button _undo;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };
    private string? _before, _after;
    private IReadOnlyList<TypingEdit> _edits = Array.Empty<TypingEdit>();
    private bool _changing, _watching;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        EventManager.RegisterClassHandler(typeof(TextBox), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, e) =>
        {
            if (sender is not TextBox box || !ReferenceEquals(sender, e.OriginalSource) || box.IsReadOnly) return;
            var id = AutomationProperties.GetAutomationId(box);
            if (id is "quick-task-title" or "task-editor-title" || (box.AcceptsReturn && Window.GetWindow(box) is ItemEditor))
                Attached.GetValue(box, b => new TypingAssist(b)).Activate();
        }));
    }

    public static void ClearTransient()
    {
        foreach (var reference in Active.ToArray()) if (reference.TryGetTarget(out var helper)) helper.Hide();
        Active.RemoveAll(r => !r.TryGetTarget(out _));
        VoiceTypingStore.Ignored.Clear();
    }

    private TypingAssist(TextBox box)
    {
        _box = box;
        _message.TextWrapping = TextWrapping.Wrap;
        _message.MaxWidth = 420;
        _undo = WorkspaceUi.Identify(Ui.Btn("Undo correction", Undo), "typing-undo-correction", "Undo correction");
        var content = new Border { Padding = new Thickness(10), CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1), BorderBrush = Ui.Res("BorderBrush"), Background = Ui.Res("CardBrush"),
            Child = Ui.Stack(_message, Ui.Row(_undo, Ui.Btn("Close", Hide))) };
        _popup = new Popup { PlacementTarget = box, Placement = PlacementMode.Bottom, StaysOpen = true,
            AllowsTransparency = true, Child = content };
        _timer.Tick += (_, _) => Hide();
        box.PreviewTextInput += (_, e) =>
        {
            if (e.Text.Any(c => char.IsWhiteSpace(c) || ".,!?;:".Contains(c)))
                box.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(CorrectPrefix));
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) CorrectPrefix();
            if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) Hide();
        };
        box.TextChanged += (_, _) =>
        {
            // A cleared quick-add field or independently replaced prefix is no longer the editable correction.
            // Do not leave an Undo button that could change a different draft after a task was submitted.
            if (!_changing && _after != null && !box.Text.StartsWith(_after, StringComparison.Ordinal)) Hide();
        };
        box.ContextMenu = new ContextMenu();
        box.ContextMenuOpening += (_, _) => BuildContextMenu();
        box.Unloaded += (_, _) => { Hide(); if (_watching) VoiceTypingStore.Changed -= UpdateDictionary; _watching = false; };
        Active.Add(new WeakReference<TypingAssist>(this));
    }

    private void Activate()
    {
        if (_watching) return;
        _watching = true;
        VoiceTypingStore.Changed += UpdateDictionary;
        UpdateDictionary();
    }

    private void UpdateDictionary()
    {
        try
        {
            _box.Language = XmlLanguage.GetLanguage("en-IN");
            SpellCheck.SetIsEnabled(_box, VoiceTypingStore.Current.AutoCorrect);
            var dictionaries = SpellCheck.GetCustomDictionaries(_box);
            dictionaries.Clear();
            // Only explicitly saved personal words belong on disk. Session Ignore never enters this file.
            var path = Path.Combine(AppPaths.DataRoot, "typing-personal.lex");
            Directory.CreateDirectory(AppPaths.DataRoot);
            File.WriteAllLines(path, PersonalWords.Clean(VoiceTypingStore.Current.Dictionary));
            dictionaries.Add(new Uri(path, UriKind.Absolute));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // OS dictionary availability does not disable deterministic offline correction rules.
        }
    }

    private void CorrectPrefix()
    {
        if (_changing || !_box.IsKeyboardFocusWithin || _box.IsReadOnly || _box.SelectionLength != 0) return;
        int caret = _box.CaretIndex;
        if (caret == 0 || caret > 32768) return;
        string prefix = _box.Text[..caret];
        var corrected = TypingCorrections.Correct(prefix, VoiceTypingStore.Current, VoiceTypingStore.Ignored);
        if (!corrected.Changed) return;
        _changing = true;
        try
        {
            _box.BeginChange();
            _box.Select(0, caret); _box.SelectedText = corrected.After;
            _box.Select(corrected.After.Length, 0);
        }
        finally { _box.EndChange(); _changing = false; }
        _before = corrected.Before; _after = corrected.After; _edits = corrected.Edits;
        _message.Text = string.Join(" · ", corrected.Edits.Take(4).Select(e => e.Before + " → " + e.After));
        _undo.IsEnabled = true;
        _popup.IsOpen = true;
        _timer.Stop(); _timer.Start();
    }

    private void Undo()
    {
        if (_before == null || _after == null) return;
        if (!_box.Text.StartsWith(_after, StringComparison.Ordinal))
        { _message.Text = "This text has changed since the correction. Use the editor's Undo instead."; _undo.IsEnabled = false; return; }
        int caret = _box.CaretIndex;
        string before = _before, after = _after;
        foreach (var edit in _edits) VoiceTypingStore.Ignored.Add(edit.Before);
        _changing = true;
        try
        {
            _box.BeginChange();
            _box.Select(0, after.Length); _box.SelectedText = before;
            _box.Select(Math.Clamp(caret + before.Length - after.Length, 0, _box.Text.Length), 0);
        }
        finally { _box.EndChange(); _changing = false; }
        Hide(); _box.Focus();
    }

    private void BuildContextMenu()
    {
        var menu = _box.ContextMenu!;
        menu.Items.Clear();
        int position = _box.GetCharacterIndexFromPoint(Mouse.GetPosition(_box), true);
        if (position < 0) position = _box.CaretIndex;
        // Bound regex work even for a very long notes field; a personal word itself is limited to 64 characters.
        int offset = Math.Max(0, position - 128);
        string nearby = _box.Text.Substring(offset, Math.Min(256, _box.Text.Length - offset));
        var match = Words.Matches(nearby).Cast<Match>().FirstOrDefault(m => position >= offset + m.Index && position <= offset + m.Index + m.Length);
        if (match != null)
        {
            string word = match.Value; int start = offset + match.Index;
            bool Same() => start + word.Length <= _box.Text.Length && _box.Text.Substring(start, word.Length) == word;
            void Add(string label, Action action)
            {
                var item = new MenuItem { Header = label }; item.Click += (_, _) => action(); menu.Items.Add(item);
            }
            var error = _box.GetSpellingError(start);
            foreach (string suggestion in error?.Suggestions.Take(5) ?? Array.Empty<string>())
            {
                string replacement = suggestion;
                Add(replacement, () => { if (Same()) { _box.Select(start, word.Length); _box.SelectedText = replacement; } });
            }
            Add("Add “" + word + "” to dictionary", () =>
            {
                try { if (VoiceTypingStore.AddWord(word)) UpdateDictionary(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                { Ui.Info("The word could not be saved. " + ex.Message); }
            });
            Add("Ignore “" + word + "” for this session", () =>
            {
                if (!Same()) return;
                VoiceTypingStore.Ignored.Add(word);
                error?.IgnoreAll(); // WPF keeps this for the control lifetime; it does not write a dictionary file.
            });
            menu.Items.Add(new Separator());
        }
        foreach (var (label, command) in new[] { ("Undo", ApplicationCommands.Undo), ("Cut", ApplicationCommands.Cut),
                     ("Copy", ApplicationCommands.Copy), ("Paste", ApplicationCommands.Paste), ("Select all", ApplicationCommands.SelectAll) })
            menu.Items.Add(new MenuItem { Header = label, Command = command, CommandTarget = _box });
    }

    private void Hide()
    {
        _timer.Stop(); _popup.IsOpen = false; _message.Text = "";
        _before = _after = null; _edits = Array.Empty<TypingEdit>();
    }
}
