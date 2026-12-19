using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Round 3, step 4 (approved 12 Dec 2026): one search for lists and tasks, and Sort and Filter.</summary>
public class TaskFindTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static long Ms(int d, int h = 0) => new DateTimeOffset(2026, 12, d, h, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static TaskList List(long id, string name, bool pinned = false, bool recursive = false, int created = 1) => new()
    {
        Id = id, Name = name, Pinned = pinned, CreatedAt = Ms(created), UpdatedAt = Ms(created),
        Type = recursive ? TaskListCycle.Recursive : null, CycleMode = recursive ? "DAILY" : null,
    };

    private static Item Task(long id, string title, bool done = false, long? due = null, Priority? priority = null, int created = 1,
        string notes = "", long? doneAt = null) => new()
    { Id = id, Tab = Tab.TASKS, Title = title, Notes = notes, Done = done, DoneAt = doneAt, DueAt = due, Priority = priority, CreatedAt = Ms(created) };

    private static readonly List<TaskList> Lists = new()
    {
        List(1, "Projects", pinned: true, created: 2), List(2, "Bills", created: 5), List(3, "Daily Task", recursive: true, created: 3),
        List(4, "Old projects", created: 1) with { DeletedAt = Ms(9) },
    };

    [Fact]
    public void One_search_finds_lists_and_tasks_whatever_the_letter_case()
    {
        var tasks = new[]
        {
            Task(1, "Pay the electricity BILL", due: Ms(12)), Task(2, "Project plan", due: Ms(11)), Task(3, "Call home", notes: "about the bill"),
            Task(4, "Old bill", done: true, doneAt: Ms(8)), Task(5, "Deleted bill") with { DeletedAt = Ms(9) },
            Task(6, "Bill for Learn") with { Tab = Tab.LEARN },
        };
        var found = TaskFind.Search(" bill ", TaskFind.ScopeAll, Lists, tasks, unsortedHasTasks: true);
        Assert.Equal(new long[] { 2 }, found.Lists.Select(l => l.Id));
        Assert.False(found.Unsorted);
        // Name or notes; Active first (earliest due first, no date last), then Done. Deleted tasks and other tabs are left out.
        Assert.Equal(new long[] { 1, 3, 4 }, found.Tasks.Select(t => t.Id));
        Assert.Equal(1, found.ListCount);
        Assert.False(found.Nothing);

        // A deleted list is never found; Projects (pinned) is.
        Assert.Equal(new long[] { 1 }, TaskFind.Search("PROJECT", TaskFind.ScopeAll, Lists, tasks, false).Lists.Select(l => l.Id));
    }

    [Fact]
    public void Show_narrows_the_results_and_Ungrouped_needs_tasks()
    {
        var tasks = new[] { Task(1, "Sort the bills") };
        Assert.Empty(TaskFind.Search("bill", TaskFind.ScopeLists, Lists, tasks, false).Tasks);
        Assert.Empty(TaskFind.Search("bill", TaskFind.ScopeTasks, Lists, tasks, false).Lists);
        Assert.Single(TaskFind.Search("bill", TaskFind.ScopeTasks, Lists, tasks, false).Tasks);

        Assert.True(TaskFind.Search("un-group", TaskFind.ScopeAll, Lists, tasks, unsortedHasTasks: true).Unsorted);
        Assert.False(TaskFind.Search("un-group", TaskFind.ScopeAll, Lists, tasks, unsortedHasTasks: false).Unsorted);
        Assert.False(TaskFind.Search("un-group", TaskFind.ScopeTasks, Lists, tasks, unsortedHasTasks: true).Unsorted);

        var none = TaskFind.Search("zzz", TaskFind.ScopeAll, Lists, tasks, true);
        Assert.True(none.Nothing);
        Assert.True(TaskFind.Search("   ", TaskFind.ScopeAll, Lists, tasks, true).Nothing);   // nothing typed, nothing found
        Assert.Equal(3, TaskFind.Scopes.Length);
    }

    [Fact]
    public void Lists_sort_five_ways_and_Todays_Pending_and_pinned_stay_first()
    {
        var pending = List(9, TaskLists.PendingName, pinned: true, created: 4);
        var stats = new[]
        {
            new TaskFind.ListStat(List(1, "Projects", pinned: true, created: 2), Active: 1, Done: 3, LastChange: Ms(6)),
            new TaskFind.ListStat(List(2, "bills", created: 5), Active: 5, Done: 0, LastChange: Ms(7)),
            new TaskFind.ListStat(List(3, "Daily Task", recursive: true, created: 3), Active: 2, Done: 2, LastChange: Ms(9)),
            new TaskFind.ListStat(List(4, "Amazon", created: 1), Active: 0, Done: 0, LastChange: Ms(1)),
            new TaskFind.ListStat(pending, Active: 9, Done: 0, LastChange: Ms(2)),
        };
        long[] Order(string sort, bool reversed = false) => TaskFind.SortLists(stats, sort, reversed, pending.Id).Select(l => l.Id).ToArray();

        // Today's Pending, then pinned, then the others in the chosen order.
        Assert.Equal(new long[] { 9, 1, 4, 2, 3 }, Order(TaskFind.ListName));                 // A to Z, case ignored
        Assert.Equal(new long[] { 9, 1, 2, 3, 4 }, Order(TaskFind.ListActive));               // 5, 2, 0 active
        Assert.Equal(new long[] { 9, 1, 3, 4, 2 }, Order(TaskFind.ListProgress));             // 50%, then 0% A to Z
        Assert.Equal(new long[] { 9, 1, 2, 3, 4 }, Order(TaskFind.ListNewest));               // created 5, 3, 1
        Assert.Equal(new long[] { 9, 1, 3, 4, 2 }, Order(TaskFind.ListType));                 // Recursive first, then A to Z
        Assert.Equal(new long[] { 9, 1, 3, 2, 4 }, Order(TaskFind.ListRecent));               // changed 9, 7, 1
        Assert.Equal(new long[] { 9, 1, 3, 2, 4 }, Order(TaskFind.ListName, reversed: true)); // Z to A inside each part
        Assert.Equal(new long[] { 9, 1, 4, 2, 3 }, Order("something else"));                  // unknown = Name

        Assert.Equal(0.75, stats[0].Progress);
        Assert.Equal(0, stats[3].Progress);   // an empty list is 0%, not an error
        Assert.Equal("Most active tasks", TaskFind.ListSortLabel(TaskFind.ListActive));
        Assert.Equal("Name", TaskFind.ListSortLabel("something else"));
    }

    [Fact]
    public void Lists_filter_by_type()
    {
        var normal = List(1, "Projects");
        var recursive = List(3, "Daily Task", recursive: true);
        Assert.True(TaskFind.ListMatches(normal, TaskFind.TypeAll) && TaskFind.ListMatches(recursive, TaskFind.TypeAll));
        Assert.True(TaskFind.ListMatches(normal, TaskFind.TypeNormal));
        Assert.False(TaskFind.ListMatches(recursive, TaskFind.TypeNormal));
        Assert.True(TaskFind.ListMatches(recursive, TaskFind.TypeRecursive));
        Assert.False(TaskFind.ListMatches(normal, TaskFind.TypeRecursive));
        Assert.Equal(0, TaskFind.ListFilterCount(TaskFind.TypeAll));
        Assert.Equal(1, TaskFind.ListFilterCount(TaskFind.TypeRecursive));
    }

    [Fact]
    public void Task_sort_follows_the_phone_until_this_PC_chooses()
    {
        // The phone sorts by date: "Due date (grouped)" is that order, so no separate phone line.
        Assert.Equal(TaskFind.TaskDue, TaskFind.EffectiveTaskSort(null, "DATE"));
        Assert.Equal(new[] { TaskFind.TaskDue, TaskFind.TaskAdded, TaskFind.TaskPriority, TaskFind.TaskName },
            TaskFind.TaskSortChoices("DATE").Select(c => c.Code));
        // The phone sorts another way: its order is offered first and is the one ticked until a choice is made.
        Assert.Equal(TaskFind.TaskPhone, TaskFind.EffectiveTaskSort(null, "PRIORITY"));
        Assert.Equal(TaskFind.TaskPhone, TaskFind.TaskSortChoices("PRIORITY")[0].Code);
        Assert.Equal("As on the phone · Priority groups", TaskFind.TaskSortLabel(null, "PRIORITY"));
        Assert.Equal(TaskFind.TaskName, TaskFind.EffectiveTaskSort(TaskFind.TaskName, "PRIORITY"));
        Assert.Equal("Name", TaskFind.TaskSortLabel(TaskFind.TaskName, "GROUP"));
        Assert.Equal("Due date (grouped)", TaskFind.TaskSortLabel("nonsense", "DATE"));
    }

    [Fact]
    public void Tasks_sort_by_day_added_priority_and_name_as_one_group_and_by_due_date_in_day_groups()
    {
        long now = Ms(10, 12);
        var tasks = new[]
        {
            Task(1, "banana", due: Ms(10, 18), priority: Priority.LOW, created: 3),
            Task(2, "Apple", due: Ms(8), priority: Priority.URGENT, created: 5),
            Task(3, "cherry", created: 4),
        };
        List<DayGroup<Item>> Groups(string? sort, bool reversed = false, string phone = "DATE") =>
            TaskFind.GroupTasks(tasks, sort, reversed, doneView: false, now, phone, Tab.TASKS, insideTaskList: true, Utc);

        var added = Assert.Single(Groups(TaskFind.TaskAdded));
        Assert.Equal("Sorted by day added", added.Label);
        Assert.Equal(new long[] { 2, 3, 1 }, added.Items.Select(i => i.Id));           // newest first

        var priority = Assert.Single(Groups(TaskFind.TaskPriority));
        Assert.Equal(new long[] { 2, 1, 3 }, priority.Items.Select(i => i.Id));        // Urgent, Low, none

        var name = Assert.Single(Groups(TaskFind.TaskName));
        Assert.Equal(new long[] { 2, 1, 3 }, name.Items.Select(i => i.Id));            // Apple, banana, cherry

        var reversed = Assert.Single(Groups(TaskFind.TaskName, reversed: true));
        Assert.Equal("Sorted by name · reversed", reversed.Label);
        Assert.Equal(new long[] { 3, 1, 2 }, reversed.Items.Select(i => i.Id));

        // Due date keeps the day groups, the same ones the phone's date order gives.
        var due = Groups(TaskFind.TaskDue);
        var phone = ItemRules.GroupForSort(tasks, false, now, "DATE", Tab.TASKS, true, Utc);
        Assert.Equal(phone.Select(g => g.Key), due.Select(g => g.Key));
        Assert.True(due.Count > 1);
        Assert.Equal(due.Select(g => g.Key).Reverse(), Groups(TaskFind.TaskDue, reversed: true).Select(g => g.Key));
        Assert.DoesNotContain(Groups(TaskFind.TaskDue, reversed: true), g => g.Label.Contains("reversed"));

        // Nothing chosen and the phone sorts by priority: the phone's groups.
        Assert.Equal(ItemRules.GroupForSort(tasks, false, now, "PRIORITY", Tab.TASKS, true, Utc).Select(g => g.Key),
            Groups(null, phone: "PRIORITY").Select(g => g.Key));
        Assert.Empty(TaskFind.GroupTasks(Array.Empty<Item>(), TaskFind.TaskName, false, false, now, "DATE", Tab.TASKS, true, Utc));
    }

    [Fact]
    public void Tasks_filter_by_priority_and_due_date()
    {
        var plain = Task(1, "plain");
        var dated = Task(2, "dated", due: Ms(12));
        var urgent = Task(3, "urgent", priority: Priority.URGENT);
        bool Match(Item item, string priority, string due) => TaskFind.TaskMatches(item, priority, due);

        Assert.True(Match(plain, TaskFind.PriorityAny, TaskFind.DueAny));
        Assert.False(Match(plain, TaskFind.PriorityWith, TaskFind.DueAny));
        Assert.True(Match(urgent, TaskFind.PriorityWith, TaskFind.DueAny));
        Assert.True(Match(dated, TaskFind.PriorityAny, TaskFind.DueDated));
        Assert.False(Match(plain, TaskFind.PriorityAny, TaskFind.DueDated));
        Assert.True(Match(plain, TaskFind.PriorityAny, TaskFind.DueUndated));
        Assert.False(Match(dated, TaskFind.PriorityAny, TaskFind.DueUndated));
        Assert.False(Match(urgent, TaskFind.PriorityWith, TaskFind.DueDated));   // both filters must hold

        Assert.Equal(0, TaskFind.TaskFilterCount(TaskFind.PriorityAny, TaskFind.DueAny));
        Assert.Equal(2, TaskFind.TaskFilterCount(TaskFind.PriorityWith, TaskFind.DueUndated));
        Assert.Equal("Filter", TaskFind.FilterLabel(0));
        Assert.Equal("Filter · 2 on", TaskFind.FilterLabel(2));
    }

    [Fact]
    public void A_page_opened_from_search_results_starts_without_a_search_and_Back_returns_to_the_results()
    {
        var nav = new TaskNavigationState();
        var list = new TaskLocation(7);

        // Overview search -> open a found list: the list opens clean, Back returns to the results.
        var opened = nav.GoWithoutSearch(list, new TaskPageMemory(Search: "milk"));
        Assert.Equal(list, nav.Current);
        Assert.Equal("", opened.Search);
        Assert.Equal("milk", nav.Back(opened).Search);

        // A search typed inside the list is remembered for it; opening the list again must not bring it back.
        nav.GoWithoutSearch(list, new TaskPageMemory());
        nav.GoWithoutSearch(TaskLocation.Lists, new TaskPageMemory(Search: "old"));
        Assert.Equal("", nav.GoWithoutSearch(list, new TaskPageMemory(Search: "bread")).Search);

        // Results that hold the list you are already in: opening it stays there and clears the search.
        var same = nav.GoWithoutSearch(list, new TaskPageMemory(Search: "list name", Vertical: 40));
        Assert.Equal(list, nav.Current);
        Assert.Equal(new TaskPageMemory(), same);
        Assert.Equal("", nav.Memory.Search);

        // With no search on, opening the current page again keeps its place.
        Assert.Equal(40, nav.GoWithoutSearch(list, new TaskPageMemory(Vertical: 40)).Vertical);
    }
}
