using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Recursive task lists (2.31): cycle boundaries, the scheduled reset, Reset now and the type change.</summary>
public class TaskListCycleTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static long Ms(int y, int m, int d, int h = 0, int min = 0) => new DateTimeOffset(y, m, d, h, min, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    // 10 Dec 2026 is a Thursday.
    private static TaskList Daily(int resetMinute = 0) => new()
    {
        Id = 5, Name = "Daily Task", Type = TaskListCycle.Recursive, CycleMode = "DAILY", ResetMinute = resetMinute,
        CreatedAt = Ms(2026, 12, 1), UpdatedAt = Ms(2026, 12, 10, 10), CycleFrom = Ms(2026, 12, 10, 10),
    };

    private static Item Task(long id, bool done = false, long? doneAt = null, long? dueAt = null, long updatedAt = 0) => new()
    { Id = id, Tab = Tab.TASKS, Title = "T" + id, ListId = 5, Group = "Daily Task", Done = done, DoneAt = doneAt, DueAt = dueAt, UpdatedAt = updatedAt };

    [Fact]
    public void Daily_boundaries_count_only_after_the_list_became_recursive()
    {
        var list = Daily();
        Assert.Null(TaskListCycle.LastBoundary(list, Ms(2026, 12, 10, 23), Utc));
        Assert.Equal(Ms(2026, 12, 11), TaskListCycle.NextBoundary(list, Ms(2026, 12, 10, 23), Utc));
        Assert.Equal(Ms(2026, 12, 11), TaskListCycle.LastBoundary(list, Ms(2026, 12, 11, 8), Utc));
        Assert.Equal(Ms(2026, 12, 12), TaskListCycle.NextBoundary(list, Ms(2026, 12, 11, 8), Utc));
        Assert.Null(TaskListCycle.LastBoundary(list with { Type = null }, Ms(2026, 12, 11, 8), Utc));
    }

    [Fact]
    public void Weekly_monthly_and_every_n_cycles_pick_their_own_days()
    {
        var weekly = Daily() with { CycleMode = "WEEKLY", CycleDays = new List<int> { 1, 4 } };
        Assert.Null(TaskListCycle.LastBoundary(weekly, Ms(2026, 12, 12, 12), Utc));
        Assert.Equal(Ms(2026, 12, 14), TaskListCycle.NextBoundary(weekly, Ms(2026, 12, 12, 12), Utc));
        Assert.Equal(Ms(2026, 12, 14), TaskListCycle.LastBoundary(weekly, Ms(2026, 12, 15), Utc));
        Assert.Equal(Ms(2026, 12, 17), TaskListCycle.NextBoundary(weekly, Ms(2026, 12, 15), Utc));

        // Day 31 in a 28-day month is the last day of that month.
        var monthly = Daily() with { CycleMode = "MONTHLY", CycleDays = new List<int> { 31 }, CycleFrom = Ms(2027, 1, 15) };
        Assert.Equal(Ms(2027, 1, 31), TaskListCycle.LastBoundary(monthly, Ms(2027, 2, 10), Utc));
        Assert.Equal(Ms(2027, 2, 28), TaskListCycle.LastBoundary(monthly, Ms(2027, 3, 1, 12), Utc));

        var fortnight = Daily(360) with { CycleMode = "EVERY_N", CycleN = 2, CycleUnit = "W" };
        Assert.Null(TaskListCycle.LastBoundary(fortnight, Ms(2026, 12, 20), Utc));
        Assert.Equal(Ms(2026, 12, 24, 6), TaskListCycle.NextBoundary(fortnight, Ms(2026, 12, 20), Utc));
        Assert.Equal(Ms(2026, 12, 24, 6), TaskListCycle.LastBoundary(fortnight, Ms(2026, 12, 30), Utc));
    }

    [Fact]
    public void Scheduled_reset_returns_done_tasks_and_keeps_ticks_made_after_the_boundary()
    {
        var list = Daily();
        long boundary = Ms(2026, 12, 11);
        var doneBefore = Task(1, true, Ms(2026, 12, 10, 20), Ms(2026, 12, 10, 9), Ms(2026, 12, 10, 20));
        var doneAfter = Task(2, true, Ms(2026, 12, 11, 1), null, Ms(2026, 12, 11, 1));
        var snoozed = Task(3) with { SnoozedUntil = Ms(2026, 12, 11, 15) };
        var future = Task(4, dueAt: Ms(2026, 12, 12, 9));
        var editedLater = Task(5, true, Ms(2026, 12, 10, 21), null, boundary + 5000);

        var reset = TaskListCycle.Due(list, new[] { doneBefore, doneAfter, snoozed, future, editedLater }, Ms(2026, 12, 11, 8), Utc);

        Assert.NotNull(reset);
        Assert.Equal(boundary, reset!.List.LastResetAt);
        Assert.Equal(boundary, reset.List.UpdatedAt);
        Assert.Equal(new long[] { 1, 3, 5 }, reset.Items.Select(i => i.Id).OrderBy(id => id).ToArray());
        var first = reset.Items.Single(i => i.Id == 1);
        Assert.False(first.Done);
        Assert.Null(first.DoneAt);
        Assert.Equal(Ms(2026, 12, 11, 9), first.DueAt);
        // Stamped from the boundary, so a tick made later on another device is still the newer copy.
        Assert.Equal(boundary, first.UpdatedAt);
        Assert.Null(reset.Items.Single(i => i.Id == 3).SnoozedUntil);
        Assert.Equal(boundary + 5001, reset.Items.Single(i => i.Id == 5).UpdatedAt);
        // Applied once: the list now carries the boundary.
        Assert.Null(TaskListCycle.Due(reset.List, reset.Items, Ms(2026, 12, 11, 9), Utc));
    }

    [Fact]
    public void A_task_that_arrives_after_the_reset_was_applied_is_still_brought_back()
    {
        long boundary = Ms(2026, 12, 11);
        var applied = Daily() with { LastResetAt = boundary, UpdatedAt = boundary };
        // Came in by sync or from a backup after the list's stamp: ticked before the boundary, edited after it.
        var late = Task(1, true, Ms(2026, 12, 10, 20), Ms(2026, 12, 10, 9), boundary + 9000);
        var tickedAfter = Task(2, true, Ms(2026, 12, 11, 1), null, Ms(2026, 12, 11, 1));
        var overdue = Task(3, dueAt: Ms(2026, 12, 9, 9));
        var reset = TaskListCycle.Due(applied, new[] { late, tickedAfter, overdue }, Ms(2026, 12, 11, 8), Utc);
        Assert.NotNull(reset);
        Assert.Equal(applied, reset!.List);
        var back = Assert.Single(reset.Items);
        Assert.Equal(1, back.Id);
        Assert.False(back.Done);
        Assert.Equal(Ms(2026, 12, 11, 9), back.DueAt);
        Assert.Equal(boundary + 9001, back.UpdatedAt);
        // Nothing left to bring in line: no reset is reported, and an Active task is not touched a second time.
        Assert.Null(TaskListCycle.Due(applied, new[] { back, tickedAfter, overdue }, Ms(2026, 12, 11, 8), Utc));
    }

    [Fact]
    public void Several_missed_cycles_are_one_reset_and_an_early_time_lands_after_the_reset_time()
    {
        var list = Daily(360);
        var task = Task(1, true, Ms(2026, 12, 10, 20), Ms(2026, 12, 10, 2), Ms(2026, 12, 10, 20));
        var reset = TaskListCycle.Due(list, new[] { task }, Ms(2026, 12, 15, 7), Utc);
        Assert.NotNull(reset);
        Assert.Equal(Ms(2026, 12, 15, 6), reset!.List.LastResetAt);
        // 02:00 is before the 06:00 reset, so the task is due at 02:00 on the following day.
        Assert.Equal(Ms(2026, 12, 16, 2), reset.Items.Single().DueAt);
    }

    [Fact]
    public void Reset_now_brings_done_tasks_back_and_moves_another_days_time_to_today()
    {
        long now = Ms(2026, 12, 12, 15);
        var done = Task(1, true, Ms(2026, 12, 11, 20), Ms(2026, 12, 11, 9));
        var doneToday = Task(2, true, Ms(2026, 12, 12, 10), Ms(2026, 12, 12, 18));
        var active = Task(3, dueAt: Ms(2026, 12, 11, 9));
        var changed = TaskListCycle.ResetNow(new[] { done, doneToday, active }, now, Utc);
        Assert.Equal(new long[] { 1, 2 }, changed.Select(i => i.Id).ToArray());
        Assert.All(changed, i => Assert.False(i.Done));
        Assert.Equal(Ms(2026, 12, 12, 9), changed[0].DueAt);
        Assert.Equal(Ms(2026, 12, 12, 18), changed[1].DueAt);
    }

    [Fact]
    public void Changing_the_type_starts_the_cycle_and_changing_only_the_reset_time_keeps_it()
    {
        long now = Ms(2026, 12, 12, 9);
        var normal = new TaskList { Id = 5, Name = "Gym", CreatedAt = Ms(2026, 12, 1), UpdatedAt = Ms(2026, 12, 1) };
        var recursive = TaskListCycle.WithType(normal, true, "WEEKLY", new[] { 4, 1, 4 }, 0, null, 0, now);
        Assert.True(TaskListCycle.IsRecursive(recursive));
        Assert.Equal(now, recursive.CycleFrom);
        Assert.Equal(new List<int> { 1, 4 }, recursive.CycleDays);
        Assert.Equal("Weekly · Mon, Thu", TaskListCycle.Label(recursive));

        var applied = recursive with { LastResetAt = Ms(2026, 12, 14) };
        var laterTime = TaskListCycle.WithType(applied, true, "WEEKLY", new[] { 1, 4 }, 1, "D", 300, Ms(2026, 12, 14, 9));
        Assert.Equal(now, laterTime.CycleFrom);
        Assert.Equal(Ms(2026, 12, 14), laterTime.LastResetAt);
        Assert.Equal("05:00", TaskListCycle.TimeLabel(TaskListCycle.ResetMinuteOf(laterTime)));

        var otherCycle = TaskListCycle.WithType(applied, true, "DAILY", null, 1, "D", 0, Ms(2026, 12, 14, 9));
        Assert.Equal(Ms(2026, 12, 14, 9), otherCycle.CycleFrom);
        Assert.Null(otherCycle.LastResetAt);

        var back = TaskListCycle.WithType(applied, false, null, null, 0, null, 0, Ms(2026, 12, 14, 9));
        Assert.False(TaskListCycle.IsRecursive(back));
        Assert.Null(back.CycleFrom);
    }

    [Fact]
    public void Auto_clear_of_done_items_leaves_the_tasks_of_a_recursive_list()
    {
        long now = Ms(2026, 12, 20);
        var phone = new PhonePrefs { GlobalDoneClearDays = 1, TasksDoneClearDays = -1 };
        var waiting = Task(1, true, Ms(2026, 12, 12), null, Ms(2026, 12, 12));
        var plain = Task(2, true, Ms(2026, 12, 12), null, Ms(2026, 12, 12)) with { ListId = 6, Group = "Home" };
        var lists = new[] { Daily() with { CycleMode = "WEEKLY", CycleDays = new List<int> { 1 } }, new TaskList { Id = 6, Name = "Home", CreatedAt = 1, UpdatedAt = 1 } };
        var cleared = ItemRules.AutoClearDue(new[] { waiting, plain }, Array.Empty<CallReminder>(), phone, now, Utc, lists).Items;
        Assert.Equal(new long[] { 2 }, cleared.Select(i => i.Id).ToArray());
        // Without the list records (or once the list is Normal again) the old rule applies.
        Assert.Equal(2, ItemRules.AutoClearDue(new[] { waiting, plain }, Array.Empty<CallReminder>(), phone, now, Utc).Items.Count);
    }

    [Fact]
    public void Merge_keeps_the_new_fields_and_heals_type_and_colour()
    {
        var a = Daily() with { Color = "#0f766e", Type = " recursive " };
        var merged = TaskLists.Merge(new[] { a }, Array.Empty<TaskList>()).Single();
        Assert.Equal("#0F766E", merged.Color);
        Assert.Equal(TaskListCycle.Recursive, merged.Type);
        Assert.Null(TaskLists.Heal(a with { Color = "teal", Type = "odd" }).Color);
        Assert.Null(TaskLists.Heal(a with { Color = "teal", Type = "odd" }).Type);
        // Equal stamps: the copy that already applied the later reset wins on every device.
        var applied = a with { LastResetAt = Ms(2026, 12, 11) };
        Assert.Equal(Ms(2026, 12, 11), TaskLists.Merge(new[] { a }, new[] { applied }).Single().LastResetAt);
        Assert.Equal(Ms(2026, 12, 11), TaskLists.Merge(new[] { applied }, new[] { a }).Single().LastResetAt);
    }
}
