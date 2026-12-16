using Remindly.Core;
using Remindly.Core.Updates;
using Xunit;

namespace Remindly.Core.Tests;

/// <summary>
/// Issue #12: a downgrade pauses automatic checks in an installed and in a portable copy, an ordinary update never
/// reads as "pinned", and a version change that does not arrive leaves the settings as they were.
/// </summary>
public class DowngradePauseTests
{
    private static AppSettings Arrive(AppSettings s, string current, string target) =>
        UpdateLogic.SettleVersionChange(UpdateLogic.StageVersionChange(s, current, target), installed: target);

    private static AppSettings Fail(AppSettings s, string current, string target) =>
        UpdateLogic.SettleVersionChange(UpdateLogic.StageVersionChange(s, current, target), installed: current);

    [Theory]
    [InlineData("2.41.0", "2.40.0", true)]
    [InlineData("2.41.0", "2.41.0-beta003", true)]       // a beta is older than its own release
    [InlineData("2.41.0-beta003", "2.41.0-beta002", true)]
    [InlineData("2.41.0", "2.41.0", false)]
    [InlineData("2.40.0", "2.41.0", false)]
    [InlineData("2.41.0-beta003", "2.41.0", false)]
    public void An_older_version_is_a_downgrade(string current, string target, bool expected) =>
        Assert.Equal(expected, UpdateLogic.IsDowngrade(current, target));

    [Fact]
    public void A_downgrade_switches_automatic_checks_off_before_the_older_copy_starts()
    {
        var staged = UpdateLogic.StageVersionChange(new AppSettings(), "2.41.0", "2.40.0");
        Assert.Equal("2.40.0", staged.UpdatePendingPinnedVersion);
        Assert.False(staged.UpdateAutoCheck);
        Assert.Equal("2.40.0", staged.UpdateAutoCheckPausedFor);
    }

    [Fact]
    public void A_downgrade_that_arrives_is_pinned_and_paused()
    {
        var s = Arrive(new AppSettings(), "2.41.0", "2.40.0");
        Assert.Equal("2.40.0", s.UpdatePinnedVersion);
        Assert.Null(s.UpdatePendingPinnedVersion);
        Assert.False(s.UpdateAutoCheck);
        Assert.True(UpdateLogic.ChecksPaused(s.UpdatePinnedVersion, s.UpdateAutoCheck));
    }

    [Fact]
    public void An_ordinary_update_keeps_automatic_checks_on_and_is_not_a_pause()
    {
        var s = Arrive(new AppSettings(), "2.40.0", "2.41.0");
        Assert.Equal("2.41.0", s.UpdatePinnedVersion);          // the chosen version is still recorded
        Assert.True(s.UpdateAutoCheck);
        Assert.Null(s.UpdateAutoCheckPausedFor);
        Assert.False(UpdateLogic.ChecksPaused(s.UpdatePinnedVersion, s.UpdateAutoCheck));
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("", false, false)]
    [InlineData("2.40.0", true, false)]
    [InlineData("2.40.0", false, true)]
    public void Updates_are_paused_only_with_a_chosen_version_and_automatic_checks_off(string? pin, bool autoCheck, bool expected) =>
        Assert.Equal(expected, UpdateLogic.ChecksPaused(pin, autoCheck));

    [Fact]
    public void A_downgrade_that_does_not_arrive_gets_its_automatic_checks_back()
    {
        var s = Fail(new AppSettings(), "2.41.0", "2.40.0");
        Assert.Null(s.UpdatePendingPinnedVersion);
        Assert.Null(s.UpdatePinnedVersion);
        Assert.True(s.UpdateAutoCheck);
        Assert.Null(s.UpdateAutoCheckPausedFor);
    }

    [Fact]
    public void A_failed_downgrade_leaves_checks_off_when_the_user_had_them_off()
    {
        var s = Fail(new AppSettings { UpdateAutoCheck = false }, "2.41.0", "2.40.0");
        Assert.False(s.UpdateAutoCheck);
        Assert.Null(s.UpdateAutoCheckPausedFor);
        Assert.Null(s.UpdatePendingPinnedVersion);
    }

