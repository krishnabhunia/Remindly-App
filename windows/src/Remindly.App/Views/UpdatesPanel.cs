using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Remindly.App.Services;
using Remindly.Core;
using Remindly.Core.Updates;

namespace Remindly.App.Views;

/// <summary>
/// The update controls: Auto update, beta updates, Check for updates, the Update or downgrade window and the
/// release notes. One set of controls for two places: the About page in design A (round 3, step 5) and
/// Settings → Updates in designs B, C and D.
/// </summary>
public sealed class UpdatesPanel : StackPanel
{
    private readonly TextBlock _updateStatus = Ui.Sub("");
    private readonly TextBlock _updateTimes = Ui.Sub("");
    private readonly ProgressBar _updateProgress = new() { Height = 6, Maximum = 100, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _installBtn;
    private readonly Button _checkBtn;

    public UpdatesPanel()
    {
        _checkBtn = WorkspaceUi.Identify(Ui.Primary("Check for updates", async () =>
        {
            if (App.Updates == null) return;
            await App.Updates.CheckNowAsync(interactive: true);
            RefreshUpdates();
        }), "updates-check", "Check for updates");
        // One button and one window for updating and downgrading (design UD2, 12 Dec 2026).
        _installBtn = WorkspaceUi.Identify(Ui.Btn("Update or downgrade…", async () =>
        {
            await OpenVersionPickerAsync();
            RefreshUpdates();
        }), "updates-choose-version", "Update or downgrade");
        // Only while shown: a design switch replaces the page, and the old one must not keep listening.
        Loaded += (_, _) => { if (App.Updates != null) App.Updates.Changed += OnUpdatesChanged; };
        Unloaded += (_, _) => { if (App.Updates != null) App.Updates.Changed -= OnUpdatesChanged; };
    }

    /// <summary>Draws the controls again from the settings. <paramref name="heading"/> adds the "Updates" title (Settings).</summary>
    public void Rebuild(bool heading)
    {
        var state = AppState.Current;
        var s = state.Settings;
        Children.Clear();
        if (heading)
        {
            Children.Add(Ui.Text("Updates", 16, FontWeights.SemiBold));
            var hint = Ui.Sub($"Remindly for Windows {UpdateService.CurrentDisplayVersion} · {InstallInfo.ModeLabel}");
            hint.Margin = new Thickness(0, 2, 0, 8);
            Children.Add(hint);
        }
        // Buttons first and on the left, then what they report, then the two switches.
        var buttons = new WrapPanel();
        foreach (var b in new Button[]
                 {
                     _checkBtn, _installBtn,
                     WorkspaceUi.Identify(Ui.Btn("Release notes", async () => await ShowInstalledReleaseNotesAsync(), "What's new and what is implemented in this version"), "updates-release-notes", "Release notes"),
                     WorkspaceUi.Identify(Ui.Btn("Releases page", () => InstallInfo.OpenUrl(UpdateLogic.ReleasesUrl)), "updates-releases-page", "Releases page"),
                 })
        {
            (b.Parent as Panel)?.Children.Remove(b);
            b.Margin = new Thickness(0, 0, 8, 6);
            buttons.Children.Add(b);
        }
        Children.Add(buttons);
        Children.Add(_updateTimes);
        Children.Add(_updateProgress);
        Children.Add(_updateStatus);
        Children.Add(WorkspaceUi.Identify(Ui.Setting("Auto update", s.UpdateAutoCheck, on =>
        {
            state.UpdateSettingsQuiet(x => x with { UpdateAutoCheck = on });
            RefreshUpdates();
        }, "Checks GitHub at startup and daily, then notifies you. An update is never installed until you choose its exact version."), "updates-auto", "Auto update"));
        Children.Add(WorkspaceUi.Identify(Ui.Setting("Include beta updates", s.UpdateBeta, on =>
        {
            state.UpdateSettingsQuiet(x => x with { UpdateBeta = on });
            App.Updates?.ResetChannel();
            RefreshUpdates();
        }, "Optional previews. Stable releases remain the default."), "updates-beta", "Include beta updates"));
        RefreshUpdates();
    }

    private void OnUpdatesChanged() => Dispatcher.BeginInvoke(RefreshUpdates);

    private void RefreshUpdates()
    {
        var u = App.Updates;
        var s = AppState.Current.Settings;
        var last = s.UpdateLastCheck > 0 ? Clock.ToLocal(s.UpdateLastCheck).ToString("ddd dd MMM, HH:mm", CultureInfo.InvariantCulture) : "never";
        var next = u != null && s.UpdateAutoCheck ? u.NextAutoCheck.ToString("ddd dd MMM", CultureInfo.InvariantCulture) : "—";
        _updateTimes.Text = s.UpdateAutoCheck ? $"Last check: {last} · next automatic check: {next}" : $"Last check: {last} · automatic checks are off";
        _updateStatus.Text = u?.Status ?? "";
        _checkBtn.IsEnabled = u is { Busy: false };
        _installBtn.Visibility = Visibility.Visible;
        _installBtn.Content = "Update or downgrade…";
        _installBtn.IsEnabled = u is { Busy: false };
        _updateProgress.Visibility = u is { Progress: >= 0 } ? Visibility.Visible : Visibility.Collapsed;
        _updateProgress.Value = Math.Max(0, u?.Progress ?? 0);
    }

    /// <summary>The Update or downgrade window (design UD2); it opens over the window this panel is in.</summary>
    public Task OpenVersionPickerAsync() => SettingsView.ShowVersionPickerAsync(Window.GetWindow(this));

    private async Task ShowInstalledReleaseNotesAsync()
    {
        var version = UpdateService.CurrentDisplayVersion;
        IReadOnlyList<ReleaseInfo> releases = [];
        try { if (App.Updates is { } updater) releases = await updater.ListVersionsAsync(CancellationToken.None); }
        catch { /* The 2.16.0 implementation catalog also works offline. */ }
        var installed = releases.FirstOrDefault(r =>
            string.Equals(r.DisplayVersion, version, StringComparison.OrdinalIgnoreCase));
        installed ??= new ReleaseInfo(UpdateLogic.ParseVersion(version) ?? new Version(0, 0, 0),
            "v" + version, "Remindly " + version, UpdateLogic.ReleasesUrl, null,
            version.Contains("-beta", StringComparison.OrdinalIgnoreCase), []);
        ReleaseNotesWindow.Show(Window.GetWindow(this), installed);
    }
}
