using System.Linq;
using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>
/// 2.43 (round 8, approved 19 Dec 2026): Today's Pending holds references. A task lives in exactly one list, or in
/// Un-grouped without one; a flag on the task shows it in Today's Pending as well. One record, two places.
/// </summary>
public class PendingReferenceTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly long Now = new DateTimeOffset(2026, 12, 19, 11, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private const long Day = 86_400_000L;
    private static readonly TaskList Pending = new() { Id = TaskLists.PendingId, Name = TaskLists.PendingName, CreatedAt = 1, UpdatedAt = 1 };
    private static readonly TaskList Home = new() { Id = 77, Name = "Home", CreatedAt = 1, UpdatedAt = 1 };
    private static readonly TaskList Office = new() { Id = 78, Name = "Office", CreatedAt = 1, UpdatedAt = 1 };
    private static readonly TaskList[] Lists = { Pending, Home, Office };
    private static Item Task(long id, long? listId = null, string? group = null, bool? inPending = null) => new()
    { Id = id, Tab = Tab.TASKS, Title = "Task " + id, ListId = listId, Group = group, InPending = inPending, CreatedAt = Now - 3 * Day };

    [Fact]
    public void The_flag_decides_and_a_task_from_before_has_the_old_rule()
    {
        Assert.True(TaskLists.InPending(Task(1), Lists));                              // no list, no flag: as 2.38 showed it
        Assert.True(TaskLists.InPending(Task(2, Pending.Id, TaskLists.PendingName), Lists));
        Assert.False(TaskLists.InPending(Task(3, Home.Id, "Home"), Lists));            // in a list, no flag
        Assert.True(TaskLists.InPending(Task(4, Home.Id, "Home", true), Lists));       // copied to Today's Pending
        Assert.False(TaskLists.InPending(Task(5, inPending: false), Lists));           // added with the checkbox off
        Assert.False(TaskLists.InPending(Task(6, inPending: true) with { DeletedAt = Now }, Lists));
        Assert.False(TaskLists.InPending(new Item { Id = 7, Tab = Tab.LEARN, InPending = true }, Lists));
    }

    [Fact]
    public void A_list_that_already_had_a_reserved_name_stays_a_list_with_its_tasks()
    {
        // "Un-grouped" and "Ungrouped" were ordinary names before 2.43; only "Unsorted" was refused.
        var old = new TaskList { Id = 90, Name = "Ungrouped", CreatedAt = 1, UpdatedAt = 1 };
        var mine = new TaskList { Id = 91, Name = "Un-grouped", CreatedAt = 1, UpdatedAt = 1 };
        var lists = new[] { Pending, Home, old, mine, new TaskList { Id = 92, Name = "Unsorted", CreatedAt = 1, UpdatedAt = 1 } };
        Assert.Equal(new long[] { 77, 90, 91 }, TaskLists.Live(lists).Where(l => l.Id != Pending.Id).Select(l => l.Id).OrderBy(i => i));
        var task = Task(1, old.Id, "Ungrouped");
        Assert.Equal(old.Id, TaskLists.ListIdOf(task, lists));
        Assert.Equal(new long[] { 1 }, TaskLists.Members(new[] { task }, old.Id, lists).Select(i => i.Id));
        Assert.Empty(TaskLists.Members(new[] { task }, TaskLists.UngroupedId, lists));
        // The names stay refused for a new list or a rename.
        Assert.False(TaskLists.ValidName("Ungrouped"));
        Assert.False(TaskLists.ValidName(" un-grouped "));
        Assert.True(TaskLists.StoredName("Ungrouped"));
        Assert.False(TaskLists.StoredName("unsorted"));
        Assert.False(TaskLists.StoredName("  "));
    }

    [Fact]
    public void Todays_Pending_is_never_a_Recursive_list()
    {
        // Android let the list be edited before 2.43. Its tasks are references now, so a reset must not reach them.
        var cycled = Pending with { Type = TaskListCycle.Recursive, CycleMode = "DAILY", CycleFrom = 1, UpdatedAt = 5 };
        Assert.Null(TaskLists.Heal(cycled).Type);
        Assert.False(TaskListCycle.IsRecursive(TaskLists.Merge(new[] { cycled }, new[] { Home }).First(l => l.Id == cycled.Id)));
        var named = new TaskList { Id = 55, Name = " today's pending ", Type = TaskListCycle.Recursive, CreatedAt = 1, UpdatedAt = 1 };
        Assert.Null(TaskLists.Heal(named).Type);
        Assert.True(TaskLists.PendingRecord(named));
        // Any other list keeps its type.
        Assert.Equal(TaskListCycle.Recursive, TaskLists.Heal(Home with { Type = TaskListCycle.Recursive }).Type);
        Assert.False(TaskLists.PendingRecord(Home));
        // Both copies are healed the same way, so neither device sees the other's copy as newer.
        Assert.False(TaskLists.HasNewer(new[] { cycled }, new[] { cycled with { Type = null } }));
        Assert.False(TaskLists.HasNewer(new[] { cycled with { Type = null } }, new[] { cycled }));
    }

    [Fact]
    public void A_name_search_matches_Un_grouped_on_its_own_name()
    {
        Assert.Equal((true, true), TaskWorkspaceRules.StandingCards(true, null));
        Assert.Equal((true, true), TaskWorkspaceRules.StandingCards(true, "  "));
        Assert.Equal((false, false), TaskWorkspaceRules.StandingCards(false, ""));          // a list-type filter hid Today's Pending
        Assert.Equal((false, true), TaskWorkspaceRules.StandingCards(false, "un-gr"));      // "Un-grouped" alone matches
        Assert.Equal((true, false), TaskWorkspaceRules.StandingCards(true, "pending"));     // and it does not ride on Today's Pending
        Assert.Equal((false, false), TaskWorkspaceRules.StandingCards(false, "office"));
    }

    [Fact]
    public void A_referenced_task_is_one_record_in_two_places()
    {
        var copied = Task(4, Home.Id, "Home", true);
        var items = new[] { Task(3, Home.Id, "Home"), copied, Task(5, inPending: false) };
        Assert.Equal(new long[] { 3, 4 }, TaskLists.Members(items, Home.Id, Lists).Select(i => i.Id));
        Assert.Equal(new long[] { 4 }, TaskLists.Members(items, Pending.Id, Lists).Select(i => i.Id));
        Assert.Equal(new long[] { 5 }, TaskLists.Members(items, TaskLists.UngroupedId, Lists).Select(i => i.Id));
        Assert.Same(copied, TaskLists.Members(items, Pending.Id, Lists).Single());      // the same task, not a copy
        Assert.Equal(Home.Id, TaskLists.HomeIdOf(copied, Lists));
        Assert.Equal("Home", TaskLists.NameOf(TaskLists.HomeIdOf(copied, Lists), Lists));
        Assert.Equal(TaskLists.UngroupedName, TaskLists.NameOf(TaskLists.UngroupedId, Lists));
        Assert.Equal(TaskLists.UngroupedName, TaskLists.NameOf(null, Lists));
    }

    [Fact]
    public void Copy_and_remove_change_only_the_reference()
    {
        var task = Task(3, Home.Id, "Home");
        var copied = TaskLists.AddToPending(task, Lists, Now);
        Assert.True(copied.InPending);
        Assert.Equal(Now, copied.PendingAt);
        Assert.Equal(Home.Id, copied.ListId);
        Assert.Equal("Home", copied.Group);

        var removed = TaskLists.RemoveFromPending(copied, Lists);
        Assert.False(removed.InPending);
        Assert.Null(removed.PendingAt);
        Assert.Equal(Home.Id, removed.ListId);
        Assert.Equal(new long[] { 3 }, TaskLists.Members(new[] { removed }, Home.Id, Lists).Select(i => i.Id));
        Assert.Empty(TaskLists.Members(new[] { removed }, Pending.Id, Lists));
    }

    [Fact]
    public void Removing_an_old_task_from_Todays_Pending_leaves_it_in_Ungrouped()
    {
        // Stored in Today's Pending by 2.30 to 2.41: taking the reference away must not leave it nowhere.
        var stored = Task(2, Pending.Id, TaskLists.PendingName);
        var removed = TaskLists.RemoveFromPending(stored, Lists);
        Assert.Null(removed.ListId);
        Assert.Null(removed.Group);
        Assert.False(removed.InPending);
        Assert.Equal(new long[] { 2 }, TaskLists.Members(new[] { removed }, TaskLists.UngroupedId, Lists).Select(i => i.Id));
        Assert.Empty(TaskLists.Members(new[] { removed }, Pending.Id, Lists));
        // A loose one: the flag is written, the list stays none.
        var loose = TaskLists.RemoveFromPending(Task(1), Lists);
        Assert.Null(loose.ListId);
        Assert.False(loose.InPending);
    }

    [Fact]
    public void Moving_a_task_keeps_its_reference()
    {
        var copied = Task(4, Home.Id, "Home", true) with { PendingAt = Now - Day };
        var moved = TaskLists.MoveTo(copied, Office, Lists);
        Assert.Equal(Office.Id, moved.ListId);
        Assert.Equal("Office", moved.Group);
        Assert.True(moved.InPending);
        Assert.Equal(Now - Day, moved.PendingAt);

        var plain = TaskLists.MoveTo(Task(3, Home.Id, "Home"), Office, Lists);
        Assert.Null(plain.InPending);                                    // not referenced before or after: nothing is written
        Assert.False(TaskLists.InPending(plain, Lists));
        // A task from before 2.43 in a list, moved to Un-grouped, must not start to show in Today's Pending.
        var taken = TaskLists.MoveTo(Task(3, Home.Id, "Home"), null, Lists);
        Assert.False(taken.InPending);
        Assert.False(TaskLists.InPending(taken, Lists));

        // An old task stored in Today's Pending moves to a list and stays referenced, now by the stored flag.
        var old = TaskLists.MoveTo(Task(2, Pending.Id, TaskLists.PendingName), Home, Lists);
        Assert.Equal(Home.Id, old.ListId);
        Assert.True(old.InPending);

        var ungrouped = TaskLists.MoveTo(copied, null, Lists);
        Assert.Null(ungrouped.ListId);
        Assert.Null(ungrouped.Group);
        Assert.True(ungrouped.InPending);
        // Today's Pending is never a place to move a task to: it becomes Un-grouped.
        Assert.Null(TaskLists.MoveTo(copied, Pending, Lists).ListId);
    }

    [Fact]
    public void A_new_task_is_placed_with_or_without_a_reference()
    {
        var blank = new Item { Id = 9, Tab = Tab.TASKS, Title = "Call the plumber", CreatedAt = Now };
        var inList = TaskLists.Place(blank, Home, true, Lists, Now);
        Assert.Equal((Home.Id, "Home", true, Now), (inList.ListId!.Value, inList.Group, inList.InPending!.Value, inList.PendingAt!.Value));
        var quiet = TaskLists.Place(blank, Home, false, Lists, Now);
        Assert.False(quiet.InPending);
        Assert.Null(quiet.PendingAt);
        var loose = TaskLists.Place(blank, null, true, Lists, Now);
        Assert.Null(loose.ListId);
        Assert.Null(loose.Group);
        Assert.True(loose.InPending);
        Assert.Null(TaskLists.Place(blank, Pending, true, Lists, Now).ListId);   // never stored in Today's Pending
    }

    [Fact]
    public void A_done_task_leaves_Todays_Pending_the_next_morning_or_at_once()
    {
        var active = Task(4, Home.Id, "Home", true);
        var doneToday = active with { Done = true, DoneAt = Now - 3_600_000 };
        var doneYesterday = active with { Done = true, DoneAt = Now - Day };
        Assert.True(TaskLists.ShownInPending(active, Lists, Now, TaskLists.LeaveNextDay, Utc));
        Assert.True(TaskLists.ShownInPending(doneToday, Lists, Now, TaskLists.LeaveNextDay, Utc));
        Assert.False(TaskLists.ShownInPending(doneYesterday, Lists, Now, TaskLists.LeaveNextDay, Utc));
        Assert.False(TaskLists.ShownInPending(doneToday, Lists, Now, TaskLists.LeaveNow, Utc));
        Assert.True(TaskLists.ShownInPending(active, Lists, Now, TaskLists.LeaveNow, Utc));
        // It stays Done in its own list either way, and Back to Active shows it in Today's Pending again.
        Assert.Single(TaskLists.Members(new[] { doneYesterday }, Home.Id, Lists));
        Assert.True(TaskLists.ShownInPending(doneYesterday with { Done = false, DoneAt = null }, Lists, Now, TaskLists.LeaveNextDay, Utc));
        Assert.Equal(TaskLists.LeaveNextDay, TaskLists.NormalizeLeave(null));
        Assert.Equal(TaskLists.LeaveNextDay, TaskLists.NormalizeLeave("nonsense"));
        Assert.Equal(TaskLists.LeaveNow, TaskLists.NormalizeLeave(" now "));
    }

    [Fact]
    public void Carried_over_means_put_there_before_today_and_still_pending()
    {
        var today = Task(1, inPending: true) with { PendingAt = Now - 3_600_000 };
        var yesterday = Task(2, inPending: true) with { PendingAt = Now - Day };
        var old = Task(3);                                              // from before 2.43: the day it was added counts
        Assert.False(TaskLists.CarriedOver(today, Lists, Now, Utc));
        Assert.True(TaskLists.CarriedOver(yesterday, Lists, Now, Utc));
        Assert.True(TaskLists.CarriedOver(old, Lists, Now, Utc));
        Assert.False(TaskLists.CarriedOver(yesterday with { Done = true, DoneAt = Now }, Lists, Now, Utc));
        Assert.False(TaskLists.CarriedOver(Task(4, Home.Id, "Home"), Lists, Now, Utc));   // not in Today's Pending at all
    }

    [Fact]
    public void Ungrouped_and_Unsorted_are_reserved_names()
    {
        Assert.False(TaskLists.ValidName("Un-grouped"));
        Assert.False(TaskLists.ValidName(" ungrouped "));
        Assert.False(TaskLists.ValidName("Unsorted"));
        Assert.True(TaskLists.ValidName("Groceries"));
        Assert.True(TaskLists.ValidName(TaskLists.PendingName));
    }

    [Fact]
    public void The_row_offers_copy_or_remove_and_move_before_delete()
    {
        Assert.Equal(new[] { TaskWorkspaceRules.MenuDone, TaskWorkspaceRules.MenuToday, TaskWorkspaceRules.MenuPendingAdd,
                TaskWorkspaceRules.MenuMove, TaskWorkspaceRules.RowDelete },
            TaskWorkspaceRules.TaskMenuActions(done: false, hasDue: false, hasLink: false, inPending: false));
        Assert.Equal(new[] { TaskWorkspaceRules.MenuDone, TaskWorkspaceRules.MenuPendingRemove, TaskWorkspaceRules.MenuMove, TaskWorkspaceRules.RowDelete },
            TaskWorkspaceRules.TaskMenuActions(done: false, hasDue: false, hasLink: false, shownAsToday: true, inPending: true));
        Assert.DoesNotContain(TaskWorkspaceRules.MenuMove, TaskWorkspaceRules.TaskMenuActions(false, false, false));   // Learn rows: unchanged
        Assert.Empty(TaskWorkspaceRules.TaskMenuActions(false, false, false, countingDown: true, inPending: true));
    }

    [Fact]
    public void Quick_add_inside_Todays_Pending_is_always_referenced_elsewhere_the_checkbox_decides()
    {
        Assert.True(TaskWorkspaceRules.QuickAddReferenced(new TaskLocation(7), 7, ticked: false));
        Assert.True(TaskWorkspaceRules.QuickAddReferenced(new TaskLocation(42), 7, ticked: true));
        Assert.False(TaskWorkspaceRules.QuickAddReferenced(new TaskLocation(42), 7, ticked: false));
        Assert.False(TaskWorkspaceRules.QuickAddReferenced(TaskLocation.AllTasks, 7, ticked: false));
        Assert.Equal("Added to Home and to Today's Pending", TaskWorkspaceRules.AddedMessage("Home", true));
        Assert.Equal("Added to Un-grouped", TaskWorkspaceRules.AddedMessage(TaskLists.UngroupedName, false));
    }

    [Fact]
    public void Editing_only_the_tick_leaves_the_tasks_place_as_it_is()
    {
        // The task's list (id 999) has not arrived on this PC yet, so the popup shows it under Un-grouped.
        var waiting = Task(1, 999, "Garden", false);
        var ticked = TaskLists.Edited(waiting, 0, null, referenced: true, wasReferenced: false, Lists, Now);
        Assert.Equal(999, ticked.ListId);
        Assert.Equal("Garden", ticked.Group);
        Assert.True(ticked.InPending);
        Assert.Equal(Now, ticked.PendingAt);
        var unticked = TaskLists.Edited(ticked, 0, null, referenced: false, wasReferenced: true, Lists, Now);
        Assert.Equal(999, unticked.ListId);
        Assert.False(unticked.InPending);
        // Nothing chosen differently: the task is not rewritten.
        Assert.Same(waiting, TaskLists.Edited(waiting, 0, null, false, false, Lists, Now));
        // Another list chosen: it moves, and the reference goes with it.
        var moved = TaskLists.Edited(ticked, 0, Office, referenced: true, wasReferenced: true, Lists, Now);
        Assert.Equal(Office.Id, moved.ListId);
        Assert.True(TaskLists.InPending(moved, Lists));
        // A task in a list, tick changed only: same list, reference added.
        var home = Task(2, Home.Id, "Home");
        var both = TaskLists.Edited(home, Home.Id, Home, referenced: true, wasReferenced: false, Lists, Now);
        Assert.Equal(Home.Id, both.ListId);
        Assert.True(both.InPending);
        // A task that 2.30 to 2.41 stored in Today's Pending, unticked: its real place (no list) is written.
        var stored = Task(3, Pending.Id, TaskLists.PendingName);
        var left = TaskLists.Edited(stored, 0, null, referenced: false, wasReferenced: true, Lists, Now);
        Assert.Null(left.ListId);
        Assert.False(TaskLists.InPending(left, Lists));
        // The list arrives while the popup is open: the popup opened under Un-grouped and nothing else was chosen,
        // so the task still keeps its list.
        var arrived = Lists.Append(new TaskList { Id = 999, Name = "Garden", CreatedAt = 1, UpdatedAt = 1 }).ToArray();
        Assert.Same(waiting, TaskLists.Edited(waiting, 0, null, false, false, arrived, Now));
        Assert.Equal(999, TaskLists.Edited(waiting, 0, null, true, false, arrived, Now).ListId);
        // The Move popup uses the same rule: an unchanged choice is never a move, whatever the task resolves to now.
        Assert.False(TaskLists.MoveChosen(openedHome: 0, chosen: 0));
        Assert.Equal(999, TaskLists.HomeIdOf(waiting, arrived));
        Assert.True(TaskLists.MoveChosen(openedHome: 0, chosen: Office.Id));
    }

    [Fact]
    public void The_new_fields_travel_in_the_task_json_and_old_json_reads_as_unset()
    {
        var task = Task(4, Home.Id, "Home", true) with { PendingAt = Now };
        string json = Json.Serialize(new RemindlyData { Items = { task } });
        Assert.Contains("\"inPending\": true", json);
        Assert.Contains("\"pendingAt\": " + Now, json);
        var back = Json.Deserialize(json)!.Items.Single();
        Assert.True(back.InPending);
        Assert.Equal(Now, back.PendingAt);
        var old = Json.Deserialize("{\"items\":[{\"id\":5,\"tab\":\"TASKS\",\"title\":\"Old\"}]}")!.Items.Single();
        Assert.Null(old.InPending);
        Assert.Null(old.PendingAt);
    }
}