    [Fact]
    public void A_failed_update_from_a_paused_copy_stays_paused()
    {
        var paused = Arrive(new AppSettings(), "2.41.0", "2.39.0");
        var s = Fail(paused, "2.39.0", "2.41.0");
        Assert.Equal("2.39.0", s.UpdatePinnedVersion);
        Assert.False(s.UpdateAutoCheck);
        Assert.Equal("2.39.0", s.UpdateAutoCheckPausedFor);
        Assert.True(UpdateLogic.ChecksPaused(s.UpdatePinnedVersion, s.UpdateAutoCheck));
    }

    [Fact]
    public void Cancelling_a_downgrade_that_could_not_start_puts_checks_back_on()
    {
        var staged = UpdateLogic.StageVersionChange(new AppSettings(), "2.41.0", "2.40.0");
        var s = UpdateLogic.CancelVersionChange(staged);
        Assert.Null(s.UpdatePendingPinnedVersion);
        Assert.True(s.UpdateAutoCheck);
        Assert.Null(s.UpdateAutoCheckPausedFor);
    }

    [Fact]
    public void A_pin_for_a_version_that_no_longer_runs_goes_with_its_own_pause()
    {
        var paused = Arrive(new AppSettings(), "2.41.0", "2.39.0");
        // Another version was installed by hand: 2.39.0 is not the running version any more.
        var s = UpdateLogic.SettleVersionChange(paused, installed: "2.41.0");
        Assert.Null(s.UpdatePinnedVersion);
        Assert.True(s.UpdateAutoCheck);
        Assert.Null(s.UpdateAutoCheckPausedFor);
    }

    [Fact]
    public void A_pin_that_goes_does_not_switch_on_checks_the_user_switched_off()
    {
        var chosen = Arrive(new AppSettings { UpdateAutoCheck = false }, "2.41.0", "2.39.0");
        var s = UpdateLogic.SettleVersionChange(chosen, installed: "2.41.0");
        Assert.Null(s.UpdatePinnedVersion);
        Assert.False(s.UpdateAutoCheck);
    }

    [Fact]
    public void A_start_with_nothing_chosen_changes_nothing()
    {
        var s = new AppSettings { UpdatePinnedVersion = "2.40.0", UpdateAutoCheck = false };
        Assert.Same(s, UpdateLogic.SettleVersionChange(s, installed: "2.40.0"));
        var plain = new AppSettings();
        Assert.Same(plain, UpdateLogic.SettleVersionChange(plain, installed: "2.40.0"));
    }

    [Fact]
    public void A_copy_paused_by_an_older_build_still_reads_as_paused()
    {
        // 2.40.0 and earlier switched checks off for a portable downgrade without remembering why.
        var s = new AppSettings { UpdatePinnedVersion = "2.38.0", UpdateAutoCheck = false };
        Assert.True(UpdateLogic.ChecksPaused(s.UpdatePinnedVersion, s.UpdateAutoCheck));
    }

    [Fact]
    public void The_first_profiles_file_remembers_the_pause_too()
    {
        var dir = Path.Combine(Path.GetTempPath(), "remindly-pause-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "remindly-data.json");
            DataStore.StageVersionChangeIn(file, "2.14.0", autoCheckOff: true);
            var staged = Json.Deserialize(File.ReadAllText(file))!.Settings;
            Assert.False(staged.UpdateAutoCheck);
            Assert.Equal("2.14.0", staged.UpdateAutoCheckPausedFor);
            // Setup failed and the newer build came back: its first start puts the checks back on.
            var settled = UpdateLogic.SettleVersionChange(staged, installed: "2.41.0");
            Assert.True(settled.UpdateAutoCheck);
            Assert.Null(settled.UpdatePendingPinnedVersion);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
