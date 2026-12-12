using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Round 3, step 3 (2.33): which designs line their buttons up on the left, and in what order.</summary>
public class WorkspaceLayoutTests
{
    [Fact]
    public void Only_design_A_lines_its_buttons_up_on_the_left()
    {
        Assert.True(WorkspaceLayout.ButtonsLeft(Designs.Fluent));
        Assert.True(WorkspaceLayout.ButtonsLeft(null));          // no design chosen yet means design A
        Assert.True(WorkspaceLayout.ButtonsLeft(" fluent "));
        Assert.False(WorkspaceLayout.ButtonsLeft(Designs.Board));
        Assert.False(WorkspaceLayout.ButtonsLeft(Designs.Command));
        Assert.False(WorkspaceLayout.ButtonsLeft(Designs.Hub));
    }

    [Fact]
    public void The_action_bar_starts_with_New_task_everywhere()
    {
        var overview = WorkspaceLayout.ActionBar(tasksTab: true, TaskLocation.Lists);
        Assert.Equal(new[] { WorkspaceLayout.NewTask, WorkspaceLayout.NewList, WorkspaceLayout.Scope, WorkspaceLayout.Search, WorkspaceLayout.Sort }, overview);

        var all = WorkspaceLayout.ActionBar(tasksTab: true, TaskLocation.AllTasks);
        Assert.Equal(new[] { WorkspaceLayout.NewTask, WorkspaceLayout.Scope, WorkspaceLayout.Status, WorkspaceLayout.Search, WorkspaceLayout.Share }, all);

        var inside = WorkspaceLayout.ActionBar(tasksTab: true, new TaskLocation(7));
        Assert.Equal(new[] { WorkspaceLayout.NewTask, WorkspaceLayout.Status, WorkspaceLayout.Search, WorkspaceLayout.Share }, inside);

        var learn = WorkspaceLayout.ActionBar(tasksTab: false, TaskLocation.AllTasks);
        Assert.Equal(new[] { WorkspaceLayout.NewTask, WorkspaceLayout.Status, WorkspaceLayout.Search, WorkspaceLayout.Share }, learn);
    }

    [Fact]
    public void New_list_is_offered_on_the_overview_only()
    {
        Assert.Contains(WorkspaceLayout.NewList, WorkspaceLayout.ActionBar(true, TaskLocation.Lists));
        Assert.DoesNotContain(WorkspaceLayout.NewList, WorkspaceLayout.ActionBar(true, TaskLocation.AllTasks));
        Assert.DoesNotContain(WorkspaceLayout.NewList, WorkspaceLayout.ActionBar(true, new TaskLocation(0)));
        Assert.DoesNotContain(WorkspaceLayout.NewList, WorkspaceLayout.ActionBar(true, new TaskLocation(-1, "TODAY")));
    }

    [Fact]
    public void Popup_buttons_on_the_left_are_Save_Cancel_then_Delete()
    {
        Assert.Equal(new[] { "save", "cancel", "delete" }, WorkspaceLayout.PopupOrder(left: true, new[] { "delete" }));
        Assert.Equal(new[] { "save", "cancel" }, WorkspaceLayout.PopupOrder(left: true));
        // Designs B, C and D keep today's order: the extra buttons, Cancel, then Save at the right end.
        Assert.Equal(new[] { "delete", "cancel", "save" }, WorkspaceLayout.PopupOrder(left: false, new[] { "delete" }));
    }

    [Fact]
    public void A_list_name_opens_Edit_list_except_for_Todays_Pending_and_Unsorted()
    {
        var settings = TaskLists.EnsurePending(new AppSettings(), 1_000);
        var pending = TaskLists.Pending(settings.TaskLists)!;
        var bills = new TaskList { Id = 42, Name = "Bills", CreatedAt = 1_000, UpdatedAt = 1_000 };
        var lists = settings.TaskLists.Append(bills).ToList();

        Assert.True(WorkspaceLayout.NameOpensEditor(bills, lists));
        Assert.False(WorkspaceLayout.NameOpensEditor(pending, lists));               // fixed name
        Assert.False(WorkspaceLayout.NameOpensEditor(null, lists));                  // Unsorted has no list record
        Assert.False(WorkspaceLayout.NameOpensEditor(bills with { DeletedAt = 2_000 }, lists));
    }
}
