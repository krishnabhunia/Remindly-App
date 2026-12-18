using Remindly.Core.Updates;
using Xunit;

namespace Remindly.Core.Tests;

public class VoiceSettingsTests
{
    [Theory]
    [InlineData("Put buttons on the right", "ButtonsSide", "RIGHT")]
    [InlineData("Set voice undo to 15 seconds", "VoiceUndoSeconds", "15")]
    [InlineData("Set voice undo time to forty five seconds", "VoiceUndoSeconds", "45")]
    [InlineData("Turn off coloured text", "ColouredText", "False")]
    [InlineData("Turn colored text off", "ColouredText", "False")]
    [InlineData("Disable close to tray", "CloseToTray", "False")]
    [InlineData("Turn close to tray off", "CloseToTray", "False")]
    [InlineData("Turn list name on top on", "TaskShareHeading", "True")]
    [InlineData("Switch design to Day Board", "Design", "BOARD")]
    [InlineData("Set theme to C", "Design", "COMMAND")]
    [InlineData("Set action icons to on hover", "ActionIcons", "ON_HOVER")]
    [InlineData("Set text scale to 115%", "TextScale", "115")]
    [InlineData("Turn off show the day a task was added", "ShowAddedDay", "False")]
    [InlineData("Set default sort for lists to progress", "DefaultListSort", "PROGRESS")]
    [InlineData("Set default task sort to priority", "DefaultTaskSort", "PRIORITY")]
    [InlineData("Enable include bought items", "ShareIncludeDone", "True")]
    [InlineData("Disable quantity and type", "ShareIncludeQty", "False")]
    [InlineData("Disable urgent tag", "ShareUrgentTag", "False")]
    [InlineData("Disable bought tag", "ShareBoughtTag", "False")]
    [InlineData("Set text after the list name to colon", "ShareHeadingSuffix", ":")]
    [InlineData("Disable show status after each task", "TaskShareStatus", "False")]
    [InlineData("Turn on list name on top", "TaskShareHeading", "True")]
    [InlineData("Turn on number the lines", "TaskShareNumbers", "True")]
    [InlineData("Set popup layout to row", "PopupLayout", "ROW")]
    [InlineData("Turn off startup popups", "StartupPopups", "False")]
    [InlineData("Set startup mode to each popup", "StartupPopupMode", "EACH")]
    [InlineData("Set wait after sign-in to five minutes", "StartupDelayMinutes", "5")]
    [InlineData("Turn auto update off", "UpdateAutoCheck", "False")]
    [InlineData("Switch on include beta updates", "UpdateBeta", "True")]
    [InlineData("Disable voice commands", "VoiceEnabled", "False")]
    [InlineData("Set voice popup to top right", "VoiceCorner", "tr")]
    [InlineData("Turn off correct spelling", "CorrectSpelling", "False")]
    [InlineData("Turn off fix simple grammar", "CorrectGrammar", "False")]
    public void SetAndUndoOnlyTheIntendedField(string text, string field, string expected)
    {
        var start = new AppSettings();
        var change = VoicePreferences.Parse(text, start);
        Assert.NotNull(change);
        Assert.Null(change.Problem);
        var changed = change.Apply(start);
        Assert.NotNull(changed);
        Assert.Equal(expected, typeof(AppSettings).GetProperty(field)!.GetValue(changed)?.ToString());
        Assert.Equal(start with { UpdateLastCheck = 99 }, change.Undo(changed with { UpdateLastCheck = 99 }));
        Assert.Null(change.Apply(changed));
        Assert.Null(change.Undo(start));
    }

    [Theory]
    [InlineData("Set voice undo to five minutes")]
    [InlineData("Set startup delay to 5 seconds")]
    [InlineData("Set text scale to 115 pixels")]
    [InlineData("Set size for task names to 16%")]
    [InlineData("Set max popups to five seconds")]
    [InlineData("Set voice undo to 5 minutes seconds")]
    public void MismatchedUnitsNeverApply(string spoken)
    {
        var start = new AppSettings { StartupPopupMode = StartupAlerts.Each };
        var change = VoicePreferences.Parse(spoken, start)!;
        Assert.NotNull(change.Problem);
        Assert.Null(change.Apply(start));
    }

    [Theory]
    [InlineData("Set voice undo to fifteen", "Set voice undo to 15 seconds")]
    [InlineData("Set undo timer to 45s", "Set undo timer to 45 seconds")]
    [InlineData("Set startup delay to five", "Set startup delay to 5 minutes")]
    [InlineData("Set startup delay to right away", "Set startup delay to Right away")]
    [InlineData("Set max popups to one", "Set max popups to 1 popup")]
    [InlineData("Set max popups to five popups", "Set max popups to 5 popups")]
    [InlineData("Set text scale to one hundred fifteen percent", "Set text scale to 115%")]
    [InlineData("Set size for task names to 16px", "Set size for task names to 16 pixels")]
    public void NumericSummariesShowTheAppliedUnits(string spoken, string expected)
    {
        var start = new AppSettings { StartupPopupMode = StartupAlerts.Each };
        var change = VoicePreferences.Parse(spoken, start)!;
        Assert.Null(change.Problem);
        Assert.Equal(expected, change.Summary);
        Assert.NotNull(change.Apply(start));
    }

