using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Remindly.App.Views;
using Remindly.Core;

namespace Remindly.App.Services;

/// <summary>One microphone and one volatile set of commands per main window, even across page or design changes.</summary>
internal sealed partial class VoiceController
{
    private readonly MainWindow _main;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly VoiceHistory _history = new();
    private readonly StackPanel _rows = Ui.Stack();
    private readonly StackPanel _popup = Ui.Stack();
    private readonly Dictionary<VoiceHistory.Entry, TextBlock> _times = new();
    private VoiceHistory.Entry? _preview;
    private bool _compact, _gear, _ticking;
    private int _listen;
    private (string, string?, string?) _owner;
    private string _corner = "";
    private static (string, string?, string?) Owner =>
        (ProfileHub.Id, App.Cloud?.Auth?.Uid, AppState.Current.Settings.CloudLinkedUid);
    private static long Now => Environment.TickCount64;
    // Dispatcher-bound. A modal confirmation can outlive the preview's remaining Undo window.
    private static long _dispatchDeadline = long.MaxValue;
    internal static bool WithinDeadline => Now < _dispatchDeadline;
    private static AppSettings Preferences => AppState.Current.Settings;
    internal VoiceHistory History => _history;

    internal VoiceController(MainWindow main)
    {
        _main = main;
        _owner = Owner;
        _main.VoicePopup.Child = new ScrollViewer { Content = _popup, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        WorkspaceUi.Identify(_main.VoicePopup, "voice-popup", "Voice actions");
        _main.Page.LayoutUpdated += (_, _) => Position();
        _history.Problem += message => main.Snack(message);
        _timer.Tick += (_, _) => Tick();
        if (App.Cloud != null) App.Cloud.Changed += () => main.Dispatcher.BeginInvoke(() => CheckOwner());
    }

    private bool CheckOwner()
    {
        if (_owner == Owner) return true;
        Clear();
        return false;
    }

    internal void Clear()
    {
        _owner = Owner;
        _history.Clear();
        ClosePreview();
        _compact = _gear = false;
        DrawPopup();
    }

    private void Position()
    {
        if (!_main.VoiceLayer.IsVisible || !_main.Page.IsVisible) return;
        var page = _main.Page;
        if (!page.IsDescendantOf(_main.ShellHost)) return;
        var at = page.TranslatePoint(new Point(0, 0), _main.ShellHost);
        var frame = new Thickness(Math.Max(0, at.X), Math.Max(0, at.Y),
            Math.Max(0, _main.ShellHost.ActualWidth - at.X - page.ActualWidth),
            Math.Max(0, _main.ShellHost.ActualHeight - at.Y - page.ActualHeight));
        if (_main.VoiceLayer.Margin != frame) _main.VoiceLayer.Margin = frame;
        _main.VoicePreview.MaxHeight = Math.Max(80, page.ActualHeight * 0.46);
        var corner = Preferences.VoiceCorner;
        _main.VoicePopup.HorizontalAlignment = corner is "tr" or "br" ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        _main.VoicePopup.VerticalAlignment = corner is "tl" or "tr" ? VerticalAlignment.Top : VerticalAlignment.Bottom;
    }

    private void SyncLayer()
    {
        bool active = _main.VoicePreview.Content != null || _history.Entries.Count != 0;
        _main.VoiceLayer.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (active) { Position(); _timer.Start(); } else _timer.Stop();
    }

    private void Tick()
    {
        if (_ticking || !CheckOwner()) return;
        _ticking = true;
        try
        {
            var now = Now;
            int count = _history.Entries.Count;
            bool pending = _history.Entries.Any(x => x.Pending && !x.Held);
            _history.Advance(now, () => Now);
            now = Now;
            if (!Preferences.VoiceEnabled)
                foreach (var hold in _history.Entries.Where(x => x.Pending).ToArray()) _history.Undo(hold, now);
            if (_preview != null && (!_history.Entries.Contains(_preview) || !_preview.Pending)) ClosePreview();
            if (_corner != Preferences.VoiceCorner || count != _history.Entries.Count ||
                pending != _history.Entries.Any(x => x.Pending && !x.Held) ||
                _times.Keys.Any(x => !x.Pending && _pendingRows.Contains(x))) DrawPopup();
            foreach (var (entry, label) in _times) label.Text = entry.SecondsLeft(now) + "s";
        }
        finally { _ticking = false; }
    }

    internal bool Shortcut(Key key, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Control && key == Key.Space) { Listen(VoiceMode.Command); return true; }
        if (key != Key.Escape || modifiers != ModifierKeys.None || _main.VoicePreview.Content == null) return false;
        CancelPreview();
        return true;
    }

