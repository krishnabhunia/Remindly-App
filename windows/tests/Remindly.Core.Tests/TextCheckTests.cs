using Remindly.Core;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>The spelling and grammar check before a task is added (design A, approved 19 Dec 2026).</summary>
public class TextCheckTests
{
    private static TextCheckResult Check(string text, params string[] personal) => TextCheck.Check(text, personal);

    [Fact]
    public void The_word_list_is_built_into_the_app_with_both_spellings()
    {
        Assert.True(Words.Count > 80_000);
        foreach (var word in new[] { "milk", "tomorrow", "colour", "color", "organise", "organize", "don't", "monday", "ghee", "rupees" })
            Assert.True(Words.Contains(word), word);
        Assert.False(Words.Contains("tomorow"));
        Assert.False(Words.Contains("dmart"));
        Assert.Equal(10, Words.Tier("the"));
    }

    [Theory]
    [InlineData("Buy milk tomorrow")]
    [InlineData("Pay the electricity bill before Friday")]
    [InlineData("Call Mum at 5pm about the B2-2604 keys")]
    [InlineData("Renew the car's insurance")]
    [InlineData("Send the EMI and KYC papers to HR")]
    [InlineData("Read https://example.com/page and mail a.b@example.com")]
    [InlineData("I don't want an umbrella, a uniform or an hour's wait")]
    [InlineData("Organise the colour chart. Then organize the color chart!")]
    [InlineData("")]
    [InlineData("   ")]
    public void Correct_text_has_no_findings(string text) => Assert.True(Check(text).Clean, text);

    [Fact]
    public void A_task_with_spelling_and_grammar_slips_is_corrected_word_by_word()
    {
        var result = Check("by milk and a egg tray from dmart tomorow");
        Assert.Equal(new[] { IssueKind.Grammar, IssueKind.Grammar, IssueKind.Unknown, IssueKind.Spelling }, result.Issues.Select(i => i.Kind));
        Assert.Equal(("by", "Buy", TextCheck.WhyBuy), (result.Issues[0].From, result.Issues[0].To, result.Issues[0].Why));
        Assert.Equal(("a", "an", TextCheck.WhyVowel), (result.Issues[1].From, result.Issues[1].To, result.Issues[1].Why));
        Assert.Equal(("dmart", "dmart", false), (result.Issues[2].Word, result.Issues[2].To, result.Issues[2].HasFix));
        Assert.Equal(("tomorow", "tomorrow"), (result.Issues[3].From, result.Issues[3].To));
        Assert.Equal("Buy milk and an egg tray from dmart tomorrow", result.Apply());
        Assert.Equal("1 spelling · 2 grammar · 1 not in dictionary", TextCheck.Summary(result));
    }

    [Fact]
    public void Each_correction_can_be_kept_as_typed()
    {
        var result = Check("by milk and a egg tray tomorow");
        var keep = result.Issues[1];
        Assert.Equal("Buy milk and a egg tray tomorrow", result.Apply(i => i != keep));
        Assert.Equal("by milk and a egg tray tomorow", result.Apply(_ => false));
        Assert.Equal(result.Text, string.Concat(result.TypedParts().Select(p => p.Text)));
        Assert.Equal(result.Apply(), string.Concat(result.ResultParts().Select(p => p.Text)));
        Assert.Equal(3, result.TypedParts().Count(p => p.Kind != null));
        Assert.Equal(new[] { "Buy", "tomorrow" }, result.ResultParts(i => i != keep).Where(p => p.Changed).Select(p => p.Text));
    }

    [Theory]
    [InlineData("recieve the parcel", "Receive the parcel")]
    [InlineData("Send teh report", "Send the report")]
    [InlineData("Update my adress", "Update my address")]
    [InlineData("Book the appointmnet", "Book the appointment")]
    [InlineData("Wait untill Monday", "Wait until Monday")]
    [InlineData("Order grocries", "Order groceries")]
    [InlineData("Meet on wensday", "Meet on Wednesday")]
    [InlineData("I dont know", "I don't know")]
    [InlineData("im late", "I'm late")]
    [InlineData("Read alot", "Read a lot")]
    [InlineData("Clean the Kitchn's shelf", "Clean the Kitchn's shelf")]
    public void Safe_spelling_corrections(string typed, string corrected) => Assert.Equal(corrected, Check(typed).Apply());

