using System.Text.Json;
using System.Text.Json.Nodes;
using Remindly.Core.Sync;
using Xunit;

namespace Remindly.Core.Tests;

public class TypingTests
{
    private static string Fix(string text, AppSettings? settings = null) =>
        TextCorrections.Apply(text, TextCorrections.Review(text, settings ?? new()));

    [Fact]
    public void Restore_one_correction_preserves_every_other_edit_and_original_case()
    {
        const string spoken = "Recieve teh order for a apple tomorrow, Zuno.";
        var edits = TextCorrections.Review(spoken, new(), word => word == "Zuno" ? [] : null);
        Assert.Equal("Receive the order for an apple tomorrow, Zuno.", TextCorrections.Apply(spoken, edits));
        Assert.Equal("Zuno", Assert.Single(edits, e => e.Replacement == null).Original);
        edits.RemoveAll(e => e.Original == "teh");
        Assert.Equal("Receive teh order for an apple tomorrow, Zuno.", TextCorrections.Apply(spoken, edits));
    }

    [Fact]
    public void Grammar_and_spelling_are_independent_and_review_ignores_completed_words()
    {
        Assert.Equal("They are at teh office", Fix("They is at teh office", new() { CorrectSpelling = false }));
        Assert.Equal("They is at the office", Fix("They is at teh office", new() { CorrectGrammar = false }));
        Assert.Equal("They are here", Fix("They is here"));
        Assert.Equal("A university", Fix("A university"));
        Assert.Equal("An hour", Fix("A hour"));
        Assert.Equal("An apple", Fix("A apple"));
        Assert.Equal("A banana", Fix("An banana"));
        Assert.Equal("They is at teh office", Fix("They is at teh office",
            new() { CorrectSpelling = false, CorrectGrammar = false }));
        const string text = "teh word teh ";
        Assert.Equal("teh word the ", TextCorrections.Apply(text, TextCorrections.Review(text, new(), completedFrom: 11)));
    }

    [Fact]
    public void Dictionary_protects_case_variants_and_normalized_words_even_in_grammar_rules()
    {
        var settings = new AppSettings { PersonalDictionary = [new("Teh", 1), new("apple", 2), new("café", 3)] };
        var edits = TextCorrections.Review("teh Teh a apple cafe\u0301", settings, _ => []);
        Assert.Empty(edits);
        settings = settings with { PersonalDictionary = PersonalDictionary.Change(settings.PersonalDictionary, "teh", true, 4) };
        Assert.Equal("the", Fix("teh", settings));
    }

    [Theory]
    [InlineData("cabbagee", "cabbage", "cabbage")]
    [InlineData("seocnd", "second", "second")]
    [InlineData("Seocnd", "Second", "Seocnd")]
    [InlineData("porter", "worker", "porter")]
    public void Only_clear_offline_spelling_suggestions_are_applied(string word, string suggestion, string expected)
    {
        Assert.Equal(expected, TextCorrections.Apply(word, TextCorrections.Review(word, new(), _ => [suggestion])));
        Assert.Null(Assert.Single(TextCorrections.Review(word, new(), _ => [suggestion, "another"])).Replacement);
    }

    [Theory]
    [InlineData("https://teh.example/address")]
    [InlineData("teh@example.com")]
    [InlineData("TEH")]
    [InlineData("xTEH42")]
    [InlineData("teh-123")]
    [InlineData("#teh")]
    [InlineData(@"C:\docs\teh.doc")]
    public void Never_rewrite_codes_or_send_non_words_for_spelling_checks(string data)
    {
        Assert.Empty(TextCorrections.Review(data, new(), _ => throw new InvalidOperationException()));
    }

    [Fact]
    public void Merge_is_commutative_and_deletions_win_ties_even_after_restore_or_a_clock_rollback()
    {
        var first = PersonalDictionary.Change([], "Abhi", false, 2000);
        var removed = PersonalDictionary.Change(first, "ABHI", true, 100);
        Assert.Equal(2001, Assert.Single(removed).UpdatedAt);
        var phone = new[] { new PersonalWord("Abhi", 2001), new("Sinhagad", 100) };
        var merged = PersonalDictionary.Merge(removed, phone);
        Assert.Equal(merged, PersonalDictionary.Merge(phone, removed));
        Assert.True(merged[0].Removed);
        Assert.Equal(2, merged.Count);
        Assert.Equal(merged, PersonalDictionary.Merge(merged, first));
        Assert.False(PersonalDictionary.Change(merged, "Abhi", false, 110)[0].Removed);
        Assert.Empty(PersonalDictionary.Merge([new("raw transcript", 1), new("123", 1), new("word", 0)]));
        Assert.Empty(PersonalDictionary.Change([], "two words", false, 1));
    }

