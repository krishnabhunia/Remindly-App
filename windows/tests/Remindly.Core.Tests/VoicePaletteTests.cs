using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Design 12.3 A (approved 21 Dec 2026): the command palette offers the closest commands; nothing runs on a guess.</summary>
public class VoicePaletteTests
{
    private static readonly List<TaskList> Lists = new()
    {
        new TaskList { Id = 11, Name = "Electricity" },
        new TaskList { Id = 12, Name = "Groceries" },
        new TaskList { Id = TaskLists.PendingId, Name = TaskLists.PendingName },
        new TaskList { Id = 13, Name = "Old bills", DeletedAt = 5 },
    };

    private static readonly List<PaletteTask> Tasks = new()
    {
        new PaletteTask(101, "Pay electricity bill"),
        new PaletteTask(102, "Book gas cylinder"),
        new PaletteTask(103, "Buy milk"),
        new PaletteTask(104, "Call the electrician about the bedroom fan"),
        new PaletteTask(105, "Renew gym membership", Done: true),
    };

    private static IReadOnlyList<PaletteCommand> Say(string words) => VoicePalette.Suggest(words, Lists, Tasks);

    [Fact]
    public void A_misheard_command_word_still_finds_Done_on_the_closest_task()
    {
        var found = Say("dun pay electric bill");
        Assert.Equal(VoicePalette.Shown, found.Count);
        Assert.Equal(PaletteKind.Done, found[0].Kind);
        Assert.Equal(101, found[0].TaskId);
        Assert.Equal("Done", found[0].Verb);
        Assert.Equal("Pay electricity bill", found[0].Target);
        // The other two are other closest commands, never the same one twice.
        Assert.Equal(found.Count, found.Select(c => (c.Kind, c.TaskId, c.ListId, c.Text)).Distinct().Count());
        Assert.True(found[0].Score > found[1].Score);
    }

    [Theory]
    [InlineData("move to today book gas", PaletteKind.Today, 102L)]
    [InlineData("today buy milk", PaletteKind.Today, 103L)]
    [InlineData("delete buy milk", PaletteKind.Delete, 103L)]
    [InlineData("remove the book gas cylinder", PaletteKind.Delete, 102L)]
    [InlineData("move call the electrician", PaletteKind.Move, 104L)]
    [InlineData("complete book gas silinder", PaletteKind.Done, 102L)]
    public void Each_command_word_acts_on_the_task_named(string said, PaletteKind kind, long taskId)
    {
        var first = Say(said)[0];
        Assert.Equal(kind, first.Kind);
        Assert.Equal(taskId, first.TaskId);
    }

    [Fact]
    public void Open_finds_a_list_by_its_name_and_Un_grouped_too()
    {
        var open = Say("open groceries")[0];
        Assert.Equal(PaletteKind.Open, open.Kind);
        Assert.Equal(12, open.ListId);
        Assert.Equal("Groceries", open.Target);

        var pending = Say("open todays pending list")[0];
        Assert.Equal(PaletteKind.Open, pending.Kind);
        Assert.Equal(TaskLists.PendingId, pending.ListId);

        var loose = Say("open ungrouped")[0];
        Assert.Equal(PaletteKind.Open, loose.Kind);
        Assert.Null(loose.ListId);
        Assert.Equal(TaskLists.UngroupedName, loose.Target);
    }

    [Fact]
    public void A_deleted_list_and_a_done_task_are_not_offered_for_Open_and_Done()
    {
        Assert.DoesNotContain(Say("open old bills"), c => c.Kind == PaletteKind.Open && c.ListId == 13);
        Assert.DoesNotContain(Say("done renew gym membership"), c => c.Kind == PaletteKind.Done && c.TaskId == 105);
        // Delete still reaches a done task.
        Assert.Contains(Say("delete renew gym membership"), c => c.Kind == PaletteKind.Delete && c.TaskId == 105);
    }

    [Fact]
    public void Add_and_Search_take_the_words_that_follow()
    {
        var add = Say("add pay the plumber to groceries")[0];
        Assert.Equal(PaletteKind.Add, add.Kind);
        Assert.Equal("Pay the plumber", add.Text);
        Assert.Equal(12, add.ListId);
        Assert.Equal("Pay the plumber → Groceries", add.Target);

        var search = Say("search for gas")[0];
        Assert.Equal(PaletteKind.Search, search.Kind);
        Assert.Equal("gas", search.Text);
    }