    [Theory]
    [InlineData("Order paneer from bigbasket", "paneer", "bigbasket")]
    [InlineData("Meet Poulomi at Kharadi", "Poulomi", "Kharadi")]
    [InlineData("Visit dmart", "dmart")]
    [InlineData("Charge the OnePlus and the MacBook", "OnePlus", "MacBook")]
    public void A_word_that_is_not_in_the_dictionary_is_asked_about_and_never_changed(string text, params string[] words)
    {
        var result = Check(text);
        Assert.Equal(words, result.UnknownWords.Select(i => i.Word));
        Assert.Empty(result.Fixes);
        Assert.Equal(text, result.Apply());
    }

    [Fact]
    public void A_word_in_the_personal_dictionary_is_never_marked()
    {
        Assert.True(Check("Order paneer from bigbasket", "Paneer", "BigBasket").Clean);
        Assert.True(Check("Visit dmart's sale", "dmart").Clean);
        // The person's own word wins over a known slip.
        Assert.True(Check("Sing the cant", "cant").Clean);
        Assert.Equal("Sing the can't", Check("Sing the cant").Apply());
    }

    [Fact]
    public void A_hyphenated_word_in_the_personal_dictionary_covers_its_parts()
    {
        Assert.Equal(new[] { "dmart" }, Check("Visit dmart-style shops").UnknownWords.Select(i => i.Word));
        Assert.True(Check("Visit dmart-style shops", "dmart-style").Clean);
        Assert.True(Check("Visit Dmart-Style, then rest", "dmart-style").Clean);
        // Only that hyphenated word: "dmart" alone is still asked about.
        Assert.Equal(new[] { "dmart" }, Check("Visit dmart and dmart-style", "dmart-style").UnknownWords.Select(i => i.Word));
    }

    [Fact]
    public void A_word_of_the_personal_dictionary_is_not_given_a_capital()
    {
        // Before it is saved it is only asked about; saving it must not turn that into a correction.
        Assert.Equal(new[] { "dmart" }, Check("dmart sale").UnknownWords.Select(i => i.Word));
        Assert.True(Check("dmart sale", "dmart").Clean);
        Assert.True(Check("Buy milk. dmart's sale ends today", "dmart").Clean);
        // A word of the built-in list still gets its capital, also when it was saved as well.
        Assert.Equal("Milk and dmart", Check("milk and dmart", "dmart", "milk").Apply());
    }

    [Fact]
    public void A_or_an_goes_with_the_next_word_as_it_will_be_spelled()
    {
        // "unifrom" becomes "uniform", which takes "a": the article that was right is left alone.
        Assert.Equal("Buy a uniform", Check("Buy a unifrom").Apply());
        Assert.Equal("Buy a uniform", Check("Buy an unifrom").Apply());
        Assert.Equal("Buy an egg tray", Check("Buy a egg tray").Apply());
    }

    [Fact]
    public void An_edit_is_asked_only_about_the_words_it_changed()
    {
        var s = new AppSettings();
        TextCheckResult? Edit(string before, string now) => TextCheckRules.ForEdit(before, now, s, Designs.Fluent, placeOn: true);
        Assert.Equal((13, 22), TextCheckRules.ChangedSpan("Call teh bank", "Call teh bank tomorrow"));
        Assert.Equal((5, 5), TextCheckRules.ChangedSpan("Call teh bank", "Call bank"));
        // "teh" was kept as typed before: adding a word after it does not ask about it again, also not at once.
        Assert.Null(Edit("Call teh bank", "Call teh bank tomorrow"));
        Assert.Null(TextCheckRules.ForEdit("Call teh bank", "Call teh bank tomorrow", s with { AddCheck = CheckModes.Auto }, Designs.Fluent, true));
        Assert.Null(Edit("Call teh bank", "Call teh bank"));
        // A new slip in the added words is asked about, and only that one.
        var added = Edit("Call teh bank", "Call teh bank tomorow");
        Assert.Equal(new[] { "tomorow" }, added!.Issues.Select(i => i.From));
        Assert.Equal("Call teh bank tomorrow", added.Apply());
        // A word that was changed is asked about; the untouched one is not.
        Assert.Equal(new[] { "bnak" }, Edit("Call teh bank", "Call teh bnak")!.UnknownWords.Select(i => i.Word).Concat(Edit("Call teh bank", "Call teh bnak")!.Fixes.Select(i => i.From)));
        // A text that was empty is new: it is checked whole.
        Assert.Equal(2, Edit("", "call teh bank")!.Issues.Count);
        Assert.Null(TextCheckRules.ForEdit("Call bank", "Call teh bank", s, Designs.Board, true));
    }

