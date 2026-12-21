namespace Remindly.Core;

// Shared records use Android's field names, epoch-millisecond times and string enums.
public enum Tab { TASKS, SHOP, LEARN }
public enum Priority { LOW, MEDIUM, HIGH, URGENT }
public enum LapseUnit { DAYS, MONTHS }
public enum CallSource { AUTO, MANUAL }

public static class TabNames
{
    public static string Title(Tab t) => t switch { Tab.SHOP => "Buy", Tab.LEARN => "Learn", _ => "Tasks" };
}

public static class PriorityNames
{
    public static string Label(Priority? p) => p switch
    {
        Priority.LOW => "Low", Priority.MEDIUM => "Medium", Priority.HIGH => "High", Priority.URGENT => "Urgent", _ => "None",
    };
    public static int Rank(Priority? p) => p switch
    {
        Priority.URGENT => 0, Priority.HIGH => 1, Priority.MEDIUM => 2, Priority.LOW => 3, _ => 4,
    };
}

public sealed record PricePoint
{
    public long At { get; init; }
    public double Price { get; init; }
    public string Shop { get; init; } = "";
    public double Qty { get; init; }
    public string Unit { get; init; } = "";
    public double UnitPrice { get; init; }
    public double Paid { get; init; }
    public double DiscountPct { get; init; }
}

public sealed record Item
{
    public long Id { get; init; }
    public Tab Tab { get; init; }
    public string Title { get; init; } = "";
    public string Notes { get; init; } = "";
    public long CreatedAt { get; init; }
    public long? DueAt { get; init; }
    public Priority? Priority { get; init; }
    /// <summary>"N" notify · "R" ring · "A" alarm (any combination) · "OFF" muted.</summary>
    public string AlertType { get; init; } = "N";
    public long? SnoozedUntil { get; init; }
    public string? Quantity { get; init; }
    public string? Price { get; init; }
    public string? ShopName { get; init; }
    public int? LapseValue { get; init; }
    public LapseUnit? LapseUnit { get; init; }
    public long? ExpiryAt { get; init; }
    public bool Personal { get; init; }
    public string? Platform { get; init; }
    public string? Url { get; init; }
    public string? Topic { get; init; }
    public List<long> MissedAt { get; init; } = new();
    public bool DueHasTime { get; init; } = true;
    public string RepeatMode { get; init; } = "OFF";
    public List<int> RepeatDays { get; init; } = new();
    public int RepeatN { get; init; } = 1;
    public string RepeatUnit { get; init; } = "D";
    public int RepeatOrd { get; init; } = 1;
    public int RepeatDow { get; init; } = 1;
    public List<int> RepeatOrdList { get; init; } = new();
    public int? RepeatCount { get; init; }
    public int RepeatDone { get; init; }
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
    public int Progress { get; init; }
    public int SpacedStep { get; init; }
    public double HoursSpent { get; init; }
    public long? OosAt { get; init; }
    public string? Unit { get; init; }
    public long? ProductId { get; init; }
    public long? ShopId { get; init; }
    public bool Staple { get; init; }
    public List<PricePoint> PriceHistory { get; init; } = new();
    public long? CalEventId { get; init; }
    /// <summary>Legacy list-name mirror for the item's own tab.</summary>
    public string? Group { get; init; }
    /// <summary>TaskList for TASKS (null = Un-grouped), ShopList for SHOP (null = Unsorted).</summary>
    public long? ListId { get; init; }
    /// <summary>
    /// 2.43: the task is also shown in Today's Pending, as a reference; it still lives in its own list. Unset on a
    /// task from before 2.43: then a task without a list of its own counts as referenced (<see cref="TaskLists.InPending"/>).
    /// </summary>
    public bool? InPending { get; init; }
    /// <summary>When the task was put into Today's Pending; before today = "Carried over". Unset: the day it was added.</summary>
    public long? PendingAt { get; init; }
    public bool Done { get; init; }
    public long? DoneAt { get; init; }
    public long? ReturnAt { get; init; }
}

