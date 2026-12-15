using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Round 3, step 5: a deleted task list goes to the Bin with its tasks and comes back with them.</summary>
public class TaskBinTests
{
    private const long Day = 86_400_000L;
    private const long Now = 1_800_000_000_000L;

    private static TaskList List(long id, string name, long updated = 100) => new() { Id = id, Name = name, CreatedAt = 50, UpdatedAt = updated };
    private static Item Task(long id, long? listId, string? group, long? deletedAt = null) =>
        new() { Id = id, Tab = Tab.TASKS, Title = "t" + id, ListId = listId, Group = group, DeletedAt = deletedAt };

    [Fact]
    public void Deleting_a_list_stamps_the_list_and_its_tasks_with_the_same_moment()
    {
        var list = List(7, "Home");
        var gone = TaskBin.Delete(list, new[] { Task(1, 7, "Home"), Task(2, null, "Home") }, Now);

        Assert.Equal(Now, gone.List.DeletedAt);
        Assert.Equal(Now, gone.List.UpdatedAt);
        Assert.All(gone.Tasks, t => { Assert.Equal(Now, t.DeletedAt); Assert.Equal(7, t.ListId); Assert.Equal("Home", t.Group); });
        // A task deleted on its own earlier, or deleted from another list, is not part of the list's record.
        var all = gone.Tasks.Concat(new[] { Task(3, 7, "Home", Now - 5), Task(4, 8, "Work", Now) });
        Assert.Equal(new long[] { 1, 2 }, TaskBin.DeletedWith(gone.List, all).Select(t => t.Id));

        // The stamp always rises above a list changed by a phone whose clock is ahead.
        Assert.Equal(Now + 501, TaskBin.Delete(List(7, "Home", updated: Now + 500), Array.Empty<Item>(), Now).List.UpdatedAt);
    }

    [Fact]
    public void The_Bin_shows_deleted_lists_for_30_days_and_never_the_ones_deleted_for_good()
    {
        var lists = new[]
        {
            List(1, "Live"),
            List(2, "Yesterday") with { DeletedAt = Now - Day },
            List(3, "Old") with { DeletedAt = Now - 31 * Day },
            List(4, "Hidden") with { DeletedAt = Now - 2 * Day },
            List(5, "Today") with { DeletedAt = Now },
            List(TaskLists.PendingId, TaskLists.PendingName) with { DeletedAt = Now },
        };
        Assert.Equal(new long[] { 5, 2 }, TaskBin.DeletedLists(lists, new long[] { 4 }, Now).Select(l => l.Id));
        Assert.Empty(TaskBin.DeletedLists(null, null, Now));
    }

    [Fact]
    public void Restoring_a_list_brings_back_the_tasks_deleted_with_it()
    {
        var gone = TaskBin.Delete(List(7, "Home"), new[] { Task(1, 7, "Home"), Task(2, 7, "Home") }, Now);
        var items = gone.Tasks.Append(Task(3, 7, "Home", Now - 5)).ToList();

        var back = TaskBin.Restore(gone.List, items, new[] { gone.List, List(8, "Work") }, Now + 10);

        Assert.Null(back.List.DeletedAt);
        Assert.Equal("Home", back.List.Name);
        Assert.Equal(Now + 10, back.List.UpdatedAt);
        Assert.True(TaskLists.Compare(back.List, gone.List) > 0);   // the restore wins on every device
        Assert.Equal(new long[] { 1, 2 }, back.Tasks.Select(t => t.Id));
        Assert.All(back.Tasks, t => { Assert.Null(t.DeletedAt); Assert.Equal(7, t.ListId); });
    }

    [Fact]
    public void A_list_restored_beside_one_of_the_same_name_gets_a_new_name()
    {
        var gone = TaskBin.Delete(List(7, "Home"), new[] { Task(1, 7, "Home") }, Now);
        var back = TaskBin.Restore(gone.List, gone.Tasks, new[] { gone.List, List(8, "home") }, Now + 10);

        Assert.Equal("Home (restored)", back.List.Name);
        Assert.Equal("Home (restored)", Assert.Single(back.Tasks).Group);
        Assert.Equal("Home (restored 2)", TaskBin.RestoreName("Home", new[] { "Home", "HOME (restored)" }));
        Assert.Equal("Home", TaskBin.RestoreName(" Home ", new[] { "Work" }));
    }

    [Fact]
    public void Days_left_count_down_from_30_and_the_last_two_weeks_are_a_warning()
    {
        Assert.Equal(30, TaskBin.DaysLeft(Now, Now));
        Assert.Equal(30, TaskBin.DaysLeft(Now, Now + 1));
        Assert.Equal(29, TaskBin.DaysLeft(Now, Now + Day));
        Assert.Equal(1, TaskBin.DaysLeft(Now, Now + 30 * Day - 1));
        Assert.Equal(0, TaskBin.DaysLeft(Now, Now + 30 * Day));
        Assert.Equal("29 days left", TaskBin.LeftLabel(29));
        Assert.Equal("1 day left", TaskBin.LeftLabel(1));
        Assert.Equal("Leaves the Bin today", TaskBin.LeftLabel(0));
        Assert.True(TaskBin.LeavingSoon(14));
        Assert.False(TaskBin.LeavingSoon(15));
    }

    [Fact]
    public void The_words_say_how_many_tasks_go_with_the_list()
    {
        Assert.Equal("List · no tasks", TaskBin.ListKind(0));
        Assert.Equal("List · 1 task", TaskBin.ListKind(1));
        Assert.Equal("List · 4 tasks", TaskBin.ListKind(4));
        Assert.Contains("its 2 tasks go to the Bin for 30 days", TaskBin.DeleteQuestion("Home", 2));
        Assert.DoesNotContain("task", TaskBin.DeleteQuestion("Home", 0));
        Assert.Equal("\"Home\" and 1 task moved to the Bin", TaskBin.DeletedMessage("Home", 1));
        Assert.Equal("\"Home\" moved to the Bin", TaskBin.DeletedMessage("Home", 0));
        Assert.StartsWith("3 in the Bin", TaskBin.Subtitle(3));
        Assert.StartsWith("Nothing in the Bin", TaskBin.Subtitle(0));
        Assert.True(TaskBin.Shows(TaskBin.All, TaskBin.Lists) && TaskBin.Shows(TaskBin.Lists, TaskBin.Lists) && !TaskBin.Shows(TaskBin.Tasks, TaskBin.Lists));
    }

    [Fact]
    public void Only_design_A_has_the_Bin_and_About_as_pages()
    {
        Assert.True(Designs.OwnPages(Designs.Fluent));
        Assert.True(Designs.OwnPages(null));
        Assert.All(new[] { Designs.Board, Designs.Command, Designs.Hub }, d => Assert.False(Designs.OwnPages(d)));
    }
}