    [Theory]
    [InlineData("call mom", "Call mom", TextCheck.WhyCapital)]
    [InlineData("Call mom. ask about the keys", "Call mom. Ask about the keys", TextCheck.WhyCapital)]
    [InlineData("Send the the report", "Send the report", TextCheck.WhyTwice)]
    [InlineData("Buy an banana", "Buy a banana", TextCheck.WhyConsonant)]
    [InlineData("Wait a hour", "Wait an hour", TextCheck.WhyVowel)]
    [InlineData("Buy an uniform", "Buy a uniform", TextCheck.WhyConsonant)]
    [InlineData("Tell him i agree", "Tell him I agree", TextCheck.WhyI)]
    [InlineData("by groceries", "Buy groceries", TextCheck.WhyBuy)]
    public void Simple_grammar_corrections(string typed, string corrected, string why)
    {
        var result = Check(typed);
        Assert.Equal(corrected, result.Apply());
        Assert.Contains(result.Issues, i => i.Kind == IssueKind.Grammar && i.Why == why);
    }

    [Theory]
    [InlineData("By Friday send the report")]
    [InlineData("by friday send the report", "By friday send the report")]
    [InlineData("By the end of the week call Rahul")]
    [InlineData("By hand deliver the papers")]
    [InlineData("He had had enough")]
    [InlineData("An EMI and a UPI payment")]
    public void Grammar_rules_leave_these_alone(string typed, string? corrected = null)
    {
        var result = Check(typed, "Rahul");
        Assert.Equal(corrected ?? typed, result.Apply());
        Assert.DoesNotContain(result.Issues, i => i.Why == TextCheck.WhyBuy || i.Why == TextCheck.WhyTwice);
    }

    [Fact]
    public void A_short_word_with_several_close_words_gets_no_guess()
    {
        Assert.Null(TextCheck.Suggest("dmart"));
        Assert.Null(TextCheck.Suggest("xyzzy"));
        Assert.Equal("tomorrow", TextCheck.Suggest("tomorow"));
        Assert.Equal("receive", TextCheck.Suggest("recieve"));
        Assert.Equal("address", TextCheck.Suggest("adress"));
        Assert.Equal("groceries", TextCheck.Suggest("grocries"));
    }

    [Fact]
    public void Settings_switch_each_part_of_the_check()
    {
        const string text = "by milk from dmart tomorow";
        Assert.DoesNotContain(TextCheck.Check(text, null, new CheckOptions(Spelling: false)).Issues, i => i.Kind != IssueKind.Grammar);
        Assert.DoesNotContain(TextCheck.Check(text, null, new CheckOptions(Grammar: false)).Issues, i => i.Kind == IssueKind.Grammar);
        Assert.Equal("by milk from dmart tomorrow", TextCheck.Check(text, null, new CheckOptions(Grammar: false)).Apply());
        Assert.DoesNotContain(TextCheck.Check(text, null, new CheckOptions(Unknown: false)).Issues, i => i.Kind == IssueKind.Unknown);
    }