public sealed record CallReminder
{
    public long Id { get; init; }
    public string Number { get; init; } = "";
    public string? Name { get; init; }
    public string AlertType { get; init; } = "N";
    public long? SnoozedUntil { get; init; }
    public string? Message { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? Company { get; init; }
    public CallSource Source { get; init; } = CallSource.MANUAL;
    public long CreatedAt { get; init; }
    public long? LastMissedAt { get; init; }
    public string? Note { get; init; }
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
    public string RepeatMode { get; init; } = "OFF";
    public List<int> RepeatDays { get; init; } = new();
    public int RepeatN { get; init; } = 1;
    public string RepeatUnit { get; init; } = "D";
    public int RepeatOrd { get; init; } = 1;
    public int RepeatDow { get; init; } = 1;
    public List<int> RepeatOrdList { get; init; } = new();
    public long? RecurAt { get; init; }
    public string? Label { get; init; }
    public int? RepeatCount { get; init; }
    public int RepeatDone { get; init; }
    public int MissedCount { get; init; }
    public bool Done { get; init; }
    public long? DoneAt { get; init; }
    public string Display => CallText.DisplayOf(FirstName, LastName, Name, Number);
}

public static class CallText
{
    public static string? FullName(string? first, string? last)
    {
        var s = ((first ?? "").Trim() + " " + (last ?? "").Trim()).Trim();
        return s.Length == 0 ? null : s;
    }
    public static string DisplayOf(string? first, string? last, string? name, string number) =>
        FullName(first, last) ?? (string.IsNullOrWhiteSpace(name) ? null : name.Trim()) ?? number;
    public static string NormalizePhone(string n)
    {
        var t = (n ?? "").Trim();
        var digits = new string(t.Where(char.IsDigit).ToArray());
        return t.StartsWith('+') ? "+" + digits : digits;
    }
    public static string WhatsAppUrl(string number, string? text)
    {
        var d = new string((number ?? "").Where(char.IsDigit).ToArray());
        var baseUrl = d.Length > 0 ? $"https://wa.me/{d}" : "https://wa.me/";
        return string.IsNullOrEmpty(text) ? baseUrl : baseUrl + "?text=" + Uri.EscapeDataString(text);
    }
}

public sealed record GeoPlace
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public double Lat { get; init; }
    public double Lng { get; init; }
    public float Radius { get; init; }
    public string Trigger { get; init; } = "ARRIVE";
    public bool Enabled { get; init; } = true;
    public long LastFired { get; init; }
    public List<string> GroupFilter { get; init; } = new();
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
}

public sealed record Shop
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string? Area { get; init; }
    public double? Lat { get; init; }
    public double? Lng { get; init; }
    public float Radius { get; init; } = 150f;
    public bool IsDefault { get; init; }
    public long? CityId { get; init; }
    public long? ChainId { get; init; }
    public string? ArriveTypes { get; init; }
    public long LastArriveFired { get; init; }
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
}

public sealed record City
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
}

public sealed record Chain
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
}

public sealed record Product
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string? Category { get; init; }
    public string? DefaultUnit { get; init; }
    public string? Note { get; init; }
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
}

public sealed record ShopList
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string? Icon { get; init; }
    public bool Pinned { get; init; }
    public int Order { get; init; }
    public long? UsualShopId { get; init; }
    public long? ShoppingDay { get; init; }
    public bool Personal { get; init; }
    public long CreatedAt { get; init; }
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
}

/// <summary>Android TaskList: separate from shopping lists, including empty lists and tombstones.</summary>
public sealed record TaskList
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string? Icon { get; init; }
    public bool Pinned { get; init; }
    public long CreatedAt { get; init; }
    public long UpdatedAt { get; init; }
    public long? DeletedAt { get; init; }
    /// <summary>"RECURSIVE": every task returns to Active at each reset. Empty = a Normal list (2.32).</summary>
    public string? Type { get; init; }
    /// <summary>DAILY · WEEKLY (CycleDays 1=Mon..7=Sun) · MONTHLY (CycleDays 1..31) · EVERY_N (CycleN + CycleUnit D/W/M).</summary>
    public string? CycleMode { get; init; }
    public List<int>? CycleDays { get; init; }
    public int CycleN { get; init; }
    public string? CycleUnit { get; init; }
    /// <summary>Reset time as minutes after midnight (0 = 00:00).</summary>
    public int ResetMinute { get; init; }
    /// <summary>When the list became Recursive or its cycle last changed; resets only count after it.</summary>
    public long? CycleFrom { get; init; }
    /// <summary>The cycle boundary whose reset was last applied.</summary>
    public long? LastResetAt { get; init; }
    /// <summary>Colour of the list name, "#RRGGBB"; empty = the theme's ink.</summary>
    public string? Color { get; init; }
    /// <summary>The list this one is inside (2.44, lists inside lists); empty = the top level. Read through <see cref="TaskTree"/>.</summary>
    public long? ParentId { get; init; }
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; init; }
}

public sealed record AppSettings
{
    public List<TaskList> TaskLists { get; init; } = new();
    public List<string> TasksGroups { get; init; } = new();
    public List<ShopList> ShopLists { get; init; } = new();
    public long? ShopDefaultListId { get; init; }
    public bool ShareIncludeDone { get; init; }
    public bool ShareIncludeQty { get; init; } = true;
    public bool ShareUrgentTag { get; init; } = true;
    public bool ShareBoughtTag { get; init; } = true;
    public string ShareHeadingSuffix { get; init; } = ":-";
    public List<string> ShopGroups { get; init; } = new();
    public List<string> ShopGroupOrder { get; init; } = new();
    public Dictionary<string, string> GroupIcons { get; init; } = new();
    public string ShopDefaultGroup { get; init; } = "";

