using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Today's Pending: the standing list for a task added without a list (approved 12 Dec 2026).</summary>
public class TodaysPendingTests
{
    [Fact]
    public void A_missing_list_is_created_once_under_the_seeded_id()
    {
        var first = TaskLists.EnsurePending(new AppSettings(), 1_000);
        var list = Assert.Single(TaskLists.Live(first.TaskLists));
        Assert.Equal(TaskLists.PendingId, list.Id);
        Assert.Equal("Today's Pending", list.Name);
        Assert.True(list.Pinned);
        Assert.Equal(1_000, list.CreatedAt);
        Assert.Equal(1_000, list.UpdatedAt);
        Assert.Same(first, TaskLists.EnsurePending(first, 2_000));
    }

    [Fact]
    public void The_id_comes_from_the_name_so_two_devices_agree()
    {
        Assert.True(TaskLists.PendingId > 0);
        Assert.Equal(TaskLists.SeedId("  today's pending "), TaskLists.PendingId);
    }

    [Fact]
    public void A_deleted_list_is_revived_never_duplicated()
    {
        var deleted = new TaskList { Id = TaskLists.PendingId, Name = TaskLists.PendingName, CreatedAt = 5, UpdatedAt = 50, DeletedAt = 50 };
        var settings = TaskLists.EnsurePending(new AppSettings { TaskLists = new() { deleted } }, 10);
        var list = Assert.Single(settings.TaskLists);
        Assert.Null(list.DeletedAt);
        Assert.Equal(5, list.CreatedAt);
        Assert.Equal(51, list.UpdatedAt);
        Assert.True(TaskLists.IsPending(list, settings.TaskLists));
    }

    [Fact]
    public void A_live_list_with_that_name_is_the_pending_list()
    {
        var named = new TaskList { Id = 42, Name = "today's pending", CreatedAt = 1, UpdatedAt = 1 };
        var settings = new AppSettings { TaskLists = new() { named, new TaskList { Id = 43, Name = "Projects", CreatedAt = 1, UpdatedAt = 1 } } };
        Assert.Equal(42, TaskLists.Pending(settings.TaskLists)!.Id);
        Assert.Same(settings, TaskLists.EnsurePending(settings, 99));
        Assert.False(TaskLists.IsPending(settings.TaskLists[1], settings.TaskLists));
    }

    [Fact]
    public void With_no_list_chosen_a_quick_added_task_goes_to_Ungrouped()
    {
        // 2.43 (approved 19 Dec 2026, replaces the rule of 12 Dec): no list means Un-grouped (0); Today's Pending
        // (7 here) shows the task as a reference and is never the list it lives in.
        var live = new[] { 42L, 7L };
        Assert.Equal(0, TaskWorkspaceRules.QuickAddTarget("New", TaskLocation.Lists, null, live, 7));
        Assert.Equal(0, TaskWorkspaceRules.QuickAddTarget("New", TaskLocation.Lists, 42, live, 7));
        Assert.Equal(0, TaskWorkspaceRules.QuickAddTarget("New", TaskLocation.AllTasks, null, live, 7));
        Assert.Equal(0, TaskWorkspaceRules.QuickAddTarget("New", TaskLocation.AllTasks, 7, live, 7));
        Assert.Equal(0, TaskWorkspaceRules.QuickAddTarget("New", new TaskLocation(7), 42, live, 7));   // added inside Today's Pending
    }

    [Fact]
    public void A_chosen_or_open_list_still_wins_and_a_missing_one_blocks_the_add()
    {
        var live = new[] { 42L };
        Assert.Equal(42, TaskWorkspaceRules.QuickAddTarget("New", TaskLocation.AllTasks, 42, live, 7));
        Assert.Equal(0, TaskWorkspaceRules.QuickAddTarget("New", TaskLocation.AllTasks, 0, live, 7));
        Assert.Null(TaskWorkspaceRules.QuickAddTarget("New", TaskLocation.AllTasks, 99, live, 7));
        Assert.Equal(42, TaskWorkspaceRules.QuickAddTarget("New", new TaskLocation(42), null, live, 7));
        Assert.Equal(0, TaskWorkspaceRules.QuickAddTarget("New", new TaskLocation(0), 42, live, 7));
        Assert.Null(TaskWorkspaceRules.QuickAddTarget("New", new TaskLocation(99), 42, live, 7));
        Assert.Null(TaskWorkspaceRules.QuickAddTarget("   ", TaskLocation.Lists, null, live, 7));
    }
}