    [Fact]
    public void The_check_runs_only_where_it_is_switched_on()
    {
        var on = new AppSettings();
        Assert.Equal(CheckModes.Ask, on.AddCheck);
        Assert.Equal(TypingMarkModes.Mark, on.TypingMarks);
        Assert.NotNull(TextCheckRules.ForAdd("by milk", on, Designs.Fluent, placeOn: true));
        Assert.Null(TextCheckRules.ForAdd("Buy milk", on, Designs.Fluent, placeOn: true));                // nothing found
        Assert.Null(TextCheckRules.ForAdd("by milk", on, Designs.Fluent, placeOn: false));                // this place is off
        Assert.Null(TextCheckRules.ForAdd("by milk", on with { AddCheck = CheckModes.Off }, Designs.Fluent, true));
        Assert.Null(TextCheckRules.ForAdd("by milk", on with { CheckSpelling = false, CheckGrammar = false }, Designs.Fluent, true));
        foreach (var design in new[] { Designs.Board, Designs.Command, Designs.Hub })
            Assert.Null(TextCheckRules.ForAdd("by milk", on, design, true));                               // design A first
        // Correct and add at once: only what can be corrected counts; a word that is just unknown asks nothing.
        var auto = on with { AddCheck = CheckModes.Auto };
        Assert.Null(TextCheckRules.ForAdd("Visit dmart", auto, Designs.Fluent, true));
        Assert.Equal("Visit dmart tomorrow", TextCheckRules.ForAdd("Visit dmart tomorow", auto, Designs.Fluent, true)!.Apply());
        // "Leave it and do not ask": unknown words are not reported.
        Assert.Null(TextCheckRules.ForAdd("Visit dmart", on with { AskUnknownWords = false }, Designs.Fluent, true));
        Assert.Null(TextCheckRules.ForAdd("Visit dmart", on with { PersonalDictionary = new() { "dmart" } }, Designs.Fluent, true));
    }

    [Fact]
    public void Marks_while_typing_follow_their_own_switch()
    {
        var s = new AppSettings();
        Assert.Equal(2, TextCheckRules.Marks("Visit dmart tomorow", s, Designs.Fluent).Count);
        Assert.Empty(TextCheckRules.Marks("Visit dmart tomorow", s with { TypingMarks = TypingMarkModes.Off }, Designs.Fluent));
        Assert.Empty(TextCheckRules.Marks("Visit dmart tomorow", s, Designs.Board));
        // Marks stay on when the check at Add is off: they are separate choices.
        Assert.Equal(2, TextCheckRules.Marks("Visit dmart tomorow", s with { AddCheck = CheckModes.Off }, Designs.Fluent).Count);
    }

    [Fact]
    public void The_personal_dictionary_holds_single_words_once_in_order()
    {
        Assert.True(PersonalWords.IsValid("dmart"));
        Assert.True(PersonalWords.IsValid("follow-up"));
        Assert.True(PersonalWords.IsValid("O'Brien"));
        foreach (var bad in new[] { "", " ", "a", "two words", "abc123", "-dash", new string('x', 41) }) Assert.False(PersonalWords.IsValid(bad), bad);
        var words = PersonalWords.Add(PersonalWords.Add(PersonalWords.Add(null, " paneer "), "dmart"), "Paneer");
        Assert.Equal(new[] { "dmart", "paneer" }, words);
        Assert.Equal(words, PersonalWords.Add(words, "not valid"));
        Assert.True(PersonalWords.Has(words, "DMART"));
        Assert.Equal(new[] { "paneer" }, PersonalWords.Remove(words, "Dmart"));
        Assert.Empty(PersonalWords.Normalize(null));
    }

    [Fact]
    public void Setting_codes_are_repaired_when_damaged_and_the_added_message_counts_words()
    {
        Assert.Equal(CheckModes.Ask, CheckModes.Normalize(null));
        Assert.Equal(CheckModes.Ask, CheckModes.Normalize("nonsense"));
        Assert.Equal(CheckModes.Auto, CheckModes.Normalize(" auto "));
        Assert.Equal(CheckModes.Off, CheckModes.Normalize("off"));
        Assert.Equal(TypingMarkModes.Mark, TypingMarkModes.Normalize("nonsense"));
        Assert.Equal(TypingMarkModes.Off, TypingMarkModes.Normalize("off"));
        Assert.Equal("1 word corrected.", TextCheck.CorrectedNote(1));
        Assert.Equal("3 words corrected.", TextCheck.CorrectedNote(3));
    }
}
