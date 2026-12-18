using Remindly.App.Views;
using Remindly.Core;
using Remindly.Core.Sync;
using Remindly.Core.Updates;

namespace Remindly.App.Services;

/// <summary>Bind a spoken preference to the same value, profile and side effects used by Settings.</summary>
internal static class VoiceSettings
{
    public static VoicePlan? Resolve(string text, MainWindow window)
    {
        var words = VoicePreferences.Words(text);
        var state = AppState.Current;
        var (key, value) = VoicePreferences.Split(words);
        if (words is "add profile" or "add a profile" or "create a profile" or "create profile")
            return Profiles.CanAdd(ProfileHub.List) ? new VoicePlan("Open Add profile", () =>
            {
                if (!Profiles.CanAdd(ProfileHub.List)) return null;
                ProfileUi.OpenAdd();
                // The editor has its own Create and Cancel actions. A confirmed account change is never replayed.
                return () => true;
            }) : VoicePlan.Error("Remove a profile before adding another.");
        if (words is "sign out" or "sign out of google" or "log out" or "sign out of google on this pc")
            return SignOut();
        if (words is "check for updates" or "check for an update" or "check for update" or "check now")
            return App.Updates is { Busy: false } updates
                ? new VoicePlan("Check GitHub for updates", updates.CheckByVoice)
                : VoicePlan.Error("The updater is busy or unavailable.");
        if (words == "resume updates") return ResumeUpdates();
        if (words is "update or downgrade" or "open update or downgrade" or "open version history")
            return ChooseVersion(new(false, null), window);
        if (VoiceVersion.Parse(text) is { } version) return ChooseVersion(version, window);
        if (VoiceWord.Parse(text) is { } word) return Word(word);
        if (key is "automatic two way sync on this pc" or "automatic two way sync" or "cloud sync" or "sync" or "automatic sync")
            return Sync(value, window);
        if (key is "sign in browser" or "login browser") return Browser(value, window);
        if (ProfileSetting(words, key, value) is { } profile) return profile;

        var change = VoicePreferences.Parse(text, state.Settings, TextLook.InstalledFonts);
        if (change == null) return null;
        if (change.Problem != null) return VoicePlan.Error(change.Problem);
        bool Set(Func<AppSettings, AppSettings?> transition)
        {
            var current = state.Settings;
            var next = transition(current);
            if (next == null) return false;
            if (next.Design != current.Design)
            {
                window.ChooseDesign(next.Design);
                return true;
            }
            state.UpdateSettingsQuiet(_ => next);
            if (next.UpdateBeta != current.UpdateBeta) App.Updates?.ResetChannel();
            if (change.Restyle) window.Restyle();
            else (window.Page.Content as IPage)?.Refresh();
            return true;
        }
        return new(change.Summary, () => Set(change.Apply) ? () => Set(change.Undo) : null);
    }

    private static VoicePlan SignOut()
    {
        if (App.Cloud is not { SignedIn: true } cloud || cloud.Auth?.Uid is not { Length: > 0 } uid)
            return VoicePlan.Error("No Google account is signed in.");
        var profile = ProfileHub.Id;
        bool SameAccount() => App.Cloud == cloud && ProfileHub.Id == profile && cloud.SignedIn && cloud.Auth?.Uid == uid;
        return new("Sign out of Google on this PC", () =>
        {
            if (!SameAccount()) return null;
            if (Ui.Confirm("Sign out of Google on this PC? Your local Remindly data and backups will be kept."))
            {
                if (!SameAccount()) return null;
                cloud.SignOut();
            }
            return () => true;
        }, Held: true);
    }

    private static VoicePlan ChooseVersion(VoiceVersion request, MainWindow window)
    {
        if (App.Updates is not { Busy: false } updates) return VoicePlan.Error("The updater is busy or unavailable.");
        var profile = ProfileHub.Id;
        var owner = App.Cloud?.Auth?.Uid;
        var linked = AppState.Current.Settings.CloudLinkedUid;
        var beta = AppState.Current.Settings.UpdateBeta;
        var current = UpdateService.CurrentDisplayVersion;
        string summary = "Open Update or downgrade";
        if (request.Version is { } target)
        {
            if (UpdateLogic.IsBetaVersion(target) && !beta)
                return VoicePlan.Error("Enable Include beta updates before requesting a beta by voice.");
            int direction = UpdateLogic.CompareVersions(target, current);
            if (direction == 0 || request.Older != (direction < 0))
                return VoicePlan.Error("Choose a newer version to update or an older version to downgrade.");
            summary = $"Select v{target} in Update or downgrade";
        }
        bool Valid() => window.IsVisible && App.Updates == updates && !updates.Busy &&
            UpdateService.CurrentDisplayVersion == current && AppState.Current.Settings.UpdateBeta == beta &&
            ProfileHub.Id == profile && App.Cloud?.Auth?.Uid == owner && AppState.Current.Settings.CloudLinkedUid == linked;
        return new(summary, () =>
        {
            if (!Valid()) return null;
            // Like the update banner, enter the picker. The user still chooses Install there.
            _ = SettingsView.ShowVersionPickerAsync(window, request, Valid);
            return () => true;
        }, Held: true);
    }

