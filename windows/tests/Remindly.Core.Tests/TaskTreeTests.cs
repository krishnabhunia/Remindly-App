using System.Linq;
using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>
/// 2.44 (round 8 part 2, approved 19 Dec 2026): lists inside lists. A list may name a parent list; any number of
/// levels. A list cannot go inside itself or a list under it, deleting a list sends everything inside it to the Bin,
/// and a Recursive list resets its own tasks only.
/// </summary>
public class TaskTreeTests
{
    private const long Now = 1_800_000_000_000L;
    private static TaskList L(long id, string name, long? parent = null, long updated = 10) =>
        new() { Id = id, Name = name, CreatedAt = 1, UpdatedAt = updated, ParentId = parent };
    private static readonly TaskList Pending = new() { Id = TaskLists.PendingId, Name = TaskLists.PendingName, CreatedAt = 1, UpdatedAt = 1 };
    private static readonly TaskList Home = L(1, "Home"), Kitchen = L(2, "Kitchen", 1), Fridge = L(3, "Fridge", 2), Garden = L(4, "Garden", 1), Office = L(5, "Office");
    private static readonly TaskList[] Lists = { Pending, Home, Kitchen, Fridge, Garden, Office };
    private static Item Task(long id, TaskList? list) => new()
    { Id = id, Tab = Tab.TASKS, Title = "Task " + id, ListId = list?.Id, Group = list?.Name, CreatedAt = Now - 1000, UpdatedAt = Now - 1000, InPending = false };

    [Fact]
    public void A_list_knows_its_parent_its_path_and_the_lists_inside_it()
    {
        var tree = TaskTree.Of(Lists);
        Assert.Null(tree.ParentOf(Home.Id));
        Assert.Equal(Home.Id, tree.ParentOf(Kitchen.Id)!.Id);
        Assert.Equal(new[] { "Home", "Office", TaskLists.PendingName }, tree.Children(0).Select(l => l.Name));
        Assert.Equal(new[] { "Garden", "Kitchen" }, tree.Children(Home.Id).Select(l => l.Name));
        Assert.Equal("Home › Kitchen › Fridge", tree.PathText(Fridge.Id));
        Assert.Equal("Home › Kitchen", tree.InsideText(Fridge.Id));
        Assert.Equal("", tree.InsideText(Home.Id));
        Assert.Equal(new[] { 0, 1, 2 }, new[] { Home, Kitchen, Fridge }.Select(l => tree.Depth(l.Id)));
        Assert.Equal(new[] { "Garden", "Kitchen", "Fridge" }, tree.Descendants(Home.Id).Select(l => l.Name));
        Assert.Equal(3, tree.Height(Home.Id));
        Assert.Equal(1, tree.Height(Office.Id));
        Assert.True(tree.IsUnder(Fridge.Id, Home.Id));
        Assert.False(tree.IsUnder(Home.Id, Fridge.Id));
        Assert.True(tree.HasChildren(Kitchen.Id));
        Assert.False(tree.HasChildren(Fridge.Id));
    }

    [Fact]
    public void The_tree_order_is_a_parent_then_everything_inside_it()
    {
        var flat = TaskTree.Of(Lists).Flat();
        Assert.Equal(new[] { "Home", "Garden", "Kitchen", "Fridge", "Office" }, flat.Select(r => r.List.Name));
        Assert.Equal(new[] { 0, 1, 1, 2, 0 }, flat.Select(r => r.Depth));
        Assert.Contains(TaskTree.Of(Lists).Flat(withPending: true), r => r.List.Id == Pending.Id);
    }

    [Fact]
    public void A_list_cannot_go_inside_itself_or_a_list_under_it()
    {
        var tree = TaskTree.Of(Lists);
        Assert.NotNull(tree.MoveProblem(Home.Id, Home.Id));
        Assert.NotNull(tree.MoveProblem(Home.Id, Kitchen.Id));
        Assert.NotNull(tree.MoveProblem(Home.Id, Fridge.Id));
        Assert.Null(tree.MoveProblem(Fridge.Id, Office.Id));
        Assert.Null(tree.MoveProblem(Kitchen.Id, 0));                  // back to the top level
        Assert.Null(tree.MoveProblem(Home.Id, Office.Id));             // a list with lists inside can move as a whole
        Assert.NotNull(tree.MoveProblem(999, Office.Id));              // a list that is gone
        Assert.NotNull(tree.MoveProblem(Office.Id, 999));
    }

