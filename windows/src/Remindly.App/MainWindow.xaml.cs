using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Remindly.App.Services;
using Remindly.App.Views;
using Remindly.Core;
using Remindly.Core.Updates;

namespace Remindly.App;

/// <summary>A screen that redraws itself from AppState.</summary>
public interface IPage
{
    void Refresh();
}

/// <summary>
/// A page that hands its place to the page that replaces it when the look changes (round 3, step 6): the list that
/// is open, the way back, the search words and an unfinished draft. See <see cref="MainWindow.Restyle"/>.
/// </summary>
public interface IKeepsPlace
{
    object Place();
    void TakePlace(object place);
}

/// <summary>A page with its own place for the message strip: directly under its buttons (round 3, design A).</summary>
public interface IMessageHost
{
    /// <summary>Null when this page's design keeps the message bar at the bottom of the window.</summary>
    ContentControl? MessageHost { get; }
}

/// <summary>One entry of a design's menu.</summary>
public sealed record NavEntry(TabItem Tab, string Label, string Glyph, int? Count);

public partial class MainWindow : Window
{
    private readonly Dictionary<TabItem, FrameworkElement> _pages = new();
    private readonly DispatcherTimer _snackTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private Action? _undo, _second;
    private string? _undoLabel, _secondLabel;
    private Button? _messageSecond;
    private TextBlock? _messageUndoText, _messageSecondText;
    private string? _snackMessage;
    private Border? _messageStrip;
    private TextBlock? _messageText;
    private Button? _messageUndo;
    private bool _shop;
    private IShell? _shell;
    private Button? _updateButton;
    private Button? _accountButton;
    private Button? _profileButton;

    /// <summary>The page area; each design's shell places it.</summary>
    public ContentControl Page { get; } = new() { Focusable = false };

    /// <summary>Design A's place for a message on a page without its own: top left, above the page.</summary>
    public ContentControl MessageSlot { get; } = new()
    { Focusable = false, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };

    /// <summary>Holds the top-right "Update to vx.y.z" button; collapsed unless GitHub offered a newer eligible version.</summary>
    public Border UpdateSlot { get; } = new() { VerticalAlignment = VerticalAlignment.Center };

    public MainWindow()
    {
        InitializeComponent();
        Title = $"Remindly {UpdateService.CurrentDisplayVersion}";
        Theme.Dress(this, ground: false, part: TextStyleRules.Base);
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        _snackTimer.Tick += (_, _) => HideSnack();
        AppState.Current.Changed += () =>
        {
            // A tab the phone just hid: move to the first one it shows, as the phone does.
            if (HiddenByPhone(SelectedTab)) { UpdateTabVisibility(); Go(HomeTab()); }
            (Page.Content as IPage)?.Refresh();
            _shell?.Sync();
        };
        // Login check: after a set-aside an Undo still on screen holds a record of the previous Google ID and
        // would write it back into the newly linked account. Drop it, and any countdown of a removed card.
        AppState.Current.DataSetAside += () => { HideSnack(); DoneFlow.CancelAll(); App.Reminders?.CloseAlerts(); };
        // A countdown started or was cancelled: redraw so its card shows (or drops) the "Moving to Done" chip.
        DoneFlow.Changed += () => (Page.Content as IPage)?.Refresh();
        if (App.Updates != null) App.Updates.Changed += () => Dispatcher.BeginInvoke(RefreshUpdateBanner);
        if (App.Cloud != null) App.Cloud.Changed += () => Dispatcher.BeginInvoke(RefreshAccountButton);
        // A profile was added, renamed or recoloured (here or in another window): the chip, the title and the stripe follow.
        ProfileHub.Changed += () => Dispatcher.BeginInvoke(RefreshProfile);
        Activated += (_, _) => ProfileHub.Refresh();
        SizeChanged += (_, e) =>
        {
            if (e.PreviousSize.Width < NarrowWidth != e.NewSize.Width < NarrowWidth) RefreshProfile();
        };
        Loaded += (_, _) => RefreshUpdateBanner();
        PreviewKeyDown += OnShortcut;
        _shop = AppState.Current.Settings.LastMode == "SHOP";
        BuildShell();
        SetMode(AppState.Current.Settings.LastMode, initial: true);
    }