    internal async void Listen(VoiceMode mode)
    {
        CheckOwner();
        if (VoiceInput.Listening) { ClosePreview(); return; }
        if (!Preferences.VoiceEnabled) { _main.Snack("Voice commands are off. Enable them in Settings → Voice."); return; }
        var round = ++_listen;
        var origin = _main.Page.Content;
        var quick = (origin as ItemsView)?.QuickVoiceList;
        Preview("", mode switch {
            VoiceMode.Add => "Listening… Say a task.",
            VoiceMode.Search => "Listening… Say what to find.",
            _ => "Listening… Say one command."
        }, ActionButton("Stop", "stop", ClosePreview));
        var result = await VoiceInput.ListenOnceAsync();
        if (round != _listen || !CheckOwner()) return;
        if (!_main.IsVisible || !Preferences.VoiceEnabled || origin != _main.Page.Content) { ClosePreview(); return; }
        if (result.Problem != null) { Error(result.Problem, mode); return; }
        if (result.Text == null) { ClosePreview(); return; }
        Heard(result.Text, mode, quick);
    }

    private void Error(string message, VoiceMode mode) =>
        Preview("", message, ActionButton("Try again", "retry", () => Listen(mode)),
            ActionButton("What can I say?", "help", ShowHelp), ActionButton("Close", "close", ClosePreview));