    [Fact]
    public void Todays_Pending_stays_at_the_top_level_and_holds_no_list()
    {
        var tree = TaskTree.Of(Lists);
        Assert.NotNull(tree.MoveProblem(Pending.Id, Home.Id));
        Assert.NotNull(tree.MoveProblem(Office.Id, Pending.Id));
        Assert.NotNull(tree.NewInsideProblem(Pending.Id));
        Assert.Null(tree.NewInsideProblem(Fridge.Id));
        Assert.Null(tree.NewInsideProblem(0));
        // A stored parent that says otherwise is ignored.
        var odd = TaskTree.Of(new[] { Pending with { ParentId = Home.Id }, Home, Office with { ParentId = Pending.Id } });
        Assert.Null(odd.ParentOf(Pending.Id));
        Assert.Null(odd.ParentOf(Office.Id));
    }

    [Fact]
    public void Moving_a_list_changes_only_its_own_record_so_everything_inside_moves_with_it()
    {
        var moved = TaskTree.Move(Kitchen, Office.Id, Now);
        Assert.Equal(Office.Id, moved.ParentId);
        Assert.Equal(Now, moved.UpdatedAt);
        var tree = TaskTree.Of(TaskLists.Merge(Lists, new[] { moved }));
        Assert.Equal("Office › Kitchen › Fridge", tree.PathText(Fridge.Id));
        Assert.Equal(new[] { "Garden" }, tree.Children(Home.Id).Select(l => l.Name));
        Assert.Null(TaskTree.Move(moved, 0, Now).ParentId);
        Assert.Equal(Now + 1, TaskTree.Move(moved, 0, Now).UpdatedAt);   // always newer than the record it replaces
        Assert.Equal("Moved the list Kitchen into Office. Everything inside it moved with it.", TaskTree.MovedMessage("Kitchen", "Office", 2));
        Assert.Equal("Moved the list Kitchen to the top level.", TaskTree.MovedMessage("Kitchen", null, 0));
    }

    [Fact]
    public void Any_number_of_levels_unless_Settings_says_at_most_three()
    {
        var tree = TaskTree.Of(Lists);
        Assert.Null(tree.MoveProblem(Office.Id, Fridge.Id));                        // a fourth level
        Assert.NotNull(tree.MoveProblem(Office.Id, Fridge.Id, TaskTree.LevelsThree));
        Assert.Null(tree.MoveProblem(Office.Id, Kitchen.Id, TaskTree.LevelsThree)); // third level
        Assert.NotNull(tree.MoveProblem(Home.Id, Office.Id, TaskTree.LevelsThree)); // Home is three levels tall already
        Assert.NotNull(tree.NewInsideProblem(Fridge.Id, TaskTree.LevelsThree));
        Assert.Null(tree.NewInsideProblem(Kitchen.Id, TaskTree.LevelsThree));
        Assert.Equal(TaskTree.LevelsAny, TaskTree.NormalizeLevels(null));
        Assert.Equal(TaskTree.LevelsAny, TaskTree.NormalizeLevels("nonsense"));
        Assert.Equal(TaskTree.LevelsThree, TaskTree.NormalizeLevels(" three "));
    }

