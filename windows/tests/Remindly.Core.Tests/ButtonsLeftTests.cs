using Remindly.Core;
using Remindly.Core.Sync;
using System.Text.Json.Nodes;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Fluent layout rules and action preferences for every Windows design.</summary>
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

    [Theory]
    [InlineData(false, true, true, "DONE,SNOOZE,TODAY,LINK,DELETE")]
    [InlineData(false, true, false, "DONE,SNOOZE,TODAY,DELETE")]
    [InlineData(false, false, true, "DONE,TODAY,LINK,DELETE")]
    [InlineData(false, false, false, "DONE,TODAY,DELETE")]
    [InlineData(true, true, true, "ACTIVE,LINK,DELETE")]
    [InlineData(true, false, false, "ACTIVE,DELETE")]
    public void Task_menu_keeps_completion_first_Delete_last_and_only_offers_available_actions(
        bool done, bool hasDue, bool hasLink, string expected)
    {
        Assert.Equal(expected.Split(','), TaskWorkspaceRules.TaskMenuActions(done, hasDue, hasLink));
        Assert.Empty(TaskWorkspaceRules.TaskMenuActions(done, hasDue, hasLink, countingDown: true));
    }

    [Fact]
    public void New_and_older_settings_without_an_explicit_choice_default_to_a_floating_hover_bar()
    {
        var legacy = Json.Deserialize("""{"settings":{}}""")!;
        Assert.Equal(ActionIconModes.OnHover, new AppSettings().ActionIcons);
        Assert.Equal(ActionIconModes.OnHover, legacy.Settings.ActionIcons);
        var popup = legacy.Settings.CardActions;
        Assert.Equal(CardActionSettings.Floating, popup.Style);
        Assert.False(popup.Above);
        Assert.True(popup.Fade);
        Assert.Equal(150, popup.FadeInMs);
        Assert.Equal(200, popup.FadeOutMs);
        Assert.Equal(150, popup.ShowDelayMs);
        Assert.Equal(300, popup.HideDelayMs);
    }

    [Theory]
    [InlineData(ActionIconModes.Always, CardActionSettings.Floating)]
    [InlineData(ActionIconModes.OnHover, CardActionSettings.Expanding)]
    [InlineData(ActionIconModes.OnHover, CardActionSettings.ReplaceLabels)]
    public void Reopening_preserves_explicit_visibility_and_popup_options(string mode, string style)
    {
        var popup = new CardActionSettings
        {
            Style = style, Above = true, Fade = false,
            FadeInMs = 100, FadeOutMs = 500, ShowDelayMs = 0, HideDelayMs = 1000,
        };
        var data = new RemindlyData { Settings = new AppSettings { ActionIcons = mode, CardActions = popup } };
        var reopened = DataStore.Heal(Json.Deserialize(Json.Serialize(data))!, 100).Settings;
        Assert.Equal(mode, reopened.ActionIcons);
        Assert.Equal(popup, reopened.CardActions);
    }

    [Fact]
    public void Invalid_popup_values_are_repaired_individually()
    {
        var data = Json.Deserialize("""
            {"settings":{"actionIcons":" always ","cardActions":{
             "style":" replace_labels ","above":true,"fadeInMs":0,"fadeOutMs":301,"showDelayMs":-1,"hideDelayMs":150}}}
            """)!;
        var healed = DataStore.Heal(data, 100).Settings;
        Assert.Equal(ActionIconModes.Always, healed.ActionIcons);
        Assert.Equal(new CardActionSettings { Style = CardActionSettings.ReplaceLabels, Above = true }, healed.CardActions);
        Assert.Equal(new CardActionSettings(), CardActionSettings.Normalize(null));
        Assert.Equal(new CardActionSettings(), CardActionSettings.Normalize(new() { Style = "unknown" }));
        Assert.Equal(ActionIconModes.OnHover, ActionIconModes.Normalize(" on_hover "));
        Assert.Equal(ActionIconModes.OnHover, ActionIconModes.Normalize(null));
        Assert.Equal(ActionIconModes.OnHover, ActionIconModes.Normalize("unknown"));
    }

    [Fact]
    public void Popup_options_are_searchable_under_action_icons()
    {
        foreach (string words in new[]
        {
            "popup style", "floating bar", "fade-in", "fade-out", "hover delay", "animation",
            "icons in place of the labels", "row opens below", "wait before hiding",
        })
            Assert.Contains(SettingsSearch.Find(words), h => h.Entry.Id == "icons" && h.Entry.Tab == SettingsTabs.Appearance);
    }

    [Fact]
    public void Point_at_row_mode_also_reveals_icons_when_keyboard_focus_reaches_the_row()
    {
        Assert.False(ActionIconModes.Show(Designs.Fluent, ActionIconModes.OnHover, pointerOver: false, keyboardFocusWithin: false));
        Assert.True(ActionIconModes.Show(Designs.Fluent, ActionIconModes.OnHover, pointerOver: true, keyboardFocusWithin: false));
        Assert.True(ActionIconModes.Show(Designs.Fluent, ActionIconModes.OnHover, pointerOver: false, keyboardFocusWithin: true));
        Assert.True(ActionIconModes.Show(Designs.Fluent, ActionIconModes.Always, pointerOver: false, keyboardFocusWithin: false));
        Assert.False(ActionIconModes.Show(Designs.Fluent, "unknown", pointerOver: false, keyboardFocusWithin: false));
        foreach (var design in new[] { Designs.Board, Designs.Command, Designs.Hub })
            Assert.True(ActionIconModes.Show(design, ActionIconModes.OnHover, pointerOver: false, keyboardFocusWithin: false));
    }

    [Fact]
    public void Action_icon_preference_stays_on_this_PC_during_cloud_sync_and_backup_import()
    {
        var popup = new CardActionSettings { Style = CardActionSettings.Expanding, HideDelayMs = 0 };
        var local = new RemindlyData { Settings = new AppSettings
        {
            ActionIcons = ActionIconModes.OnHover,
            CardActions = popup,
            TaskLists = new() { new TaskList { Id = 42, Name = "Work", CreatedAt = 100, UpdatedAt = 100 } },
        } };
        var remote = new CloudDocument("app", """{"settingsUpdatedAt":50,"taskLists":[],"shopLists":[],"phoneOnlyFlag":true}""", 50, 71);
        var plan = CloudListSettings.Reconcile(remote, local.Settings, 200);
        var uploaded = JsonNode.Parse(plan.Upload!.Json)!;
        Assert.Null(uploaded["actionIcons"]);
        Assert.Null(uploaded["cardActions"]);
        Assert.True(uploaded["phoneOnlyFlag"]!.GetValue<bool>());
        DataStore.MergeInto(local, new RemindlyData { Settings = plan.Incoming }, 200);
        Assert.Equal(ActionIconModes.OnHover, local.Settings.ActionIcons);
        Assert.Equal(popup, local.Settings.CardActions);

        var backup = new RemindlyData { Settings = new AppSettings { ActionIcons = ActionIconModes.Always } };
        DataStore.MergeInto(local, backup, 300);
        Assert.Equal(ActionIconModes.OnHover, local.Settings.ActionIcons);
        Assert.Equal(popup, local.Settings.CardActions);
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
