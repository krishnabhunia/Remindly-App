using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

public sealed partial class ItemsView
{
    private readonly Border _voiceBar = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
    private readonly TextBlock _voiceHeard = Ui.Sub("");
    private readonly TextBlock _voiceWill = Ui.Text("");
    private readonly TextBlock _voiceCorrection = Ui.Sub("");
    private readonly StackPanel _voiceButtons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
    private readonly DispatcherTimer _voiceClearTimer = new();
    private Button? _voiceButton, _quickMic, _searchMic;
    private VoiceWorkspace? _voiceOwner;
    private long? _voiceEntry;
    private int _voiceRound;
    private bool VoiceOffered => _left && _tab == Tab.TASKS;

    private void BuildVoiceControls()
    {
        if (!VoiceOffered) return;
        _voiceButton = WorkspaceUi.Identify(Ui.Btn("Voice", () => Listen(VoiceMode.Command), "Speak a command · Ctrl+Space"), "voice-command", "Voice command");
        _quickMic = WorkspaceUi.Identify(Ui.IconBtn(Glyphs.Microphone, () => Listen(VoiceMode.Add), "Speak a task; no list named means Today's Pending"), "voice-add", "Add a task by voice");
        _searchMic = WorkspaceUi.Identify(Ui.IconBtn(Glyphs.Microphone, () => Listen(VoiceMode.Search), "Speak search words"), "voice-search", "Search by voice");
        WorkspaceUi.Identify(_voiceBar, "voice-bar", "Heard speech and intended action");
        _voiceBar.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        _voiceBar.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        _voiceBar.Child = Ui.Stack(_voiceHeard, _voiceWill, _voiceCorrection, _voiceButtons);
        _voiceClearTimer.Tick += (_, _) => HideVoice();
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is not MainWindow main) return;
            _voiceOwner = VoiceWorkspace.For(main);
            _voiceOwner.History.Changed += OnVoiceHistoryChanged;
        };
        Unloaded += (_, _) =>
        {
            HideVoice();
            if (_voiceOwner != null) _voiceOwner.History.Changed -= OnVoiceHistoryChanged;
            _voiceOwner = null;
        };
    }

    private async void Listen(VoiceMode mode)
    {
        if (!VoiceOffered) return;
        if (!VoiceTypingStore.Current.VoiceEnabled) { ShowVoice("", "Voice is off. Turn it on in Settings → Voice."); return; }
        if (VoiceInput.Listening) { HideVoice(); return; }
        HideVoice(); int round = ++_voiceRound;
        ShowVoice("Listening…", "Say one command. Your microphone stops after this sentence.");
        _voiceClearTimer.Stop();
        _voiceButtons.Children.Clear();
        _voiceButtons.Children.Add(WorkspaceUi.Identify(Ui.Btn("Cancel", HideVoice), "voice-cancel", "Cancel listening"));
        var result = await VoiceInput.ListenOnceAsync();
        if (round != _voiceRound || !IsLoaded) return;
        if (result.Problem != null) { ShowVoice("", result.Problem); return; }
        if (string.IsNullOrWhiteSpace(result.Text)) { HideVoice(); return; }
        ActVoice(result.Text, mode);
    }

    private void ActVoice(string words, VoiceMode mode)
    {
        if (!VoiceOffered) return;
        if (!VoiceTypingStore.Current.VoiceEnabled) { ShowVoice("", "Voice is off in Settings → Voice."); return; }
        var request = VoiceRequests.Parse(words, mode, AppState.Current.Settings.TaskLists);
        string heard = words.Length <= 2048 ? words : words[..2048];
        var owner = _voiceOwner ?? VoiceWorkspace.For(App.Current.Main);
        if (request.Kind == VoiceActionKind.UndoLast)
        { if (owner.History.UndoLast()) HideVoice(); else ShowVoice("", "There is no unexpired voice command to undo."); return; }
        if (request.Kind == VoiceActionKind.UndoAll) { owner.History.UndoAll(); HideVoice(); return; }
        if (request.Kind == VoiceActionKind.Help) { HideVoice(); Ui.Info(VoiceRequests.Help); return; }
        if (request.Kind == VoiceActionKind.Unknown) { ShowVoice(heard, request.Problem ?? "That command was not understood."); return; }
        try
        {
            if (request.Kind == VoiceActionKind.Add)
            {
                string title = TypingCorrections.Correct(request.Target, VoiceTypingStore.Current, VoiceTypingStore.Ignored).After;
                if (ItemRules.DupActiveMatch(AppState.Current.Data.Items, Tab.TASKS, title))
                    throw new InvalidOperationException("An active task with that name already exists. Use the on-screen Add task button to confirm a duplicate.");
            }
            if (request.Kind is VoiceActionKind.Done or VoiceActionKind.Active)
            {
                var matches = AppState.Current.LiveItems(Tab.TASKS).Where(i => VoiceRequests.Key(i.Title) == VoiceRequests.Key(request.Target)).ToArray();
                if (matches.Length == 1 && matches[0].Done == (request.Kind == VoiceActionKind.Done))
                { ShowVoice(heard, request.Kind == VoiceActionKind.Done ? "That task is already done. Nothing changed." : "That task is already active. Nothing changed."); return; }
            }
            var plan = VoiceActions.Prepare(request, this);
            ShowVoice(heard, plan.Preview);
            _voiceCorrection.Text = plan.Correction ?? "";
            _voiceButtons.Children.Clear();
            long? id = null;
            _voiceButtons.Children.Add(WorkspaceUi.Identify(Ui.Btn(plan.Held ? "Cancel pending action" : "Undo this command", () =>
            { if (id is long command) owner.History.Undo(command); HideVoice(); }), "voice-undo-current", "Undo or cancel this command"));
            if (plan.UndoCorrection != null)
            {
                var correction = WorkspaceUi.Identify(Ui.Btn("Undo correction", () =>
                {
                    if (id is not long command || !owner.Contains(command)) return;
                    try
                    {
                        plan.UndoCorrection();
                        _voiceCorrection.Text = "Original wording kept.";
                        _voiceWill.Text = VoiceRequests.Preview(request);
                    }
                    catch (InvalidOperationException ex) { _voiceCorrection.Text = ex.Message; }
                }), "voice-undo-correction", "Undo the wording correction");
                _voiceButtons.Children.Add(correction);
            }
            _voiceButtons.Children.Add(WorkspaceUi.Identify(Ui.Btn("Close preview", HideVoice), "voice-close", "Close preview; the Undo popup stays available"));
            _voiceEntry = null;
            id = owner.Submit(plan);
            _voiceEntry = id;
            if (id != null) _voiceClearTimer.Stop();
        }
        catch (InvalidOperationException ex) { ShowVoice(heard, ex.Message); }
    }

    private void ShowVoice(string heard, string will)
    {
        _voiceEntry = null;
        _voiceHeard.Text = heard.Length == 0 ? "" : "Heard: " + heard;
        _voiceWill.Text = will; _voiceCorrection.Text = "";
        _voiceButtons.Children.Clear();
        _voiceButtons.Children.Add(Ui.Btn("What can I say?", () => Ui.Info(VoiceRequests.Help)));
        _voiceButtons.Children.Add(WorkspaceUi.Identify(Ui.Btn("Close", HideVoice), "voice-close", "Close voice preview"));
        _voiceBar.Visibility = Visibility.Visible;
        _voiceClearTimer.Stop(); _voiceClearTimer.Interval = TimeSpan.FromSeconds(VoiceTypingStore.Current.UndoSeconds); _voiceClearTimer.Start();
    }

    private void OnVoiceHistoryChanged()
    {
        if (_voiceEntry is long id && _voiceOwner?.Contains(id) != true) HideVoice();
    }

    private void HideVoice()
    {
        ++_voiceRound; VoiceInput.Stop(); _voiceClearTimer.Stop();
        _voiceEntry = null; _voiceBar.Visibility = Visibility.Collapsed;
        _voiceHeard.Text = _voiceWill.Text = _voiceCorrection.Text = ""; _voiceButtons.Children.Clear();
    }

    private bool HandleVoiceShortcut(Key key, ModifierKeys modifiers)
    {
        if (!VoiceOffered) return false;
        if (key == Key.Space && modifiers == ModifierKeys.Control) { Listen(VoiceMode.Command); return true; }
        if (key == Key.Escape && modifiers == ModifierKeys.None && _voiceBar.Visibility == Visibility.Visible)
        {
            if (_voiceEntry is long id && _voiceOwner?.History.Rows.FirstOrDefault(row => row.Id == id) is { Applied: false }) _voiceOwner.History.Undo(id);
            HideVoice(); return true;
        }
        return false;
    }

    internal void VoiceHeardForTest(string words, VoiceMode mode) => ActVoice(words, mode);

    internal sealed record VoiceTaskPlace(TaskNavigationState Navigation, TaskPageMemory Memory, string Scope,
        string ListType, string? ListSort, string? TaskSort, bool TaskSortPicked, bool ListReversed, bool TaskReversed,
        string Priority, string Due);

    internal VoiceTaskPlace CaptureVoiceTaskPlace()
    {
        var navigation = _navigation.Copy(); var memory = ReadMemory(); navigation.Remember(memory);
        return new(navigation, memory, _searchScope, _listType, _listSortPick, _taskSortPick, _taskSortPicked,
            _listReversed, _taskReversed, _taskPriority, _taskDue);
    }

    internal void RestoreVoiceTaskPlace(VoiceTaskPlace place)
    {
        _navigation = place.Navigation.Copy(); _searchScope = place.Scope;
        _listType = place.ListType; _listSortPick = place.ListSort; _taskSortPick = place.TaskSort; _taskSortPicked = place.TaskSortPicked;
        _listReversed = place.ListReversed; _taskReversed = place.TaskReversed; _taskPriority = place.Priority; _taskDue = place.Due;
        CommandView = _navigation.Current.QuickView; RestoreMemory(place.Memory); Refresh(); SyncMenu();
    }

    internal string VoiceLocationStamp => JsonSerializer.Serialize(new
    {
        CurrentLocation, _search.Text, _doneView, Draft = _quick.Text, Destination = ReadMemory().Destination,
        _searchScope, _listType, _listSortPick, _taskSortPick, _taskSortPicked, _listReversed, _taskReversed, _taskPriority, _taskDue,
    });

    internal PreparedVoice PrepareVoiceSearch(string words)
    {
        string before = _search.Text;
        return new PreparedVoice
        {
            Preview = $"Will search for “{words}”.",
            Run = () =>
            {
                var page = App.Current.Main.VoiceTaskPage;
                if (page._search.Text != before) throw new InvalidOperationException("The search changed after the command was understood.");
                page._search.Text = words; page.Refresh();
                return () =>
                {
                    var latest = App.Current.Main.VoiceTaskPage;
                    if (latest._search.Text != words) throw new InvalidOperationException("A later search was kept.");
                    latest._search.Text = before; latest.Refresh();
                };
            },
        };
    }

    internal PreparedVoice PrepareVoiceView(VoiceRequest request)
    {
        bool lists = request.Target.Equals("lists", StringComparison.OrdinalIgnoreCase);
        string value = request.Value.Trim(); bool reversed = value.EndsWith(" reversed", StringComparison.OrdinalIgnoreCase);
        if (reversed) value = value[..^9].Trim();
        string key = VoiceRequests.Key(value);
        string? code = null;
        if (request.Kind == VoiceActionKind.Sort)
        {
            var choices = lists ? TaskFind.ListSorts : TaskFind.TaskSorts;
            code = choices.FirstOrDefault(c => VoiceRequests.Key(c.Code) == key || VoiceRequests.Key(c.Label) == key).Code;
            code ??= key switch { "duedate" when !lists => TaskFind.TaskDue, "newest" when lists => TaskFind.ListNewest,
                "recent" when lists => TaskFind.ListRecent, "added" when !lists => TaskFind.TaskAdded, _ => null };
            if (code == null) throw new InvalidOperationException("Use one of the choices in the Sort menu, optionally followed by ‘reversed’.");
        }
        else if (lists)
        {
            code = key switch { "all" or "alllists" => TaskFind.TypeAll, "normal" or "normallists" => TaskFind.TypeNormal,
                "recursive" or "recursivelists" => TaskFind.TypeRecursive, _ => null };
            if (code == null) throw new InvalidOperationException("Filter lists by all, normal or recursive.");
        }
        else if (key is not ("all" or "active" or "done" or "withpriority" or "withapriorityonly" or "anypriority" or "dated" or "hasaduedate" or "undated" or "noduedate" or "anydate"))
            throw new InvalidOperationException("Filter tasks by active, done, with priority, any priority, has a due date, no due date, any date or all.");
        string expectedBefore = VoiceLocationStamp;
        return new PreparedVoice
        {
            Preview = VoiceRequests.Preview(request),
            Run = () =>
            {
                var page = App.Current.Main.VoiceTaskPage;
                if (page.VoiceLocationStamp != expectedBefore) throw new InvalidOperationException("The task view changed after the command was understood.");
                var before = page.CaptureVoiceTaskPlace();
                if (lists && !page.CurrentLocation.IsOverview) page.ShowTaskLists();
                if (!lists && page.CurrentLocation.IsOverview) page.ShowAllTasks();
                page._search.Text = "";
                if (request.Kind == VoiceActionKind.Sort)
                {
                    if (lists) { _listSortPick = code; _listReversed = reversed; }
                    else { _taskSortPick = code; _taskSortPicked = true; _taskReversed = reversed; }
                }
                else if (lists) _listType = code!;
                else switch (key)
                {
                    case "active": page.SetDoneView(false); break;
                    case "done": page.SetDoneView(true); break;
                    case "withpriority": case "withapriorityonly": _taskPriority = TaskFind.PriorityWith; break;
                    case "anypriority": _taskPriority = TaskFind.PriorityAny; break;
                    case "dated": case "hasaduedate": _taskDue = TaskFind.DueDated; break;
                    case "undated": case "noduedate": _taskDue = TaskFind.DueUndated; break;
                    case "anydate": _taskDue = TaskFind.DueAny; break;
                    default: _taskPriority = TaskFind.PriorityAny; _taskDue = TaskFind.DueAny; break;
                }
                page.Refresh(); string expectedAfter = page.VoiceLocationStamp;
                return () =>
                {
                    var latest = App.Current.Main.VoiceTaskPage;
                    if (latest.VoiceLocationStamp != expectedAfter) throw new InvalidOperationException("A later view change was kept. Undo that newer command first.");
                    latest.RestoreVoiceTaskPlace(before);
                };
            },
        };
    }
}