    public string VersionLabel => $"Version {UpdateService.CurrentDisplayVersion} · {InstallInfo.ModeLabel}";

    /// <summary>A test build (x.y.z-betaNNN): every design shows a small Beta chip next to the version.</summary>
    public bool IsBetaBuild => Remindly.Core.Info.BuildInfo.IsBeta(UpdateService.CurrentDisplayVersion);

    /// <summary>ⓘ next to the version, F1 and About (Settings → About in designs B, C and D) open the Info window.</summary>
    public InfoWindow OpenInfo(string tab = InfoWindow.BuildTab) => InfoWindow.Open(tab);

    public BuyView Buy => (BuyView)PageFor(BuyTab);

    public bool IsShop => _shop;

    public string Design => Theme.Design;

    public TabItem? SelectedTab => NavTabs.SelectedItem as TabItem;

    private bool HubDesign => Theme.Design == Designs.Hub;

    /// <summary>Round 3, step 5 (design A): the Bin and About are pages in the menu, and the account card sits at its foot.</summary>
    public bool OwnPages => Designs.OwnPages(Theme.Design);

    /// <summary>The account and sync chip. Design A's shell places it at the bottom of the menu as a card.</summary>
    public Button? AccountCard => OwnPages ? _accountButton : null;

    /// <summary>Redraws the menu after a move inside a page (opening a list changes which entry is selected).</summary>
    public void SyncShell() => _shell?.Sync();

    /// <summary>Records in the Bin, for the menu; null when the phone's Count badges are off.</summary>
    public int? BinCount => AppState.Current.Phone.Badges ? AppState.Current.BinCount : null;

    private TaskList? PendingList => TaskLists.Pending(AppState.Current.Settings.TaskLists);

    /// <summary>Active tasks in Today's Pending, for the menu.</summary>
    public int? PendingCount
    {
        get
        {
            var s = AppState.Current;
            if (!s.Phone.Badges) return null;
            return PendingList is { } list ? ItemsView.ListMembers(list.Id).Count(i => !i.Done) : 0;
        }
    }

    /// <summary>True while the Tasks page shows the list Today's Pending.</summary>
    public bool PendingOpen => SelectedTab == TasksTab && Page.Content is ItemsView view && PendingList is { } list &&
        view.CurrentLocation.ListId == list.Id;

    /// <summary>Menu → Today's Pending: the Tasks page, inside that list.</summary>
    public void OpenPending()
    {
        Go(TasksTab);
        if (SelectedTab == TasksTab && PageFor(TasksTab) is ItemsView view) view.OpenTaskList(ItemsView.PendingListId());
    }

    /// <summary>Settings on the Alerts tab: where the Today's Pending alarm is set (2.45).</summary>
    public void OpenAlertSettings()
    {
        Go(SettingsTab);
        if (PageFor(SettingsTab) is SettingsView settings) settings.ShowTab(SettingsTabs.Alerts);
    }

    /// <summary>Menu → Tasks: the Tasks page as it was left; a second click (or a click from Today's Pending) shows the lists.</summary>
    public void OpenTasks()
    {
        bool already = SelectedTab == TasksTab;
        Go(TasksTab);
        if (already && Page.Content is ItemsView view && !view.CurrentLocation.IsOverview) view.ShowTaskLists();
    }

    private FrameworkElement PageFor(TabItem tab)
    {
        if (_pages.TryGetValue(tab, out var p)) return p;
        FrameworkElement page = tab == TodayTab ? new TodayHubView()
            : tab == TasksTab ? new ItemsView(Tab.TASKS)
            : tab == LearnTab ? new ItemsView(Tab.LEARN)
            : tab == CallsTab ? new CallsView()
            : tab == OverviewTab ? new ShopHubView()
            : tab == BuyTab ? new BuyView()
            : tab == ShopsTab ? new ShopsView()
            : tab == ProductsTab ? new ProductsView()
            : tab == BinTab ? new BinView()
            : tab == AboutTab ? new AboutView()
            : new SettingsView();
        // Step 6: after a change of text style or buttons side the new page continues where the old one was.
        if (_places.Remove(tab, out var place) && page is IKeepsPlace keeper) keeper.TakePlace(place);
        _pages[tab] = page;
        return page;
    }