    [Fact]
    public void Sync_patches_only_explicit_words_and_keeps_android_fields_and_tombstones()
    {
        var local = new AppSettings { CorrectSpelling = false, CorrectGrammar = false,
            PersonalDictionary = [new("Khadki", 1), new("Teh", 12, true)] };
        var cloud = new CloudDocument("app", """
            {"settingsUpdatedAt":500,"phoneSetting":"preserve","personalDictionary":[
              {"word":"teh","updatedAt":10,"removed":false},{"word":"Pune","updatedAt":19,"removed":false}]}
            """, 500, CloudWire.Schema);
        var plan = CloudListSettings.Reconcile(cloud, local, 200);
        var upload = Assert.IsType<CloudDocument>(plan.Upload);
        Assert.Equal(501, upload.UpdatedAt);
        var outgoing = JsonNode.Parse(upload.Json)!;
        Assert.Equal("preserve", outgoing["phoneSetting"]!.GetValue<string>());
        Assert.Null(outgoing["correctSpelling"]);
        Assert.Null(outgoing["correctGrammar"]);
        var words = outgoing["personalDictionary"]!.Deserialize<List<PersonalWord>>(Json.Options)!;
        Assert.Equal(3, words.Count);
        Assert.True(words.Single(x => x.Word == "Teh").Removed);
        var desktop = new RemindlyData { Settings = local };
        DataStore.MergeInto(desktop, new() { Settings = plan.Incoming }, 600, fromAccountSync: true);
        Assert.Equal(words, desktop.Settings.PersonalDictionary);
        Assert.False(desktop.Settings.CorrectSpelling);
        Assert.False(desktop.Settings.CorrectGrammar);
        Assert.Null(CloudListSettings.Reconcile(upload, desktop.Settings, 800).Upload);
        var waiting = CloudListSettings.Reconcile(null, local, 900);
        Assert.Null(waiting.Upload);
        DataStore.MergeInto(desktop, new() { Settings = waiting.Incoming }, 900, fromAccountSync: true);
        Assert.Equal(words, desktop.Settings.PersonalDictionary);
    }

    [Fact]
    public void Dictionary_only_profiles_use_the_existing_login_gate_and_cannot_leak_to_a_different_account()
    {
        var data = new RemindlyData { Settings = new() { PersonalDictionary = [new("Zuno", 10, true)] } };
        Assert.True(LoginCheck.HasData(data));
        Assert.Equal(DeviceData.Unlinked, LoginCheck.Classify(data, null, "new"));
        var cleared = LoginCheck.Cleared(data);
        Assert.Empty(cleared.Settings.PersonalDictionary);
        data.Settings = data.Settings with { CloudLinkedUid = "A" };
        cleared.Settings = cleared.Settings with { CloudLinkedUid = "B" };
        DataStore.MergeInto(cleared, data, 150);
        Assert.Empty(cleared.Settings.PersonalDictionary);
    }

    [Fact]
    public void Dictionary_backups_require_the_same_linked_owner_and_ignore_unowned_android_words()
    {
        var incoming = Json.Deserialize("""
            {"items":[],"personalDictionary":[{"word":"Zuno","updatedAt":9}],
             "settings":{"personalDictionary":[{"word":"Teh","updatedAt":10}]}}
            """)!;
        var desktop = new RemindlyData();
        DataStore.MergeInto(desktop, incoming, 50);
        Assert.Empty(desktop.Settings.PersonalDictionary);
        desktop.Settings = desktop.Settings with { CloudLinkedUid = "A" };
        DataStore.MergeInto(desktop, incoming, 51);
        Assert.Empty(desktop.Settings.PersonalDictionary);
        incoming.Settings = incoming.Settings with { CloudLinkedUid = "A" };
        DataStore.MergeInto(desktop, incoming, 52);
        Assert.Equal("Teh", Assert.Single(desktop.Settings.PersonalDictionary).Word);
        Assert.Equal(desktop.Settings.PersonalDictionary, Json.Deserialize(Json.Serialize(desktop))!.Settings.PersonalDictionary);
    }
}
