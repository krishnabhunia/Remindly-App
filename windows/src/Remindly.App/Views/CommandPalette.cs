using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// Design 12.3 A (approved 21 Dec 2026): the command palette. Ctrl+Space or the Voice button opens it and listens.
/// The words land in a box — they can also be typed, or fixed by typing — and the three closest commands are shown,
/// matched against the user's own task and list names (<see cref="VoicePalette"/>). Nothing runs on a guess: say
/// “one”, press 1–3, click, or press Enter for the first. A command that changes a task says so with Undo.
/// The mics beside Add task and Search stay as they were (design 12.3 C): any words are fine there.
/// </summary>
public sealed partial class ItemsView
{
    private readonly Border _palette = new() { Visibility = Visibility.Collapsed };
    private readonly TextBox _paletteBox = new();
    private readonly StackPanel _paletteOptions = new();
    private readonly TextBlock _paletteHint = Ui.Sub(VoicePalette.Hint);
    private readonly Border _paletteMicDot = new();
    private Button? _paletteMic;
    private IReadOnlyList<PaletteCommand> _paletteFound = Array.Empty<PaletteCommand>();
    private int _paletteChosen;
    private int _paletteRound;

    private void BuildPalette()
    {
        if (!VoiceOffered) return;
        _paletteMicDot.Width = _paletteMicDot.Height = 30;
        _paletteMicDot.CornerRadius = new CornerRadius(15);
        _paletteMicDot.Child = Ui.Glyph(Glyphs.Microphone, 15, Ui.Res("OnAccentBrush"));
        ((TextBlock)_paletteMicDot.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)_paletteMicDot.Child).VerticalAlignment = VerticalAlignment.Center;
        _paletteMic = WorkspaceUi.Action("voice-palette-mic", "Listen", _paletteMicDot, () => PaletteListen());
        _paletteMic.Padding = new Thickness(0);
        _paletteMic.ToolTip = "Listen again (Ctrl+Space)";
        _paletteMic.Margin = new Thickness(0, 0, 10, 0);

        _paletteBox.FontSize = 15;
        _paletteBox.BorderThickness = new Thickness(0);
        _paletteBox.Background = Brushes.Transparent;
        _paletteBox.VerticalContentAlignment = VerticalAlignment.Center;
        _paletteBox.ToolTip = "What was heard. Type here to fix a word, or to type a command.";
        WorkspaceUi.Identify(_paletteBox, "voice-palette-box", "Command");
        // Typing ends any listen, and a result already on its way is dropped (the round moves on) so it cannot
        // overwrite the typed words or pick from the new suggestions.
        _paletteBox.TextChanged += (_, _) => { if (!_paletteSetting) { _paletteRound++; StopPaletteListen(); PaletteRefresh(); } };
        _paletteBox.PreviewKeyDown += PaletteKeys;

