using Remindly.Core;
using Xunit;
namespace Remindly.Core.Tests;

public class VoiceHistoryTests
{
    [Fact]
    public void Independent_deadlines_include_the_preview_second()
    {
        var history = new VoiceHistory();
        int count = 0;
        Func<bool> Run() { count++; return () => --count >= 0; }
        var first = history.Schedule("One", 0, 3, false, Run);
        var second = history.Schedule("Two", 400, 60, false, Run);
        history.Advance(999);
        Assert.Equal(0, count);
        history.Advance(1000);
        Assert.Equal(1, count);
        Assert.Equal(2, first.SecondsLeft(1000));
        Assert.Equal(60, second.SecondsLeft(1000));
        history.Advance(1400);
        Assert.Equal(2, count);
        history.Advance(3000);
        Assert.Single(history.Entries);
        Assert.False(history.Undo(first, 3000));
        Assert.True(history.Undo(second, 3000));
        Assert.Equal(1, count);
    }

    [Fact]
    public void Held_actions_wait_then_run_once_even_with_nested_dialogs()
    {
        foreach (int seconds in VoicePreferences.UndoTimes)
        {
            var h = new VoiceHistory();
            long due = 150 + seconds * 1000;
            int calls = 0;
            var entry = h.Schedule("Hold", 150, seconds, true, () =>
            {
                calls++;
                h.Advance(due);
                return () => true;
            });
            h.Advance(due - 1);
            Assert.Equal(0, calls);
            Assert.True(entry.Pending);
            h.Advance(due);
            h.Advance(due + 1);
            Assert.Equal(1, calls);
            Assert.Empty(h.Entries);
        }
    }

    [Fact]
    public void Undo_all_cancels_pending_then_reverses_applied_edits_in_reverse_order()
    {
        var h = new VoiceHistory();
        var order = new List<string>();
        Func<bool> Edit(string id) { order.Add(id); return () => { order.Add("-" + id); return true; }; }
        h.Schedule("a", 1, 10, false, () => Edit("a"));
        h.Schedule("b", 2, 10, false, () => Edit("b"));
        h.Schedule("held", 3, 5, true, () => Edit("held"));
        h.Advance(1200);
        h.Schedule("pending", 1250, 10, false, () => Edit("pending"));
        h.UndoAll(1300);
        h.Advance(20000);
        Assert.Equal(new[] { "a", "b", "-b", "-a" }, order);
        Assert.Empty(h.Entries);
    }

    [Fact]
    public void A_conflicting_undo_can_be_retried_and_profile_reset_forgets_everything()
    {
        var h = new VoiceHistory();
        bool changed = true, ran = false;
        var edit = h.Schedule("edit", 0, 5, false, () => () => !changed);
        h.Advance(1000);
        Assert.False(h.Undo(edit, 2000));
        changed = false;
        Assert.True(h.Undo(edit, 2500));
        h.Schedule("hold", 3000, 10, true, () => { ran = true; return null; });
        h.Clear();
        h.Advance(15000);
        Assert.False(ran);
        Assert.Empty(h.Entries);
    }

    [Fact]
    public void Discard_late_preview_and_reject_stale_targets()
    {
        var h = new VoiceHistory();
        var problems = new List<string>();
        h.Problem += problems.Add;
        int calls = 0;
        h.Schedule("late", 0, 3, false, () => { calls++; return null; });
        h.Schedule("stale", 0, 3, true, () => null);
        h.Advance(3001);
        Assert.Equal(0, calls);
        Assert.Single(problems);
        Assert.Empty(h.Entries);
    }
}
