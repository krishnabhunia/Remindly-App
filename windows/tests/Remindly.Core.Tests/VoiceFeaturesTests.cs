using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

public class VoiceRequestsTests
{
    private static readonly TaskList[] Lists =
    {
        new() { Id = 11, Name = "Home" }, new() { Id = 12, Name = "Work" },
        new() { Id = TaskLists.PendingId, Name = TaskLists.PendingName },
    };

    [Theory]
    [InlineData("add pay rent", VoiceActionKind.Add)]
    [InlineData("search for rent", VoiceActionKind.Search)]
    [InlineData("rename task rent to electricity", VoiceActionKind.RenameTask)]
    [InlineData("delete task rent", VoiceActionKind.DeleteTask)]
    [InlineData("mark rent done", VoiceActionKind.Done)]
    [InlineData("mark rent active", VoiceActionKind.Active)]
    [InlineData("move rent to Work", VoiceActionKind.MoveTask)]
    [InlineData("set date of rent to tomorrow", VoiceActionKind.SetDate)]
    [InlineData("remove date from rent", VoiceActionKind.RemoveDate)]
    [InlineData("new normal list Personal", VoiceActionKind.NewList)]
    [InlineData("new recursive list Daily", VoiceActionKind.NewList)]
    [InlineData("rename list Home to Personal", VoiceActionKind.RenameList)]
    [InlineData("delete list Home", VoiceActionKind.DeleteList)]
    [InlineData("reset list Daily", VoiceActionKind.ResetList)]
    [InlineData("restore task rent", VoiceActionKind.RestoreTask)]
    [InlineData("restore list Home", VoiceActionKind.RestoreList)]
    [InlineData("open list Home", VoiceActionKind.Open)]
    [InlineData("open voice settings", VoiceActionKind.Open)]
    [InlineData("sort tasks by name", VoiceActionKind.Sort)]
    [InlineData("filter lists recursive", VoiceActionKind.Filter)]
    [InlineData("turn coloured text off", VoiceActionKind.Setting)]
    [InlineData("turn off coloured text", VoiceActionKind.Setting)]
    [InlineData("set text size to 110", VoiceActionKind.Setting)]
    [InlineData("delete rent forever", VoiceActionKind.DeleteForever)]
    [InlineData("empty bin", VoiceActionKind.EmptyBin)]
    [InlineData("check for updates", VoiceActionKind.CheckUpdates)]
    [InlineData("update app", VoiceActionKind.Update)]
    [InlineData("downgrade", VoiceActionKind.Downgrade)]
    [InlineData("sign out", VoiceActionKind.SignOut)]
    [InlineData("undo last", VoiceActionKind.UndoLast)]
    [InlineData("undo all", VoiceActionKind.UndoAll)]
    [InlineData("what can i say", VoiceActionKind.Help)]
    public void Approved_command_families_parse(string text, VoiceActionKind expected) =>
        Assert.Equal(expected, VoiceRequests.Parse(text, VoiceMode.Command, Lists).Kind);

    [Fact]
    public void Unnamed_add_always_targets_Pending_not_the_open_list()
    {
        var command = VoiceRequests.Parse("add pay rent", VoiceMode.Command, Lists);
        Assert.Equal(VoiceActionKind.Add, command.Kind);
        Assert.Null(command.ListId);
        Assert.Equal(TaskLists.PendingName, command.Value);
        var mic = VoiceRequests.Parse("pay rent", VoiceMode.Add, Lists);
        Assert.Equal(TaskLists.PendingName, mic.Value);
        var named = VoiceRequests.Parse("add pay rent to Home", VoiceMode.Command, Lists);
        Assert.Equal(11L, named.ListId);
    }

    [Fact]
    public void An_explicit_missing_or_ambiguous_list_is_not_guessed()
    {
        Assert.Equal(VoiceActionKind.Unknown, VoiceRequests.Parse("add milk to list Missing", VoiceMode.Command, Lists).Kind);
        var duplicates = Lists.Append(new TaskList { Id = 99, Name = "home" });
        Assert.Equal(VoiceActionKind.Unknown, VoiceRequests.Parse("add milk to Home", VoiceMode.Command, duplicates).Kind);
    }

    [Fact]
    public void Only_irreversible_categories_are_held()
    {
        var held = new[] { VoiceActionKind.DeleteForever, VoiceActionKind.EmptyBin, VoiceActionKind.Update,
            VoiceActionKind.Downgrade, VoiceActionKind.SignOut };
        foreach (var kind in Enum.GetValues<VoiceActionKind>())
            Assert.Equal(held.Contains(kind), new VoiceRequest(kind, "").Held);
        Assert.True(VoiceRequests.Parse("new recursive list Daily", VoiceMode.Command, Lists).Recursive);
        Assert.False(VoiceRequests.Parse("new normal list Daily", VoiceMode.Command, Lists).Recursive);
    }

    [Theory]
    [InlineData("03/04/2027", 2027, 4, 3)]
    [InlineData("2027-04-03", 2027, 4, 3)]
    [InlineData("3 April 2027", 2027, 4, 3)]
    [InlineData("today", 2026, 12, 18)]
    [InlineData("tomorrow", 2026, 12, 19)]
    public void Dates_use_explicit_Indian_day_month_order(string text, int year, int month, int day)
    {
        Assert.True(VoiceRequests.TryDate(text, new DateTime(2026, 12, 18), out var date, out var timed));
        Assert.Equal(new DateTime(year, month, day), date.Date);
        Assert.False(timed);
    }