    [Fact]
    public void A_missing_deleted_or_looped_parent_leaves_the_list_at_the_top_level()
    {
        var orphan = TaskTree.Of(new[] { L(2, "Kitchen", 1), L(3, "Fridge", 2) });
        Assert.Null(orphan.ParentOf(2));
        Assert.Equal("Kitchen › Fridge", orphan.PathText(3));
        var deleted = TaskTree.Of(new[] { L(1, "Home") with { DeletedAt = 5 }, L(2, "Kitchen", 1) });
        Assert.Null(deleted.ParentOf(2));
        // Two devices moved two lists into each other: both stay at the top level, and a list under one of them keeps its place.
        var loop = TaskTree.Of(new[] { L(1, "A", 2), L(2, "B", 1), L(3, "C", 1) });
        Assert.Null(loop.ParentOf(1));
        Assert.Null(loop.ParentOf(2));
        Assert.Equal(1, loop.ParentOf(3)!.Id);
        Assert.Equal(3, loop.Flat().Count);
        Assert.Null(TaskTree.Of(new[] { L(1, "Self", 1) }).ParentOf(1));
        Assert.Null(TaskLists.Heal(L(1, "Self", 1)).ParentId);
        Assert.Null(TaskLists.Heal(L(1, "Zero", 0)).ParentId);
    }

    [Fact]
    public void A_task_lives_in_its_own_list_not_in_the_lists_around_it()
    {
        var items = new[] { Task(1, Home), Task(2, Kitchen), Task(3, Fridge) };
        Assert.Equal(new long[] { 1 }, TaskLists.Members(items, Home.Id, Lists).Select(i => i.Id));
        Assert.Equal(new long[] { 2 }, TaskLists.Members(items, Kitchen.Id, Lists).Select(i => i.Id));
    }

    [Fact]
    public void A_recursive_list_resets_its_own_tasks_only()
    {
        var done = new[] { Task(1, Home) with { Done = true, DoneAt = Now - 10 }, Task(2, Kitchen) with { Done = true, DoneAt = Now - 10 } };
        var reset = TaskListCycle.ResetNow(TaskLists.Members(done, Home.Id, Lists).Where(i => i.Done), Now);
        Assert.Equal(new long[] { 1 }, reset.Select(i => i.Id));
        Assert.All(reset, i => Assert.False(i.Done));
    }

    [Fact]
    public void Deleting_a_list_sends_everything_inside_it_to_the_Bin_and_Restore_brings_it_back()
    {
        var items = new[] { Task(1, Home), Task(2, Kitchen), Task(3, Fridge), Task(4, Office) };
        var gone = TaskBin.DeleteTree(Home, Lists, l => TaskLists.Members(items, l.Id, Lists), Now);
        Assert.Equal(new[] { "Home", "Garden", "Kitchen", "Fridge" }, gone.Lists.Select(l => l.Name));
        Assert.All(gone.Lists, l => Assert.Equal(Now, l.DeletedAt));
        Assert.Equal(new long[] { 1, 2, 3 }, gone.Tasks.Select(i => i.Id).OrderBy(i => i));
        Assert.All(gone.Tasks, i => Assert.Equal(Now, i.DeletedAt));

        var lists = TaskLists.Merge(Lists, gone.Lists);
        var after = items.Select(i => gone.Tasks.FirstOrDefault(g => g.Id == i.Id) ?? i).ToList();
        Assert.DoesNotContain(TaskLists.Live(lists), l => l.Id is 1 or 2 or 3 or 4);
        // One row in the Bin: the lists inside and all the tasks are part of it.
        var rows = TaskBin.Rows(lists, null, Now);
        Assert.Equal(new[] { "Home" }, rows.Select(l => l.Name));
        Assert.Equal(3, TaskBin.DeletedInside(rows[0], lists).Count);
        Assert.Equal(3, TaskBin.DeletedWithAll(rows[0], after, lists).Count);
        Assert.Equal("List · 3 lists and 3 tasks inside", TaskBin.ListKind(3, 3));
        Assert.Equal("List · 2 tasks", TaskBin.ListKind(0, 2));

        var back = TaskBin.RestoreTree(rows[0], after, lists, Now + 5);
        Assert.Equal(4, back.Lists.Count);
        Assert.All(back.Lists, l => Assert.Null(l.DeletedAt));
        Assert.Equal(3, back.Tasks.Count);
        Assert.All(back.Tasks, i => Assert.Null(i.DeletedAt));
        var restored = TaskTree.Of(TaskLists.Merge(lists, back.Lists));
        Assert.Equal("Home › Kitchen › Fridge", restored.PathText(Fridge.Id));
    }