    // ───────────────────────── design (Settings → Appearance) ─────────────────────────

    /// <summary>Settings → Appearance: remembers the design on this PC and switches to it.</summary>
    public void ChooseDesign(string design)
    {
        var code = Designs.Normalize(design);
        if (AppState.Current.Settings.Design != code) AppState.Current.UpdateSettingsQuiet(x => x with { Design = code });
        _places.Clear();   // choosing a design starts every page afresh (step 6 keeps places only across a restyle)
        ApplyDesign(code);
    }

    private readonly Dictionary<TabItem, object> _places = new();

    /// <summary>
    /// Step 6: Settings → Appearance changed how every page is drawn (text styles, the size for the whole app, the
    /// buttons side, coloured text). All pages are rebuilt in the same design, and each page that has a place —
    /// the open list and the way back, the search, an unfinished draft — continues from it.
    /// </summary>
    public void Restyle()
    {
        // A place that no page has taken yet stays: after two changes in a row the Tasks page was never rebuilt in
        // between, and it must still continue from where it was. Only pages that exist now give a newer place.
        foreach (var (tab, page) in _pages)
            if (page is IKeepsPlace keeper) _places[tab] = keeper.Place();
        ApplyDesign(Theme.Design);
    }

    /// <summary>Switches the whole window to another design; the current mode and screen are kept.</summary>
    public void ApplyDesign(string design)
    {
        if (Designs.Normalize(design) != Theme.Design) _places.Clear();   // another design starts its pages afresh, as before
        var keep = SelectedTab;
        Theme.Apply(design, _shop ? "SHOP" : "TASK");
        FontSize = TextLook.Size(14);   // step 6: the window's own text follows the size chosen for everything
        _pages.Clear();
        Page.Content = null;
        BuildShell();
        UpdateTabVisibility();
        var target = keep != null && keep.Visibility == Visibility.Visible ? keep : HomeTab();
        if (!ReferenceEquals(NavTabs.SelectedItem, target)) NavTabs.SelectedItem = target;
        ShowSelected();
        RefreshUpdateBanner();
    }

    private void BuildShell()
    {
        Detach(Page);
        Detach(UpdateSlot);
        Detach(MessageSlot);
        BuildMessageStrip();
        _updateButton = BuildUpdateButton();
        _accountButton = Ui.Btn("Sign in with Google", () =>
        {
            Go(SettingsTab);
            if (PageFor(SettingsTab) is SettingsView settings) settings.OpenCloudWizard();
        });
        _accountButton.Margin = new Thickness(0, 0, 10, 0);
        _profileButton = BuildProfileButton();
        // Design A (round 3): the account chip is a card at the bottom of the menu, not a chip at the top right.
        UpdateSlot.Child = OwnPages ? Ui.Row(_profileButton, _updateButton) : Ui.Row(_profileButton, _accountButton, _updateButton);
        _shell = Shells.Create(Theme.Design, this);
        ShellHost.Content = _shell.Root;
        _shell.Sync();
        RefreshUpdateBanner();
        RefreshAccountButton();
        RefreshProfile();
    }

    // ───────────────────────── profiles (design D3) ─────────────────────────

    private const double NarrowWidth = 1000;

    /// <summary>The profile chip beside the sync chip, in every design: "W Work ▾" opens the profile menu.</summary>
    private Button BuildProfileButton()
    {
        var b = Ui.Btn("", () => { });
        b.Margin = new Thickness(0, 0, 10, 0);
        b.Click += (_, _) => ProfileUi.Menu(b).IsOpen = true;
        System.Windows.Automation.AutomationProperties.SetAutomationId(b, "profile-chip");
        return b;
    }

