using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Round 3, step 3 (approved 12 Dec 2026): where buttons, row actions and popup buttons go.</summary>
public class ButtonsLeftTests
{
    [Fact]
    public void Only_design_A_lines_its_buttons_up_on_the_left_for_now()
    {
        Assert.True(Designs.ButtonsLeft(Designs.Fluent));
        Assert.True(Designs.ButtonsLeft(null));          // an unknown design falls back to A
        Assert.True(Designs.ButtonsLeft(" fluent "));
        foreach (var design in new[] { Designs.Board, Designs.Command, Designs.Hub }) Assert.False(Designs.ButtonsLeft(design));
        Assert.DoesNotContain("details pane", Designs.Info(Designs.Fluent).Summary);
    }

    [Fact]
    public void Row_actions_sit_beside_the_name_and_step_aside_for_Undo()
    {
        // Active with a date: Snooze, Delete, ⋯ — in that order.
        Assert.Equal(new[] { TaskWorkspaceRules.RowSnooze, TaskWorkspaceRules.RowDelete, TaskWorkspaceRules.RowMore },
            TaskWorkspaceRules.RowActions(done: false, hasDue: true, countingDown: false));
        // No date, or already Done: nothing to snooze.
        Assert.Equal(new[] { TaskWorkspaceRules.RowDelete, TaskWorkspaceRules.RowMore },
            TaskWorkspaceRules.RowActions(done: false, hasDue: false, countingDown: false));
        Assert.Equal(new[] { TaskWorkspaceRules.RowDelete, TaskWorkspaceRules.RowMore },
            TaskWorkspaceRules.RowActions(done: true, hasDue: true, countingDown: false));
        // While "Moving to Done" counts down, Undo has the row to itself.
        Assert.Empty(TaskWorkspaceRules.RowActions(done: false, hasDue: true, countingDown: true));
        Assert.Empty(TaskWorkspaceRules.RowActions(done: true, hasDue: false, countingDown: true));
    }

    [Fact]
    public void Popup_buttons_read_Save_Cancel_Delete_on_the_left()
    {
        Assert.Equal(new[] { TaskWorkspaceRules.PopupSave, TaskWorkspaceRules.PopupCancel, TaskWorkspaceRules.PopupExtra },
            TaskWorkspaceRules.PopupOrder(buttonsLeft: true));
        // The earlier layout is untouched: extras, Cancel, then Save on the right edge.
        Assert.Equal(new[] { TaskWorkspaceRules.PopupExtra, TaskWorkspaceRules.PopupCancel, TaskWorkspaceRules.PopupSave },
            TaskWorkspaceRules.PopupOrder(buttonsLeft: false));
    }

    [Fact]
    public void A_list_name_opens_its_editor_except_for_Unsorted_and_Todays_Pending()
    {
        var settings = TaskLists.EnsurePending(new AppSettings(), 1_000);
        var pending = TaskLists.Pending(settings.TaskLists)!;
        var work = new TaskList { Id = 42, Name = "Work", CreatedAt = 1_000, UpdatedAt = 1_000 };
        var lists = settings.TaskLists.Append(work).ToList();
        Assert.True(TaskWorkspaceRules.ListNameEditable(work, lists));
        Assert.False(TaskWorkspaceRules.ListNameEditable(pending, lists));            // fixed name
        Assert.False(TaskWorkspaceRules.ListNameEditable(null, lists));               // Unsorted has no record
        Assert.False(TaskWorkspaceRules.ListNameEditable(work with { DeletedAt = 2_000 }, lists));
    }
}