    [Fact]
    public void Add_and_Search_keep_the_text_as_typed_after_the_command_words()
    {
        var add = VoicePalette.Suggest("add Email Alice@example.com at 10:30", Lists, Tasks, max: 10)
            .First(c => c.Kind == PaletteKind.Add);
        Assert.Equal("Email Alice@example.com at 10:30", add.Text);

        var search = VoicePalette.Suggest("search for alice@example.com", Lists, Tasks, max: 10)
            .First(c => c.Kind == PaletteKind.Search);
        Assert.Equal("alice@example.com", search.Text);
        Assert.Equal("“alice@example.com”", search.Target);

        // Leading spaces and a word with an apostrophe still split where the words do.
        var spaced = VoicePalette.Suggest("  search   Today's list!", Lists, Tasks, max: 10).First(c => c.Kind == PaletteKind.Search);
        Assert.Equal("Today's list!", spaced.Text);
    }

    [Fact]
    public void Words_that_name_nothing_offer_Add_first_and_Search_second()
    {
        var found = Say("zebra quokka");
        Assert.Equal(new[] { PaletteKind.Add, PaletteKind.Search }, found.Select(c => c.Kind).ToArray());
    }

    [Fact]
    public void Add_takes_its_command_word_off_once()
    {
        var add = VoicePalette.Suggest("add Add salt", Lists, Tasks, max: 10).First(c => c.Kind == PaletteKind.Add);
        Assert.Equal("Add salt", add.Text);
        var listed = VoicePalette.Suggest("add Add salt to groceries", Lists, Tasks, max: 10).First(c => c.Kind == PaletteKind.Add);
        Assert.Equal("Add salt", listed.Text);
        Assert.Equal(12, listed.ListId);
        // The voice bar's Add mic still takes a spoken "add" off, as before.
        Assert.Equal("Call the office", VoiceCommands.Parse("add call the office", VoiceMode.Add, Lists).Text);
    }

    [Fact]
    public void Without_a_command_word_the_closest_names_are_offered_and_Add_and_Search_stay_possible()
    {
        var found = VoicePalette.Suggest("buy milk", Lists, Tasks, max: 10);
        Assert.Contains(found, c => c.TaskId == 103);
        Assert.Contains(found, c => c.Kind == PaletteKind.Add && c.Text == "Buy milk");
        Assert.Contains(found, c => c.Kind == PaletteKind.Search && c.Text == "buy milk");
        // A command that was not said never outranks the same command said with its word.
        Assert.True(Say("done buy milk")[0].Score > found.First(c => c.TaskId == 103).Score);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Nothing_said_offers_nothing(string? said) => Assert.Empty(VoicePalette.Suggest(said, Lists, Tasks));

    [Fact]
    public void A_command_word_alone_offers_no_task()
    {
        Assert.DoesNotContain(Say("done"), c => c.TaskId != null);
    }

    [Theory]
    [InlineData("one", 0)]
    [InlineData("1", 0)]
    [InlineData("the first", 0)]
    [InlineData("Number two", 1)]
    [InlineData("three", 2)]
    [InlineData("third", 2)]
    [InlineData("cancel", -1)]
    public void A_number_picks_a_command_by_its_place(string said, int place) => Assert.Equal(place, VoicePalette.Choice(said));

    [Theory]
    [InlineData("four")]
    [InlineData("one two")]
    [InlineData("")]
    public void Other_words_pick_nothing(string said) => Assert.Null(VoicePalette.Choice(said));

    [Theory]
    [InlineData("dun", "done")]
    [InlineData("electric", "electricity")]
    [InlineData("silinder", "cylinder")]
    public void Misheard_words_still_match(string heard, string meant) => Assert.True(VoicePalette.WordMatch(heard, meant) >= 0.6);

    [Theory]
    [InlineData("milk", "bill")]
    [InlineData("to", "today")]
    public void Different_words_do_not(string a, string b) => Assert.True(VoicePalette.WordMatch(a, b) < 0.6);

    [Fact]
    public void The_command_words_are_offered_to_the_recogniser()
    {
        Assert.Contains("done", VoicePalette.CommandWords);
        Assert.Contains("move to today", VoicePalette.CommandWords);
        Assert.Contains("open", VoicePalette.CommandWords);
        Assert.Equal(VoicePalette.CommandWords.Count, VoicePalette.CommandWords.Distinct().Count());
    }
}