    [Fact]
    public void A_list_deleted_on_its_own_keeps_its_own_row_when_its_parent_is_deleted_later()
    {
        var early = TaskBin.DeleteTree(Kitchen, Lists, _ => Enumerable.Empty<Item>(), Now);
        var lists = TaskLists.Merge(Lists, early.Lists);
        var later = TaskBin.DeleteTree(Home, lists, _ => Enumerable.Empty<Item>(), Now + 100);
        Assert.Equal(new[] { "Home", "Garden" }, later.Lists.Select(l => l.Name));   // Kitchen and Fridge were gone already
        lists = TaskLists.Merge(lists, later.Lists);
        Assert.Equal(new[] { "Home", "Kitchen" }, TaskBin.Rows(lists, null, Now + 200).Select(l => l.Name));
        // Restoring only the inner branch: its parent is still in the Bin, so it shows at the top level.
        var kitchen = TaskBin.Rows(lists, null, Now + 200).First(l => l.Name == "Kitchen");
        var back = TaskBin.RestoreTree(kitchen, Enumerable.Empty<Item>(), lists, Now + 300);
        var tree = TaskTree.Of(TaskLists.Merge(lists, back.Lists));
        Assert.Null(tree.ParentOf(Kitchen.Id));
        Assert.Equal("Kitchen › Fridge", tree.PathText(Fridge.Id));
    }

    [Fact]
    public void Restored_lists_never_share_a_name_with_a_live_list_or_with_each_other()
    {
        var gone = TaskBin.DeleteTree(Home, Lists, _ => Enumerable.Empty<Item>(), Now);
        var lists = TaskLists.Merge(Lists, gone.Lists).Append(L(50, "Kitchen")).ToList();
        var back = TaskBin.RestoreTree(TaskBin.Rows(lists, null, Now).First(), Enumerable.Empty<Item>(), lists, Now + 1);
        Assert.Contains(back.Lists, l => l.Name == "Kitchen (restored)");
        Assert.Equal(back.Lists.Count, back.Lists.Select(l => l.Name.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public void The_parent_is_stored_synced_and_settles_an_equal_pair()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Kitchen, Json.Options);
        Assert.Contains("\"parentId\":1", json.Replace(" ", ""));
        Assert.Equal(1, System.Text.Json.JsonSerializer.Deserialize<TaskList>(json, Json.Options)!.ParentId);
        // A list from before 2.44 has no parent.
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<TaskList>("{\"id\":9,\"name\":\"Old\"}", Json.Options)!.ParentId);
        var top = Kitchen with { ParentId = null };
        Assert.True(TaskLists.Compare(Kitchen, top) > 0);
        Assert.Equal(1, TaskLists.Merge(new[] { top }, new[] { Kitchen }).Single().ParentId);
        Assert.Equal(1, TaskLists.Merge(new[] { Kitchen }, new[] { top }).Single().ParentId);
        // A newer record always wins, whatever it says about the parent.
        Assert.Null(TaskLists.Merge(new[] { Kitchen }, new[] { top with { UpdatedAt = 11 } }).Single().ParentId);
    }

    [Fact]
    public void The_words_for_what_a_list_holds()
    {
        Assert.Equal("", TaskTree.InsideSummary(0, 5));
        Assert.Equal("1 list inside · 1 task in all", TaskTree.InsideSummary(1, 1));
        Assert.Equal("2 lists inside · 7 tasks in all", TaskTree.InsideSummary(2, 7));
        Assert.Equal("Normal list · 1 list inside · 4 tasks here", TaskTree.OpenSummary(false, 1, 4));
        Assert.Contains("2 lists and 1 task", TaskBin.DeleteQuestion("Home", 2, 1));
        Assert.Equal(TaskBin.DeleteQuestion("Home", 3), TaskBin.DeleteQuestion("Home", 0, 3));
        Assert.Equal("\"Home\" and the 1 list inside it moved to the Bin", TaskBin.DeletedMessage("Home", 1, 0));
    }
}
