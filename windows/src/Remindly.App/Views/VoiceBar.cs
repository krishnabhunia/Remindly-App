using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.Core;

namespace Remindly.App.Views;

public sealed partial class ItemsView
{
    private Button? _voiceButton, _quickMic, _searchMic;
    internal string VoiceDraft => _quick.Text;
    internal long? QuickVoiceList => CurrentLocation.IsInsideList ? CurrentLocation.ListId :
        CurrentLocation.IsOverview ? null : (_destination.SelectedItem as DestinationChoice)?.Id;

    private void BuildVoiceControls()
    {
        if (_tab != Tab.TASKS) return;
        void Listen(VoiceMode mode) => App.Current.Main.Voice.Listen(mode);
        _voiceButton = WorkspaceUi.Identify(Ui.Btn("Voice", () => Listen(VoiceMode.Command),
            "Say a command (Ctrl+Space)"), "voice-command", "Voice command");
        _quickMic = WorkspaceUi.Identify(Ui.IconBtn(Glyphs.Microphone, () => Listen(VoiceMode.Add), "Say a task to add"),
            "voice-add", "Say a task to add");
        _searchMic = WorkspaceUi.Identify(Ui.IconBtn(Glyphs.Microphone, () => Listen(VoiceMode.Search), "Search by voice"),
            "voice-search", "Search by voice");
    }

    internal void VoiceHeardForTest(string heard, VoiceMode mode) => App.Current.Main.Voice.Heard(heard, mode, QuickVoiceList);

    private sealed record Filters(string? ListSort, bool ListReversed, string ListType,
        string? TaskSort, bool TaskPicked, bool TaskReversed, string Priority, string Due);
    private static Filters CurrentFilters => new(_listSortPick, _listReversed, _listType, _taskSortPick,
        _taskSortPicked, _taskReversed, _taskPriority, _taskDue);
    private static void SetFilters(Filters f) =>
        (_listSortPick, _listReversed, _listType, _taskSortPick, _taskSortPicked, _taskReversed, _taskPriority, _taskDue) =
        (f.ListSort, f.ListReversed, f.ListType, f.TaskSort, f.TaskPicked, f.TaskReversed, f.Priority, f.Due);

    internal Func<bool> ChangeView(Action<ItemsView> change)
    {
        var original = ReadMemory();
        var navigation = _navigation.Copy();
        var filters = CurrentFilters;
        string scope = _searchScope;
        change(this);
        Refresh();
        var after = ReadMemory();
        var target = CurrentLocation;
        var expectedFilters = CurrentFilters;
        string expectedScope = _searchScope;
        return () =>
        {
            var page = App.Current.Main.VoiceTasksPage;
            var current = page.ReadMemory();
            if (page.CurrentLocation != target || current.Search != after.Search || current.Done != after.Done ||
                page._searchScope != expectedScope || CurrentFilters != expectedFilters) return false;
            // Do not overwrite a draft typed after the spoken navigation.
            if (current.Draft != after.Draft || current.Destination != after.Destination)
            {
                if (target != navigation.Current) return false;
                original = original with { Draft = current.Draft, Destination = current.Destination };
            }
            page._navigation = navigation;
            CommandView = navigation.Current.QuickView;
            page._searchScope = scope;
            SetFilters(filters);
            page.RestoreMemory(original);
            page.Refresh();
            page.SyncMenu();
            return true;
        };
    }

    internal void VoiceSearch(string query)
    {
        _search.Text = query;
        _search.CaretIndex = query.Length;
    }

    internal Action<ItemsView>? ViewCommand(string words)
    {
        if (words is "go back" or "back") return v => v.BackInTasks();
        if (words is "clear search") return v => v.VoiceSearch("");
        if (words is "clear filters" or "clear filter" or "remove filters")
            return v => { v.ClearFilters(); if (v.HasCommandFilter) v.ShowAllTasks(); };
        if (words is "show lists only" or "show tasks only" or "show lists and tasks" or "lists only" or "tasks only")
            return v => v._searchScope = words.EndsWith("lists only") ? TaskFind.ScopeLists :
                words.EndsWith("tasks only") ? TaskFind.ScopeTasks : TaskFind.ScopeAll;

        void Tasks(ItemsView v)
        {
            if (v.CurrentLocation.IsOverview) v.ShowAllTasks();
            v.VoiceSearch("");
        }
        if (words is "show active" or "show done" or "show done tasks" or "show active tasks" or "show completed tasks")
            return v => { Tasks(v); v.SetDoneView(!words.Contains("active")); };

        if (words.StartsWith("show ") || words.StartsWith("filter "))
        {
            var term = words[(words.IndexOf(' ') + 1)..];
            if (term.StartsWith("by ")) term = term[3..];
            var quick = QuickViews.FirstOrDefault(q => term == q.Label.ToLowerInvariant() || term == q.Label.ToLowerInvariant() + " tasks");
            if (quick != null) return v => { v.Navigate(new TaskLocation(-1, quick.Code)); v.SetDoneView(false); };
            if (term is "all lists" or "normal lists" or "recursive lists")
                return v => { _listType = term == "normal lists" ? TaskFind.TypeNormal : term == "recursive lists" ? TaskFind.TypeRecursive : TaskFind.TypeAll; v.ShowTaskLists(); };
            if (term is "tasks with priority" or "with a priority only" or "priority" or "any priority")
                return v => { Tasks(v); _taskPriority = term == "any priority" ? TaskFind.PriorityAny : TaskFind.PriorityWith; };
            if (term is "dated tasks" or "undated tasks" or "tasks with a due date" or "tasks without a due date" or "has a due date" or "no due date" or "any due date")
                return v => { Tasks(v); _taskDue = term == "any due date" ? TaskFind.DueAny :
                    term is "undated tasks" or "tasks without a due date" or "no due date" ? TaskFind.DueUndated : TaskFind.DueDated; };
        }
        if (!words.StartsWith("sort ") && !words.StartsWith("reverse ")) return null;
        bool lists = words.Contains("lists") || (!words.Contains("tasks") && CurrentLocation.IsOverview);
        bool reverse = words.StartsWith("reverse ") || words.EndsWith(" descending") || words.EndsWith(" reversed");
        string sort = words[(words.LastIndexOf(" by ", StringComparison.Ordinal) + 4)..]
            .Replace(" descending", "").Replace(" ascending", "").Replace(" reversed", "");
        if (!words.Contains(" by ")) sort = "";
        if (sort == "" && !reverse && !words.EndsWith("normal order")) return null;
        var choices = lists ? TaskFind.ListSorts : TaskFind.TaskSorts;
        string? code = choices.FirstOrDefault(c => c.Label.ToLowerInvariant().Split(" (")[0] == sort || c.Code.ToLowerInvariant() == sort).Code;
        if (lists && sort == "most active") code = TaskFind.ListActive;
        if (!lists && sort is "phone" or "as on the phone") code = TaskFind.TaskPhone;
        if (sort.Length > 0 && code == null) return null;
        return v =>
        {
            if (lists)
            {
                v.ShowTaskLists();
                if (code != null) _listSortPick = code;
                _listReversed = reverse;
            }
            else
            {
                Tasks(v);
                if (code != null) { _taskSortPick = code == TaskFind.TaskPhone ? null : code; _taskSortPicked = true; }
                _taskReversed = reverse;
            }
        };
    }
}
