using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

public class VoiceHistoryTests
{
    [Fact]
    public void Deadlines_begin_at_understanding_and_remain_independent()
    {
        long now = 0;
        int applied = 0;
        var history = new VoiceHistory(() => now);
        long first = history.Stage("first", 3, false, () => { applied++; return () => applied--; })!.Value;
        now = 1000;
        long second = history.Stage("second", 5, false, () => { applied++; return () => applied--; })!.Value;
        Assert.True(history.Apply(first));
        Assert.True(history.Apply(second));
        Assert.Equal(2, applied);
        now = 2999;
        Assert.Equal(new[] { 1, 4 }, history.Rows.Select(r => r.SecondsLeft));
        now = 3000;
        Assert.False(history.Undo(first));
        history.Tick();
        Assert.Single(history.Rows);
        Assert.Equal(second, history.Rows[0].Id);
        Assert.True(history.Undo(second));
        Assert.Equal(1, applied);
        Assert.Empty(history.Rows);
    }

    [Fact]
    public void Held_commands_run_only_once_at_their_deadline()
    {
        long now = 100;
        int calls = 0;
        var history = new VoiceHistory(() => now);
        long id = history.Stage("held", 3, true, () => { calls++; return null; })!.Value;
        Assert.False(history.Apply(id));
        now = 3099; history.Tick(); Assert.Equal(0, calls);
        now = 3100; history.Tick(); Assert.Equal(1, calls);
        history.Tick(); Assert.Equal(1, calls);
        Assert.Empty(history.Rows);
    }

    [Fact]
    public void Undo_of_a_preview_and_cancel_of_a_held_command_never_execute_them()
    {
        int calls = 0;
        var history = new VoiceHistory(() => 0);
        var first = history.Stage("preview", 10, false, () => { calls++; return null; })!.Value;
        var second = history.Stage("held", 10, true, () => { calls++; return null; })!.Value;
        Assert.True(history.Undo(first));
        Assert.False(history.Apply(first));
        Assert.True(history.Undo(second));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Undo_all_is_reverse_order_and_can_include_held_actions()
    {
        int value = 1;
        var history = new VoiceHistory(() => 0);
        long first = history.Stage("double", 10, false, () => { value *= 2; return () => value /= 2; })!.Value;
        long second = history.Stage("increment", 10, false, () => { value++; return () => value--; })!.Value;
        history.Apply(first); history.Apply(second);
        history.Stage("never", 10, true, () => throw new Exception("Must not execute"));
        history.UndoAll();
        Assert.Equal(1, value);
        Assert.Empty(history.Rows);
    }

    [Fact]
    public void Closing_or_changing_account_discards_even_expired_held_actions()
    {
        long now = 0;
        int calls = 0;
        var history = new VoiceHistory(() => now);
        history.Stage("sign out", 3, true, () => { calls++; return null; });
        now = 4000;
        history.Clear(); history.Tick();
        Assert.Equal(0, calls);
        Assert.Empty(history.Rows);
    }

    [Fact]
    public void Disabling_voice_keeps_undo_for_applied_changes_but_cancels_pending_actions()
    {
        int value = 0;
        var history = new VoiceHistory(() => 0);
        long id = history.Stage("applied", 10, false, () => { value++; return () => value--; })!.Value;
        history.Apply(id);
        history.Stage("held", 10, true, () => throw new Exception("Must not run"));
        history.Stage("preview", 10, false, () => throw new Exception("Must not run"));
        history.CancelPending();
        Assert.Single(history.Rows);
        Assert.True(history.UndoLast());
        Assert.Equal(0, value);
    }

    [Fact]
    public void A_held_signout_that_clears_the_queue_prevents_later_held_actions()
    {
        long now = 0;
        int calls = 0;
        var history = new VoiceHistory(() => now);
        history.Stage("sign out", 3, true, () => { history.Clear(); return null; });
        history.Stage("delete", 3, true, () => { calls++; return null; });
        now = 3000; history.Tick();
        Assert.Equal(0, calls);
        Assert.Empty(history.Rows);
    }

    [Fact]
    public void Reentrant_execution_is_at_most_once_and_exceptions_are_reported_without_retry()
    {
        int calls = 0;
        var history = new VoiceHistory(() => 0);
        long id = 0;
        id = history.Stage("reentrant", 10, false, () =>
        {
            calls++; Assert.False(history.Apply(id)); return null;
        })!.Value;
        Assert.True(history.Apply(id)); Assert.False(history.Apply(id)); Assert.Equal(1, calls);
        string? failure = null;
        history.Failed += message => failure = message;
        long bad = history.Stage("bad", 10, false, () => throw new InvalidOperationException("The task changed."))!.Value;
        Assert.False(history.Apply(bad));
        Assert.Equal("The task changed.", failure);
        Assert.DoesNotContain(history.Rows, r => r.Id == bad);
    }

    [Fact]
    public void Expired_unapplied_previews_do_not_execute_and_capacity_is_bounded()
    {
        long now = 0;
        var history = new VoiceHistory(() => now);
        var id = history.Stage("preview", 3, false, () => throw new Exception("Must not execute"))!.Value;
        now = 3000;
        Assert.False(history.Apply(id));
        Assert.Empty(history.Rows);
        for (int i = 0; i < 64; i++) Assert.NotNull(history.Stage("entry", 60, true, () => null));
        Assert.Null(history.Stage("overflow", 60, true, () => null));
        Assert.Equal(64, history.Count);
    }

    [Theory]
    [InlineData(3)] [InlineData(5)] [InlineData(7)] [InlineData(10)]
    [InlineData(15)] [InlineData(30)] [InlineData(45)] [InlineData(60)]
    public void Every_approved_duration_is_accepted(int seconds) => Assert.Equal(seconds, VoicePolicy.Duration(seconds));

    [Fact]
    public void Invalid_preferences_use_the_approved_defaults()
    {
        Assert.Equal(10, VoicePolicy.Duration(0));
        Assert.Equal(10, VoicePolicy.Duration(int.MaxValue));
        Assert.Equal("Bottom left", VoicePolicy.Corner(null));
        Assert.Equal("Bottom left", VoicePolicy.Corner("outside"));
        Assert.Equal(4, VoicePolicy.Corners.Length);
    }
}