    // Windows-only preferences are never published as a replacement for Android settings.
    public bool UpdateAutoCheck { get; init; } = true;
    public bool UpdateBeta { get; init; }
    public string? UpdatePinnedVersion { get; init; }
    public string? UpdatePendingPinnedVersion { get; init; }
    /// <summary>
    /// The version whose downgrade switched automatic checks off (they were on before it), else null. When that
    /// version does not arrive the checks come back on; "Resume updates" clears it. PC only, never uploaded.
    /// </summary>
    public string? UpdateAutoCheckPausedFor { get; init; }
    public long UpdateLastCheck { get; init; }
    public bool StartWithWindows { get; init; }
    /// <summary>
    /// The browser this profile opens Google sign-in in (design remindly-2.24.0.D1): the program's path, or empty to
    /// ask every time. Kept on this PC in this profile's own data; never sent to the cloud.
    /// </summary>
    public string? SignInBrowserPath { get; init; }
    /// <summary>The name shown for <see cref="SignInBrowserPath"/>, e.g. "Brave".</summary>
    public string? SignInBrowserName { get; init; }
    public bool CloseToTray { get; init; } = true;
    // Sharing a task list as text (2.25): how the Share window opens and what the one-click Copy lines write.
    public bool TaskShareStatus { get; init; } = true;
    public bool TaskShareHeading { get; init; }
    public bool TaskShareNumbers { get; init; }
    public bool CloudSyncEnabled { get; init; }
    public bool CloudSyncSetupComplete { get; init; }
    /// <summary>The Firebase uid this PC's data belongs to (login check, 2.22). Empty = never linked to an ID.</summary>
    public string? CloudLinkedUid { get; init; }
    /// <summary>That ID's e-mail, only to name the owner in the login-check dialogs.</summary>
    public string? CloudLinkedEmail { get; init; }
    /// <summary>True once the one-time upgrade link has been considered on this PC.</summary>
    public bool CloudLinkChecked { get; init; }
    public List<long> CloudHiddenDeletedItemIds { get; init; } = new();
    public List<long> CloudHiddenDeletedCallIds { get; init; } = new();
    /// <summary>Deleted task lists removed from this PC's Bin for good (2.37). Their records stay, so the deletion still syncs.</summary>
    public List<long> BinHiddenTaskListIds { get; init; } = new();
    public string LastMode { get; init; } = "TASK";
    public string ListSort { get; init; } = "RECENT";
    public string ListInnerGroup { get; init; } = "DATE";
    public int SnoozeMinutes { get; init; } = 10;
    public int DefaultDueHour { get; init; } = 9;
    public int DeviceTag { get; init; }
    public string Design { get; init; } = Designs.Default;
    /// <summary>Local visibility preference for task actions and for Fluent's list and header actions.</summary>
    public string ActionIcons { get; init; } = ActionIconModes.Default;
    /// <summary>Only on this PC. Retained when switching to always visible actions or importing a backup.</summary>
    public CardActionSettings CardActions { get; init; } = new();
    /// <summary>
    /// How design A draws the list cards and task cards of the Tasks page: one of <see cref="CardLayouts"/> (2.46,
    /// round 9). This PC's appearance choice; preserved on import and never published to Android's settings.
    /// </summary>
    public string CardLayout { get; init; } = CardLayouts.Default;
    /// <summary>
    /// The Settings tab used last (<see cref="SettingsTabs"/>, 2.39), so Settings opens there again. Empty: General.
    /// Kept on this PC only: preserved on import and never published to Android's settings.
    /// </summary>
    public string SettingsTab { get; init; } = "";
    // Reminders already due when Windows starts (2.29, approved design SP1). Kept on this PC only.
    public bool StartupPopups { get; init; } = true;
    public string StartupPopupMode { get; init; } = StartupAlerts.DefaultMode;
    public int StartupDelayMinutes { get; init; } = StartupAlerts.DefaultDelayMinutes;
    public int StartupMaxPopups { get; init; } = StartupAlerts.DefaultMaxPopups;
    /// <summary>Which reminder popup layout this PC uses: <see cref="PopupLayouts"/> A (row) or B (split footer).</summary>
    public string PopupLayout { get; init; } = PopupLayouts.Default;