        var head = Ui.Columns("Auto,*", _paletteMic, _paletteBox);
        head.Margin = new Thickness(12, 10, 12, 10);
        var headLine = new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Ui.Res("BorderBrush"), Child = head };
        WorkspaceUi.Identify(_paletteOptions, "voice-palette-options", "Closest commands");
        _paletteHint.TextWrapping = TextWrapping.Wrap;
        WorkspaceUi.Identify(_paletteHint, "voice-palette-hint", "How to choose");
        var foot = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Res("BorderBrush"), Padding = new Thickness(12, 7, 12, 8), Child = _paletteHint,
        };
        _palette.Child = Ui.Stack(headLine, _paletteOptions, foot);
        _palette.Background = Ui.Res("CardBrush");
        _palette.BorderBrush = Ui.Res("BorderBrush");
        _palette.BorderThickness = new Thickness(1);
        _palette.CornerRadius = new CornerRadius(12);
        _palette.Margin = new Thickness(0, 0, 0, 12);
        _palette.MaxWidth = 560;
        _palette.HorizontalAlignment = WorkspaceUi.Side;
        _palette.Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 8, Opacity = 0.14, Direction = 270, Color = Colors.Black };
        _palette.PreviewKeyDown += PaletteKeys;
        WorkspaceUi.Identify(_palette, "voice-palette", "Command palette");
        PaintMic(false);
    }

    /// <summary>True while the palette is open.</summary>
    internal bool PaletteOpen => _palette.Visibility == Visibility.Visible;

    /// <summary>Opens the palette (Ctrl+Space, the Voice button) and, unless asked not to, listens at once.</summary>
    internal void OpenPalette(bool listen = true)
    {
        if (!VoiceOffered) return;
        HideVoice();
        SetPaletteText("");
        _palette.Visibility = Visibility.Visible;
        PaletteRefresh();
        _paletteBox.Focus();
        if (listen) PaletteListen();
    }

    internal void ClosePalette()
    {
        _paletteRound++;
        StopPaletteListen();
        _palette.Visibility = Visibility.Collapsed;
        _paletteOptions.Children.Clear();
        _paletteFound = Array.Empty<PaletteCommand>();
    }

    private bool _paletteSetting;

    private void SetPaletteText(string text)
    {
        _paletteSetting = true;
        _paletteBox.Text = text;
        _paletteBox.CaretIndex = text.Length;
        _paletteSetting = false;
    }

    private void PaintMic(bool listening)
    {
        _paletteMicDot.Background = Ui.Res(listening ? "DangerBrush" : "AccentBrush");
        if (_paletteMic != null) AutomationProperties.SetName(_paletteMic, listening ? "Listening — press to stop" : "Listen");
    }

    private void StopPaletteListen()
    {
        if (VoiceInput.Listening) VoiceInput.Stop();
        PaintMic(false);
    }

    /// <summary>Listens for a command, then — when there is something to choose — for “one”, “two” or “three”.</summary>
    private async void PaletteListen()
    {
        if (VoiceInput.Listening) { StopPaletteListen(); return; }
        int round = ++_paletteRound;
        PaintMic(true);
        _paletteHint.Text = "Listening… say a command, for example “Done pay electricity bill” or “Open Groceries”.";
        var heard = await VoiceInput.ListenOnceAsync(VoicePalette.CommandWords, PaletteNames());
        if (!StillListening(round)) return;
        PaintMic(false);
        if (heard.Problem != null) { _paletteHint.Text = heard.Problem; return; }
        if (heard.Text == null) { PaletteRefresh(); return; }
        PaletteHeard(heard.Text);
        if (_paletteFound.Count == 0) return;
        // A second, short listen for the number only. Typing or a key stops it.
        PaintMic(true);
        var choice = await VoiceInput.ListenOnceAsync(onlyWords: VoicePalette.ChoiceWords);
        if (!StillListening(round)) return;
        PaintMic(false);
        if (VoicePalette.Choice(choice.Text) is int place)
        {
            if (place < 0) ClosePalette();
            else PaletteRun(place);
        }
    }

    /// <summary>
    /// A listen counts only while it is the latest one and the palette is on screen. Leaving the Tasks page keeps this
    /// view (and the palette's own Visible) for later, so "one" said on another page must not run a command here.
    /// </summary>
    private bool StillListening(int round)
    {
        if (round != _paletteRound || !PaletteOpen) return false;
        if (_palette.IsVisible) return true;
        PaintMic(false);
        return false;
    }

    /// <summary>The words heard go into the box as if typed, and the closest commands are shown.</summary>
    private void PaletteHeard(string text)
    {
        SetPaletteText(text);
        PaletteRefresh();
    }

    /// <summary>For the UI smoke test, which has no microphone: the palette as if a listen had heard these words.</summary>
    internal void PaletteHeardForTest(string heard)
    {
        if (!PaletteOpen) OpenPalette(listen: false);
        PaletteHeard(heard);
    }

    /// <summary>The user's own names, for the recogniser to listen for: every live task and list.</summary>
    private static List<string> PaletteNames()
    {
        var state = AppState.Current;
        return state.LiveItems(Tab.TASKS).Select(i => i.Title)
            .Concat(TaskLists.Live(state.Settings.TaskLists).Select(l => l.Name)).Append(TaskLists.UngroupedName).ToList();
    }

    private void PaletteRefresh()
    {
        var state = AppState.Current;
        var tasks = state.LiveItems(Tab.TASKS).Select(i => new PaletteTask(i.Id, i.Title, i.Done));
        _paletteFound = VoicePalette.Suggest(_paletteBox.Text, state.Settings.TaskLists, tasks);
        _paletteChosen = 0;
        _paletteHint.Text = _paletteBox.Text.Trim().Length == 0 ? VoicePalette.Empty
            : _paletteFound.Count == 0 ? "No command matches yet. " + VoicePalette.Empty : VoicePalette.Hint;
        PaintOptions();
    }

    private void PaintOptions()
    {
        _paletteOptions.Children.Clear();
        for (int i = 0; i < _paletteFound.Count; i++)
        {
            int place = i;
            var command = _paletteFound[i];
            bool chosen = i == _paletteChosen;
            var badge = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(6),
                Background = chosen ? Ui.Res("AccentBrush") : Ui.Res("SurfaceBrush"),
                Child = Ui.Text((i + 1).ToString(), 12, FontWeights.Bold, chosen ? Ui.Res("OnAccentBrush") : Ui.Res("InkSubtleBrush"), wrap: false),
            };
            ((TextBlock)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)badge.Child).VerticalAlignment = VerticalAlignment.Center;
            var words = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Res("InkBrush"), VerticalAlignment = VerticalAlignment.Center };
            words.Inlines.Add(new System.Windows.Documents.Run(command.Verb) { FontWeight = FontWeights.Bold });
            words.Inlines.Add(new System.Windows.Documents.Run(" · " + command.Target));
            words.Margin = new Thickness(10, 0, 10, 0);
            var enter = Ui.Text(chosen ? "Enter" : "", 12, color: Ui.Res("InkSubtleBrush"), wrap: false);
            enter.VerticalAlignment = VerticalAlignment.Center;
            var row = WorkspaceUi.Action($"voice-palette-option-{i + 1}", $"{i + 1}: {command.Verb} · {command.Target}",
                Ui.Columns("Auto,*,Auto", badge, words, enter), () => PaletteRun(place));
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.Padding = new Thickness(12, 8, 12, 8);
            row.Background = chosen ? Ui.Res("AccentSoftBrush") : Brushes.Transparent;
            _paletteOptions.Children.Add(row);
        }
    }

    private void PaletteKeys(object sender, KeyEventArgs e)
    {
        if (e.Handled || !PaletteOpen) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool inBox = ReferenceEquals(e.OriginalSource, _paletteBox);
        int number = key switch { Key.D1 or Key.NumPad1 => 0, Key.D2 or Key.NumPad2 => 1, Key.D3 or Key.NumPad3 => 2, _ => -1 };
        // 1–3 pick a command; while typing in the box the digits are the user's words, so Alt+1–3 there.
        if (number >= 0 && (mods == ModifierKeys.Alt || (mods == ModifierKeys.None && !inBox)))
        {
            e.Handled = true;
            PaletteRun(number);
            return;
        }
        if (mods != ModifierKeys.None) return;
        switch (key)
        {
            case Key.Enter:
                // Enter on an option the keyboard moved to runs that option; on the mic it presses the mic.
                if (e.OriginalSource is ButtonBase focused)
                {
                    int at = _paletteOptions.Children.IndexOf(focused);
                    if (at < 0) return;
                    e.Handled = true;
                    PaletteRun(at);
                    break;
                }
                e.Handled = true;
                PaletteRun(_paletteChosen);
                break;
            case Key.Down or Key.Up when _paletteFound.Count > 0:
                e.Handled = true;
                _paletteChosen = (_paletteChosen + (key == Key.Down ? 1 : _paletteFound.Count - 1)) % _paletteFound.Count;
                PaintOptions();
                break;
            case Key.Escape:
                e.Handled = true;
                ClosePalette();
                break;
        }
    }

    /// <summary>Runs the command at this place in the palette and closes it.</summary>
    internal void PaletteRun(int place)
    {
        if (place < 0 || place >= _paletteFound.Count) return;
        var command = _paletteFound[place];
        ClosePalette();
        var state = AppState.Current;
        Item? Task() => command.TaskId is long id && state.Item(id) is { DeletedAt: null, Tab: Tab.TASKS } item ? item : null;
        switch (command.Kind)
        {
            case PaletteKind.Done or PaletteKind.Today or PaletteKind.Delete or PaletteKind.Move:
                if (Task() is not { } task) { App.Current.Main.Snack("This task is no longer available."); return; }
                Bulk(command.Kind switch
                {
                    PaletteKind.Done => CardSelection.Done,
                    PaletteKind.Today => CardSelection.Today,
                    PaletteKind.Delete => CardSelection.Delete,
                    _ => CardSelection.Move,
                }, new[] { task });
                return;
            case PaletteKind.Open:
                OpenTaskList(command.ListId ?? TaskLists.UngroupedId);
                return;
            case PaletteKind.Add:
            {
                // The check before adding (approved 19 Dec 2026) corrects a spoken task at once; the message offers
                // Undo correction and Undo add, as for quick add.
                string typed = command.Text ?? "";
                var found = TextCheckRules.ForVoice(typed, state.Settings, Theme.Design);
                string text = found == null ? typed : found.Apply();
                long listId = command.ListId ?? (command.ListName == TaskLists.PendingName ? PendingListId() : TaskListForNew ?? TaskLists.UngroupedId);
                bool? referenced = listId == PendingListId() ? true : TaskWorkspaceRules.QuickAddReferenced(CurrentLocation, PendingListId(), _alsoPending.IsChecked == true);
                AddChecked(_tab, typed, text, found?.Fixes.Count() ?? 0, listId, referenced);
                return;
            }
            case PaletteKind.Search:
                _search.Text = command.Text ?? "";
                _search.CaretIndex = _search.Text.Length;
                return;
        }
    }
}