    private static VoicePlan ResumeUpdates()
    {
        var s = AppState.Current.Settings;
        var pin = s.UpdatePinnedVersion;
        var pausedFor = s.UpdateAutoCheckPausedFor;
        if (App.Updates is not { Busy: false } updates || !UpdateLogic.ChecksPaused(pin, s.UpdateAutoCheck) ||
            s.UpdatePendingPinnedVersion != null) return VoicePlan.Error("Updates are not paused or an install is in progress.");
        return new("Resume automatic update checks", () =>
        {
            var state = AppState.Current;
            if (updates.Busy || state.Settings.UpdatePinnedVersion != pin || state.Settings.UpdateAutoCheck ||
                state.Settings.UpdatePendingPinnedVersion != null || state.Settings.UpdateAutoCheckPausedFor != pausedFor) return null;
            updates.ClearVersionPin(resumeAutoCheck: true);
            return () =>
            {
                if (updates.Busy || !state.Settings.UpdateAutoCheck || state.Settings.UpdatePinnedVersion != null ||
                    state.Settings.UpdatePendingPinnedVersion != null || state.Settings.UpdateAutoCheckPausedFor != null) return false;
                state.UpdateSettings(x => x with { UpdateAutoCheck = false, UpdatePinnedVersion = pin, UpdateAutoCheckPausedFor = pausedFor });
                return true;
            };
        });
    }

    private static VoicePlan Word(VoiceWord word)
    {
        var state = AppState.Current;
        var before = word.Find(state.Settings.PersonalDictionary);
        if (!PersonalDictionary.Valid(word.Text)) return VoicePlan.Error("Choose a single word for your dictionary.");
        if (word.Remove != (before is { Removed: false }))
            return VoicePlan.Error(word.Remove ? "The word isn’t in your dictionary." : "The word is already in your dictionary.");
        bool Change(PersonalWord? expected, string spelling, bool remove, bool undo = false)
        {
            var current = word.Find(state.Settings.PersonalDictionary);
            // A more recent voice undo re-stamps the same logical dictionary record.
            if (current != expected && !(undo && current != null && expected != null &&
                current.Word == expected.Word && current.Removed == expected.Removed)) return false;
            state.UpdateSettings(s => s with
            {
                PersonalDictionary = PersonalDictionary.Change(s.PersonalDictionary, spelling, remove, state.Now)
            });
            return word.Find(state.Settings.PersonalDictionary)?.Removed == remove;
        }
        return new(word.Remove ? $"Remove “{word.Text}” from the dictionary" : $"Add “{word.Text}” to the dictionary", () =>
        {
            if (!Change(before, word.Text, word.Remove)) return null;
            var applied = word.Find(state.Settings.PersonalDictionary);
            return () => Change(applied, before?.Word ?? word.Text, !word.Remove, undo: true);
        });
    }

    private static VoicePlan Sync(string value, MainWindow window)
    {
        if (value is not ("on" or "off")) return VoicePlan.Error("Say turn cloud sync on or off.");
        if (App.Cloud is not { Ready: true } cloud) return VoicePlan.Error("Cloud sync isn't configured.");
        var enabled = value == "on";
        var state = AppState.Current;
        var uid = cloud.Auth?.Uid;
        var linked = state.Settings.CloudLinkedUid;
        var setup = state.Settings.CloudSyncSetupComplete;
        if (state.Settings.CloudSyncEnabled == enabled) return VoicePlan.Error("Cloud sync is already " + value + ".");
        bool SameAccount() => App.Cloud == cloud && uid == cloud.Auth?.Uid && linked == state.Settings.CloudLinkedUid;
        bool Toggle(bool on)
        {
            if (!SameAccount() || state.Settings.CloudSyncEnabled == on || setup != state.Settings.CloudSyncSetupComplete) return false;
            if (on)
            {
                if (!setup || !cloud.LinkedToSignedIn) return false;
                cloud.Resume();
            }
            else cloud.Pause();
            return true;
        }
        if (enabled && (!setup || !cloud.LinkedToSignedIn))
            return new("Open account setup before enabling sync", () =>
            {
                if (!SameAccount()) return null;
                var page = window.SelectedTab;
                window.OpenAccountSetup();
                return () =>
                {
                    if (page == null || window.SelectedTab != window.SettingsTab) return false;
                    window.Go(page);
                    return true;
                };
            });
        return new("Turn cloud sync " + value, () => Toggle(enabled) ? () => Toggle(!enabled) : null);
    }