    /// <summary>
    /// The chip always shows this window's profile ("Default" until it is renamed). The title and the colour stripe
    /// name the profile only once a second profile exists, so a PC with one profile looks as it did before.
    /// </summary>
    private void RefreshProfile()
    {
        var me = ProfileHub.Me;
        Title = Profiles.WindowTitle($"Remindly {UpdateService.CurrentDisplayVersion}", ProfileHub.List, ProfileHub.Id);
        ProfileStripe.Visibility = ProfileHub.ShowsIdentity ? Visibility.Visible : Visibility.Collapsed;
        ProfileStripe.Background = Ui.Hex(me.Colour);
        if (_profileButton == null) return;
        var name = Ui.Text(me.Name, 13.5, wrap: false);
        name.MaxWidth = 130;
        // A narrow window keeps the dot and the arrow only, so the sync chip and the update button stay in view.
        name.Visibility = ActualWidth > 0 && ActualWidth < NarrowWidth ? Visibility.Collapsed : Visibility.Visible;
        _profileButton.Content = Ui.Row(ProfileUi.Dot(me, 18), name, Ui.Text("  ▾", 12, color: Ui.Res("InkSubtleBrush"), wrap: false));
        System.Windows.Automation.AutomationProperties.SetName(_profileButton, $"Profile {me.Name}");
        _profileButton.ToolTip = $"Profiles on this PC · {Profiles.CountLabel(ProfileHub.List)}";
    }

    /// <summary>"Manage profiles…": Settings, scrolled to the Profiles section.</summary>
    public void OpenProfileSettings()
    {
        App.Current.ShowMain();
        Go(SettingsTab);
        if (PageFor(SettingsTab) is SettingsView settings) settings.ShowProfiles();
    }

    /// <summary>Opens the sign-in wizard; with checkNow an ID that is already signed in goes straight to its account check.</summary>
    public void OpenAccountSetup(bool checkNow = false)
    {
        App.Current.ShowMain();
        Go(SettingsTab);
        if (PageFor(SettingsTab) is SettingsView settings) settings.OpenCloudWizard(checkNow);
    }

    private static void Detach(FrameworkElement e)
    {
        switch (e.Parent)
        {
            case Panel p: p.Children.Remove(e); break;
            case Decorator d: d.Child = null; break;
            case ContentControl c: c.Content = null; break;
        }
    }

    private Button BuildUpdateButton()
    {
        var b = new Button { Margin = new Thickness(0), Padding = new Thickness(14, 7, 14, 7), FontWeight = FontWeights.SemiBold };
        switch (Theme.Design)
        {
            case Designs.Board:
                b.Background = Ui.Res("AmberSoftBrush");
                b.BorderBrush = Ui.Res("AmberSoftBrush");
                b.Foreground = Ui.Res("AmberBrush");
                break;
            case Designs.Hub:
                b.Style = (Style)FindResource("Primary");
                b.Margin = new Thickness(0);
                b.Padding = new Thickness(16, 9, 16, 9);
                break;
            default:
                b.Background = Brushes.Transparent;
                b.BorderBrush = Ui.Res("AccentBrush");
                b.Foreground = Ui.Res("AccentBrush");
                break;
        }
        b.Click += UpdateBannerButton_Click;
        return b;
    }

    // ───────────────────────── mode + navigation ─────────────────────────

    public void SetMode(string mode, bool initial = false)
    {
        bool shop = mode == "SHOP";
        bool changed = shop != _shop;
        _shop = shop;
        App.ApplyMode(shop ? "SHOP" : "TASK");
        if (changed) BuildShell();
        UpdateTabVisibility();
        if (NavTabs.SelectedItem is not TabItem sel || sel.Visibility != Visibility.Visible || initial || changed)
            NavTabs.SelectedItem = HomeTab();
        if (!initial && AppState.Current.Settings.LastMode != (shop ? "SHOP" : "TASK"))
            AppState.Current.UpdateSettingsQuiet(s => s with { LastMode = shop ? "SHOP" : "TASK" });
        ShowSelected();
    }

    public void ToggleMode() => SetMode(_shop ? "TASK" : "SHOP");

    private TabItem HomeTab() => _shop ? (HubDesign ? OverviewTab : BuyTab) : (HubDesign ? TodayTab : FirstTaskTab());

    /// <summary>The first task-mode tab the phone shows (Android firstVisibleTab), else Settings.</summary>
    private TabItem FirstTaskTab()
    {
        var phone = AppState.Current.Phone;
        return phone.ShowTasks ? TasksTab : phone.ShowLearn ? LearnTab : phone.ShowCalls ? CallsTab : SettingsTab;
    }

    private bool HiddenByPhone(TabItem? tab)
    {
        var phone = AppState.Current.Phone;
        return tab == TasksTab && !phone.ShowTasks || tab == LearnTab && !phone.ShowLearn || tab == CallsTab && !phone.ShowCalls;
    }

