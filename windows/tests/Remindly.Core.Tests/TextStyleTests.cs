using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Round 3, step 6: text styles for each part, the size for the whole app, the buttons side, the default sorts.</summary>
public class TextStyleTests
{
    private static Dictionary<string, TextStyle> Styles(params (string Part, TextStyle Style)[] parts) =>
        TextStyleRules.Normalize(parts.ToDictionary(p => p.Part, p => p.Style));

    [Fact]
    public void Nothing_chosen_leaves_every_size_font_and_colour_as_drawn()
    {
        var none = new Dictionary<string, TextStyle>();
        Assert.Equal(1.0, TextStyleRules.Factor(none, 100));
        Assert.Equal(12.5, TextStyleRules.SizeOf(12.5, TextStyleRules.TaskMeta, none, 100));
        Assert.Equal(24, TextStyleRules.SizeOf(24, TextStyleRules.Title, null, 100));
        Assert.Null(TextStyleRules.FontOf(TextStyleRules.TaskName, none));
        Assert.Null(TextStyleRules.ColourOf(TextStyleRules.TaskName, none));
        Assert.Null(TextStyleRules.BoldOf(TextStyleRules.TaskName, none));
        Assert.Equal("10 parts · all default", TextStyleRules.Summary(none));
        Assert.True(new TextStyle().IsDefault);
    }

    [Fact]
    public void A_part_uses_its_own_size_and_everything_else_follows_the_base_size_and_the_whole_app_size()
    {
        var styles = Styles((TextStyleRules.Base, new TextStyle { Size = 16 }), (TextStyleRules.TaskName, new TextStyle { Size = 20 }));
        // The task name has its own size; a detail line drawn at 12.5 grows with the base (16 against 14).
        Assert.Equal(20, TextStyleRules.SizeOf(15, TextStyleRules.TaskName, styles, 100));
        Assert.Equal(12.5 * 16 / 14, TextStyleRules.SizeOf(12.5, TextStyleRules.TaskMeta, styles, 100), 6);
        // The size for the whole app scales both.
        Assert.Equal(30, TextStyleRules.SizeOf(15, TextStyleRules.TaskName, styles, 150));
        Assert.Equal(12.5 * 16 / 14 * 1.5, TextStyleRules.SizeOf(12.5, TextStyleRules.TaskMeta, styles, 150), 6);
        // An unknown size for the whole app is 100%.
        Assert.Equal(100, TextStyleRules.NormalizeScale(137));
        Assert.Equal("100% (default)", TextStyleRules.ScaleLabel(100));
        // An editor with its own size scales against the 14 it is drawn in; without one it follows the base.
        var dialog = Styles((TextStyleRules.Dialog, new TextStyle { Size = 18 }));
        Assert.Equal(18 / 14.0, TextStyleRules.WindowFactor(TextStyleRules.Dialog, dialog, 100), 6);
        Assert.Equal(16 / 14.0, TextStyleRules.WindowFactor(TextStyleRules.Dialog, styles, 100), 6);
        Assert.Equal(1.0, TextStyleRules.WindowFactor(TextStyleRules.Alert, null, 100));
    }

    [Fact]
    public void Font_colour_and_bold_follow_the_base_until_the_part_has_its_own()
    {
        var styles = Styles(
            (TextStyleRules.Base, new TextStyle { Font = "Georgia", Colour = "TEAL", Bold = true }),
            (TextStyleRules.TaskName, new TextStyle { Font = "Verdana", Colour = "RED", Bold = false }),
            (TextStyleRules.ListName, new TextStyle { Colour = TextStyleRules.ListColour }));
        Assert.Equal("Verdana", TextStyleRules.FontOf(TextStyleRules.TaskName, styles));
        Assert.Equal("Georgia", TextStyleRules.FontOf(TextStyleRules.Nav, styles));
        Assert.Equal("#B42318", TextStyleRules.ColourOf(TextStyleRules.TaskName, styles));
        Assert.Equal("#0F766E", TextStyleRules.ColourOf(TextStyleRules.Nav, styles));
        Assert.False(TextStyleRules.BoldOf(TextStyleRules.TaskName, styles));
        Assert.True(TextStyleRules.BoldOf(TextStyleRules.Nav, styles));
        // "The list's colour" needs a list that has one; without it the app's own colour stays.
        Assert.Equal("#C2410C", TextStyleRules.ColourOf(TextStyleRules.ListName, styles, "#c2410c"));
        Assert.Null(TextStyleRules.ColourOf(TextStyleRules.ListName, styles, null));
        Assert.Null(TextStyleRules.ColourOf(TextStyleRules.ListName, styles, "orange"));
        // The Bold box shows the design's own weight until it is changed.
        Assert.True(TextStyleRules.BoldShown(TextStyleRules.Title, null));
        Assert.False(TextStyleRules.BoldShown(TextStyleRules.Nav, null));
        Assert.False(TextStyleRules.BoldShown(TextStyleRules.TaskName, styles));
    }