    private static VoicePlan Browser(string value, MainWindow window)
    {
        if (App.Cloud is not { Ready: true }) return VoicePlan.Error("Sign-in is not configured.");
        SignInBrowser? target = null;
        bool pick = value is "other" or "other program";
        if (!pick && value is not ("ask" or "ask every time"))
        {
            var matches = BrowserCatalog.Registered().Where(b =>
                value is "windows default" or "default" ? b.IsWindowsDefault :
                VoicePreferences.Words(b.Name) == value || VoicePreferences.Words(b.Name).EndsWith(" " + value, StringComparison.Ordinal)).ToList();
            if (matches.Count != 1) return VoicePlan.Error("Choose a single installed browser by name.");
            target = matches[0];
        }
        var previous = BrowserCatalog.Remembered();
        return new("Set sign-in browser to " + value, () =>
        {
            var next = pick ? BrowserCatalog.PickProgram(window) : target;
            if (!VoiceController.WithinDeadline || (pick && next == null) || BrowserCatalog.Remembered() != previous) return null;
            BrowserCatalog.Remember(next);
            (window.Page.Content as SettingsView)?.Refresh();
            var applied = BrowserCatalog.Remembered();
            if (next?.ExePath != applied?.ExePath) return null;
            return () =>
            {
                if (BrowserCatalog.Remembered() != applied) return false;
                BrowserCatalog.Remember(previous);
                (window.Page.Content as SettingsView)?.Refresh();
                return BrowserCatalog.Remembered() == previous;
            };
        });
    }

    // Use the profile service rather than editing the profile file. This also maintains the shared Windows Run entry.
    private static VoicePlan? ProfileSetting(string words, string key, string value)
    {
        string? name = null;
        string property;
        if (key == "start with windows" || key.StartsWith("start ", StringComparison.Ordinal) && key.EndsWith(" with windows", StringComparison.Ordinal))
        {
            if (value is not ("on" or "off")) return VoicePlan.Error("Say turn Start with Windows on or off.");
            property = "startup";
            if (key != "start with windows") name = key[6..^13];
        }
        else if (key is "default profile") { property = "default"; name = value; }
        else if (words.StartsWith("make ", StringComparison.Ordinal) && words.EndsWith(" the default profile", StringComparison.Ordinal))
        {
            name = words[5..^20];
            property = "default";
        }
        else if (key == "profile colour" || key.StartsWith("profile colour for ", StringComparison.Ordinal))
        {
            if (key != "profile colour") name = key[19..];
            property = "colour";
        }
        else return null;

        var matches = ProfileHub.List.Where(p => name is null or "this profile" ? p.Id == ProfileHub.Id : VoicePreferences.Words(p.Name) == name).ToList();
        if (matches.Count != 1) return VoicePlan.Error("Choose a single profile by name.");
        var profile = matches[0].Copy();
        var id = profile.Id;

        VoicePlan Set<T>(string summary, Func<Profile, T> read, T next, Func<T, ProfileChange> change)
        {
            var before = read(profile);
            if (EqualityComparer<T>.Default.Equals(before, next)) return VoicePlan.Error("This profile already has that setting.");
            bool Apply(T expected, T target)
            {
                ProfileHub.Refresh();
                if (Profiles.Find(ProfileHub.List, id) is not { } live || live.CreatedAt != profile.CreatedAt || live.Uid != profile.Uid ||
                    !EqualityComparer<T>.Default.Equals(read(live), expected)) return false;
                var result = change(target);
                if (!result.Ok) Ui.Info(result.Error ?? "The profile could not be changed.");
                return result.Ok;
            }
            return new(summary, () => Apply(before, next) ? () => Apply(next, before) : null);
        }

        if (property == "default")
            return Set($"Make {profile.Name} the default profile", _ => Profiles.DefaultOf(ProfileHub.List).Id, id, ProfileHub.SetDefault);
        if (property == "colour")
        {
            int index = Array.FindIndex(Profiles.PaletteNames, n => VoicePreferences.Words(n) == value);
            return index < 0 ? VoicePlan.Error("Choose " + string.Join(", ", Profiles.PaletteNames) + ".")
                : Set($"Set {profile.Name} profile colour to {value}", p => p.Colour, Profiles.Palette[index], colour => ProfileHub.SetColour(id, colour));
        }
        return Set($"Start {profile.Name} with Windows · {value}", p => p.StartWithWindows, value == "on", on =>
        {
            var result = ProfileHub.SetStartWithWindows(id, on);
            if (result.Ok && id == ProfileHub.Id) AppState.Current.UpdateSettingsQuiet(s => s with { StartWithWindows = on });
            return result;
        });
    }
}
