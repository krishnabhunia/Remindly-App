using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Design 12.3 C: a key for every task command, and a sheet that lists them.</summary>
public class TaskShortcutsTests
{
    [Theory]
    [InlineData("D", CardSelection.Done)]
    [InlineData("t", CardSelection.Today)]
    [InlineData("M", CardSelection.Move)]
    [InlineData("Delete", CardSelection.Delete)]
    public void A_letter_stands_for_a_selection_action(string key, string action) => Assert.Equal(action, TaskShortcuts.ActionFor(key));

    [Theory]
    [InlineData("N")]
    [InlineData("X")]
    [InlineData("")]
    public void Other_keys_stand_for_no_task_action(string key) => Assert.Null(TaskShortcuts.ActionFor(key));

    [Fact]
    public void The_sheet_lists_every_key_once_and_itself()
    {
        var keys = TaskShortcuts.Sheet.Select(s => s.Keys).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        foreach (var key in new[] { "D", "T", "M", "Del", "N", "Ctrl+F", "Ctrl+Z", "Ctrl+Space", "?" }) Assert.Contains(key, keys);
        Assert.All(TaskShortcuts.Sheet, s => Assert.False(string.IsNullOrWhiteSpace(s.What)));
    }
}