    [Fact]
    public void RestrictUnavailableChoicesAndCheckAgainBeforeApplying()
    {
        var each = new AppSettings { StartupPopupMode = StartupAlerts.Each };
        var change = VoicePreferences.Parse("Set max popups to five", each)!;
        Assert.Equal(5, change.Apply(each)!.StartupMaxPopups);
        Assert.Null(change.Apply(each with { StartupPopups = false }));
        Assert.NotNull(VoicePreferences.Parse("Set max popups to five", new())!.Problem);
        Assert.NotNull(VoicePreferences.Parse("Set undo time to 4 seconds", new())!.Problem);
        Assert.NotNull(VoicePreferences.Parse("Set undo time to -5 seconds", new())!.Problem);
        Assert.NotNull(VoicePreferences.Parse("Set snooze length to 5 minutes", new())!.Problem);
        Assert.NotNull(VoicePreferences.Parse("Put buttons on the right", new() { Design = Designs.Board })!.Problem);
        Assert.Null(VoicePreferences.Parse("Add turn off auto update to Work", new()));
        Assert.Null(VoicePreferences.Parse("Move Buy milk to Home", new()));
    }

    [Fact]
    public void TextStyleUndoPreservesOtherChangesToSamePart()
    {
        foreach (var part in TextStyleRules.Parts)
        {
            var label = part.Label.Split(" (")[0];
            var a = new AppSettings();
            var size = VoicePreferences.Parse($"Set size for {label} to sixteen", a)!;
            var b = size.Apply(a)!;
            var c = VoicePreferences.Parse($"Set {label} colour to teal", b)!.Apply(b)!;
            var d = VoicePreferences.Parse($"Set {label} font to Arial", c, () => ["Arial"])!.Apply(c)!;
            var e = VoicePreferences.Parse($"Turn on bold for {label}", d)!.Apply(d)!;
            Assert.Equal(16, e.TextStyles[part.Code].Size);
            Assert.Equal(new TextStyle { Font = "Arial", Colour = "TEAL", Bold = true }, size.Undo(e)!.TextStyles[part.Code]);
            var otherSize = VoicePreferences.Parse($"Set size for {label} to 18", e)!.Apply(e)!;
            Assert.Null(size.Undo(otherSize));
        }
    }

    [Fact]
    public void ExactVersionSelectionDoesNotSubstituteLatestOrChangeDirection()
    {
        var current = "2.43.0";
        var target = UpdateLogic.ReleaseFromTag("v2.40.2")!;
        var beta = UpdateLogic.ReleaseFromTag("v2.45.0-beta007")!;
        var catalog = new[] { target, beta, UpdateLogic.ReleaseFromTag("v2.44.0")! };
        var older = VoiceVersion.Parse("Downgrade to 2.40.2.")!;
        Assert.Equal(older, VoiceVersion.Parse("Downgrade to two point forty point two"));
        Assert.Same(target, older.Exact(catalog, current, false));
        Assert.Null(older.Exact(catalog, "2.40.1", false));
        Assert.Null(older.Exact(catalog, "2.40.2", false));
        Assert.Null(older.Exact([target with { Assets = [] }], current, false));
        Assert.Null(VoiceVersion.Parse("Update to 2.43.1")!.Exact(catalog, current, true));
        var preview = VoiceVersion.Parse("Update to 2 point 45 point 0 beta 7")!;
        Assert.Same(beta, preview.Exact(catalog, current, true));
        Assert.Null(preview.Exact(catalog, current, false));
        Assert.Null(VoiceVersion.Parse("Update Pay rent to Friday"));
        Assert.Null(VoiceVersion.Parse("Update to 2.43.1 and sign out"));
    }

    [Fact]
    public void DictionaryIsOptInForExactlyOneWord()
    {
        var add = VoiceWord.Parse("Add Zuno to my personal dictionary.")!;
        Assert.False(add.Remove);
        Assert.Equal("Zuno", add.Text);
        var words = PersonalDictionary.Change([], add.Text, false, 100);
        var remove = VoiceWord.Parse("Remove the word zuno from dictionary")!;
        Assert.True(remove.Remove);
        Assert.Equal("Zuno", remove.Find(words)!.Word);
        Assert.Null(VoiceWord.Parse("Add Zuno to Home"));
        Assert.False(PersonalDictionary.Valid(VoiceWord.Parse("Add two words to dictionary")!.Text));
    }
}