    [Fact]
    public void Times_are_explicit_and_invalid_dates_are_rejected()
    {
        Assert.True(VoiceRequests.TryDate("tomorrow at 9 am", new DateTime(2026, 12, 18), out var date, out var timed));
        Assert.True(timed); Assert.Equal(9, date.Hour); Assert.Equal(19, date.Day);
        foreach (string input in new[] { "31/02/2027", "soon", "04/03", "tomorrow at 29:00", "today at 9 am at 10 am" })
            Assert.False(VoiceRequests.TryDate(input, DateTime.Today, out _, out _));
    }
}

public class TypingCorrectionsTests
{
    [Fact]
    public void Conservative_spelling_and_simple_grammar_report_exact_edits()
    {
        var result = TypingCorrections.Correct("i dont recieve teh calender", new());
        Assert.Equal("I don't receive the calendar", result.After);
        Assert.Equal("i dont recieve teh calender", result.Before);
        Assert.Equal(5, result.Edits.Count);
        Assert.Equal(new TypingEdit(0, "i", "I"), result.Edits[0]);
    }

    [Fact]
    public void Saved_and_session_ignored_words_are_never_changed_even_with_other_case()
    {
        var options = new VoiceTypingOptions { Dictionary = new() { "Teh", "DONT", "i" } };
        var result = TypingCorrections.Correct("teh dont i RECIEVE Krishna Mumbai", options, new[] { "recieve" });
        Assert.False(result.Changed);
        Assert.Empty(result.Edits);
    }

    [Fact]
    public void Case_urls_addresses_and_unknown_names_are_preserved()
    {
        Assert.Equal("THE The the", TypingCorrections.Correct("TEH Teh teh", new()).After);
        const string text = "teh@example.com https://teh.in/a C:\\teh\\recieve.txt abc_teh Krishna Kalyan";
        Assert.Equal(text, TypingCorrections.Correct(text, new()).After);
        Assert.Equal("The.", TypingCorrections.Correct("Teh.", new()).After);
    }

    [Fact]
    public void Each_switch_controls_only_its_own_rules()
    {
        Assert.Equal("i dont the", TypingCorrections.Correct("i dont teh", new() { SimpleGrammar = false }).After);
        Assert.Equal("I don't teh", TypingCorrections.Correct("i dont teh", new() { AutoCorrect = false }).After);
        Assert.False(TypingCorrections.Correct("i dont teh", new() { AutoCorrect = false, SimpleGrammar = false }).Changed);
    }

    [Fact]
    public void Dictionary_normalizes_and_validates_words_without_accepting_paths_or_phrases()
    {
        Assert.Equal(new[] { "Krishna", "Mumbai" }, PersonalWords.Clean(new[] { " Krishna ", "krishna", "Mumbai", "" }));
        Assert.Equal("नमस्ते", PersonalWords.Normalize("नमस्ते"));
        Assert.Equal("é".Normalize(), PersonalWords.Normalize("é"));
        foreach (string bad in new[] { "two words", "../word", "word@example.com", new string('a', 65) })
            Assert.Null(PersonalWords.Normalize(bad));
    }
}

public class VoiceRecordPatchTests
{
    [Fact]
    public void Undo_reverts_only_changed_fields_and_keeps_later_unrelated_edits()
    {
        var before = new Item { Id = 11, Title = "Before", Notes = "Original", UpdatedAt = 1 };
        var after = before with { Title = "After", UpdatedAt = 2 };
        var current = after with { Notes = "Later note", UpdatedAt = 3 };
        var restored = new VoiceRecordPatch<Item>(before, after).Undo(current, out bool conflict);
        Assert.False(conflict);
        Assert.Equal("Before", restored.Title);
        Assert.Equal("Later note", restored.Notes);
        Assert.Equal(3L, restored.UpdatedAt);
    }

    [Fact]
    public void A_later_same_field_edit_or_deletion_is_never_overwritten()
    {
        var before = new Item { Id = 11, Title = "Before" };
        var after = before with { Title = "After" };
        var patch = new VoiceRecordPatch<Item>(before, after);
        var current = after with { Title = "Later" };
        Assert.Equal(current, patch.Undo(current, out bool conflict)); Assert.True(conflict);
        var deleted = after with { DeletedAt = 100 };
        Assert.Equal(deleted, patch.Undo(deleted, out conflict)); Assert.True(conflict);
    }

    [Fact]
    public void Timestamp_only_changes_are_not_undoable_content_changes()
    {
        var before = new TaskList { Id = 1, Name = "Home", UpdatedAt = 1 };
        var after = before with { UpdatedAt = 2 };
        Assert.False(new VoiceRecordPatch<TaskList>(before, after).HasChanges);
        Assert.True(VoiceRecordPatch<TaskList>.SameValue(before, after));
    }

    [Fact]
    public void Navigation_copy_preserves_drafts_and_back_stack_independently()
    {
        var state = new TaskNavigationState();
        state.Go(new TaskLocation(11), new TaskPageMemory(Search: "list search", Draft: "home draft"));
        state.Go(new TaskLocation(12), new TaskPageMemory(Search: "task search", Draft: "list draft", Vertical: 25));
        var copy = state.Copy();
        state.Go(TaskLocation.AllTasks, new TaskPageMemory(Draft: "later"));
        var remembered = copy.Back(new TaskPageMemory());
        Assert.Equal(new TaskLocation(11), copy.Current);
        Assert.Equal("list draft", remembered.Draft);
        Assert.Equal("task search", remembered.Search);
        Assert.Equal(25, remembered.Vertical);
        Assert.Equal(TaskLocation.AllTasks, state.Current);
    }
}