    // Round 3, step 6 (design A, approved 12 Dec 2026): this PC's own choices. Never published to the phone.
    /// <summary>Where buttons, Undo and row actions line up: <see cref="ButtonSides"/> Left or Right.</summary>
    public string ButtonsSide { get; init; } = ButtonSides.Default;
    /// <summary>Off: list names, the day added and overdue dates are drawn in the plain text colour.</summary>
    public bool ColouredText { get; init; } = true;
    /// <summary>Off: task cards do not show the day the task was added.</summary>
    public bool ShowAddedDay { get; init; } = true;
    /// <summary>Text size for the whole app in percent, one of <see cref="TextStyleRules.Scales"/>.</summary>
    public int TextScale { get; init; } = TextStyleRules.DefaultScale;
    /// <summary>Font, size, colour and bold for each part (<see cref="TextStyleRules.Parts"/>); only changed parts are stored.</summary>
    public Dictionary<string, TextStyle> TextStyles { get; init; } = new();
    /// <summary>The list order the Tasks page starts with, one of <see cref="TaskFind.ListSorts"/>.</summary>
    public string DefaultListSort { get; init; } = TaskFind.ListName;
    /// <summary>The task order the Tasks page starts with; empty = as on the phone.</summary>
    public string DefaultTaskSort { get; init; } = "";

    // 2.43 (round 8, approved 19 Dec 2026): Today's Pending holds references. This PC's own choices.
    /// <summary>"Also add to Today's Pending" starts ticked on a new task (New task popup and quick add).</summary>
    public bool AddToPendingDefault { get; init; } = true;
    /// <summary>When a task marked Done leaves Today's Pending: <see cref="TaskLists.LeaveNextDay"/> or <see cref="TaskLists.LeaveNow"/>.</summary>
    public string PendingDoneLeaves { get; init; } = Remindly.Core.TaskLists.LeaveNextDay;
    /// <summary>Lists inside lists (2.44): "ANY" number of levels, or at most "THREE".</summary>
    public string ListLevels { get; init; } = TaskTree.LevelsAny;
    /// <summary>
    /// The Today's Pending alarm (2.45): one setting for the phone and the PC. It syncs with the settings document
    /// under the same name, and the newer copy wins.
    /// </summary>
    public PendingAlarmSettings PendingAlarm { get; init; } = new();
    /// <summary>The last ring time this PC rang for. Kept on this PC only.</summary>
    public long PendingAlarmLastRung { get; init; }
    // Spelling and grammar check before a task is added (design A, approved 19 Dec 2026). This PC's own choices
    // and words: kept on import and never published to the phone (the Android app has no check yet).
    /// <summary>When a task is added: <see cref="CheckModes"/> Ask (a popup), Auto (correct at once) or Off.</summary>
    public string AddCheck { get; init; } = CheckModes.Default;
    /// <summary>While typing: <see cref="TypingMarkModes"/> Mark (underlines) or Off.</summary>
    public string TypingMarks { get; init; } = TypingMarkModes.Default;
    public bool CheckSpelling { get; init; } = true;
    public bool CheckGrammar { get; init; } = true;
    /// <summary>Where the check runs: quick add, the New task and edit popup, tasks added by voice.</summary>
    public bool CheckQuickAdd { get; init; } = true;
    public bool CheckEditor { get; init; } = true;
    public bool CheckVoice { get; init; } = true;
    /// <summary>Off: a word that is not in the dictionary is left as it is and not asked about.</summary>
    public bool AskUnknownWords { get; init; } = true;
    /// <summary>The personal dictionary (<see cref="PersonalWords"/>): words the check never marks.</summary>
    public List<string> PersonalDictionary { get; init; } = new();

    /// <summary>
    /// A read-only copy of the phone's own settings that Windows follows (approved S1–S16). It comes from the synced
    /// settings document or an Android backup; Windows never publishes it, so it cannot overwrite the phone.
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("pcPhonePrefs")]
    public PhonePrefs Phone { get; init; } = new();
}

public sealed class RemindlyData
{
    public int Version { get; set; } = 2;
    public string App { get; set; } = "Remindly";
    public long ExportedAt { get; set; }
    public List<Item> Items { get; set; } = new();
    public List<GeoPlace> Places { get; set; } = new();
    public List<CallReminder>? Calls { get; set; } = new();
    public AppSettings Settings { get; set; } = new();
    public List<Shop> Shops { get; set; } = new();
    public List<Product> Products { get; set; } = new();
    public List<City> Cities { get; set; } = new();
    public List<Chain> Chains { get; set; } = new();
    public List<string> FiredKeys { get; set; } = new();
    // Android data-only backups put list metadata at the root, not under settings.
    // Heal consumes these aliases; Windows persists only the canonical settings copy.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<TaskList>? TaskLists { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? TasksGroups { get; set; }
}