    [Fact]
    public void Only_real_choices_for_known_parts_are_stored()
    {
        var raw = new Dictionary<string, TextStyle>
        {
            [TextStyleRules.Title] = new() { Size = 28, Colour = "purple", Font = "  Calibri  " },
            [TextStyleRules.Nav] = new() { Size = 13 },
            [TextStyleRules.Tag] = new() { Size = 99, Colour = "PINK", Font = "" },   // nothing valid: not stored
            ["NOPE"] = new() { Size = 14 },
        };
        var clean = TextStyleRules.Normalize(raw);
        Assert.Equal(new[] { TextStyleRules.Nav, TextStyleRules.Title }, clean.Keys.OrderBy(k => k));
        Assert.Equal(new TextStyle { Size = 28, Colour = "PURPLE", Font = "Calibri" }, clean[TextStyleRules.Title]);
        Assert.Equal("10 parts · 2 changed", TextStyleRules.Summary(raw));

        // Setting a part back to its defaults removes it from the table.
        var back = TextStyleRules.With(clean, TextStyleRules.Nav, new TextStyle());
        Assert.Equal(new[] { TextStyleRules.Title }, back.Keys);
        var changed = TextStyleRules.With(back, TextStyleRules.Button, new TextStyle { Bold = true });
        Assert.True(changed[TextStyleRules.Button].Bold);
        Assert.Equal("Default · 24 px", TextStyleRules.SizeLabel(null, TextStyleRules.Title));
        Assert.Equal("18 px", TextStyleRules.SizeLabel(18, TextStyleRules.Title));
        Assert.Equal(10, TextStyleRules.Parts.Length);
        Assert.Equal(TextStyleRules.Parts.Length, TextStyleRules.Parts.Select(p => p.Code).Distinct().Count());
    }

    [Fact]
    public void The_choices_survive_saving_and_loading_and_bad_values_are_healed()
    {
        var data = new RemindlyData
        {
            Settings = new AppSettings
            {
                ButtonsSide = "right", TextScale = 130, ColouredText = false, ShowAddedDay = false,
                DefaultListSort = "progress", DefaultTaskSort = "priority",
                TextStyles = new() { [TextStyleRules.TaskName] = new TextStyle { Size = 18, Bold = false, Colour = "GREEN" } },
            },
        };
        var loaded = DataStore.Heal(Json.Deserialize(Json.Serialize(data))!, 1_800_000_000_000L).Settings;
        Assert.Equal(ButtonSides.Right, loaded.ButtonsSide);
        Assert.Equal(130, loaded.TextScale);
        Assert.False(loaded.ColouredText);
        Assert.False(loaded.ShowAddedDay);
        Assert.Equal(TaskFind.ListProgress, loaded.DefaultListSort);
        Assert.Equal(TaskFind.TaskPriority, loaded.DefaultTaskSort);
        Assert.Equal(new TextStyle { Size = 18, Bold = false, Colour = "GREEN" }, loaded.TextStyles[TextStyleRules.TaskName]);

        var odd = DataStore.Heal(new RemindlyData
        {
            Settings = new AppSettings { ButtonsSide = "middle", TextScale = 7, DefaultListSort = "?", DefaultTaskSort = "?", TextStyles = null! },
        }, 1_800_000_000_000L).Settings;
        Assert.Equal(ButtonSides.Left, odd.ButtonsSide);
        Assert.Equal(100, odd.TextScale);
        Assert.Equal(TaskFind.ListName, odd.DefaultListSort);
        Assert.Equal("", odd.DefaultTaskSort);
        Assert.Empty(odd.TextStyles);
        // A new PC starts as before this step: left, coloured, the added day shown, 100%.
        var fresh = new AppSettings();
        Assert.True(fresh.ColouredText && fresh.ShowAddedDay && fresh.ButtonsSide == ButtonSides.Left && fresh.TextScale == 100);
    }

    [Fact]
    public void Buttons_go_right_only_in_design_A_and_only_when_chosen()
    {
        Assert.False(ButtonSides.IsRight(Designs.Fluent, null));
        Assert.False(ButtonSides.IsRight(Designs.Fluent, "LEFT"));
        Assert.True(ButtonSides.IsRight(Designs.Fluent, "Right"));
        Assert.False(ButtonSides.IsRight(Designs.Board, "RIGHT"));
        Assert.False(ButtonSides.IsRight(Designs.Command, "RIGHT"));
        Assert.True(Designs.TextStyles(Designs.Fluent));
        Assert.False(Designs.TextStyles(Designs.Hub));
    }

    [Fact]
    public void The_page_starts_with_the_default_sort_until_another_is_picked()
    {
        // Lists: the setting, until a sort is picked in the session.
        Assert.Equal(TaskFind.ListName, TaskFind.EffectiveListSort(null, null));
        Assert.Equal(TaskFind.ListProgress, TaskFind.EffectiveListSort(null, "PROGRESS"));
        Assert.Equal(TaskFind.ListNewest, TaskFind.EffectiveListSort(TaskFind.ListNewest, "PROGRESS"));
        Assert.Equal(TaskFind.ListName, TaskFind.EffectiveListSort("?", "?"));

        // Tasks: empty means the phone's order; a pick wins, even the pick "as on the phone".
        Assert.Null(TaskFind.StartTaskSort(""));
        Assert.Null(TaskFind.StartTaskSort("PHONE"));
        Assert.Equal(TaskFind.TaskName, TaskFind.StartTaskSort("name"));
        Assert.Equal(TaskFind.TaskPriority, TaskFind.ChosenTaskSort(null, picked: false, "PRIORITY"));
        Assert.Null(TaskFind.ChosenTaskSort(null, picked: true, "PRIORITY"));
        Assert.Equal(TaskFind.TaskAdded, TaskFind.ChosenTaskSort(TaskFind.TaskAdded, picked: true, "PRIORITY"));
        var choices = TaskFind.StartTaskSortChoices("PRIORITY");
        Assert.Equal("", choices[0].Code);
        Assert.Equal("As on the phone · Priority groups", choices[0].Label);
        Assert.Equal(TaskFind.TaskSorts.Length + 1, choices.Count);
    }
}
