using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Remindly.App.Services;
using Remindly.Core;
using Remindly.Core.Sync;
using Remindly.Core.Updates;

namespace Remindly.App.Views;

/// <summary>
/// Settings, in tabs on top (2.39, option A): General · Appearance · Tasks &amp; lists · Alerts · Account &amp; sync.
/// Designs B, C and D also keep the Bin and About &amp; updates here, as two more tabs. The title and the tabs stay in
/// place while the open tab scrolls, and the page opens on the tab used last.
/// Design A (2.40, round 3 step 6): a search above the tabs finds a setting by its name or a related word, and the
/// tabs hold Buttons side, Coloured text, Text styles, the default sorts and Show the day a task was added.
/// </summary>
public sealed class SettingsView : Grid, IPage
{
    private readonly StackPanel _root = new() { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly WrapPanel _tabs = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Dictionary<string, StackPanel> _panels = new();
    private readonly UpdatesPanel _updates = new();
    private readonly BinPanel _bin = new(page: false);
    private Border? _profilesCard;
    private string _tab = "";       // the open tab; empty until the first Refresh reads the one used last
    private string _tabsFor = "";   // the tab codes the buttons were built for
    private bool _applying;

    // Design A (round 3, step 6). The search words are kept while Remindly runs: a change of text style or of the
    // buttons side rebuilds every page, and Settings must come back as it was (the open tab is in AppSettings).
    private static string _query = "";
    private static double? _restoreScroll;
    private static List<string>? _fonts;
    private readonly WorkspaceSearchBox _search = new() { Hint = SettingsSearch.Hint, Width = 380 };
    private readonly StackPanel _searchArea = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 4) };
    private readonly StackPanel _results = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _head = new() { MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _tabsLine = new();
    private Button _clear = null!;
    private bool _syncing;

    private bool Searching => Designs.TextStyles(Theme.Design) && SettingsSearch.HasWords(_query);

    /// <summary>Where a search result leads: the control's id on the page, by the id of its catalogue entry.</summary>
    private static readonly Dictionary<string, string> Anchors = new()
    {
        ["tray"] = "settings-close-to-tray", ["phone"] = "settings-phone",
        ["design"] = "settings-design", ["side"] = "settings-buttons-side", ["icons"] = "settings-action-icons", ["cards"] = "settings-card-layout",
        ["colour"] = "settings-coloured-text", ["scale"] = "settings-text-scale", ["textstyles"] = "settings-text-styles",
        ["pending"] = "settings-pending-list", ["addpending"] = "settings-add-to-pending", ["pendingdone"] = "settings-pending-done", ["listlevels"] = "settings-list-levels", ["pendingalarm"] = "settings-pending-alarm",
        ["added"] = "settings-show-added", ["sortlists"] = "settings-default-list-sort",
        ["sorttasks"] = "settings-default-task-sort", ["share"] = "settings-share", ["popup"] = "settings-popup-layout",
        ["popstart"] = "settings-startup-popups", ["google"] = "settings-account", ["cloud"] = "settings-cloud-sync",
        ["browser"] = "settings-signin-browser", ["profiles"] = "settings-profiles", ["backup"] = "settings-backup",
        ["addcheck"] = "settings-add-check", ["checkfor"] = "settings-check-for", ["unknownword"] = "settings-unknown-words",
        ["typingmarks"] = "settings-typing-marks", ["dictionary"] = "settings-dictionary",
    };

    public SettingsView()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var head = _head;
        head.Children.Add(Ui.H1("Settings"));
        BuildSearch();
        head.Children.Add(_searchArea);
        WorkspaceUi.Identify(_tabs, "settings-tabs", "Settings tabs");
        // The line under the tabs runs the width of the page, so the open tab's accent line sits on it.
        _tabsLine.BorderBrush = Ui.Res("BorderBrush");
        _tabsLine.BorderThickness = new Thickness(0, 0, 0, 1);
        _tabsLine.Margin = new Thickness(0, 4, 0, 0);
        _tabsLine.Child = _tabs;
        head.Children.Add(_tabsLine);
        Children.Add(head);
        _scroll.Content = _root;
        SetRow(_scroll, 1);
        Children.Add(_scroll);
        // Only while shown: a design switch replaces this page, and the old one must not keep listening.
        Loaded += (_, _) =>
        {
            if (App.Cloud != null) App.Cloud.Changed += OnCloudChanged;
            ProfileHub.Changed += OnProfilesChanged;
        };
        Unloaded += (_, _) =>
        {
            if (App.Cloud != null) App.Cloud.Changed -= OnCloudChanged;
            ProfileHub.Changed -= OnProfilesChanged;
        };
    }

    /// <summary>The open tab (a <see cref="SettingsTabs"/> code).</summary>
    public string CurrentTab => SettingsTabs.Normalize(_tab.Length > 0 ? _tab : AppState.Current.Settings.SettingsTab, Theme.Design);

    /// <summary>Opens a tab and remembers it, so Settings opens there next time. A tab this design lacks opens General.</summary>
    public void ShowTab(string code)
    {
        code = SettingsTabs.Normalize(code, Theme.Design);
        bool moved = code != _tab;
        _tab = code;
        if (_query.Length > 0) SetQuery("");   // opening a tab ends a search
        var state = AppState.Current;
        if (state.Settings.SettingsTab != code) state.UpdateSettingsQuiet(x => x with { SettingsTab = code });
        ApplyTab();
        if (moved) _scroll.ScrollToTop();
    }

    private void BuildTabs(IReadOnlyList<SettingsTabInfo> tabs)
    {
        string key = string.Join(",", tabs.Select(t => t.Code));
        if (key == _tabsFor) return;   // same tabs: keep the buttons, and the keyboard focus on them
        _tabsFor = key;
        _tabs.Children.Clear();
        foreach (var t in tabs)
        {
            var code = t.Code;
            var button = new RadioButton
            {
                Content = t.Label, GroupName = "settingstabs", Tag = code, Style = (Style)Application.Current.Resources["PageTab"],
                ToolTip = "Settings → " + t.Label,
            };
            button.Checked += (_, _) => { if (!_applying) ShowTab(code); };
            _tabs.Children.Add(WorkspaceUi.Identify(button, "settings-tab-" + code.ToLowerInvariant(), t.Label + " tab"));
        }
    }

    private void ApplyTab()
    {
        _applying = true;
        try
        {
            // While words are typed in the search (design A), the results take the place of the tabs and their sections.
            bool searching = Searching;
            foreach (var (code, panel) in _panels) panel.Visibility = !searching && code == _tab ? Visibility.Visible : Visibility.Collapsed;
            foreach (var button in _tabs.Children.OfType<RadioButton>()) button.IsChecked = (string)button.Tag == _tab;
            _tabsLine.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            _results.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
            _clear.Visibility = _query.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _applying = false; }
    }

    public void Refresh()
    {
        var state = AppState.Current;
        var s = state.Settings;
        string design = Theme.Design;
        var tabs = SettingsTabs.For(design);
        _tab = SettingsTabs.Normalize(_tab.Length > 0 ? _tab : s.SettingsTab, design);
        BuildTabs(tabs);
        // Design A: the search, and room for the Text styles table. The other designs keep the narrower page.
        bool stepSix = Designs.TextStyles(design);
        _searchArea.Visibility = stepSix ? Visibility.Visible : Visibility.Collapsed;
        _head.MaxWidth = _root.MaxWidth = stepSix ? 1000 : 860;
        _root.Children.Clear();
        _root.Children.Add(_results);
        _panels.Clear();
        foreach (var t in tabs)
        {
            var panel = WorkspaceUi.Identify(new StackPanel(), "settings-panel-" + t.Code.ToLowerInvariant(), t.Label);
            _panels[t.Code] = panel;
            _root.Children.Add(panel);
        }
        // Each section goes to its tab (SettingsTabs.TabOf); every tab is built, and only the open one is shown.
        void Add(string section, UIElement card) => _panels[SettingsTabs.TabOf(section)].Children.Add(card);

        // ── General ──
        var gen = Section("General", null);
        gen.Children.Add(WorkspaceUi.Identify(Ui.Setting("Keep running in the notification area when the window is closed", s.CloseToTray,
            on => state.UpdateSettingsQuiet(x => x with { CloseToTray = on }), "Off: closing the window exits Remindly and no reminders fire until you start it again."),
            "settings-close-to-tray", "Keep running in the notification area when the window is closed"));
        gen.Children.Add(Ui.Sub("Start with Windows is set for each profile — see Profiles on the Account & sync tab."));
        gen.Children.Add(Ui.Sub("Snooze length and the time date-only items ring now come from your phone — see Follows your phone below."));
        Add(SettingsTabs.SecGeneral, Card(gen));

        // ── Follows your phone (approved S1–S14, S16) ──
        Add(SettingsTabs.SecPhone, Card(PhoneSection(state)));

        // ── Appearance (Windows; macOS when its app exists — never on Android) ──
        Add(SettingsTabs.SecAppearance, Card(LookSection(state)));
        // Design A (step 6): the text size for the whole app, and font, size, colour and bold for each part.
        if (stepSix) Add(SettingsTabs.SecAppearance, Card(TextSection(state)));

        // ── Tasks & lists (design A, step 6): Today's Pending, the added day, the default sorts ──
        if (stepSix)
        {
            Add(SettingsTabs.SecSharing, Card(TaskListsSection(state)));
            Add(SettingsTabs.SecSharing, Card(SortSection(state)));
        }

        // ── Tasks & lists: Sharing a list ──
        var share = Section("Sharing a list", "The text is \"Groceries:-\", a blank line, then \"1. Milk - 2 / L - Urgent - Bought\".");
        WorkspaceUi.Identify(share, "settings-share", "Sharing a list");
        share.Children.Add(Ui.Setting("Include bought items", s.ShareIncludeDone, on => state.UpdateSettingsQuiet(x => x with { ShareIncludeDone = on })));
        share.Children.Add(Ui.Setting("Quantity / type (\"2 / L\")", s.ShareIncludeQty, on => state.UpdateSettingsQuiet(x => x with { ShareIncludeQty = on })));
        share.Children.Add(Ui.Setting("\" - Urgent\" on urgent items", s.ShareUrgentTag, on => state.UpdateSettingsQuiet(x => x with { ShareUrgentTag = on })));
        share.Children.Add(Ui.Setting("\" - Bought\" on bought items", s.ShareBoughtTag, on => state.UpdateSettingsQuiet(x => x with { ShareBoughtTag = on })));
        var suffix = new TextBox { Text = s.ShareHeadingSuffix, Width = 70 };
        suffix.LostFocus += (_, _) => state.UpdateSettingsQuiet(x => x with { ShareHeadingSuffix = suffix.Text });
        share.Children.Add(Ui.Row(Ui.Sub("Text after the list name "), suffix));
        // Task lists (2.25): the same section, so the page keeps one place for sharing.
        share.Children.Add(WorkspaceUi.Identify(Ui.Header("Task lists"), "settings-task-share", "Task lists"));
        share.Children.Add(Ui.Sub("A task list is shared as \"Pay rent - Done\", one task per line (Share ▾ inside a list). These switches set how the Share window opens and what the one-click Copy lines write."));
        share.Children.Add(WorkspaceUi.Identify(Ui.Setting("Show status after each task (\" - Done\" / \" - Active\")", s.TaskShareStatus,
            on => state.UpdateSettingsQuiet(x => x with { TaskShareStatus = on })), "settings-task-share-status", "Show status after each task"));
        share.Children.Add(WorkspaceUi.Identify(Ui.Setting("List name on top", s.TaskShareHeading,
            on => state.UpdateSettingsQuiet(x => x with { TaskShareHeading = on }), "Uses the text after the list name set above."), "settings-task-share-heading", "List name on top"));
        share.Children.Add(WorkspaceUi.Identify(Ui.Setting("Number the lines", s.TaskShareNumbers,
            on => state.UpdateSettingsQuiet(x => x with { TaskShareNumbers = on })), "settings-task-share-numbers", "Number the lines"));
        Add(SettingsTabs.SecSharing, Card(share));

        // ── Alerts: Reminder popups (approved design SP1, 2.29): this PC only ──
        // 2.45 (round 8, screen 8): the Today's Pending alarm — one setting for the phone and this PC.
        Add(SettingsTabs.SecPopups, Card(PendingAlarmSection(state)));
        Add(SettingsTabs.SecPopups, Card(PopupSection(state)));

        // ── Account & sync — approved A+B+C: account entry, sync health and guided first-time setup ──
        var cloud = App.Cloud;
        // ── Typing (design A): marks while typing, the check before a task is added, the personal dictionary ──
        if (TextCheckRules.Offered(design))
        {
            Add(SettingsTabs.SecTyping, Card(TypingMarksSection(state)));
            Add(SettingsTabs.SecTyping, Card(AddCheckSection(state)));
            Add(SettingsTabs.SecTyping, Card(DictionarySection(state)));
        }

        var sync = Section("Account & Sync", "Keep Android and Windows on the same Google account, with safe two-way Firestore synchronization.");
        WorkspaceUi.Identify(sync, "settings-account", "Account & Sync");
        if (cloud?.ConfigurationError != null)
            sync.Children.Add(Ui.Sub(cloud.ConfigurationError));
        else if (cloud == null)
            sync.Children.Add(Ui.Sub("Cloud synchronization is not available in UI smoke-test mode."));
        else
        {
            sync.Children.Add(Ui.Text(cloud.SignedIn
                ? $"Google account: {cloud.Email}"
                : "Not connected to Google", 15, FontWeights.SemiBold));
            var current = cloud.Sync;
            sync.Children.Add(Ui.Sub($"Status: {SyncStatusText.Label(current?.Status)} · " +
                $"Last successful sync: {(current?.LastSuccessAt > 0 ? Clock.ToLocal(current.LastSuccessAt).ToString("dd MMM yyyy, HH:mm") : "Never")}"));
            if (!string.IsNullOrEmpty(current?.LastError)) sync.Children.Add(Ui.Sub("Sync error: " + current.LastError));
            if (!string.IsNullOrEmpty(s.CloudLinkedUid))
                sync.Children.Add(Ui.Sub("This PC's data belongs to " +
                    (string.IsNullOrWhiteSpace(s.CloudLinkedEmail) ? "a Google ID" : s.CloudLinkedEmail) +
                    (cloud.SignedIn && !cloud.LinkedToSignedIn ? " — a different Google ID is signed in, so nothing syncs until the account is checked." : ".")));
            else if (cloud.SignedIn)
                sync.Children.Add(Ui.Sub("This PC's data is not linked to a Google ID yet. Open Account / Setup to check the account; nothing syncs until then."));
            if (cloud.SignedIn && current is { Enabled: true })
                sync.Children.Add(Ui.Sub(current.Live
                    ? "Live updates: connected — a change on your phone arrives here within seconds."
                    : "Live updates: not connected" + (string.IsNullOrEmpty(current.LiveError) ? "" : " (" + current.LiveError + ")") +
                      " — Remindly keeps checking the cloud and re-reads everything every 10 minutes until they are back."));
            if (current?.Status == Remindly.Core.Sync.CloudStatus.Syncing)
                sync.Children.Add(new ProgressBar { Value = current.Progress, Maximum = 100, Height = 6, Margin = new Thickness(0, 8, 0, 8) });
            sync.Children.Add(Ui.Row(
                Ui.Primary(cloud.SignedIn ? "Account / Setup" : "Sign in with Google", OpenCloudWizard),
                Ui.Btn("Sync now", async () =>
                {
                    try { await cloud.SyncNowAsync(); }
                    catch (Exception ex) { Ui.Info("Sync could not complete: " + ex.Message); }
                }),
                Ui.Btn("Sign out", () =>
                {
                    if (Ui.Confirm("Sign out of Google on this PC? Your local Remindly data and backups will be kept."))
                        cloud.SignOut();
                })));
            var browser = SignInBrowserRow(s);
            if (browser is FrameworkElement browserRow) WorkspaceUi.Identify(browserRow, "settings-signin-browser", "Sign-in browser");
            sync.Children.Add(browser);
            sync.Children.Add(WorkspaceUi.Identify(Ui.Setting("Automatic two-way sync on this PC", s.CloudSyncEnabled, enabled =>
            {
                try
                {
                    if (!enabled) cloud.Pause();
                    else if (!s.CloudSyncSetupComplete || !cloud.LinkedToSignedIn) OpenCloudWizard();
                    else cloud.Resume();
                }
                catch (Exception ex) { Ui.Info(ex.Message); }
                Refresh();
            }, "Android also needs Google Account → Cloud sync (beta) enabled."), "settings-cloud-sync", "Automatic two-way sync on this PC"));
            sync.Children.Add(Ui.Sub("Syncs: Tasks, Learn, Calls, Buy items/lists, Shops and saved places. " +
                "Cities, chains and product catalogue are currently local on Android; they remain available through manual backup until Android cloud support is added."));
            sync.Children.Add(Ui.Sub("Conflict policy: newer updatedAt wins per record; deletedAt tombstones are retained. " +
                "The first connection creates a recoverable local backup before uploading."));
        }
        Add(SettingsTabs.SecAccount, Card(sync));

        // ── Profiles (approved design D3): one window per Google ID on this PC ──
        _profilesCard = Card(ProfilesSection());
        Add(SettingsTabs.SecProfiles, _profilesCard);

        // ── Backup ──
        var bk = WorkspaceUi.Identify(Section("Backup and your phone", "Import an Android backup (Settings → Backup on the phone, a remindly-data-*.json file) to bring your tasks, lists, calls and Buy items to this PC. Importing twice changes nothing; the newer copy of each record wins."), "settings-backup", "Backup and your phone");
        bk.Children.Add(Ui.Row(
            Ui.Primary("Import a backup…", Import),
            Ui.Btn("Export a backup…", Export),
            Ui.Btn("Open the data folder", () => InstallInfo.OpenUrl(AppPaths.DataRoot))));
        bk.Children.Add(Ui.Sub($"Saved automatically to {AppPaths.DataFile} · a daily copy is kept for 7 days."));
        var setAside = DataStore.SetAsideFiles();
        if (setAside.Count > 0)
        {
            bk.Children.Add(Ui.Text("Set-aside data", 14, FontWeights.SemiBold));
            bk.Children.Add(Ui.Sub("Copies made when a different Google ID took over this PC. They stay until you delete them."));
            foreach (var file in setAside.Take(20))
            {
                var path = file;
                bk.Children.Add(Ui.Columns("*,Auto",
                    Ui.Text($"{Path.GetFileNameWithoutExtension(path)}  ·  {File.GetLastWriteTime(path):dd-MMM-yyyy HH:mm}", 13.5),
                    Ui.Row(Ui.Btn("Restore", () => RestoreSetAside(path)),
                           Ui.Btn("Delete", () => DeleteSetAside(path), style: "Danger"))));
            }
        }
        Add(SettingsTabs.SecBackup, Card(bk));

        // Design A: the Bin and About (with the update controls) are pages in the navigation, not tabs here.
        if (!Designs.OwnPages(design))
        {
            // ── Bin ── (the same rows as the Bin page of design A)
            var bin = Section("Bin", TaskBin.Subtitle(state.BinCount));
            _bin.Rebuild();
            bin.Children.Add(Detach(_bin));
            Add(SettingsTabs.SecBin, Card(bin));

            // ── About & updates ──
            _updates.Rebuild(heading: true);
            Add(SettingsTabs.SecUpdates, Card(Detach(_updates)));
            var v = UpdateService.CurrentDisplayVersion;
            var about = Section("About", null);
            about.Children.Add(Ui.Text($"Remindly {v} for Windows", 15, FontWeights.SemiBold));
            about.Children.Add(Ui.Sub($"{InstallInfo.ModeLabel} copy · {InstallInfo.ExePath}"));
            about.Children.Add(Ui.Sub(AboutView.Description));
            var info = Ui.Primary("Info", () => App.Current.Main.OpenInfo(), "This build, what's implemented, what's new and what's under the hood (F1)");
            about.Children.Add(Ui.Row(info, Ui.Btn("Source on GitHub", () => InstallInfo.OpenUrl(UpdateLogic.RepoUrl)), Ui.Btn("Log file", () => InstallInfo.OpenUrl(AppPaths.LogFile))));
            Add(SettingsTabs.SecAbout, Card(about));
        }

        if (stepSix) BuildResults(); else _results.Children.Clear();
        ApplyTab();
        if (_restoreScroll is double offset)
        {
            _restoreScroll = null;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => _scroll.ScrollToVerticalOffset(offset));
        }
    }

    // ───────────── design A (round 3, step 6): the search, and the new settings ─────────────

    private void BuildSearch()
    {
        WorkspaceUi.Identify(_search, "settings-search", "Search settings");
        _search.Margin = new Thickness(0, 0, 8, 0);
        _search.Text = _query;
        _search.TextChanged += (_, _) =>
        {
            if (_syncing || _query == _search.Text) return;
            _query = _search.Text;
            BuildResults();
            ApplyTab();
            _scroll.ScrollToTop();
        };
        _search.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape || _query.Length == 0) return;
            SetQuery(""); ApplyTab(); e.Handled = true;
        };
        _clear = WorkspaceUi.Identify(Ui.Btn("Clear", () => { SetQuery(""); ApplyTab(); _search.Focus(); }), "settings-search-clear", "Clear the search");
        _clear.Visibility = Visibility.Collapsed;
        _searchArea.Children.Add(Ui.Row(_search, _clear));
        var help = Ui.Sub(SettingsSearch.Help);
        help.Margin = new Thickness(0, 6, 0, 4);
        _searchArea.Children.Add(WorkspaceUi.Identify(help, "settings-search-help", "How the search works"));
    }

    private void SetQuery(string query)
    {
        _query = query;
        if (_search.Text != query)
        {
            _syncing = true;
            try { _search.Text = query; _search.CaretIndex = query.Length; }
            finally { _syncing = false; }
        }
        BuildResults();
    }

    private void BuildResults()
    {
        _results.Children.Clear();
        if (!Searching) return;
        var hits = SettingsSearch.Find(_query);
        var count = Ui.Header(SettingsSearch.CountLabel(hits.Count, _query));
        count.Margin = new Thickness(0, 6, 0, 8);
        _results.Children.Add(WorkspaceUi.Identify(count, "settings-search-count", count.Text));
        if (hits.Count == 0)
        {
            _results.Children.Add(WorkspaceUi.Identify(Ui.EmptyState(SettingsSearch.CountLabel(0, _query), SettingsSearch.NoResultHelp),
                "settings-search-empty", "No setting matches"));
            return;
        }
        var rows = new StackPanel();
        foreach (var hit in hits)
        {
            var entry = hit.Entry;
            var open = WorkspaceUi.Link("settings-result-" + entry.Id, "Open " + entry.Name, entry.Name, () => Open(entry), 14.5,
                color: Ui.Res("AccentInkBrush"));
            open.HorizontalAlignment = HorizontalAlignment.Left;
            var where = Ui.Sub(SettingsSearch.Where(entry) + "  ·  " + entry.Description);
            var why = Ui.Pill(hit.Why, Ui.Res("InkSubtleBrush"), Ui.Res("NavSelectedBrush"), 11.5);
            why.Margin = new Thickness(12, 0, 0, 0);
            var row = Ui.Columns("*,Auto", Ui.Stack(open, where), WorkspaceUi.Identify(why, "settings-result-why-" + entry.Id, hit.Why));
            row.Margin = new Thickness(0, 6, 0, 6);
            rows.Children.Add(row);
        }
        _results.Children.Add(Card(WorkspaceUi.Identify(rows, "settings-search-results", "Search results")));
    }

    /// <summary>A search result: the Bin and About open their own page; a setting opens its tab, in view and marked.</summary>
    private void Open(SettingEntry entry)
    {
        SetQuery("");
        ApplyTab();
        var main = App.Current.Main;
        if (entry.Tab == SettingsTabs.Bin) { main.Go(main.BinTab); return; }
        if (entry.Tab == SettingsTabs.About) { main.Go(main.AboutTab); return; }
        ShowTab(entry.Tab);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => Mark(entry.Id));
    }

    /// <summary>Brings a found setting into view and gives it a soft accent ground until the page is next redrawn.</summary>
    private void Mark(string id)
    {
        if (!Anchors.TryGetValue(id, out var automationId) || ById(_root, automationId) is not { } target) return;
        target.BringIntoView();
        var soft = Ui.Res("AccentSoftBrush");
        switch (target)
        {
            case Panel panel: panel.Background = soft; break;
            case Control control: control.Background = soft; break;
            case TextBlock text: text.Background = soft; break;
            case Border border: border.Background = soft; break;
        }
        System.Windows.Automation.AutomationProperties.SetHelpText(target, "Found by the search");
    }

    private static FrameworkElement? ById(DependencyObject root, string automationId)
    {
        if (root is FrameworkElement element && System.Windows.Automation.AutomationProperties.GetAutomationId(element) == automationId) return element;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            if (ById(child, automationId) is { } found) return found;
        return null;
    }

    /// <summary>A change that every page shows (text styles, buttons side, coloured text): all pages are rebuilt, and Settings returns to the same place.</summary>
    private void Relook()
    {
        _restoreScroll = _scroll.VerticalOffset;
        Application.Current.Dispatcher.BeginInvoke(() => App.Current.Main.Restyle());
    }

    /// <summary>One setting as a row: its name and a line about it on the left, its control on the right.</summary>
    private static Grid SettingRow(string id, string name, string? hint, FrameworkElement control)
    {
        var words = hint == null ? Ui.Stack(Ui.Text(name, 14, FontWeights.SemiBold)) : Ui.Stack(Ui.Text(name, 14, FontWeights.SemiBold), Ui.Sub(hint));
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(16, 0, 0, 0);
        var row = Ui.Columns("*,Auto", words, control);
        row.Margin = new Thickness(0, 6, 0, 6);
        return WorkspaceUi.Identify(row, id, name);
    }

    private static ComboBox Choice<T>(string id, string name, IEnumerable<(T Value, string Label)> choices, T current, Action<T> pick, double width = 220)
    {
        var box = new ComboBox { Width = width, HorizontalAlignment = HorizontalAlignment.Left };
        int index = 0, selected = 0;
        foreach (var (value, label) in choices)
        {
            box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            if (EqualityComparer<T>.Default.Equals(value, current)) selected = index;
            index++;
        }
        box.SelectedIndex = selected;
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem item) pick(item.Tag is T value ? value : default!); };
        return WorkspaceUi.Identify(box, id, name);
    }

    // ── Appearance (Windows; macOS when its app exists — never on Android) ──
    private static StackPanel ActionIconSettings(AppState state)
    {
        var current = CardActionSettings.Normalize(state.Settings.CardActions);
        var modes = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var panel = Ui.Stack(WorkspaceUi.Identify(Ui.Header("Action icons"), "settings-action-icons", "Action icons"),
            SettingRow("settings-action-visibility-row", "Show action icons",
                "In hover mode, Tab also reveals the actions.", modes));

        ComboBox Field<T>(string key, string label, IEnumerable<(T, string)> options, T value,
            Func<CardActionSettings, T, CardActionSettings> change)
        {
            string id = "settings-action-" + key;
            var box = Choice(id, label, options, value, selected =>
                state.UpdateSettingsQuiet(s => s with { CardActions = change(s.CardActions, selected) }), 240);
            panel.Children.Add(SettingRow(id + "-row", label, null, box));
            return box;
        }

        static IEnumerable<(int, string)> Times(IReadOnlyList<int> values) =>
            values.Select(ms => (ms, ms == 0 ? "None" : $"{ms} ms"));

        var style = Field("style", "Icon popup style", new[]
        {
            (CardActionSettings.Floating, "Floating bar"),
            (CardActionSettings.Expanding, "Row opens below the text"),
            (CardActionSettings.ReplaceLabels, "Icons in place of the labels"),
        }, current.Style, (s, v) => s with { Style = v });
        var placement = Field("placement", "Floating bar place",
            new[] { (false, "Below the task text"), (true, "Above the task text") }, current.Above, (s, v) => s with { Above = v });
        var animation = Field("animation", "Animation", new[] { (true, "Fade"), (false, "None") },
            current.Fade, (s, v) => s with { Fade = v });
        var reducedMotion = Ui.Sub("Windows animation effects are off. Task actions will appear and disappear without fading.");
        panel.Children.Add(reducedMotion);
        var fadeIn = Field("fade-in", "Fade-in time", Times(CardActionSettings.FadeTimes),
            current.FadeInMs, (s, v) => s with { FadeInMs = v });
        var fadeOut = Field("fade-out", "Fade-out time", Times(CardActionSettings.FadeTimes),
            current.FadeOutMs, (s, v) => s with { FadeOutMs = v });
        var showDelay = Field("show-delay", "Wait before showing", Times(CardActionSettings.ShowDelays),
            current.ShowDelayMs, (s, v) => s with { ShowDelayMs = v });
        var hideDelay = Field("hide-delay", "Wait before hiding", Times(CardActionSettings.HideDelays),
            current.HideDelayMs, (s, v) => s with { HideDelayMs = v });

        void UpdateControls()
        {
            bool hover = ActionIconModes.Normalize(state.Settings.ActionIcons) == ActionIconModes.OnHover;
            bool motion = SystemParameters.ClientAreaAnimation;
            var settings = state.Settings.CardActions;
            style.IsEnabled = showDelay.IsEnabled = hideDelay.IsEnabled = hover;
            placement.IsEnabled = hover && settings.Style == CardActionSettings.Floating;
            animation.IsEnabled = hover && motion;
            fadeIn.IsEnabled = fadeOut.IsEnabled = hover && motion && settings.Fade;
            reducedMotion.Visibility = hover && !motion ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach (var (code, label) in new[]
        {
            (ActionIconModes.OnHover, "Popup on hover"),
            (ActionIconModes.Always, "Always shown"),
        })
        {
            var chip = Ui.Chip(label, "actionicons", ActionIconModes.Normalize(state.Settings.ActionIcons) == code, () =>
            {
                state.UpdateSettingsQuiet(s => s with { ActionIcons = code });
                UpdateControls();
            });
            modes.Children.Add(WorkspaceUi.Identify(chip, "settings-action-icons-" + code.ToLowerInvariant(), label));
        }
        style.SelectionChanged += (_, _) => UpdateControls();
        animation.SelectionChanged += (_, _) => UpdateControls();
        void MotionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation)) UpdateControls();
        }
        panel.Loaded += (_, _) => { SystemParameters.StaticPropertyChanged += MotionChanged; UpdateControls(); };
        panel.Unloaded += (_, _) => SystemParameters.StaticPropertyChanged -= MotionChanged;
        UpdateControls();
        return panel;
    }

    private StackPanel LookSection(AppState state)
    {
        var s = state.Settings;
        bool tabbed = Designs.TextStyles(Theme.Design);
        var look = Section(tabbed ? "Look" : "Appearance", "Pick how Remindly looks on this PC. Only this PC changes: your phone keeps its own look and your data stays the same.");
        if (tabbed) look.Children.Add(WorkspaceUi.Identify(Ui.Header("Design"), "settings-design", "Design"));
        var designs = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var d in Designs.All) designs.Children.Add(DesignCard(d, s.Design == d.Code));
        look.Children.Add(designs);
        if (tabbed)
        {
            // Step 6: where buttons, Undo and row actions line up.
            var sides = new WrapPanel();
            foreach (var (code, label) in ButtonSides.All)
            {
                var choice = code;
                var chip = Ui.Chip(label, "buttonsside", ButtonSides.Normalize(s.ButtonsSide) == choice, () =>
                {
                    if (ButtonSides.Normalize(state.Settings.ButtonsSide) == choice) return;
                    state.UpdateSettingsQuiet(x => x with { ButtonsSide = choice });
                    Relook();
                });
                sides.Children.Add(WorkspaceUi.Identify(chip, "settings-buttons-side-" + choice.ToLowerInvariant(), "Buttons on the " + label.ToLowerInvariant()));
            }
            look.Children.Add(SettingRow("settings-buttons-side", "Buttons side", "Where buttons, Undo and row actions line up. Names and text stay on the left.", sides));
        }
        look.Children.Add(ActionIconSettings(state));
        if (Designs.ButtonsLeft(s.Design))
        {
            // 2.46 (round 9): how the list cards and task cards of the Tasks page are drawn.
            look.Children.Add(WorkspaceUi.Identify(Ui.Header("List and task cards"), "settings-card-layout", "List and task cards"));
            var layouts = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
            string chosen = CardLayouts.Normalize(s.CardLayout);
            foreach (var layout in CardLayouts.All)
            {
                var code = layout.Code;
                var chip = Ui.Chip(CardLayouts.Label(layout), "cardlayout", chosen == code, () =>
                {
                    if (CardLayouts.Normalize(state.Settings.CardLayout) == code) return;
                    state.UpdateSettingsQuiet(x => x with { CardLayout = code });
                    Relook();
                });
                chip.ToolTip = layout.Blurb;
                chip.Margin = new Thickness(0, 0, 6, 6);
                layouts.Children.Add(WorkspaceUi.Identify(chip, "settings-card-layout-" + code.ToLowerInvariant(), CardLayouts.Label(layout)));
            }
            look.Children.Add(layouts);
            var about = Ui.Sub(CardLayouts.Info(chosen).Blurb + " The Tasks page changes at once; your lists and tasks stay the same. This setting changes only this PC.");
            about.TextWrapping = TextWrapping.Wrap;
            look.Children.Add(WorkspaceUi.Identify(about, "settings-card-layout-about", "About the chosen layout"));
        }
        if (tabbed)
            look.Children.Add(WorkspaceUi.Identify(Ui.Setting("Coloured text", s.ColouredText, on =>
            {
                state.UpdateSettingsQuiet(x => x with { ColouredText = on });
                Relook();
            }, "List names in their own colour, the day added in green and overdue dates in red. Off: all in the plain text colour."),
                "settings-coloured-text", "Coloured text"));
        return look;
    }

    // ── Text (step 6): one size for the whole app, and font, size, colour and bold for each part ──
    private StackPanel TextSection(AppState state)
    {
        var s = state.Settings;
        var text = Section("Text", "Font type, size and colour for every part of the app. Only this PC changes.");
        text.Children.Add(SettingRow("settings-text-scale", "Text size for the whole app", "Makes every text bigger or smaller together.",
            Choice("settings-text-scale-box", "Text size for the whole app", TextStyleRules.Scales.Select(v => (v, TextStyleRules.ScaleLabel(v))),
                TextStyleRules.NormalizeScale(s.TextScale), v =>
                {
                    if (TextStyleRules.NormalizeScale(state.Settings.TextScale) == v) return;
                    state.UpdateSettingsQuiet(x => x with { TextScale = v });
                    Relook();
                }, 170)));

        var heading = WorkspaceUi.Identify(Ui.Header("Text styles"), "settings-text-styles", "Text styles");
        heading.Margin = new Thickness(0, 10, 0, 2);
        text.Children.Add(heading);
        text.Children.Add(WorkspaceUi.Identify(Ui.Sub(TextStyleRules.Summary(s.TextStyles) +
            ". A part left on Default follows “Everything (base text)”."), "text-styles-summary", "Text styles summary"));

        _fonts ??= TextLook.InstalledFonts();
        var fontChoices = new List<string> { "Design font (default)" };
        fontChoices.AddRange(_fonts);
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var width in new[] { "180", "170", "140", "170", "56", "*" })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width == "*" ? new GridLength(1, GridUnitType.Star) : new GridLength(double.Parse(width, CultureInfo.InvariantCulture)) });
        void Cell(FrameworkElement element, int row, int column)
        {
            element.Margin = new Thickness(0, 4, 10, 4);
            element.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(element, row); Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string[] heads = { "Part of the app", "Font", "Size", "Colour", "Bold", "Preview" };
        for (int c = 0; c < heads.Length; c++) Cell(Ui.Text(heads[c], 11.5, FontWeights.Bold, Ui.Res("InkSubtleBrush"), wrap: false), 0, c);

        int line = 1;
        foreach (var part in TextStyleRules.Parts)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string code = part.Code, key = code.ToLowerInvariant();
            var style = TextStyleRules.Of(s.TextStyles, code);
            void Change(Func<TextStyle, TextStyle> edit)
            {
                var now = TextStyleRules.Of(state.Settings.TextStyles, code);
                var next = edit(now);
                if (next == now) return;
                state.UpdateSettingsQuiet(x => x with { TextStyles = TextStyleRules.With(x.TextStyles, code, next) });
                Relook();
            }
            Cell(Ui.Text(part.Label, 13.5, FontWeights.SemiBold), line, 0);

            var font = new ComboBox { ItemsSource = fontChoices, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
            int fontIndex = string.IsNullOrWhiteSpace(style.Font) ? 0 : fontChoices.FindIndex(1, f => string.Equals(f, style.Font, StringComparison.OrdinalIgnoreCase));
            if (fontIndex < 0) { fontChoices.Add(style.Font!); fontIndex = fontChoices.Count - 1; }   // a font this PC no longer has stays listed
            font.SelectedIndex = fontIndex;
            font.SelectionChanged += (_, _) => Change(t => t with { Font = font.SelectedIndex <= 0 ? null : font.SelectedItem as string });
            Cell(WorkspaceUi.Identify(font, $"text-style-{key}-font", "Font for " + part.Label), line, 1);

            var sizes = new List<(int? Value, string Label)> { (null, TextStyleRules.SizeLabel(null, code)) };
            sizes.AddRange(TextStyleRules.Sizes.Select(v => ((int?)v, TextStyleRules.SizeLabel(v, code))));
            Cell(Choice($"text-style-{key}-size", "Size for " + part.Label, sizes, style.Size, v => Change(t => t with { Size = v }), 130), line, 2);

            string colourNow = TextStyleRules.NormalizeColour(style.Colour);
            Cell(Choice($"text-style-{key}-colour", "Colour for " + part.Label,
                TextStyleRules.Colours.Select(c => (c.Code, c.Label)), colourNow,
                v => Change(t => t with { Colour = v.Length == 0 ? null : v }), 160), line, 3);

            var bold = new CheckBox { IsChecked = TextStyleRules.BoldShown(code, s.TextStyles) };
            bold.Click += (_, _) => Change(t => t with { Bold = bold.IsChecked == true });
            Cell(WorkspaceUi.Identify(bold, $"text-style-{key}-bold", "Bold for " + part.Label), line, 4);

            // The preview is drawn as the part is: its own size or the size of everything, its font, colour and weight.
            var preview = new TextBlock
            {
                Text = part.Sample, TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = TextStyleRules.SizeOf(part.Size, code, s.TextStyles, s.TextScale),
                FontWeight = TextStyleRules.BoldShown(code, s.TextStyles) || TextStyleRules.BoldOf(code, s.TextStyles) == true ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = TextLook.Colour(code, SampleListColour) ?? Ui.Res(code == TextStyleRules.TaskMeta ? "InkSubtleBrush" : "InkBrush"),
            };
            if (TextLook.Font(code) is { } family) preview.FontFamily = family;
            Cell(WorkspaceUi.Identify(preview, $"text-style-{key}-preview", "Preview of " + part.Label), line, 5);
            line++;
        }
        // A narrow window (the smallest leaves about 500 px here) cannot hold six columns: the table then scrolls
        // sideways, so Colour, Bold and the preview stay reachable. The wheel keeps scrolling the page, and never
        // changes a choice box by accident; an open choice list keeps the wheel for itself.
        grid.MinWidth = 880;
        var across = new ScrollViewer
        {
            Content = WorkspaceUi.Identify(grid, "text-styles-table", "Text styles"),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Padding = new Thickness(0, 0, 0, 6),
        };
        across.PreviewMouseWheel += (_, e) =>
        {
            if (e.Handled || grid.Children.OfType<ComboBox>().Any(box => box.IsDropDownOpen)) return;
            e.Handled = true;
            _scroll.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = _scroll });
        };
        text.Children.Add(WorkspaceUi.Identify(across, "text-styles-scroll", "Text styles table"));

        var reset = WorkspaceUi.Identify(Ui.Btn("Reset all text to default", () =>
        {
            var before = state.Settings;
            if (before.TextStyles.Count == 0 && TextStyleRules.NormalizeScale(before.TextScale) == TextStyleRules.DefaultScale) return;
            state.UpdateSettingsQuiet(x => x with { TextStyles = new(), TextScale = TextStyleRules.DefaultScale });
            App.Current.Main.Snack("All text is back to the design's own look", () =>
            {
                state.UpdateSettingsQuiet(x => x with { TextStyles = TextStyleRules.Normalize(before.TextStyles), TextScale = before.TextScale });
                Relook();
            });
            Relook();
        }), "text-styles-reset", "Reset all text to default");
        reset.IsEnabled = s.TextStyles.Count > 0 || TextStyleRules.NormalizeScale(s.TextScale) != TextStyleRules.DefaultScale;
        var foot = Ui.Row(reset, Ui.Sub("  The font list shows the fonts installed on this PC."));
        foot.Margin = new Thickness(0, 10, 0, 0);
        foot.HorizontalAlignment = WorkspaceUi.Side;
        text.Children.Add(foot);
        return text;
    }

    /// <summary>The colour the previews use for "The list's colour": an orange, as a list could have.</summary>
    private const string SampleListColour = "#C2410C";

    // ── Tasks & lists (step 6) ──
    private static StackPanel TaskListsSection(AppState state)
    {
        var s = state.Settings;
        var lists = Section("Task lists", null);
        var pending = Ui.Text(TaskLists.UngroupedName, 14, FontWeights.SemiBold, Ui.Res("AccentInkBrush"));
        lists.Children.Add(SettingRow("settings-pending-list", "Task added without a list",
            "Always goes to this list. Today's Pending shows it as a reference when the box below is ticked on the task.", pending));
        // 2.43 (round 8, screen 9): the two choices about Today's Pending. Kept on this PC.
        lists.Children.Add(WorkspaceUi.Identify(Ui.Setting("Start with “Also add to Today's Pending” ticked", s.AddToPendingDefault,
            on => state.UpdateSettingsQuiet(x => x with { AddToPendingDefault = on }),
            "In the New task popup and beside quick add. You can still untick it on the task before saving."),
            "settings-add-to-pending", "Start with Also add to Today's Pending ticked"));
        lists.Children.Add(SettingRow("settings-pending-done", "A task marked Done in Today's Pending",
            "It is always marked Done in its own list at the same moment.",
            Choice("settings-pending-done-box", "A task marked Done in Today's Pending", new[]
            {
                (TaskLists.LeaveNextDay, "Leaves the next morning"), (TaskLists.LeaveNow, "Leaves at once"),
            }, TaskLists.NormalizeLeave(s.PendingDoneLeaves), v => state.UpdateSettingsQuiet(x => x with { PendingDoneLeaves = v }))));
        // 2.44 (round 8, screen 9): lists inside lists. Kept on this PC; lists that already go deeper stay as they are.
        lists.Children.Add(SettingRow("settings-list-levels", "Lists inside lists",
            "Deleting a list sends the lists and tasks inside it to the Bin for 30 days. Restore brings all of it back.",
            Choice("settings-list-levels-box", "Lists inside lists", new[]
            {
                (TaskTree.LevelsAny, "Any number of levels"), (TaskTree.LevelsThree, "At most 3 levels"),
            }, TaskTree.NormalizeLevels(s.ListLevels), v => state.UpdateSettingsQuiet(x => x with { ListLevels = v }))));
        lists.Children.Add(WorkspaceUi.Identify(Ui.Setting("Show the day a task was added", s.ShowAddedDay,
            on => state.UpdateSettingsQuiet(x => x with { ShowAddedDay = on }),
            "On each task card. The added day never changes when you edit the task."), "settings-show-added", "Show the day a task was added"));
        return lists;
    }

    // ── Typing (design A, approved 19 Dec 2026): the spelling and grammar check before a task is added ──

    /// <summary>One choice of several, each with its hint under it.</summary>
    private static StackPanel Radios(string id, string name, IEnumerable<(string Code, string Label, string Hint)> choices, string current, Action<string> pick)
    {
        var group = WorkspaceUi.Identify(new StackPanel(), id, name);
        string groupName = Guid.NewGuid().ToString("N");
        foreach (var (code, label, hint) in choices)
        {
            var radio = new RadioButton
            {
                GroupName = groupName, IsChecked = code == current, Margin = new Thickness(0, 4, 0, 4),
                Content = hint.Length == 0 ? Ui.Text(label, 14, FontWeights.SemiBold) : Ui.Stack(Ui.Text(label, 14, FontWeights.SemiBold), Ui.Sub(hint)),
            };
            radio.Checked += (_, _) => pick(code);
            group.Children.Add(WorkspaceUi.Identify(radio, id + "-" + code.ToLowerInvariant(), label));
        }
        return group;
    }

    private static CheckBox Tick(string id, string label, string? hint, bool on, Action<bool> change) =>
        WorkspaceUi.Identify(Ui.Setting(label, on, change, hint), id, label);

    private static TextBlock SubHead(string text)
    {
        var head = Ui.Text(text, 13, FontWeights.SemiBold, Ui.Res("InkSubtleBrush"));
        head.Margin = new Thickness(0, 12, 0, 2);
        return head;
    }

    private static StackPanel TypingMarksSection(AppState state)
    {
        var sec = Section("While typing", "Design A, Tasks: the quick-add box and the New task and edit popup. Only this PC changes.");
        sec.Children.Add(Radios("settings-typing-marks", "While typing", TypingMarkModes.Choices, TypingMarkModes.Normalize(state.Settings.TypingMarks),
            v => state.UpdateSettingsQuiet(x => x with { TypingMarks = v })));
        return sec;
    }

    private static StackPanel AddCheckSection(AppState state)
    {
        var s = state.Settings;
        var sec = Section("When a task is added", "Spelling and grammar are checked on this PC, with no internet. Only this PC changes.");
        sec.Children.Add(Radios("settings-add-check", "When a task is added", CheckModes.Choices, CheckModes.Normalize(s.AddCheck),
            v => state.UpdateSettingsQuiet(x => x with { AddCheck = v })));

        var what = WorkspaceUi.Identify(new StackPanel(), "settings-check-for", "Check for and check in");
        what.Children.Add(SubHead("Check for"));
        what.Children.Add(Tick("settings-check-spelling", "Spelling", null, s.CheckSpelling, on => state.UpdateSettingsQuiet(x => x with { CheckSpelling = on })));
        what.Children.Add(Tick("settings-check-grammar", "Grammar",
            "Simple fixes, offline: a capital letter at the start, a / an, the same word twice, “I”, and “by” typed for “buy”.",
            s.CheckGrammar, on => state.UpdateSettingsQuiet(x => x with { CheckGrammar = on })));
        what.Children.Add(SubHead("Check in"));
        what.Children.Add(Tick("settings-check-quick", "Quick add", null, s.CheckQuickAdd, on => state.UpdateSettingsQuiet(x => x with { CheckQuickAdd = on })));
        what.Children.Add(Tick("settings-check-editor", "New task and edit popup", "Title and notes, checked on Save.",
            s.CheckEditor, on => state.UpdateSettingsQuiet(x => x with { CheckEditor = on })));
        what.Children.Add(Tick("settings-check-voice", "Tasks added by voice", "Corrected at once. The voice bar offers Use as heard.",
            s.CheckVoice, on => state.UpdateSettingsQuiet(x => x with { CheckVoice = on })));
        sec.Children.Add(what);

        var unknown = WorkspaceUi.Identify(new StackPanel(), "settings-unknown-words", "A word that is not in the dictionary");
        unknown.Children.Add(SubHead("A word that is not in the dictionary"));
        unknown.Children.Add(Radios("settings-unknown", "A word that is not in the dictionary",
            new[] { ("ASK", "Ask to add it to my dictionary", ""), ("LEAVE", "Leave it and do not ask", "") },
            s.AskUnknownWords ? "ASK" : "LEAVE", v => state.UpdateSettingsQuiet(x => x with { AskUnknownWords = v == "ASK" })));
        sec.Children.Add(unknown);
        return sec;
    }

    private static StackPanel DictionarySection(AppState state)
    {
        var sec = WorkspaceUi.Identify(Section("Personal dictionary",
            "Your own words, which the check never marks: names, brands, words of another language. Kept on this PC; they will sync with the phone when the Android app has the check."),
            "settings-dictionary", "Personal dictionary");
        var words = WorkspaceUi.Identify(new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }, "settings-dictionary-words", "Words in the personal dictionary");
        var count = WorkspaceUi.Identify(Ui.Sub(""), "settings-dictionary-count", "Number of words");
        count.Margin = new Thickness(0, 8, 0, 0);
        var note = WorkspaceUi.Identify(Ui.Text("", 12.5, color: Ui.Res("AmberBrush")), "settings-dictionary-note", "Word not added");
        note.Visibility = Visibility.Collapsed;
        var box = WorkspaceUi.Identify(Ui.Input("", "Type a word", width: 260), "settings-dictionary-word", "Word to add");
        void Draw()
        {
            words.Children.Clear();
            var list = state.Settings.PersonalDictionary;
            foreach (var word in list)
            {
                string own = word;
                var remove = WorkspaceUi.Identify(Ui.IconBtn(Glyphs.Delete, () =>
                {
                    state.UpdateSettingsQuiet(x => x with { PersonalDictionary = PersonalWords.Remove(x.PersonalDictionary, own) });
                    Draw();
                }, "Remove " + own), "settings-dictionary-remove-" + own.ToLowerInvariant(), "Remove " + own);
                var name = Ui.Text(own, 14, wrap: false);
                name.VerticalAlignment = VerticalAlignment.Center;
                name.Margin = new Thickness(0, 0, 6, 0);
                words.Children.Add(new Border
                {
                    BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
                    Padding = new Thickness(12, 2, 4, 2), Margin = new Thickness(0, 0, 8, 8), Child = Ui.Row(name, remove),
                });
            }
            count.Text = list.Count == 0 ? "No words yet. A word saved from the check appears here."
                : (list.Count == 1 ? "1 word" : list.Count + " words") + ". Remove a word to have it checked again.";
        }
        void AddWord()
        {
            string word = box.Text.Trim();
            bool valid = PersonalWords.IsValid(word);
            note.Text = valid ? "" : "Type one word: letters, with - or ' inside, 2 to 40 characters.";
            note.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
            if (!valid) return;
            state.UpdateSettingsQuiet(x => x with { PersonalDictionary = PersonalWords.Add(x.PersonalDictionary, word) });
            box.Clear();
            Draw();
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { AddWord(); e.Handled = true; } };
        var add = WorkspaceUi.Identify(Ui.Btn("Add word", AddWord), "settings-dictionary-add", "Add word");
        add.Margin = new Thickness(8, 0, 0, 0);
        sec.Children.Add(Ui.Row(box, add));
        sec.Children.Add(note);
        sec.Children.Add(words);
        sec.Children.Add(count);
        Draw();
        return sec;
    }

    private static StackPanel SortSection(AppState state)
    {
        var s = state.Settings;
        var sort = Section("Sort and filter", "The order the Tasks page starts with. The Sort button on the page still changes it until Remindly is closed.");
        sort.Children.Add(SettingRow("settings-default-list-sort", "Default sort for lists", "Used until you pick another sort.",
            Choice("settings-default-list-sort-box", "Default sort for lists", TaskFind.ListSorts.Select(c => (c.Code, c.Label)),
                TaskFind.StartListSort(s.DefaultListSort), v => state.UpdateSettingsQuiet(x => x with { DefaultListSort = v }))));
        string phone = state.Phone.Sort(Tab.TASKS);
        sort.Children.Add(SettingRow("settings-default-task-sort", "Default sort for tasks", "Used until you pick another sort.",
            Choice("settings-default-task-sort-box", "Default sort for tasks", TaskFind.StartTaskSortChoices(phone),
                TaskFind.StartTaskSort(s.DefaultTaskSort) ?? "", v => state.UpdateSettingsQuiet(x => x with { DefaultTaskSort = v }))));
        return sort;
    }

    private void OnCloudChanged() => Dispatcher.BeginInvoke(Refresh);

    private void OnProfilesChanged() => Dispatcher.BeginInvoke(Refresh);

    /// <summary>
    /// Design remindly-2.24.0.D1, screen F: the browser this profile opens Google sign-in in. "Change" offers the same
    /// list as the sign-in window, plus "Ask every time". This is the only place in Settings where it appears.
    /// </summary>
    private UIElement SignInBrowserRow(AppSettings s)
    {
        var label = SignInBrowsers.ChoiceLabel(s.SignInBrowserPath, s.SignInBrowserName);
        var change = Ui.Btn("Change", () => { });
        System.Windows.Automation.AutomationProperties.SetName(change, "Change the sign-in browser");
        change.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = change, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var ask = new MenuItem { Header = "Ask every time", IsCheckable = true, IsChecked = string.IsNullOrWhiteSpace(s.SignInBrowserPath) };
            ask.Click += (_, _) => { BrowserCatalog.Remember(null); Refresh(); };
            menu.Items.Add(ask);
            menu.Items.Add(new Separator());
            foreach (var b in BrowserCatalog.Registered())
            {
                var browser = b;
                var item = new MenuItem
                {
                    Header = b.IsWindowsDefault ? b.Name + "  (Windows default)" : b.Name,
                    IsCheckable = true,
                    IsChecked = SignInBrowsers.SamePath(b.ExePath, s.SignInBrowserPath),
                };
                item.Click += (_, _) => { BrowserCatalog.Remember(browser); Refresh(); };
                menu.Items.Add(item);
            }
            var other = new MenuItem { Header = "Other program…" };
            other.Click += (_, _) =>
            {
                var picked = BrowserCatalog.PickProgram(Window.GetWindow(this));
                if (picked != null) { BrowserCatalog.Remember(picked); Refresh(); }
            };
            menu.Items.Add(other);
            menu.IsOpen = true;
        };
        return Ui.Columns("*,Auto",
            Ui.Stack(Ui.Text("Sign-in browser: " + label, 14, FontWeights.SemiBold),
                     Ui.Sub("Used when this profile signs in to Google. Kept on this PC only.")),
            change);
    }

    public void OpenCloudWizard() => OpenCloudWizard(false);

    public void OpenCloudWizard(bool checkNow)
    {
        ShowTab(SettingsTabs.Account);
        var cloud = App.Cloud;
        if (cloud == null) { Ui.Info("Google sign-in is not available in smoke-test mode."); return; }
        var window = new CloudSetupWindow(cloud, checkNow) { Owner = App.Current.Main };
        window.ShowDialog();
        Refresh();
    }

    /// <summary>"Manage profiles…" from the profile menu: the Account &amp; sync tab, with the Profiles section in view.</summary>
    public void ShowProfiles()
    {
        ShowTab(SettingsTabs.Account);
        Refresh();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => _profilesCard?.BringIntoView());
    }

    /// <summary>
    /// Settings → Profiles: every profile on this PC with Start with Windows, Rename, Colour, Create desktop shortcut and
    /// Remove. Account &amp; Sync above keeps showing this window's Google ID only.
    /// </summary>
    private StackPanel ProfilesSection()
    {
        var list = ProfileHub.List;
        var sec = Section("Profiles", $"One window per Google ID on this PC. {Profiles.CountLabel(list)} in use.");
        WorkspaceUi.Identify(sec, "settings-profiles", "Profiles");
        foreach (var p in list)
        {
            var profile = p;
            bool mine = profile.Id == ProfileHub.Id;
            bool open = ProfileHub.IsOpen(profile.Id);
            var title = Ui.Row(Ui.Text(profile.Name, 14.5, FontWeights.SemiBold, wrap: false));
            if (mine) title.Children.Add(new Border { Margin = new Thickness(8, 0, 0, 0), Child = Ui.Pill("This window", Ui.Res("AccentInkBrush"), Ui.Res("AccentSoftBrush"), 11.5, FontWeights.Bold) });
            if (profile.IsDefault)
            {
                var star = new Border { Margin = new Thickness(8, 0, 0, 0), Child = Ui.Pill("★ Default", Ui.Res("AmberBrush"), Ui.Res("AmberSoftBrush"), 11.5, FontWeights.Bold) };
                star.ToolTip = "The Start-menu icon and Windows start-up open this profile.";
                title.Children.Add(star);
            }
            var account = string.IsNullOrEmpty(profile.Email) ? "Not signed in" : profile.Email;
            var status = Ui.Sub(mine ? account : $"{account} · {(open ? "open" : "closed")}");

            var start = new CheckBox { IsChecked = profile.StartWithWindows, Content = Ui.Text("Start with Windows", 13.5, wrap: false), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            start.ToolTip = "Starts this profile hidden in the notification area, so its reminders fire before you open it.";
            System.Windows.Automation.AutomationProperties.SetName(start, $"Start {profile.Name} with Windows");
            start.Click += (_, _) =>
            {
                bool on = start.IsChecked == true;
                var r = ProfileHub.SetStartWithWindows(profile.Id, on);
                if (!r.Ok) Ui.Info(r.Error ?? "Start with Windows could not be changed.");
                else if (mine) AppState.Current.UpdateSettingsQuiet(x => x with { StartWithWindows = on });
                Refresh();
            };

            var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            actions.Children.Add(start);
            if (!mine) actions.Children.Add(Ui.Btn(open ? "Bring to front" : "Open window", () =>
            {
                if (!ProfileHub.Open(profile.Id)) Ui.Info($"{profile.Name} could not be opened. Details are in the log file.");
            }));
            if (!profile.IsDefault)
            {
                var makeDefault = Ui.Btn("★ Make default", () =>
                {
                    var r = ProfileHub.SetDefault(profile.Id);
                    if (!r.Ok) Ui.Info(r.Error ?? "The default profile could not be changed.");
                    else App.Current.Main.Snack($"{profile.Name} is now the default profile. The Start-menu icon opens it.");
                    Refresh();
                }, "The Start-menu icon and Windows start-up will open this profile");
                System.Windows.Automation.AutomationProperties.SetName(makeDefault, $"Make {profile.Name} the default profile");
                actions.Children.Add(makeDefault);
            }
            actions.Children.Add(Ui.Btn("Rename", () => { new RenameProfileWindow(profile).Open(); Refresh(); }));
            actions.Children.Add(ColourButton(profile));
            actions.Children.Add(Ui.Btn("Create desktop shortcut", () =>
            {
                try
                {
                    var file = InstallInfo.CreateProfileShortcut(profile);
                    Log.Info($"Profiles: desktop shortcut for {profile.Id} created: {file}");
                    App.Current.Main.Snack($"Shortcut \"{Path.GetFileNameWithoutExtension(file)}\" is on the desktop.");
                }
                catch (Exception ex)
                {
                    Log.Error($"Profiles: the desktop shortcut for {profile.Id} could not be created", ex);
                    Ui.Info("The shortcut could not be created: " + ex.Message);
                }
            }, "Puts a shortcut on the desktop that starts this profile"));
            var remove = Ui.Btn("Remove", () => RemoveProfile(profile), style: "Danger");
            remove.ToolTip = mine ? "Closes this window and moves this profile's folder to profiles\\_removed\\" : "Closes its window and moves its folder to profiles\\_removed\\";
            System.Windows.Automation.AutomationProperties.SetName(remove, $"Remove {profile.Name}");
            actions.Children.Add(remove);

            var row = new Border
            {
                BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 10),
                Child = Ui.Columns("Auto,*", ProfileUi.Dot(profile, 30), Ui.Stack(title, status, actions)),
            };
            sec.Children.Add(row);
        }
        var add = Ui.Primary("＋ Add profile…", ProfileUi.OpenAdd);
        add.IsEnabled = Profiles.CanAdd(list);
        add.ToolTip = add.IsEnabled ? "A new window for another Google ID" : $"{Profiles.Max} of {Profiles.Max} profiles are in use. Remove one to add another.";
        System.Windows.Controls.ToolTipService.SetShowOnDisabled(add, true);
        sec.Children.Add(Ui.Row(add));
        sec.Children.Add(Ui.Sub("Any profile can be removed, including the first and the one in this window. ★ Default is the profile the " +
            "Start-menu icon opens. Removing a profile closes its window, signs it out and moves its folder to profiles\\_removed\\, " +
            "where it is kept for 30 days. The Google account and its cloud data are not touched."));
        return sec;
    }

    private Button ColourButton(Profile profile)
    {
        var b = Ui.Btn("Colour", () => { }, $"{Profiles.ColourName(profile.Colour)} — choose another colour");
        b.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            for (int i = 0; i < Profiles.Palette.Length; i++)
            {
                var colour = Profiles.Palette[i];
                bool current = string.Equals(colour, profile.Colour, StringComparison.OrdinalIgnoreCase);
                var item = new MenuItem
                {
                    Header = Ui.Row(new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Ui.Hex(colour), Margin = new Thickness(0, 0, 8, 0) },
                        new TextBlock { Text = Profiles.PaletteNames[i] + (current ? "  ✓" : ""), Foreground = SystemColors.MenuTextBrush }),
                };
                item.Click += (_, _) =>
                {
                    var r = ProfileHub.SetColour(profile.Id, colour);
                    if (!r.Ok) Ui.Info(r.Error ?? "The colour could not be changed.");
                    Refresh();
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
        return b;
    }

    private void RemoveProfile(Profile profile)
    {
        ProfileHub.Refresh();
        var current = Profiles.Find(ProfileHub.List, profile.Id);
        if (current == null) { Ui.Info("That profile no longer exists.", "Remove profile"); Refresh(); return; }
        var dialog = new RemoveProfileWindow(current);
        dialog.Open();
        if (dialog.Removed && current.Id != ProfileHub.Id)
            App.Current.Main.Snack($"{current.Name} was removed. Its folder is kept for 30 days in profiles\\_removed\\.");
        Refresh();
    }

    /// <summary>One design to choose: colour swatches, name, a line about it, and "In use" on the current one.</summary>
    private static Button DesignCard(DesignInfo d, bool selected)
    {
        var p = Theme.Palettes[d.Code];
        var swatches = Ui.Row();
        foreach (var hex in new[] { p.Surface, p.Card, p.Task.Accent, p.Shop.Accent, p.Ink })
            swatches.Children.Add(new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Background = Theme.Brush(hex), BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 5, 0) });
        var name = Ui.Text($"{d.Letter} · {d.Name}" + (d.Code == Designs.Default ? " (default)" : ""), 15, FontWeights.SemiBold, wrap: false);
        name.FontFamily = Theme.FontOf(p.Font);
        var head = Ui.Columns("*,Auto", name, selected ? Ui.Pill("In use", Ui.Res("AccentInkBrush"), Ui.Res("AccentSoftBrush"), 12, FontWeights.Bold) : new Border());
        var summary = Ui.Sub(d.Summary);
        summary.Margin = new Thickness(0, 4, 0, 10);
        var body = Ui.Stack(head, summary, swatches);
        var b = Ui.Plain(body, () =>
        {
            if (selected) return;
            Application.Current.Dispatcher.BeginInvoke(() => App.Current.Main.ChooseDesign(d.Code));
        }, selected ? "The design in use" : $"Switch to {d.Name}");
        b.Padding = new Thickness(14, 12, 14, 12);
        b.Margin = new Thickness(0, 0, 10, 10);
        b.BorderThickness = new Thickness(selected ? 2 : 1);
        b.BorderBrush = selected ? Ui.Res("AccentBrush") : Ui.Res("BorderBrush");
        b.Background = Ui.Res("CardBrush");
        b.VerticalContentAlignment = VerticalAlignment.Top;
        System.Windows.Automation.AutomationProperties.SetName(b, $"Design {d.Letter}, {d.Name}" + (selected ? ", in use" : ""));
        return b;
    }

    private static T Detach<T>(T e) where T : FrameworkElement
    {
        switch (e.Parent)
        {
            case Panel panel: panel.Children.Remove(e); break;
            case Decorator holder: holder.Child = null; break;   // a card (Border) of the previous refresh
        }
        return e;
    }

    /// <summary>The phone's settings Windows follows, read-only, with where they came from.</summary>
    private static StackPanel PhoneSection(AppState state)
    {
        var p = state.Phone;
        var sec = Section("Follows your phone", "These are Remindly's settings on your Android phone. Windows uses them so both behave the same. Change them on the phone: Remindly → Settings.");
        WorkspaceUi.Identify(sec, "settings-phone", "Follows your phone");
        string from = p.Source switch
        {
            "sync" => "Synced from your phone" + (p.SyncedAt > 0 ? " · " + Clock.FormatDayTime(p.SyncedAt) : ""),
            "backup" => "From a phone backup" + (p.SyncedAt > 0 ? " · " + Clock.FormatDayTime(p.SyncedAt) : ""),
            _ => "Using the phone's defaults — sign in and sync, or import a phone backup, to use your own.",
        };
        var source = Ui.Text(from, 13.5, FontWeights.SemiBold, p.Source.Length > 0 ? Ui.Res("SuccessBrush") : Ui.Res("InkSubtleBrush"));
        source.Margin = new Thickness(0, 0, 0, 8);
        WorkspaceUi.Identify(source, "settings-phone-source", from);
        sec.Children.Add(source);

        static string Secs(int s) => s == 0 ? "Off" : s + " s";
        static string Days(int d) => d <= 0 ? "Off" : d + " days";
        static string OnOff(bool b) => b ? "On" : "Off";
        static string Shown(bool b) => b ? "Shown" : "Hidden";
        Tab?[] tabs = { Tab.TASKS, Tab.LEARN, Tab.SHOP, null };
        string Per(Func<Tab?, string> f) => string.Join(" · ", tabs.Select(t => (t switch { Tab.TASKS => "Tasks", Tab.LEARN => "Learn", Tab.SHOP => "Buy", _ => "Calls" }) + " " + f(t)));
        string Due(Tab t)
        {
            var (due, timed) = p.NewDue(t, state.Now);
            return due is long at ? Clock.FormatDay(at) + (timed ? ", " + Clock.FormatTime(at) : "") : "None";
        }
        var card = p.Card(Tab.TASKS);
        var calls = new List<string>();
        if (p.CallCardShowNumber) calls.Add("number"); if (p.CallCardShowMissedAt) calls.Add("missed at"); if (p.CallCardShowMissedCount) calls.Add("missed count");
        if (p.CallCardShowNote) calls.Add("note"); if (p.CallCardShowLabel) calls.Add("label"); if (p.CallCardShowNext) calls.Add("next");
        var visible = new List<string>(); if (p.ShowTasks) visible.Add("Tasks"); if (p.ShowLearn) visible.Add("Learn"); if (p.ShowCalls) visible.Add("Calls");
        var rows = new (string Label, string Value)[]
        {
            ("Move-to-Done delay", Per(t => Secs(p.DelaySec(t)))),
            ("Auto-clear Done items (to the Bin on this PC)", Per(t => Days(p.ClearDays(t)))),
            ("Delete style", Per(t => p.ConfirmDelete(t) ? "Confirm" : "Undo")),
            ("Card details (Tasks)", $"Priority {Shown(card.Priority)} · Date {Shown(card.DateTime)} · Checkbox {Shown(card.Checkbox)} · Repeat {Shown(card.Repeat)} · Reminder type {Shown(card.AlertType)}"),
            ("\"Medium\" tag", Shown(p.ShowMediumTag)),
            ("Sort", $"Tasks {p.Sort(Tab.TASKS)} · Learn {p.Sort(Tab.LEARN)}"),
            ("Visible tabs", visible.Count > 0 ? string.Join(" · ", visible) : "None"),
            ("Count badges", OnOff(p.Badges)),
            ("Call card details", calls.Count > 0 ? string.Join(" · ", calls) : "Name only"),
            ("Time format", p.TimeFormat switch { "H12" => "12-hour", "H24" => "24-hour", _ => "Phone default (follows Windows)" }),
            ("Date-only items ring at", $"{p.DueMinuteOfDay / 60:00}:{p.DueMinuteOfDay % 60:00}"),
            ("Snooze length", p.SnoozeMinutes + " min"),
            ("New item's due date", $"Tasks {Due(Tab.TASKS)} · Learn {Due(Tab.LEARN)} · Buy {Due(Tab.SHOP)}"),
            ("New item opens on", $"Tasks {p.NewSchedule(Tab.TASKS)} · Learn {p.NewSchedule(Tab.LEARN)} · Buy {p.NewSchedule(Tab.SHOP)}"),
            ("Alerts", Per(t => OnOff(p.AlertsOn(t))) + " · \"Alerts on this PC\" can still silence this PC"),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = Ui.Text(rows[i].Label, 13.5, color: Ui.Res("InkSubtleBrush"));
            var value = Ui.Text(rows[i].Value, 13.5, FontWeights.SemiBold);
            label.Margin = value.Margin = new Thickness(0, 3, 12, 3);
            WorkspaceUi.Identify(value, "settings-phone-" + i, rows[i].Label);
            Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
            grid.Children.Add(label); grid.Children.Add(value);
        }
        sec.Children.Add(grid);
        return sec;
    }

    /// <summary>
    /// Settings → Reminder popups (approved design SP1): the popup layout (A row / B split footer) and what happens to
    /// reminders that are already due when Windows starts. Kept on this PC only; the phone never sees these.
    /// </summary>
    private static StackPanel PopupSection(AppState state)
    {
        var s = state.Settings;
        var sec = Section("Reminder popups", "How reminder cards look and what happens when Windows starts. Only this PC changes; your phone keeps its own notifications.");

        sec.Children.Add(WorkspaceUi.Identify(Ui.Header("Popup layout"), "settings-popup-layout", "Popup layout"));
        var layouts = new WrapPanel();
        foreach (var l in PopupLayouts.All)
        {
            var code = l.Code;
            var chip = Ui.Chip(l.Label, "popuplayout", PopupLayouts.Normalize(s.PopupLayout) == code,
                () => state.UpdateSettingsQuiet(x => x with { PopupLayout = code }));
            layouts.Children.Add(WorkspaceUi.Identify(chip, "settings-popup-layout-" + code.ToLowerInvariant(), l.Label));
        }
        sec.Children.Add(layouts);
        sec.Children.Add(Ui.Sub("Both layouts have a Dismiss button and a larger ✕. Dismiss closes the card; the reminder is not marked done."));
        sec.Children.Add(Ui.Row(
            Ui.Btn("Show a sample popup", () => App.Reminders?.ShowSample(summary: false)),
            Ui.Btn("Show a sample summary card", () => App.Reminders?.ShowSample(summary: true))));

        sec.Children.Add(WorkspaceUi.Identify(Ui.Header("At Windows startup"), "settings-startup-popups", "At Windows startup"));
        var options = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        var maxBox = new ComboBox { Width = 150, HorizontalAlignment = HorizontalAlignment.Left };
        void Enable()
        {
            var now = state.Settings;
            options.IsEnabled = now.StartupPopups;
            maxBox.IsEnabled = now.StartupPopups && StartupAlerts.NormalizeMode(now.StartupPopupMode) == StartupAlerts.Each;
        }
        sec.Children.Add(WorkspaceUi.Identify(Ui.Setting("Show reminder popups when Windows starts", s.StartupPopups, on =>
        {
            state.UpdateSettingsQuiet(x => x with { StartupPopups = on });
            Enable();
        }, "Off: reminders that are due when Windows starts wait in the tray (\"3 reminders due\") until you open Remindly."),
            "settings-startup-popups-on", "Show reminder popups when Windows starts"));

        options.Children.Add(Ui.Text("How to show them", 13.5));
        var modes = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        foreach (var m in StartupAlerts.Modes)
        {
            var code = m.Code;
            var chip = Ui.Chip(m.Label, "startupmode", StartupAlerts.NormalizeMode(s.StartupPopupMode) == code, () =>
            {
                state.UpdateSettingsQuiet(x => x with { StartupPopupMode = code });
                Enable();
            });
            modes.Children.Add(WorkspaceUi.Identify(chip, "settings-startup-mode-" + code.ToLowerInvariant(), m.Label));
        }
        options.Children.Add(modes);

        var delay = new ComboBox { Width = 150, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var d in StartupAlerts.DelayChoices) delay.Items.Add(new ComboBoxItem { Content = StartupAlerts.DelayLabel(d), Tag = d });
        delay.SelectedIndex = Math.Max(0, StartupAlerts.DelayChoices.ToList().IndexOf(StartupAlerts.NormalizeDelay(s.StartupDelayMinutes)));
        delay.SelectionChanged += (_, _) =>
        {
            if (delay.SelectedItem is ComboBoxItem { Tag: int d }) state.UpdateSettingsQuiet(x => x with { StartupDelayMinutes = d });
        };
        options.Children.Add(Ui.Columns("*,Auto", Ui.Text("Wait after sign-in", 13.5), WorkspaceUi.Identify(delay, "settings-startup-delay", "Wait after sign-in")));

        foreach (var n in StartupAlerts.MaxChoices) maxBox.Items.Add(new ComboBoxItem { Content = n.ToString(), Tag = n });
        maxBox.SelectedIndex = Math.Max(0, StartupAlerts.MaxChoices.ToList().IndexOf(StartupAlerts.NormalizeMax(s.StartupMaxPopups)));
        maxBox.SelectionChanged += (_, _) =>
        {
            if (maxBox.SelectedItem is ComboBoxItem { Tag: int n }) state.UpdateSettingsQuiet(x => x with { StartupMaxPopups = n });
        };
        var maxRow = Ui.Columns("*,Auto", Ui.Text("Most popups at once (Each popup)", 13.5), WorkspaceUi.Identify(maxBox, "settings-startup-max", "Most popups at once"));
        maxRow.Margin = new Thickness(0, 6, 0, 0);
        options.Children.Add(maxRow);
        options.Children.Add(Ui.Sub("More than that: the last card lists the rest (\"+N more\"). Reminders that come due while the PC is running still pop up as usual."));
        sec.Children.Add(options);
        Enable();
        return sec;
    }

    /// <summary>
    /// Settings → Alerts → Today's Pending alarm (round 8, screen 8): on or off, the gap between rings, the ring hours,
    /// what happens the next day, which tasks ring, and how it shows. One setting for the phone and this PC: a change
    /// here is sent to the phone at the next sync, and a change on the phone arrives here the same way.
    /// </summary>
    /// <summary>Writes "Next ring" of the open alarm section again (2.45): the reminder tick calls it when that time has passed.</summary>
    public static void RefreshPendingAlarmNext() { try { _alarmNextRefresh?.Invoke(); } catch { } }
    private static Action? _alarmNextRefresh;

    private static StackPanel PendingAlarmSection(AppState state)
    {
        var sec = Section("Today's Pending alarm", "Rings at a regular gap while Today's Pending has pending tasks. Same on the phone and this PC.");
        WorkspaceUi.Identify(sec, "settings-pending-alarm", "Today's Pending alarm");
        var options = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        var next = Ui.Sub("");
        var fromBox = new TextBox { Width = 70 };
        var toBox = new TextBox { Width = 70 };
        var hoursNote = Ui.Sub("No ring outside these hours.");
        void Change(Func<PendingAlarmSettings, PendingAlarmSettings> change)
        {
            state.ChangePendingAlarm(change, redraw: false);
            Show();
        }
        void Show()
        {
            var now = state.Settings.PendingAlarm;
            options.IsEnabled = now.On;
            next.Text = "Next ring: " + PendingAlarm.NextText(now, state.Now);
            if (!fromBox.IsKeyboardFocused) fromBox.Text = PendingAlarm.TimeText(now.FromMin);
            if (!toBox.IsKeyboardFocused) toBox.Text = PendingAlarm.TimeText(now.ToMin);
        }
        _alarmNextRefresh = Show;
        var alarm = state.Settings.PendingAlarm;
        sec.Children.Add(WorkspaceUi.Identify(Ui.Setting("Ring while Today's Pending has pending tasks", alarm.On,
            on => Change(s => s with { On = on }), "Turn this off and the list never rings."), "settings-pending-alarm-on", "Ring while Today's Pending has pending tasks"));

        options.Children.Add(Ui.Text("Ring every", 13.5));
        var gaps = new WrapPanel { Margin = new Thickness(0, 4, 0, 2) };
        string gapGroup = "pendingAlarmGap" + Guid.NewGuid().ToString("N");
        foreach (int gap in PendingAlarm.Gaps)
        {
            int minutes = gap;
            var chip = Ui.Chip(PendingAlarm.GapLabel(minutes), gapGroup, alarm.GapMin == minutes, () => Change(s => s with { GapMin = minutes }));
            chip.Margin = new Thickness(0, 0, 6, 6);
            gaps.Children.Add(WorkspaceUi.Identify(chip, $"settings-pending-alarm-gap-{minutes}", "Ring every " + PendingAlarm.GapLabel(minutes)));
        }
        options.Children.Add(WorkspaceUi.Identify(gaps, "settings-pending-alarm-gaps", "Ring every"));
        options.Children.Add(WorkspaceUi.Identify(next, "settings-pending-alarm-next", "Next ring"));

        var between = Ui.Text("Ring between", 13.5);
        between.Margin = new Thickness(0, 10, 0, 4);
        options.Children.Add(between);
        void Hours()
        {
            var from = PendingAlarm.ParseTime(fromBox.Text);
            var to = PendingAlarm.ParseTime(toBox.Text);
            if (from is not int f || to is not int t || t <= f)
            {
                hoursNote.Text = "Enter two times as 08:00 and 22:00, the first before the second. Nothing was changed.";
                hoursNote.Foreground = Ui.Res("DangerBrush");
                return;
            }
            hoursNote.Text = "No ring outside these hours.";
            hoursNote.ClearValue(TextBlock.ForegroundProperty);
            var now = state.Settings.PendingAlarm;
            if (now.FromMin != f || now.ToMin != t) Change(s => s with { FromMin = f, ToMin = t });
        }
        foreach (var box in new[] { fromBox, toBox })
        {
            box.LostKeyboardFocus += (_, _) => Hours();
            box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Hours(); } };
        }
        var and = Ui.Text("and", 13.5);
        and.Margin = new Thickness(8, 0, 8, 0); and.VerticalAlignment = VerticalAlignment.Center;
        hoursNote.Margin = new Thickness(12, 0, 0, 0); hoursNote.VerticalAlignment = VerticalAlignment.Center;
        var hours = new WrapPanel();
        hours.Children.Add(WorkspaceUi.Identify(fromBox, "settings-pending-alarm-from", "Day starts"));
        hours.Children.Add(and);
        hours.Children.Add(WorkspaceUi.Identify(toBox, "settings-pending-alarm-to", "Day ends"));
        hours.Children.Add(WorkspaceUi.Identify(hoursNote, "settings-pending-alarm-hours-note", "Ring hours"));
        options.Children.Add(hours);

        void Radios(string heading, string id, string current, (string Code, string Label, string? Hint)[] choices, Action<string> pick)
        {
            var label = Ui.Text(heading, 13.5);
            label.Margin = new Thickness(0, 12, 0, 2);
            options.Children.Add(label);
            string group = id + Guid.NewGuid().ToString("N");
            foreach (var (code, text, hint) in choices)
            {
                string chosen = code;
                var radio = new RadioButton
                {
                    GroupName = group, IsChecked = current == code, Margin = new Thickness(0, 4, 0, 2),
                    Content = hint == null ? Ui.Text(text) : Ui.Stack(Ui.Text(text), Ui.Sub(hint)),
                };
                radio.Checked += (_, _) => pick(chosen);
                options.Children.Add(WorkspaceUi.Identify(radio, $"{id}-{code.ToLowerInvariant()}", text));
            }
        }
        Radios("Tasks still pending when the day ends", "settings-pending-alarm-nextday", PendingAlarm.NormalizeNextDay(alarm.NextDay), new[]
        {
            (PendingAlarm.Carry, "Keep them in the list and start the alarm again the next day", (string?)"They show a Carried over tag. The first ring is at the start of the ring hours."),
            (PendingAlarm.Quiet, "Keep them in the list, no alarm for them the next day", (string?)"Only tasks added that day ring."),
        }, code => { if (state.Settings.PendingAlarm.NextDay != code) Change(s => s with { NextDay = code }); });
        Radios("Ring for", "settings-pending-alarm-ringfor", PendingAlarm.NormalizeRingFor(alarm.RingFor), new[]
        {
            (PendingAlarm.All, "Every pending task in the list", (string?)null),
            (PendingAlarm.Due, "Only tasks due today or earlier", (string?)"A task due on a later day starts ringing on its day. A task without a due date does not ring."),
        }, code => { if (state.Settings.PendingAlarm.RingFor != code) Change(s => s with { RingFor = code }); });

        var shows = Ui.Text("The alarm shows as", 13.5);
        shows.Margin = new Thickness(0, 12, 0, 2);
        options.Children.Add(shows);
        options.Children.Add(WorkspaceUi.Identify(Ui.Setting("Popup with a Dismiss button", alarm.Popup, on => Change(s => s with { Popup = on }),
            "On this PC it is a card with the reminder popups; off, a Windows notification. On the phone it is a notification with Open and Stop for today."),
            "settings-pending-alarm-popup", "Popup with a Dismiss button"));
        options.Children.Add(WorkspaceUi.Identify(Ui.Setting("Sound", alarm.Sound, on => Change(s => s with { Sound = on }),
            "On this PC the Windows sound; on the phone the notification sound."), "settings-pending-alarm-sound", "Sound"));
        sec.Children.Add(options);
        Show();
        return sec;
    }

    private static StackPanel Section(string title, string? hint)
    {
        var p = new StackPanel();
        p.Children.Add(Ui.Text(title, 16, FontWeights.SemiBold));
        if (hint != null) { var h = Ui.Sub(hint); h.Margin = new Thickness(0, 2, 0, 8); p.Children.Add(h); }
        return p;
    }

    private static Border Card(UIElement child)
    {
        var c = Ui.Card(child);
        c.Padding = new Thickness(16, 12, 16, 14);
        c.Margin = new Thickness(0, 12, 0, 0);
        return c;
    }

    /// <summary>The Update or downgrade window. In design A the same controls live on the About page.</summary>
    public Task OpenVersionPickerAsync()
    {
        ShowTab(SettingsTabs.About);
        return ShowVersionPickerAsync(Window.GetWindow(this));
    }

    /// <summary>The height of one version line in the Update or downgrade window. It was 48 in the list of design UD1.</summary>
    public const double VersionLineHeight = 36;

    /// <summary>One line of the Update or downgrade list. <see cref="Release"/> is null on the current version's own line.</summary>
    private sealed record VersionLine(ReleaseInfo? Release, bool Older, bool IsCurrent, string Version, string Page, Border Row, RadioButton Pick);

    /// <summary>
    /// The Update or downgrade window: one window with ONE list (design UD2 revision 4, option B, 12 Dec 2026).
    /// Newest first: the new versions on top, the current version in its place (light yellow), the old versions
    /// below. Nothing folds and there are no headings; two tags on every line say what it is (New / Current / Old,
    /// then Release / Beta). Three filters (All, Release, Beta) work on the whole list, and one "What's changed"
    /// button at the bottom left opens the release notes of the selected line. Nothing installs until the action
    /// button is pressed; a beta and every downgrade ask first.
    /// </summary>
    public static async Task ShowVersionPickerAsync(Window? owner)
    {
        if (App.Updates is not { Busy: false } coordinator) return;
        IReadOnlyList<ReleaseInfo> catalog;
        try { catalog = await coordinator.ListVersionsAsync(CancellationToken.None); }
        catch (Exception ex) { Ui.Info("Could not load the versions from GitHub: " + ex.Message); return; }

        var current = UpdateService.CurrentDisplayVersion;
        var newer = VersionWindows.Side(catalog, current, older: false);
        var olderSide = VersionWindows.Side(catalog, current, older: true);
        var window = new Window
        {
            Title = VersionWindows.Title,
            Width = 700, Height = 620, MinWidth = 540, MinHeight = 440,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner, ShowInTaskbar = false,
        };
        window.SetResourceReference(Window.BackgroundProperty, "SurfaceBrush");
        // Plain TextBlocks inherit this, so labels stay readable on the dark designs' surface.
        window.SetResourceReference(Window.ForegroundProperty, "InkBrush");
        var root = new DockPanel { Margin = new Thickness(20) };
        var head = new StackPanel();
        DockPanel.SetDock(head, Dock.Top);
        head.Children.Add(Ui.H2(VersionWindows.Heading));
        head.Children.Add(new TextBlock { Text = VersionWindows.Lead, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8), Foreground = Ui.Res("InkSubtleBrush") });
        // Shown only while updates are really paused (a downgrade switched automatic checks off). A version
        // chosen as an ordinary update, with automatic checks still on, is not a pause and says nothing here.
        if (AppState.Current.Settings is { UpdatePinnedVersion: { Length: > 0 } pinned } versionSettings &&
            UpdateLogic.ChecksPaused(pinned, versionSettings.UpdateAutoCheck))
        {
            var pinLabel = new TextBlock { Text = $"Pinned to v{pinned}: automatic checks are paused.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            var unpin = new Button { Content = "Resume updates", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8) };
            unpin.Click += (_, _) =>
            {
                coordinator.ClearVersionPin(resumeAutoCheck: true);
                pinLabel.Text = "Updates resumed: automatic checks are on again.";
                unpin.IsEnabled = false;
            };
            head.Children.Add(pinLabel);
            head.Children.Add(unpin);
        }
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(chips);
        root.Children.Add(head);

        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(foot, Dock.Bottom);
        // One button for every line, at the bottom left: the release notes of the selected version.
        var changes = new Button { Content = VersionWindows.ChangedLink, IsEnabled = false, Padding = new Thickness(14, 7, 14, 7) };
        var changesVersion = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), Foreground = Ui.Res("InkSubtleBrush") };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(10, 0, 0, 0) };
        var apply = new Button { Content = VersionWindows.Action(null, false), IsEnabled = false, Padding = new Thickness(16, 7, 16, 7) };
        apply.Style = (Style)Application.Current.Resources["Primary"];
        DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(apply, Dock.Right);
        DockPanel.SetDock(changes, Dock.Left); DockPanel.SetDock(changesVersion, Dock.Left);
        foot.Children.Add(cancel); foot.Children.Add(apply); foot.Children.Add(changes); foot.Children.Add(changesVersion);
        root.Children.Add(foot);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 34, Margin = new Thickness(0, 8, 0, 0), Foreground = Ui.Res("InkSubtleBrush") };
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);

        // ONE scrolling list, newest first: the new versions, the current version in its place, the old versions.
        var list = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        window.Content = root;

        // The current version's line is light yellow in every design, so its words have fixed dark colours.
        var yellow = Ui.Hex("#FEF9C3");
        var yellowEdge = Ui.Hex("#CA8A04");
        var onYellow = Ui.Hex("#1B1B1F");

        var filter = 0;
        VersionLine? selected = null;
        var lines = new List<VersionLine>();
        var chipButtons = new List<RadioButton>();
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            var chip = Ui.Chip(VersionWindows.FilterText(VersionWindows.Filters[i], VersionWindows.Count(newer, olderSide, i)), "versionfilter",
                i == 0, () => { filter = index; Populate(); });
            chip.Margin = new Thickness(0, 0, 8, 6);
            chipButtons.Add(chip);
            chips.Children.Add(chip);
        }

        // A small rounded tag: New / Current / Old, Release / Beta, Latest.
        Border Tag(string words, System.Windows.Media.Brush? background, System.Windows.Media.Brush edge, System.Windows.Media.Brush ink, double width = double.NaN, bool bold = false) => new()
        {
            Child = new TextBlock { Text = words, FontSize = 12, FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold, Foreground = ink,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Background = background, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 0, 8, 1), MinHeight = 18, Width = width, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };

        void Mark()
        {
            foreach (var line in lines)
            {
                var on = ReferenceEquals(line, selected);
                line.Row.BorderBrush = on ? Ui.Res("AccentBrush") : line.IsCurrent ? yellowEdge : Ui.Res("BorderBrush");
                line.Row.BorderThickness = new Thickness(on ? 2 : 1);
            }
        }

        void ShowSelection()
        {
            var release = selected?.Release;
            var older = selected is { Older: true };
            var isCurrent = selected is { IsCurrent: true };
            apply.IsEnabled = release is not null;
            apply.Content = VersionWindows.Action(release, older, isCurrent);
            // An older version turns the same button into "Downgrade to", in the second colour.
            if (older) { apply.Background = Ui.Hex("#B45309"); apply.Foreground = System.Windows.Media.Brushes.White; apply.BorderBrush = Ui.Hex("#B45309"); }
            else { apply.ClearValue(Control.BackgroundProperty); apply.ClearValue(Control.ForegroundProperty); apply.ClearValue(Control.BorderBrushProperty); }
            status.Text = VersionWindows.Status(release, older, VersionWindows.Apply(newer, filter).Count, VersionWindows.Apply(olderSide, filter).Count, isCurrent);
            changes.IsEnabled = selected is not null;
            changesVersion.Text = selected is null ? "" : "v" + selected.Version;
            Mark();
        }

        // One line, 36 high: its round selector, two tags (New / Current / Old, then Release / Beta) and the version.
        VersionLine AddLine(ReleaseInfo? release, bool older)
        {
            var isCurrent = release is null;
            var version = release?.DisplayVersion ?? current;
            var beta = release?.IsBeta ?? UpdateLogic.IsBetaVersion(current);
            var latest = release is not null && !older && VersionWindows.IsLatest(newer, release);
            var tags = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            tags.Children.Add(isCurrent
                ? Tag(VersionWindows.CurrentTag, Ui.Hex("#FDE68A"), yellowEdge, Ui.Hex("#713F12"), width: 66, bold: true)
                : older
                    ? Tag(VersionWindows.OldTag, null, Ui.Res("InkSubtleBrush"), Ui.Res("InkSubtleBrush"), width: 66, bold: true)
                    : Tag(VersionWindows.NewTag, Ui.Res("AccentSoftBrush"), Ui.Res("AccentBrush"), Ui.Res("AccentInkBrush"), width: 66, bold: true));
            tags.Children.Add(new TextBlock { Text = "v" + version, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            var channel = beta ? (isCurrent ? Ui.Hex("#8A5A00") : Ui.Res("AmberBrush")) : (isCurrent ? Ui.Hex("#15803D") : Ui.Res("SuccessBrush"));
            tags.Children.Add(Tag(VersionWindows.ChannelTag(beta), null, channel, channel));
            if (latest) tags.Children.Add(Tag("Latest", null, Ui.Res("AccentBrush"), Ui.Res("AccentInkBrush")));
            var pick = new RadioButton
            {
                GroupName = "remindlyversions", VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(8, 0, 0, 0), Content = tags,
            };
            System.Windows.Automation.AutomationProperties.SetName(pick, release is null ? VersionWindows.CurrentLine(current) : VersionWindows.Line(release, older, latest));
            if (isCurrent) pick.Foreground = onYellow;
            else pick.SetResourceReference(Control.ForegroundProperty, "InkBrush");
            var row = new Border { Child = pick, MinHeight = VersionLineHeight, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 0, 4) };
            if (isCurrent) row.Background = yellow;
            var page = release is null ? VersionWindows.CurrentPage(catalog, current) : VersionWindows.Page(release);
            var line = new VersionLine(release, older, isCurrent, version, page, row, pick);
            pick.Checked += (_, _) => { selected = line; ShowSelection(); };
            lines.Add(line);
            list.Children.Add(row);
            return line;
        }

        void AddEmpty(bool older) => list.Children.Add(new TextBlock
        {
            Text = VersionWindows.Empty(older, filter), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(16, 8, 16, 12), Foreground = Ui.Res("InkSubtleBrush"),
        });

        void Populate()
        {
            var keep = selected?.Release?.DisplayVersion;
            var keepCurrent = selected is { IsCurrent: true };
            var newerShown = VersionWindows.Apply(newer, filter);
            var olderShown = VersionWindows.Apply(olderSide, filter);
            list.Children.Clear();
            lines.Clear();
            selected = null;
            foreach (var release in newerShown) AddLine(release, older: false);
            if (newerShown.Count == 0) AddEmpty(older: false);
            var currentLine = AddLine(null, older: false);
            foreach (var release in olderShown) AddLine(release, older: true);
            if (olderShown.Count == 0) AddEmpty(older: true);
            // The newest release is chosen when the window opens; an older version is never chosen for the user:
            // with nothing newer to offer, the current version's own line is the selected one.
            var chosen = keepCurrent ? null : VersionWindows.Preselect(newerShown, olderShown, keep);
            (chosen is null ? currentLine : lines.First(l => ReferenceEquals(l.Release, chosen))).Pick.IsChecked = true;
            ShowSelection();
        }

        changes.Click += (_, _) => { if (selected is { } line) InstallInfo.OpenUrl(line.Page); };
        cancel.Click += (_, _) => window.Close();
        apply.Click += async (_, _) =>
        {
            if (selected is not { Release: { } release }) return;
            var older = selected.Older;
            var question = VersionWindows.Question(current, release, older);
            // A build from before profiles opens the first profile only; the others stay on this PC untouched.
            if (!UpdateLogic.SupportsProfiles(release.DisplayVersion) && ProfileHub.List.Count > 1)
                question = (question ?? $"Install v{release.DisplayVersion}?") +
                    $"\n\nVersion {release.DisplayVersion} has no profiles: only the first profile ({Profiles.Find(ProfileHub.List, Profiles.DefaultId)?.Name ?? Profiles.DefaultName}) opens until you update again. " +
                    "The other profiles stay on this PC and come back with the next update.";
            // A build from before 2.26.0 cannot open another default profile: it always opens the first one.
            var defaultWarning = UpdateLogic.DefaultProfileWarning(release.DisplayVersion,
                Profiles.Find(ProfileHub.List, Profiles.DefaultId) != null,
                Profiles.DefaultOf(ProfileHub.List).Id == Profiles.DefaultId,
                Profiles.DefaultOf(ProfileHub.List).Name);
            if (defaultWarning.Length > 0)
                question = (question ?? $"Install v{release.DisplayVersion}?") + defaultWarning;
            if (question is not null && MessageBox.Show(window, question, VersionWindows.QuestionTitle(older), MessageBoxButton.YesNo,
                    older ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

            // An installed copy downgrades like a portable one (issue #12): the chosen version's own Setup runs
            // silently after the data backup. The build's install test proves it against the newest release.
            // Dialog 3.5: with several profiles open the update closes and reopens all of them — say so first.
            if (!ProfileUi.ConfirmUpdateAll()) return;
            window.Close();
            try { await coordinator.InstallSelectedAsync(release); }
            catch (Exception ex) { Ui.Info("The selected version could not be installed: " + ex.Message); }
        };
        Populate();
        window.ShowDialog();
    }

    private void Import()
    {
        var dlg = new OpenFileDialog { Filter = "Remindly backup (*.json)|*.json|All files|*.*", Title = "Import a Remindly backup (Android or Windows)" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var blob = DataStore.Parse(File.ReadAllText(dlg.FileName));
            if (blob == null) { Ui.Info("That file is not a Remindly backup."); return; }
            var snap = AppState.Current.TakeSnapshot();
            var r = AppState.Current.Import(blob);
            Ui.Info($"Imported from {(r.FromAndroid ? "your phone" : "a Windows backup")}:\n\n• {r.Items} task / Learn / Buy item(s) new or newer\n• {r.Lists} new list(s)\n• {r.Calls} call-back(s)\n• {r.Shops} shop(s), {r.Products} product(s)");
            App.Current.Main.Snack("Backup imported", () => AppState.Current.Restore(snap));
        }
        catch (Exception ex)
        {
            Log.Error("Import failed", ex);
            Ui.Info("Import failed: " + ex.Message);
        }
    }

    /// <summary>Brings a set-aside copy back by merging it into the data on this PC (newer record wins), with Undo.</summary>
    private void RestoreSetAside(string path)
    {
        try
        {
            var s = AppState.Current.Settings;
            var where = string.IsNullOrEmpty(s.CloudLinkedUid) ? "the data on this PC"
                : $"the data on this PC, which syncs to {(string.IsNullOrWhiteSpace(s.CloudLinkedEmail) ? "the linked Google ID" : s.CloudLinkedEmail)}";
            if (!Ui.Confirm($"Restore {Path.GetFileName(path)}?\n\nIts records are added to {where}. The set-aside file is kept.")) return;
            var blob = DataStore.Parse(File.ReadAllText(path));
            if (blob == null) { Ui.Info("That set-aside file could not be read. It was left untouched."); return; }
            var snap = AppState.Current.TakeSnapshot();
            var r = AppState.Current.Import(blob);
            App.Current.Main.Snack($"Restored {r.Items} item(s), {r.Calls} call-back(s) and {r.Lists} list(s)", () => AppState.Current.Restore(snap));
        }
        catch (Exception ex)
        {
            Log.Error("Restoring set-aside data failed", ex);
            Ui.Info("Restore failed: " + ex.Message);
        }
    }

    private void DeleteSetAside(string path)
    {
        try
        {
            if (!Remindly.Core.Sync.LoginCheck.IsSetAsideFile(path)) return;
            if (!Ui.Confirm($"Delete {Path.GetFileName(path)} for good?\n\nThis set-aside copy cannot be recovered afterwards.")) return;
            File.Delete(path);
            Refresh();
        }
        catch (Exception ex)
        {
            Log.Error("Deleting set-aside data failed", ex);
            Ui.Info("Delete failed: " + ex.Message);
        }
    }

    private void Export()
    {
        var dlg = new SaveFileDialog { Filter = "Remindly backup (*.json)|*.json", FileName = $"remindly-windows-{DateTime.Now:yyyy-MM-dd}.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            AppState.Current.Export(dlg.FileName);
            App.Current.Main.Snack("Backup saved");
        }
        catch (Exception ex) { Ui.Info("Export failed: " + ex.Message); }
    }
}