    internal void Heard(string raw, VoiceMode mode, long? quickListId = null)
    {
        if (!CheckOwner() || !Preferences.VoiceEnabled) return;
        var text = string.Join(" ", raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', '?', '!', ',');
        string words = text.ToLowerInvariant();
        if (mode == VoiceMode.Command)
        {
            if (words is "undo" or "undo last" or "cancel last" or "undo all")
            {
                ClosePreview();
                if (words == "undo all") _history.UndoAll(Now);
                else if (_history.Entries.FirstOrDefault() is { } last) _history.Undo(last, Now);
                DrawPopup(); return;
            }
            if (words is "what can i say" or "voice help" or "help") { ShowHelp(); return; }
        }
        VoiceDictation? dictation = null;
        string Correct(string title)
        {
            dictation = TypingAssist.Dictation(title);
            return dictation.Corrected;
        }

        VoicePlan? plan;
        try
        {
            var parsed = VoiceCommands.Parse(text, mode, Preferences.TaskLists);
            plan = parsed.Kind == VoiceKind.Search ? Search(parsed.Text)
                : mode == VoiceMode.Search ? null
                : mode == VoiceMode.Add
                    ? VoiceTasks.Resolve(text, mode, quickListId, Correct)
                    : VoiceSettings.Resolve(text, _main) ?? ContextAction(text) ?? Navigate(text) ??
                      VoiceTasks.Resolve(text, mode, quickListId, Correct) ?? ButtonPlan(text);
        }
        catch (Exception) { plan = null; }
        if (plan == null || plan.Problem != null)
        {
            Error(plan?.Problem ?? "I couldn’t match that command. Try “Add buy milk” or “Open Settings”.", mode);
            return;
        }
        if (plan.Choices is { Count: > 0 } choices)
        {
            var buttons = choices.Select((choice, i) => ActionButton(choice.Summary, "choice-" + i,
                () => Schedule(text, choice, dictation))).ToList();
            buttons.Add(ActionButton("Cancel", "cancel", ClosePreview));
            Preview(text, plan.Summary, buttons.ToArray());
            return;
        }
        Schedule(text, plan, dictation);
    }

    private readonly Dictionary<VoiceHistory.Entry, FrameworkElement> _corrections = new();
    private readonly HashSet<VoiceHistory.Entry> _pendingRows = new();

    private void Schedule(string text, VoicePlan plan, VoiceDictation? dictation)
    {
        if (plan.Problem != null) { Error(plan.Problem, VoiceMode.Command); return; }
        var owner = Owner;
        long deadline = long.MaxValue;
        var entry = _history.Schedule(plan.Summary, Now, Preferences.VoiceUndoSeconds, plan.Held, () =>
        {
            if (owner != Owner || !_main.IsVisible || !_main.IsEnabled || !Preferences.VoiceEnabled) return null;
            _dispatchDeadline = deadline;
            try { return WithinDeadline ? plan.Apply() : null; }
            finally { _dispatchDeadline = long.MaxValue; }
        });
        if (!plan.Held) deadline = entry.Deadline;
        if (dictation != null && plan.ReplaceText != null)
        {
            var strip = TypingAssist.Strip(dictation, replacement =>
            {
                if (!CheckOwner() || !_history.Entries.Contains(entry) || Now >= entry.Deadline) return;
                try { plan.ReplaceText(replacement); }
                catch (InvalidOperationException) { _main.Snack("This changed again. Review the item first."); }
            });
            if (strip != null) _corrections[entry] = strip;
        }
        Preview(text, plan.Summary, ActionButton("Cancel", "cancel", CancelPreview));
        _preview = entry;
        DrawPopup();
    }

    private void Undo(VoiceHistory.Entry entry)
    {
        if (!CheckOwner()) return;
        _history.Undo(entry, Now);
        if (_preview == entry) ClosePreview();
        DrawPopup();
    }

    private void CancelPreview()
    {
        if (_preview != null) Undo(_preview);
        else ClosePreview();
    }

    private void ClosePreview()
    {
        ++_listen;
        if (VoiceInput.Listening) VoiceInput.Stop();
        _preview = null;
        _main.VoicePreview.Content = null;
        SyncLayer();
    }

    private static Button ActionButton(string label, string id, Action click) =>
        WorkspaceUi.Identify(Ui.Btn(label, click), "voice-" + id, label);

    private void Preview(string heard, string summary, params Button[] commands)
    {
        _preview = null;
        var buttons = new WrapPanel();
        foreach (var b in commands) { b.Margin = new Thickness(0, 6, 8, 0); buttons.Children.Add(b); }
        var panel = Ui.Stack();
        if (heard.Length != 0) panel.Children.Add(Ui.Sub("Heard “" + heard + "”"));
        panel.Children.Add(Ui.Text(summary, 14, FontWeights.SemiBold));
        panel.Children.Add(buttons);
        var bar = WorkspaceUi.Identify(Ui.Card(panel), "voice-bar", "Voice preview");
        bar.MaxWidth = 570;
        bar.Background = Ui.Res("AccentSoftBrush");
        _main.VoicePreview.Content = new ScrollViewer { Content = bar, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        SyncLayer();
    }

    private void DrawPopup()
    {
        var live = _history.Entries;
        _corner = Preferences.VoiceCorner;
        _popup.Children.Clear();
        _rows.Children.Clear();
        _times.Clear();
        _pendingRows.Clear();
        foreach (var stale in _corrections.Keys.Where(k => !live.Contains(k)).ToArray()) _corrections.Remove(stale);
        _main.VoicePopup.Visibility = live.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SyncLayer();
        if (live.Count == 0) { _gear = false; return; }

        var gear = WorkspaceUi.RowIcon("voice-gear", "Popup settings", Glyphs.Settings,
            () => { _gear = !_gear; DrawPopup(); }, round: false);
        gear.Margin = new Thickness(4, 0, 8, 0);
        var fold = ActionButton(_compact ? "Expand" : "Collapse", "collapse", () => { _compact = !_compact; DrawPopup(); });
        var header = new WrapPanel();
        header.Children.Add(Ui.Text(_compact ? $"Voice · {live.Count}   " : "Voice actions    ", 15, FontWeights.SemiBold));
        if (_compact)
        {
            var last = live[0];
            header.Children.Add(Counter(last));
            header.Children.Add(ActionButton(last.Pending ? "Cancel" : "Undo last", "last", () => Undo(last)));
        }
        header.Children.Add(gear);
        header.Children.Add(fold);
        _popup.Children.Add(header);
        if (_gear) _popup.Children.Add(Choices(true));
        if (_compact) return;

        int number = 0;
        foreach (var entry in live)
        {
            var title = !entry.Pending && entry.Label.StartsWith("Will add ", StringComparison.Ordinal)
                ? "Added " + entry.Label[9..] : entry.Label;
            var line = Ui.Columns("*,Auto,Auto", Ui.Text(title + (entry.Held ? " · Waiting" : ""), 13,
                    color: Ui.Res(entry.Held ? "AmberBrush" : "InkBrush")),
                Counter(entry), ActionButton(entry.Pending ? "Cancel" : "Undo", "undo-" + number++, () => Undo(entry)));
            line.Margin = new Thickness(0, 5, 0, 5);
            _rows.Children.Add(line);
            if (!entry.Pending && _corrections.TryGetValue(entry, out var strip)) _rows.Children.Add(strip);
        }
        _popup.Children.Add(_rows);
        _popup.Children.Add(ActionButton("Undo all", "all", () =>
        {
            if (CheckOwner()) _history.UndoAll(Now);
            ClosePreview();
            DrawPopup();
        }));
    }

    private TextBlock Counter(VoiceHistory.Entry entry)
    {
        var timer = Ui.Text(entry.SecondsLeft(Now) + "s", 13, FontWeights.SemiBold, Ui.Res("AccentInkBrush"));
        timer.Margin = new Thickness(8, 0, 8, 0);
        timer.VerticalAlignment = VerticalAlignment.Center;
        _times[entry] = timer;
        if (entry.Pending) _pendingRows.Add(entry);
        return timer;
    }

    private static FrameworkElement Choices(bool popup)
    {
        var times = VoicePreferences.UndoTimes;
        var corners = VoicePreferences.Corners;
        var time = new ComboBox { ItemsSource = times.Select(n => n + " seconds"), MinWidth = 125,
            SelectedIndex = Math.Max(0, Array.IndexOf(times, Preferences.VoiceUndoSeconds)) };
        var corner = new ComboBox { ItemsSource = corners.Select(x => x.Label), MinWidth = 135,
            SelectedIndex = Math.Max(0, Array.FindIndex(corners, c => c.Code == Preferences.VoiceCorner)) };
        string id = popup ? "voice-popup-" : "settings-voice-";
        WorkspaceUi.Identify(time, id + "time", "Undo time");
        WorkspaceUi.Identify(corner, id + "corner", "Popup corner");
        void Save(Func<AppSettings, AppSettings> change)
        {
            AppState.Current.UpdateSettingsQuiet(change);
            var main = App.Current.Main;
            if (popup && main.Page.Content is SettingsView view) view.Refresh();
            if (!popup) main.Voice.DrawPopup();
            main.Voice.Position();
        }
        time.SelectionChanged += (_, _) => { if (time.SelectedIndex >= 0) Save(s => s with { VoiceUndoSeconds = times[time.SelectedIndex] }); };
        corner.SelectionChanged += (_, _) => { if (corner.SelectedIndex >= 0) Save(s => s with { VoiceCorner = corners[corner.SelectedIndex].Code }); };
        var pick = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
        var first = Ui.Stack(Ui.Sub("Undo time"), time);
        first.Margin = new Thickness(0, 0, 10, 0);
        pick.Children.Add(first);
        pick.Children.Add(Ui.Stack(Ui.Sub("Popup corner"), corner));
        return pick;
    }

    internal static FrameworkElement Settings()
    {
        var enabled = Ui.Setting("Voice commands", Preferences.VoiceEnabled, on =>
        {
            AppState.Current.UpdateSettingsQuiet(s => s with { VoiceEnabled = on });
            if (!on) App.Current.Main.Voice.Clear();
        }, "Use a microphone or Ctrl + Space. Press Esc to stop.");
        return Ui.Stack(Ui.H2("Voice input"), enabled,
            Ui.Sub("One sentence at a time, offline on this PC. English (India) preferred. No recording or transcript history."),
            ActionButton("What can I say?", "examples", () => App.Current.Main.Voice.ShowHelp()),
            Ui.Header("Undo popup"), Choices(false),
            Ui.Sub("Each command keeps its own timer. Permanent deletion, Empty Bin, update, downgrade and sign out wait for expiry."));
    }

    internal void ShowHelp() => Preview("", """
        What can I say?
        Add buy milk · Add pay rent to Home · Search for travel
        Rename Pay rent to Pay May rent · Move Buy milk to Home
        Mark Pay rent done · Mark Pay rent active · Delete Pay rent
        Set Pay rent to tomorrow at nine AM · Remove the date from Pay rent
        Create a normal list called Travel · Create a recursive list called Walks every day at six AM · Reset Walks now
        Sort lists by progress · Show overdue tasks · Clear filters
        Open Home · Open Backup · Open Settings and show Alerts · Turn off coloured text
        Set voice undo to 15 seconds · Check for updates · Undo last · Undo all
        Add Zuno to my dictionary · Remove Zuno from dictionary
        Set font for task names to Calibri · Make Work the default profile
        Say “Press” and the label of an available action. Confirmations still apply.
        """, ActionButton("Close", "close", ClosePreview));
}
