using System.Linq;
using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>
/// 2.38 (approved 15 Dec 2026): there is no Unsorted list — a task without a list is shown in Today's Pending — and
/// inside Today's Pending every card reads today's date, without a time. Both are rules for showing: nothing is rewritten.
/// </summary>
public class PendingRulesTests
{
    private static readonly TaskList Pending = new() { Id = TaskLists.PendingId, Name = TaskLists.PendingName, CreatedAt = 1, UpdatedAt = 1 };
    private static readonly TaskList Work = new() { Id = 77, Name = "Work", CreatedAt = 1, UpdatedAt = 1 };
    private static Item Task(long id, long? listId = null, string? group = null, long? due = null, bool done = false) => new()
    { Id = id, Tab = Tab.TASKS, Title = "Task " + id, ListId = listId, Group = group, DueAt = due, DueHasTime = due != null, Done = done, CreatedAt = id };

    [Fact]
    public void A_task_without_a_list_is_shown_in_Todays_Pending_and_is_not_rewritten()
    {
        var lists = new[] { Pending, Work };
        var loose = Task(1);
        var items = new[] { loose, Task(2, Work.Id, "Work"), Task(3, Pending.Id, TaskLists.PendingName) };
        Assert.Equal(Pending.Id, TaskLists.HomeIdOf(loose, lists));
        Assert.Null(TaskLists.ListIdOf(loose, lists));                 // the task's own list is still "none"
        Assert.Equal(new long[] { 1, 3 }, TaskLists.Members(items, Pending.Id, lists).Select(i => i.Id));
        Assert.Equal(new long[] { 2 }, TaskLists.Members(items, Work.Id, lists).Select(i => i.Id));
        Assert.Empty(TaskLists.Members(items, TaskLists.UnsortedId, lists));   // nothing is left for an Unsorted list
        Assert.Null(loose.ListId);
        Assert.Null(loose.Group);
    }

    [Fact]
    public void A_task_of_a_deleted_or_unknown_list_is_shown_in_Todays_Pending_too()
    {
        var gone = Work with { DeletedAt = 9, UpdatedAt = 9 };
        var lists = new[] { Pending, gone };
        Assert.Equal(Pending.Id, TaskLists.HomeIdOf(Task(1, Work.Id, "Work"), lists));
        Assert.Equal(Pending.Id, TaskLists.HomeIdOf(Task(2, 12345, null), lists));
    }

    [Fact]
    public void Other_tabs_have_no_task_list()
    {
        var learn = new Item { Id = 5, Tab = Tab.LEARN, Title = "Read" };
        Assert.Null(TaskLists.HomeIdOf(learn, new[] { Pending }));
        Assert.Empty(TaskLists.Members(new[] { learn }, Pending.Id, new[] { Pending }));
    }

    [Fact]
    public void Todays_Pending_must_exist_only_while_a_live_task_has_no_list()
    {
        var withoutPending = new[] { Work };
        Assert.True(TaskLists.NeedsPending(new[] { Task(1) }, withoutPending));
        Assert.False(TaskLists.NeedsPending(new[] { Task(1, Work.Id, "Work") }, withoutPending));
        Assert.False(TaskLists.NeedsPending(new[] { Task(1) with { DeletedAt = 3 } }, withoutPending));   // in the Bin
        Assert.False(TaskLists.NeedsPending(new[] { Task(1) }, new[] { Pending, Work }));                    // already there
        // Until it exists the task has no home yet; creating the list gives it one.
        Assert.Null(TaskLists.HomeIdOf(Task(1), withoutPending));
        var created = TaskLists.EnsurePending(new AppSettings { TaskLists = withoutPending.ToList() }, 50);
        Assert.Equal(TaskLists.PendingId, TaskLists.HomeIdOf(Task(1), created.TaskLists));
    }

    [Fact]
    public void Inside_Todays_Pending_the_day_groups_become_one_Today_group()
    {
        var zone = TimeZoneInfo.Utc;
        long now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        long day = 86_400_000L;
        var items = new[] { Task(1, due: now - 2 * day), Task(2, due: now + 3_600_000), Task(3, due: now + 3 * day), Task(4) };
        var groups = ItemRules.GroupByDay(items, false, now, zone);
        Assert.Equal(new[] { "overdue", "2026-12-14", "2026-12-17", "none" }, groups.Select(g => g.Key));

        var today = Assert.Single(TaskFind.AsToday(groups, now, zone));
        Assert.Equal("today", today.Key);
        Assert.True(TaskFind.HeadingIsToday(today.Key));   // the heading shows the date, so the rows need not
        Assert.Equal("Today · Mon, 14 Dec", today.Label);
        Assert.Equal(new long[] { 1, 2, 3, 4 }, today.Items.Select(i => i.Id));   // the order they had
        Assert.Equal("Today · Mon, 14 Dec", TaskFind.TodayLabel(now, zone));
        // The stored due dates are untouched.
        Assert.Equal(now - 2 * day, today.Items[0].DueAt);
        Assert.Null(today.Items[3].DueAt);
    }

    [Fact]
    public void Groups_of_another_sort_are_left_as_they_are()
    {
        long now = 1_800_000_000_000;
        var items = new[] { Task(1, due: now - 5), Task(2) };
        var byName = TaskFind.GroupTasks(items, TaskFind.TaskName, false, false, now, "DATE", Tab.TASKS, true, TimeZoneInfo.Utc);
        var kept = Assert.Single(TaskFind.AsToday(byName, now, TimeZoneInfo.Utc));
        Assert.Equal("sorted:" + TaskFind.TaskName, kept.Key);
        Assert.False(TaskFind.HeadingIsToday(kept.Key));   // not a date heading: each timeline row shows today's date itself
        Assert.Empty(TaskFind.AsToday(Array.Empty<DayGroup<Item>>(), now));
    }

    [Fact]
    public void The_Day_Board_puts_every_Todays_Pending_task_in_the_Today_column()
    {
        var zone = TimeZoneInfo.Utc;
        long now = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var items = new[] { Task(1, due: now - 3 * 86_400_000L), Task(2, due: now + 5 * 86_400_000L), Task(3) };
        var columns = DesktopViews.BoardColumnsAsToday(items, now, zone);
        Assert.Equal(new[] { DesktopViews.Overdue, DesktopViews.Today, DesktopViews.Tomorrow, DesktopViews.Later }, columns.Select(c => c.Key));
        Assert.Equal(new long[] { 1, 2, 3 }, columns[1].Items.Select(i => i.Id));
        Assert.All(new[] { columns[0], columns[2], columns[3] }, c => Assert.Empty(c.Items));
    }

    [Fact]
    public void A_Todays_Pending_card_has_no_Move_to_today_icon()
    {
        Assert.Contains(TaskWorkspaceRules.MenuToday, TaskWorkspaceRules.TaskMenuActions(done: false, hasDue: true, hasLink: false));
        Assert.Equal(new[] { TaskWorkspaceRules.MenuDone, TaskWorkspaceRules.RowSnooze, TaskWorkspaceRules.MenuLink, TaskWorkspaceRules.RowDelete },
            TaskWorkspaceRules.TaskMenuActions(done: false, hasDue: true, hasLink: true, countingDown: false, shownAsToday: true));
        // Delete stays last, and Undo still has the row to itself while the countdown runs.
        Assert.Equal(TaskWorkspaceRules.RowDelete, TaskWorkspaceRules.TaskMenuActions(false, false, false, false, true)[^1]);
        Assert.Empty(TaskWorkspaceRules.TaskMenuActions(false, true, true, countingDown: true, shownAsToday: true));
    }
}
