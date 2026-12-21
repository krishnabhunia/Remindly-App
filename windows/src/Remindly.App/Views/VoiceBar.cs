using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

/// <summary>
/// Issue #51, part 1 (design A, Tasks): add a task and search by voice. The Voice button in the action bar and
/// Ctrl+Space take a command ("Add …", "Search …"); the mic beside quick add takes a task; the mic beside the search
/// box takes words to search for. The voice bar shows what was heard and what will happen before anything runs: a
/// task is added only when Add task is pressed, and a search fills the same search box as typing.
/// </summary>
public sealed partial class ItemsView
{
    private readonly Border _voiceBar = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _voiceHeard = Ui.Sub("");
    private readonly TextBlock _voiceWill = Ui.Text("", 14);
    private readonly StackPanel _voiceButtons = Ui.Row();
    private Button? _voiceButton, _quickMic, _searchMic;
    private int _voiceRound;

    /// <summary>Voice is offered on the Tasks page of design A (round 3 layout); B, C and D follow later.</summary>
    private bool VoiceOffered => _left && _tab == Tab.TASKS;

    private void BuildVoiceControls()
    {
        if (!VoiceOffered) return;
        // Design 12.3 A: Voice opens the command palette and listens; the words can also be typed there.
        _voiceButton = WorkspaceUi.Identify(Ui.Btn("Voice", () => OpenPalette(),
            "Say or type a command: Done, Move to today, Open, Add, Search… (Ctrl+Space)"), "voice-command", "Voice command");
        _quickMic = WorkspaceUi.Identify(Ui.IconBtn(Glyphs.Microphone, () => Listen(VoiceMode.Add), "Say a task to add"),
            "voice-add", "Say a task to add");
        _searchMic = WorkspaceUi.Identify(Ui.IconBtn(Glyphs.Microphone, () => Listen(VoiceMode.Search), "Search by voice"),
            "voice-search", "Search by voice");

        _voiceWill.TextWrapping = TextWrapping.Wrap;
        _voiceHeard.TextWrapping = TextWrapping.Wrap;
        _voiceButtons.Margin = new Thickness(0, 8, 0, 0);
        var body = Ui.Stack(_voiceHeard, _voiceWill, _voiceButtons);
        _voiceBar.Child = body;
        WorkspaceUi.Identify(_voiceBar, "voice-bar", "Voice");
        _voiceBar.Padding = new Thickness(10, 8, 10, 8);
        _voiceBar.Margin = new Thickness(0, 0, 0, 10);
        _voiceBar.CornerRadius = new CornerRadius(8);
        _voiceBar.BorderThickness = new Thickness(1);
        _voiceBar.BorderBrush = Ui.Res("BorderBrush");
        _voiceBar.Background = Ui.Res("AccentSoftBrush");
        _voiceBar.HorizontalAlignment = WorkspaceUi.Side;
        _voiceBar.MaxWidth = 560;
    }

    private async void Listen(VoiceMode mode)
    {
        if (!VoiceOffered) return;
        if (VoiceInput.Listening) { VoiceInput.Stop(); return; }
        if (PaletteOpen) ClosePalette();
        int round = ++_voiceRound;
        ShowVoice("", "Listening… " + (mode switch
        {
            VoiceMode.Add => "say the task, for example “Pay rent to Home”.",
            VoiceMode.Search => "say what to search for.",
            _ => "say “Add” and a task, or “Search” and a word.",
        }), VoiceAction("Stop", "voice-stop", VoiceInput.Stop));
        var heard = await VoiceInput.ListenOnceAsync();
        if (round != _voiceRound) return; // a newer listen or Cancel took over
        if (heard.Problem != null) { ShowVoice("", heard.Problem, VoiceAction("Try again", "voice-retry", () => Listen(mode)), CloseAction()); return; }
        if (heard.Text == null) { HideVoice(); return; }
        Act(VoiceCommands.Parse(heard.Text, mode, AppState.Current.Settings.TaskLists), mode);
    }