    private void UpdateTabVisibility()
    {
        TodayTab.Visibility = !_shop && HubDesign ? Visibility.Visible : Visibility.Collapsed;
        OverviewTab.Visibility = _shop && HubDesign ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in new[] { TasksTab, LearnTab, CallsTab }) t.Visibility = _shop || HiddenByPhone(t) ? Visibility.Collapsed : Visibility.Visible;
        foreach (var t in new[] { BuyTab, ShopsTab, ProductsTab }) t.Visibility = _shop ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in new[] { BinTab, AboutTab }) t.Visibility = OwnPages ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Go(TabItem tab)
    {
        if (tab == TodayTab && !HubDesign) tab = TasksTab;
        if (HiddenByPhone(tab)) tab = FirstTaskTab();   // never open a tab the phone hides (quick views, shortcuts, alerts)
        if (tab == OverviewTab && !HubDesign) tab = BuyTab;
        // Those designs keep both inside Settings, each on its own tab there (2.39).
        string? settingsTab = null;
        if ((tab == BinTab || tab == AboutTab) && !OwnPages)
        {
            settingsTab = tab == BinTab ? SettingsTabs.Bin : SettingsTabs.About;
            tab = SettingsTab;
        }
        bool shopTab = tab == BuyTab || tab == ShopsTab || tab == ProductsTab || tab == OverviewTab;
        bool taskTab = tab == TasksTab || tab == LearnTab || tab == CallsTab || tab == TodayTab;
        if (shopTab && !_shop) SetMode("SHOP");
        if (taskTab && _shop) SetMode("TASK");
        NavTabs.SelectedItem = tab;
        ShowSelected();
        if (settingsTab != null && PageFor(SettingsTab) is SettingsView settings) settings.ShowTab(settingsTab);
    }

    public TabItem TabFor(Tab t) => t switch { Tab.SHOP => BuyTab, Tab.LEARN => LearnTab, _ => TasksTab };

    /// <summary>Every screen of the current design (the smoke test walks these).</summary>
    public IEnumerable<TabItem> AllTabs => HubDesign
        ? new[] { TodayTab, TasksTab, LearnTab, CallsTab, OverviewTab, BuyTab, ShopsTab, ProductsTab, SettingsTab }
        : OwnPages ? new[] { TasksTab, LearnTab, CallsTab, BuyTab, ShopsTab, ProductsTab, BinTab, SettingsTab, AboutTab }
        : new[] { TasksTab, LearnTab, CallsTab, BuyTab, ShopsTab, ProductsTab, SettingsTab };

    /// <summary>The menu for the current mode, with live counts.</summary>
    public List<NavEntry> NavEntries()
    {
        var s = AppState.Current;
        var phone = s.Phone;
        // The phone's Count badges switch (approved S9): no counts when it is off.
        int? Open(Tab t) => phone.Badges ? s.LiveItems(t).Count(i => !i.Done) : null;
        var list = new List<NavEntry>();
        if (_shop)
        {
            if (HubDesign) list.Add(new NavEntry(OverviewTab, "Overview", Glyphs.Home, null));
            list.Add(new NavEntry(BuyTab, "Buy", Glyphs.Cart, Open(Tab.SHOP)));
            list.Add(new NavEntry(ShopsTab, "Shops", Glyphs.Shop, phone.Badges ? s.Shops.Count : null));
            list.Add(new NavEntry(ProductsTab, "Products", Glyphs.Package, phone.Badges ? s.Products.Count : null));
        }
        else
        {
            if (HubDesign) list.Add(new NavEntry(TodayTab, "Today", Glyphs.Home, null));
            // The phone's Visible tabs (approved S8): a tab hidden on the phone is hidden here too.
            if (phone.ShowTasks) list.Add(new NavEntry(TasksTab, "Tasks", Glyphs.Tasks, Open(Tab.TASKS)));
            if (phone.ShowLearn) list.Add(new NavEntry(LearnTab, "Learn", Glyphs.Learn, Open(Tab.LEARN)));
            if (phone.ShowCalls) list.Add(new NavEntry(CallsTab, "Calls", Glyphs.Phone, phone.Badges ? s.LiveCalls().Count(c => !c.Done) : null));
        }
        return list;
    }

    private void ShowSelected()
    {
        if (ShellHost == null || NavTabs?.SelectedItem is not TabItem t) return; // selection events arrive during InitializeComponent
        var page = PageFor(t);
        if (!ReferenceEquals(Page.Content, page)) Page.Content = page;
        (page as IPage)?.Refresh();
        _shell?.Sync();
        PlaceSnack();   // a message still on screen follows to the page now shown
    }

    private void NavTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource == NavTabs) ShowSelected();
    }

    /// <summary>F1 Info · Ctrl+K command bar (Command Dark) · Ctrl+1…4 menu entries (then Settings) · Ctrl+M Task / Shop · Ctrl+N new task / Learn item.</summary>
    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None) { OpenInfo(); e.Handled = true; return; }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.K && _shell?.FocusCommand() == true) { e.Handled = true; return; }
        if (e.Key == Key.M) { ToggleMode(); e.Handled = true; return; }
        if (e.Key == Key.N && (SelectedTab == TasksTab || SelectedTab == LearnTab || SelectedTab == TodayTab))
        {
            ItemEditor.New(SelectedTab == LearnTab ? Tab.LEARN : Tab.TASKS);
            e.Handled = true;
            return;
        }
        int n = e.Key switch { Key.D1 => 0, Key.D2 => 1, Key.D3 => 2, Key.D4 => 3, _ => -1 };
        var entries = NavEntries();
        if (n >= 0 && n < entries.Count) { Go(entries[n].Tab); e.Handled = true; }
        else if (n == entries.Count) { Go(SettingsTab); e.Handled = true; } // three sections: Ctrl+4 is Settings
    }

    // ───────────────────────── entry points (tray, alerts) ─────────────────────────

    public void OpenItem(Item item)
    {
        App.Current.ShowMain();
        if (item.Tab == Tab.SHOP && ShopLists.ListIdOf(item, AppState.Current.Settings.ShopLists) is long lid)
        {
            Go(BuyTab);
            Buy.OpenList(lid);
        }
        else Go(TabFor(item.Tab));
        ItemEditor.Edit(item);
    }

    public void OpenList(long listId)
    {
        App.Current.ShowMain();
        Go(BuyTab);
        Buy.OpenList(listId);
    }

    public void NewItemFromTray()
    {
        Go(TasksTab);
        ItemEditor.New(Tab.TASKS);
    }

    // ───────────────────────── snackbar ─────────────────────────

    /// <param name="undoLabel">The words on the Undo button; "Undo" when null.</param>
    /// <param name="second">A second action beside it (design A's strip), e.g. Undo add next to Undo correction.</param>
    public void Snack(string message, Action? undo = null, string? undoLabel = null, Action? second = null, string? secondLabel = null)
    {
        _snackMessage = message;
        _undo = undo;
        _undoLabel = undoLabel;
        _second = second;
        _secondLabel = secondLabel;
        PlaceSnack();
        _snackTimer.Stop();
        _snackTimer.Interval = TimeSpan.FromSeconds(WorkspaceUi.ButtonsLeft ? 8 : 6);
        _snackTimer.Start();
    }

    /// <summary>
    /// Round 3: in design A the message and its Undo sit in a strip directly under the page's buttons, top left
    /// (a page without its own place shows it top left above the page). The other designs keep the bar at the bottom.
    /// </summary>
    private void PlaceSnack()
    {
        if (_snackMessage == null) return;
        var host = WorkspaceUi.ButtonsLeft ? (Page.Content as IMessageHost)?.MessageHost ?? MessageSlot : null;
        if (host == null || _messageStrip == null || _messageText == null || _messageUndo == null)
        {
            ClearStrip();
            SnackText.Text = _snackMessage;
            SnackUndo.Visibility = _undo == null ? Visibility.Collapsed : Visibility.Visible;
            SnackBar.Visibility = Visibility.Visible;
            return;
        }
        SnackBar.Visibility = Visibility.Collapsed;
        if (!ReferenceEquals(host.Content, _messageStrip)) { ClearStrip(); host.Content = _messageStrip; }
        _messageText.Text = _snackMessage;
        _messageUndo.Visibility = _undo == null ? Visibility.Collapsed : Visibility.Visible;
        if (_messageUndoText != null) _messageUndoText.Text = _undoLabel ?? "Undo";
        System.Windows.Automation.AutomationProperties.SetName(_messageUndo, _undoLabel ?? "Undo");
        if (_messageSecond != null && _messageSecondText != null)
        {
            _messageSecond.Visibility = _second == null ? Visibility.Collapsed : Visibility.Visible;
            _messageSecondText.Text = _secondLabel ?? "";
            System.Windows.Automation.AutomationProperties.SetName(_messageSecond, _secondLabel ?? "Second action");
        }
        host.Visibility = Visibility.Visible;
    }

    private void ClearStrip()
    {
        if (_messageStrip?.Parent is not ContentControl host) return;
        host.Content = null;
        host.Visibility = Visibility.Collapsed;
    }

    /// <summary>Built with the shell, so its colours follow the design in use.</summary>
    private void BuildMessageStrip()
    {
        ClearStrip();
        // The text has the middle column and wraps there, so Undo stays inside the page in a narrow window.
        _messageText = WorkspaceUi.Identify(Ui.Text("", 13.5), "message-text", "Message");
        _messageText.MaxWidth = 560;
        _messageUndoText = Ui.Text("Undo", 13, FontWeights.Bold, Ui.Res("AccentInkBrush"), wrap: false);
        _messageUndo = WorkspaceUi.Action("message-undo", "Undo", _messageUndoText, UndoSnack);
        _messageUndo.Padding = new Thickness(10, 3, 10, 3);
        _messageUndo.Margin = new Thickness(10, 0, 0, 0);
        // A second action for messages that offer two (Undo correction · Undo add after the check before adding).
        _messageSecondText = Ui.Text("", 13, FontWeights.Bold, Ui.Res("AccentInkBrush"), wrap: false);
        _messageSecond = WorkspaceUi.Action("message-second", "Second action", _messageSecondText, SecondSnack);
        _messageSecond.Padding = new Thickness(10, 3, 10, 3);
        _messageSecond.Margin = new Thickness(4, 0, 0, 0);
        _messageSecond.Visibility = Visibility.Collapsed;
        var tick = Ui.Glyph(Glyphs.Check, 13, Ui.Res("SuccessBrush"));
        tick.Margin = new Thickness(0, 0, 8, 0);
        _messageStrip = WorkspaceUi.Identify(new Border
        {
            Background = Ui.Res("AccentSoftBrush"), BorderBrush = Ui.Res("BorderBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 5, 6, 5), HorizontalAlignment = HorizontalAlignment.Left,
            Child = Ui.Columns("Auto,*,Auto,Auto", tick, _messageText, _messageUndo, _messageSecond),
        }, "message-strip", "Message");
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_messageStrip, System.Windows.Automation.AutomationLiveSetting.Polite);
    }

    private void HideSnack()
    {
        _snackTimer.Stop();
        SnackBar.Visibility = Visibility.Collapsed;
        ClearStrip();
        _undo = null;
        _second = null;
        _undoLabel = _secondLabel = null;
        _snackMessage = null;
    }

    /// <summary>Design 12.3 C: Ctrl+Z on the Tasks page is the Undo of the message on screen, when it has one.</summary>
    internal bool TryUndo()
    {
        if (_undo == null) return false;
        UndoSnack();
        return true;
    }

    private void UndoSnack()
    {
        var u = _undo;
        HideSnack();
        u?.Invoke();
    }

    private void SecondSnack()
    {
        var second = _second;
        HideSnack();
        second?.Invoke();
    }

    private void SnackUndo_Click(object sender, RoutedEventArgs e) => UndoSnack();

    // ───────────────────────── updates button (top right) ─────────────────────────

    private void RefreshUpdateBanner()
    {
        var u = App.Updates;
        if (_updateButton != null && u?.Last is { Status: UpdateStatus.UpdateAvailable, Release: ReleaseInfo r } &&
            UpdateLogic.IsNewer(UpdateService.CurrentDisplayVersion, r))
        {
            _updateButton.Visibility = Visibility.Visible;
            // The label stays "Update to vx.y.z" (AGENTS.md); download progress goes in the tooltip.
            _updateButton.Content = Ui.Row(Ui.Glyph(Glyphs.Download, 14, _updateButton.Foreground),
                Ui.Text($"  Update to v{r.DisplayVersion}", 13.5, FontWeights.SemiBold, _updateButton.Foreground, wrap: false));
            _updateButton.ToolTip = u.Progress >= 0 ? $"Downloading Remindly {r.DisplayVersion}… {u.Progress}%" : $"Remindly {r.DisplayVersion} is available";
            _updateButton.IsEnabled = !u.Busy;
        }
        else if (_updateButton != null) _updateButton.Visibility = Visibility.Collapsed;
    }

    private void RefreshAccountButton()
    {
        if (_accountButton == null) return;
        var cloud = App.Cloud;
        // A drawn cloud and a coloured dot replace the ☁ emoji, and the state is plain words, never "UpToDate".
        var cloudIcon = Ui.Glyph(Glyphs.Cloud, 15, Ui.Res("InkBrush"));
        cloudIcon.Margin = new Thickness(0, 0, 8, 0);
        string name;
        if (cloud?.SignedIn == true)
        {
            var status = cloud.Sync?.Status;
            var label = SyncStatusText.Label(status);
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 8, Height = 8, Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                Fill = SyncStatusText.Tone(status) switch
                {
                    SyncTone.Good => Ui.Res("SuccessBrush"),
                    SyncTone.Busy => Ui.Res("BlueBrush"),
                    SyncTone.Problem => Ui.Res("DangerBrush"),
                    _ => Ui.Res("InkSubtleBrush"),
                },
            };
            if (OwnPages)
            {
                // The card: the Google ID on the first line, the sync state below it.
                var mail = Ui.Text(cloud.Email ?? "Connected", 13, FontWeights.SemiBold, wrap: false);
                mail.TextTrimming = TextTrimming.CharacterEllipsis;
                dot.Margin = new Thickness(0, 0, 6, 0);
                var state = Ui.Text(label, 12.5, color: Ui.Res("InkSubtleBrush"), wrap: false);
                state.TextTrimming = TextTrimming.CharacterEllipsis;
                _accountButton.Content = Ui.Columns("Auto,*", cloudIcon, Ui.Stack(mail, Ui.Columns("Auto,*", dot, state)));
            }
            else
                _accountButton.Content = Ui.Row(cloudIcon, Ui.Text(cloud.Email ?? "Connected", 13.5, wrap: false), dot,
                    Ui.Text(label, 13.5, wrap: false));
            name = $"Account {cloud.Email ?? "connected"}, sync {label}";
        }
        else
        {
            _accountButton.Content = OwnPages
                ? Ui.Columns("Auto,*", cloudIcon, Ui.Stack(Ui.Text("Sign in with Google", 13, FontWeights.SemiBold, wrap: false),
                    Ui.Text("Keeps this PC in step with your phone", 12.5, color: Ui.Res("InkSubtleBrush"))))
                : Ui.Row(cloudIcon, Ui.Text("Sign in with Google", 13.5, wrap: false));
            name = "Sign in with Google";
        }
        System.Windows.Automation.AutomationProperties.SetAutomationId(_accountButton, "account-sync");
        System.Windows.Automation.AutomationProperties.SetName(_accountButton, name);
        _accountButton.ToolTip = cloud?.ConfigurationError ?? "Account & Sync";
    }

    private async void UpdateBannerButton_Click(object sender, RoutedEventArgs e)
    {
        // The Update button opens the Update or downgrade window (design UD2) with the newest release chosen.
        // Nothing installs until the version is confirmed there.
        // Design A keeps the update controls on the About page; the other designs keep them in Settings.
        if (OwnPages)
        {
            Go(AboutTab);
            if (PageFor(AboutTab) is AboutView about) await about.OpenVersionPickerAsync();
            return;
        }
        Go(SettingsTab);
        if (PageFor(SettingsTab) is SettingsView settings)
            await settings.OpenVersionPickerAsync();
    }

    // ───────────────────────── close → notification area ─────────────────────────

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.Exiting && !App.IsSmokeTest && AppState.Current.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            App.Tray?.HintStillRunning();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (!App.Exiting && !App.IsSmokeTest) App.Current.ExitApp("main window closed");
    }
}
