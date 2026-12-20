using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Round 9c (approved 20 Dec 2026): the box on a task card selects it; the line above the cards acts on all selected.</summary>
public class CardSelectionTests
{
    private static readonly long[] Shown = { 11, 12, 13, 14, 15 };

    [Fact]
    public void A_click_selects_and_a_second_click_lets_go()
    {
        var one = CardSelection.Toggle(Array.Empty<long>(), 12);
        Assert.Equal(new long[] { 12 }, one);
        Assert.Equal(new long[] { 12, 14 }, CardSelection.Toggle(one, 14).OrderBy(x => x));
        Assert.Empty(CardSelection.Toggle(one, 12));
        Assert.Equal(new long[] { 12 }, one);   // the set it was given is not changed
    }

    [Fact]
    public void Shift_click_takes_every_card_from_the_last_one_clicked_to_this_one()
    {
        Assert.Equal(new long[] { 12, 13, 14 }, CardSelection.Range(new long[] { 12 }, Shown, 12, 14).OrderBy(x => x));
        // Upwards too, and what was selected before stays.
        Assert.Equal(new long[] { 11, 12, 13, 15 }, CardSelection.Range(new long[] { 13, 15 }, Shown, 13, 11).OrderBy(x => x));
        // A range never unselects: both ends and everything between are selected afterwards.
        Assert.Equal(new long[] { 12, 13, 14 }, CardSelection.Range(new long[] { 12, 13, 14 }, Shown, 12, 14).OrderBy(x => x));
        // No last click, or one that is no longer on the page: a plain click.
        Assert.Equal(new long[] { 14 }, CardSelection.Range(Array.Empty<long>(), Shown, null, 14));
        Assert.Equal(new long[] { 14 }, CardSelection.Range(Array.Empty<long>(), Shown, 99, 14));
        Assert.Empty(CardSelection.Range(new long[] { 14 }, Shown, 99, 14));
    }

    [Fact]
    public void Only_what_the_page_shows_stays_selected()
    {
        Assert.Equal(new long[] { 12, 15 }, CardSelection.Prune(new long[] { 12, 15, 40, 41 }, Shown).OrderBy(x => x));
        Assert.Empty(CardSelection.Prune(new long[] { 40 }, Shown));
        Assert.Empty(CardSelection.Prune(new long[] { 12 }, Array.Empty<long>()));
    }

    [Fact]
    public void The_box_above_the_cards_is_empty_in_between_or_ticked()
    {
        Assert.False(CardSelection.AllState(0, 5));
        Assert.Null(CardSelection.AllState(2, 5));
        Assert.True(CardSelection.AllState(5, 5));
        Assert.False(CardSelection.AllState(0, 0));
        Assert.Equal(Shown, CardSelection.ToggleAll(new long[] { 12 }, Shown).OrderBy(x => x));
        Assert.Equal(Shown, CardSelection.ToggleAll(Array.Empty<long>(), Shown).OrderBy(x => x));
        Assert.Empty(CardSelection.ToggleAll(Shown, Shown));
        Assert.Empty(CardSelection.ToggleAll(Array.Empty<long>(), Array.Empty<long>()));
    }

    [Fact]
    public void The_line_above_the_cards_says_what_is_shown_selected_or_moving()
    {
        Assert.Equal("4 active tasks", CardSelection.Text(0, 4, "active"));
        Assert.Equal("1 active task", CardSelection.Text(0, 1, "active"));
        Assert.Equal("2 done tasks", CardSelection.Text(0, 2, "done"));
        Assert.Equal("7 tasks", CardSelection.Text(0, 7));
        Assert.Equal("1 task", CardSelection.Text(0, 1, " "));
        Assert.Equal("2 selected", CardSelection.Text(2, 4, "active"));
        Assert.Equal("1 selected", CardSelection.Text(1, 4));
        Assert.Equal("Moving 2 tasks to Done", CardSelection.Text(2, 4, "active", moving: 2));
        Assert.Equal("Moving 1 task to Done", CardSelection.Text(0, 4, "active", moving: 1));
        Assert.Contains("Shift+click", CardSelection.Hint);
        Assert.Contains("Ctrl+A", CardSelection.Hint);
        Assert.Contains("Esc", CardSelection.Hint);
    }

    [Fact]
    public void The_icons_for_the_selected_tasks_follow_what_is_selected()
    {
        // Active tasks, some not yet in Today's Pending: every action, Delete last.
        Assert.Equal(new[] { CardSelection.Done, CardSelection.Today, CardSelection.ToPending, CardSelection.Move, CardSelection.Delete },
            CardSelection.Actions(active: 2, done: 0, notInPending: 1));
        // All of them already in Today's Pending: nothing to copy.
        Assert.Equal(new[] { CardSelection.Done, CardSelection.Today, CardSelection.Move, CardSelection.Delete },
            CardSelection.Actions(2, 0, 0));
        // Only done tasks: Back to Active takes the place of Done, and there is no Move to today.
        Assert.Equal(new[] { CardSelection.Active, CardSelection.ToPending, CardSelection.Move, CardSelection.Delete },
            CardSelection.Actions(0, 3, 3));
        // Active and done together (a search): Done for the active ones.
        Assert.Equal(CardSelection.Done, CardSelection.Actions(1, 2, 0)[0]);
        Assert.Empty(CardSelection.Actions(0, 0, 0));
    }

    [Fact]
    public void One_message_for_an_action_on_several_tasks()
    {
        Assert.Equal("3 tasks done", CardSelection.Result(CardSelection.Done, 3));
        Assert.Equal("1 task back to Active", CardSelection.Result(CardSelection.Active, 1));
        Assert.Equal("2 tasks moved to today", CardSelection.Result(CardSelection.Today, 2));
        Assert.Equal("2 tasks copied to Today's Pending as references", CardSelection.Result(CardSelection.ToPending, 2));
        Assert.Equal("4 tasks moved to the Bin", CardSelection.Result(CardSelection.Delete, 4));
        Assert.Equal("", CardSelection.Result("OTHER", 2));
        Assert.Equal("1 task", CardSelection.Tasks(1));
        Assert.Equal("0 tasks", CardSelection.Tasks(-1));
    }
}