    /// <param name="place">The destination already shown for this command; Use as heard and Use corrected keep it.</param>
    private void Act(VoiceCommand command, VoiceMode mode, bool asHeard = false, (long? ListId, string Name)? place = null)
    {
        string heard = command.Heard.Length == 0 ? "" : $"Heard: “{command.Heard}”";
        // 2.43: with no list named and none open the task goes to Un-grouped; Today's Pending shows it as quick add does.
        string defaultList = place is { } shown ? shown.Name : CurrentLocation.IsInsideList && CurrentList is { } open ? open.Name : TaskLists.UngroupedName;
        string will = VoiceCommands.Preview(command, defaultList);
        switch (command.Kind)
        {
            case VoiceKind.Add:
                // The destination is fixed now, as shown: opening another list before Add task does not move the task.
                long? openList = place is { } fixedPlace ? fixedPlace.ListId : TaskListForNew;
                var kept = (openList, defaultList);
                // The check before adding (approved 19 Dec 2026): a spoken task is corrected at once, with no
                // popup; Use as heard puts the recognised words back before the task is added.
                var found = asHeard ? null : TextCheckRules.ForVoice(command.Text, AppState.Current.Settings, Theme.Design);
                var say = found == null ? command : command with { Text = found.Apply() };
                if (found != null) will = VoiceCommands.Preview(say, defaultList) + " " + TextCheck.CorrectedNote(found.Fixes.Count());
                var add = VoiceAction("Add task", "voice-confirm-add", () => ConfirmVoiceAdd(say, openList), primary: true);
                var actions = new List<Button> { add };
                if (found != null) actions.Add(VoiceAction("Use as heard", "voice-as-heard", () => Act(command, mode, asHeard: true, place: kept)));
                else if (asHeard) actions.Add(VoiceAction("Use corrected", "voice-corrected", () => Act(command, mode, place: kept)));
                actions.Add(VoiceAction("Cancel", "voice-cancel", HideVoice));
                ShowVoice(heard, will, actions.ToArray());
                add.Focus();
                break;
            case VoiceKind.Search:
                // Searching changes nothing, so it runs at once in the same box as typing.
                _search.Text = command.Text;
                _search.CaretIndex = _search.Text.Length;
                ShowVoice(heard, will, CloseAction());
                break;
            default:
                ShowVoice(heard, will, VoiceAction("Try again", "voice-retry", () => Listen(mode)), CloseAction());
                break;
        }
    }

    private void ConfirmVoiceAdd(VoiceCommand command, long? openList)
    {
        // A named list wins; with none named, the list that was open when the preview was shown, else Un-grouped.
        // "to Today's Pending" (or that list open) adds to Un-grouped with a reference there.
        long listId = command.ListId ?? (command.ListName == TaskLists.PendingName ? PendingListId() : openList ?? TaskLists.UngroupedId);
        bool? referenced = listId == PendingListId() ? true : TaskWorkspaceRules.QuickAddReferenced(CurrentLocation, PendingListId(), _alsoPending.IsChecked == true);
        if (AddQuick(_tab, command.Text, listId, referenced)) HideVoice();
    }

    private void ShowVoice(string heard, string will, params Button[] buttons)
    {
        _voiceHeard.Text = heard;
        _voiceHeard.Visibility = heard.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _voiceWill.Text = will;
        _voiceButtons.Children.Clear();
        foreach (var b in buttons) { b.Margin = new Thickness(0, 0, 8, 0); _voiceButtons.Children.Add(b); }
        _voiceBar.Visibility = Visibility.Visible;
    }

    private void HideVoice()
    {
        _voiceRound++;
        if (VoiceInput.Listening) VoiceInput.Stop();
        _voiceBar.Visibility = Visibility.Collapsed;
        _voiceButtons.Children.Clear();
    }

    private Button CloseAction() => VoiceAction("Close", "voice-close", HideVoice);

    /// <summary>
    /// For the UI smoke test, which has no microphone: act on words as if a listen had heard them. A command goes to
    /// the palette (design 12.3 A); the mics beside Add task and Search keep the voice bar.
    /// </summary>
    internal void VoiceHeardForTest(string heard, VoiceMode mode)
    {
        if (mode == VoiceMode.Command) { PaletteHeardForTest(heard); return; }
        Act(VoiceCommands.Parse(heard, mode, AppState.Current.Settings.TaskLists), mode);
    }

    private static Button VoiceAction(string label, string id, Action action, bool primary = false) =>
        WorkspaceUi.Identify(primary ? Ui.Primary(label, action) : Ui.Btn(label, action), id, label);

    /// <summary>
    /// Ctrl+Space opens the command palette and listens (pressed again while it is open: listen again, or stop);
    /// Esc closes the palette or the voice bar while one is open.
    /// </summary>
    private bool HandleVoiceShortcut(Key key, ModifierKeys modifiers)
    {
        if (!VoiceOffered) return false;
        if (modifiers == ModifierKeys.Control && key == Key.Space)
        {
            if (PaletteOpen) PaletteListen(); else OpenPalette();
            return true;
        }
        if (modifiers == ModifierKeys.None && key == Key.Escape && PaletteOpen) { ClosePalette(); return true; }
        if (modifiers == ModifierKeys.None && key == Key.Escape && _voiceBar.Visibility == Visibility.Visible) { HideVoice(); return true; }
        return false;
    }
}
