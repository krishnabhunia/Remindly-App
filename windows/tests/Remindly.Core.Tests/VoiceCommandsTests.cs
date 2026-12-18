using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>Issue #51, part 1: voice add and voice search on Windows (design A).</summary>
public class VoiceCommandsTests
{
    private static readonly List<TaskList> Lists = new()
    {
        new TaskList { Id = 11, Name = "Groceries" },
        new TaskList { Id = 12, Name = "Home Repairs" },
        new TaskList { Id = TaskLists.PendingId, Name = TaskLists.PendingName },
        new TaskList { Id = 13, Name = "Old", DeletedAt = 5 },
        new TaskList { Id = 14, Name = "My Work" },
        new TaskList { Id = 15, Name = "Work" },
        new TaskList { Id = 16, Name = "Reading List" },
    };

    [Theory]
    [InlineData("add buy milk", "Buy milk")]
    [InlineData("Add a task call the bank.", "Call the bank")]
    [InlineData("remind me to pay rent", "Pay rent")]
    [InlineData("  new   task   water the plants ", "Water the plants")]
    public void Add_with_no_list_named_goes_where_quick_add_puts_it(string heard, string title)
    {
        var c = VoiceCommands.Parse(heard, VoiceMode.Command, Lists);
        Assert.Equal(VoiceKind.Add, c.Kind);
        Assert.Equal(title, c.Text);
        Assert.Null(c.ListId);
        Assert.Null(c.ListName);
        Assert.Equal($"Will add “{title}” to Today's Pending.", VoiceCommands.Preview(c, TaskLists.PendingName));
    }

    [Theory]
    [InlineData("add buy milk to groceries", "Buy milk", 11L, "Groceries")]
    [InlineData("add fix the tap to the home repairs list", "Fix the tap", 12L, "Home Repairs")]
    [InlineData("add fix the tap in my Home Repairs", "Fix the tap", 12L, "Home Repairs")]
    [InlineData("add go to the bank to groceries", "Go to the bank", 11L, "Groceries")]
    public void A_named_list_is_used_and_cut_from_the_title(string heard, string title, long listId, string listName)
    {
        var c = VoiceCommands.Parse(heard, VoiceMode.Command, Lists);
        Assert.Equal(VoiceKind.Add, c.Kind);
        Assert.Equal(title, c.Text);
        Assert.Equal(listId, c.ListId);
        Assert.Equal(listName, c.ListName);
        Assert.Equal($"Will add “{title}” to {listName}.", VoiceCommands.Preview(c, "Anything"));
    }

    [Theory]
    [InlineData("add call alice to my work", 14L, "My Work")]
    [InlineData("add call alice to work", 15L, "Work")]
    [InlineData("add call alice to the work list", 15L, "Work")]
    [InlineData("add dune to reading list", 16L, "Reading List")]
    public void A_list_whose_name_starts_or_ends_with_my_the_or_list_is_matched_as_said(string heard, long listId, string listName)
    {
        var c = VoiceCommands.Parse(heard, VoiceMode.Command, Lists);
        Assert.Equal((listId, listName), (c.ListId!.Value, c.ListName));
    }

    [Fact]
    public void Words_after_to_that_are_not_a_list_stay_in_the_title()
    {
        var c = VoiceCommands.Parse("add go to the bank", VoiceMode.Command, Lists);
        Assert.Equal("Go to the bank", c.Text);
        Assert.Null(c.ListId);
    }

    [Fact]
    public void A_deleted_list_is_not_matched()
    {
        var c = VoiceCommands.Parse("add sweep to old", VoiceMode.Command, Lists);
        Assert.Equal("Sweep to old", c.Text);
        Assert.Null(c.ListId);
    }

    [Fact]
    public void Todays_pending_spoken_without_the_apostrophe_is_found_even_before_the_list_exists()
    {
        var withList = VoiceCommands.Parse("add post the letter to todays pending", VoiceMode.Command, Lists);
        Assert.Equal(TaskLists.PendingId, withList.ListId);
        Assert.Equal("Post the letter", withList.Text);

        var noList = VoiceCommands.Parse("add post the letter to today's pending", VoiceMode.Command, Array.Empty<TaskList>());
        Assert.Null(noList.ListId);
        Assert.Equal(TaskLists.PendingName, noList.ListName);
        Assert.Equal("Post the letter", noList.Text);
    }

    [Theory]
    [InlineData("search milk", "milk")]
    [InlineData("Search for electricity bill?", "electricity bill")]
    [InlineData("find rent", "rent")]
    [InlineData("look for passport", "passport")]
    public void Search_commands_fill_the_search_words(string heard, string query)
    {
        var c = VoiceCommands.Parse(heard, VoiceMode.Command, Lists);
        Assert.Equal(VoiceKind.Search, c.Kind);
        Assert.Equal(query, c.Text);
        Assert.Equal($"Searching for “{query}”.", VoiceCommands.Preview(c, ""));
    }

    [Fact]
    public void The_quick_add_mic_takes_a_task_with_or_without_add()
    {
        Assert.Equal("Buy milk", VoiceCommands.Parse("buy milk", VoiceMode.Add, Lists).Text);
        Assert.Equal("Buy milk", VoiceCommands.Parse("add buy milk", VoiceMode.Add, Lists).Text);
        var named = VoiceCommands.Parse("eggs to groceries", VoiceMode.Add, Lists);
        Assert.Equal(("Eggs", 11L), (named.Text, named.ListId!.Value));
        // "Search …" said into the quick-add mic is still a task, never a search.
        Assert.Equal(VoiceKind.Add, VoiceCommands.Parse("search the attic", VoiceMode.Add, Lists).Kind);
    }

    [Fact]
    public void The_search_mic_takes_words_with_or_without_search()
    {
        Assert.Equal("milk", VoiceCommands.Parse("milk", VoiceMode.Search, Lists).Text);
        Assert.Equal("milk", VoiceCommands.Parse("search for milk", VoiceMode.Search, Lists).Text);
        Assert.Equal(VoiceKind.Search, VoiceCommands.Parse("add milk", VoiceMode.Search, Lists).Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("hello there")]
    [InlineData("add")]
    [InlineData("search for")]
    public void Anything_else_is_not_run(string? heard)
    {
        var c = VoiceCommands.Parse(heard, VoiceMode.Command, Lists);
        Assert.Equal(VoiceKind.Unknown, c.Kind);
        Assert.Contains(VoiceCommands.Help, VoiceCommands.Preview(c, ""));
    }

    [Fact]
    public void A_list_name_alone_is_not_an_empty_task()
    {
        var c = VoiceCommands.Parse("add to groceries", VoiceMode.Command, Lists);
        Assert.Equal(VoiceKind.Add, c.Kind);
        Assert.Equal("To groceries", c.Text);
    }

    [Theory]
    [InlineData(new[] { "en-US", "en-IN", "en-GB" }, "en-IN")]
    [InlineData(new[] { "en-US", "en-GB" }, "en-GB")]
    [InlineData(new[] { "de-DE", "en-US" }, "en-US")]
    [InlineData(new[] { "fr-FR" }, "fr-FR")]
    [InlineData(new string[0], null)]
    public void English_India_is_preferred_then_other_English(string[] installed, string? expected) =>
        Assert.Equal(expected, VoiceCommands.PickCulture(installed));
}
