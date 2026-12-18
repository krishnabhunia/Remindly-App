using Remindly.Core.Info;
using Xunit;

namespace Remindly.Core.Tests;

public class ArchivedChangelogTests
{
    [Theory]
    [InlineData("2.42.0-beta001", "2.42.0")]
    [InlineData("2.41.0", "2.41.0")]
    [InlineData("2.18.0-beta001", "2.18.0")]
    public void Both_current_and_archived_release_notes_are_available_offline(string build, string expected)
    {
        var notes = InfoResources.WhatsNew(build);
        Assert.NotNull(notes);
        Assert.Equal(expected, notes.Version);
        Assert.False(string.IsNullOrWhiteSpace(notes.Body));
    }
}
