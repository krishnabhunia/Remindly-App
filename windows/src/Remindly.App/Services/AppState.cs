using Remindly.Core;
using Remindly.Core.Sync;

namespace Remindly.App.Services;

/// <summary>A point-in-time copy used for Undo (records are immutable, so copying the lists is enough).</summary>
public sealed record Snapshot(List<Item> Items, List<CallReminder> Calls, AppSettings Settings);

/// <summary>
/// The single owner of Remindly's data on this PC. Every change goes through here, is saved at once
/// (atomic write) and raises <see cref="Changed"/> so the screens redraw.
/// </summary>
public sealed class AppState
{
    public static AppState Current { get; private set; } = null!;

    public RemindlyData Data { get; private set; }
    public event Action? Changed;
    /// <summary>Login check: this PC's data was just set aside. Anything still holding one of its records (an Undo) must let go.</summary>
    public event Action? DataSetAside;

    private AppState(RemindlyData d) => Data = d;

    public static AppState Load()
    {
        Current = new AppState(DataStore.Load());
        Current.Save();
        return Current;
    }

    public AppSettings Settings => Data.Settings;
    /// <summary>The phone's settings Windows follows (read-only on the PC).</summary>
    public PhonePrefs Phone => Data.Settings.Phone ?? new PhonePrefs();
    public long Now => Clock.NowMs();

    public void Save()
    {
        try { DataStore.Save(Data); }
        catch (Exception ex) { Log.Error("Save failed", ex); }
    }

    private void Commit()
    {
        Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// The day changed while Remindly stayed open: the open page is drawn again, because Today's Pending depends on
    /// the day (a task done yesterday leaves it, a pending one is "Carried over"). Nothing is saved.
    /// </summary>
    public void NotifyDayChanged() => Changed?.Invoke();

    public Snapshot TakeSnapshot() => new(Data.Items.ToList(), (Data.Calls ?? new()).ToList(), Data.Settings);

    public void Restore(Snapshot s)
    {
        Data.Items = s.Items.ToList();
        Data.Calls = s.Calls.ToList();
        Data.Settings = s.Settings;
        Commit();
    }

    // ───────────────────────── items ─────────────────────────

    public IEnumerable<Item> LiveItems(Tab tab) => Data.Items.Where(i => i.Tab == tab && i.DeletedAt == null);

    public Item? Item(long id) => Data.Items.FirstOrDefault(i => i.Id == id);

    public void Upsert(Item item) => UpsertMany(new[] { item });

    public void UpsertMany(IEnumerable<Item> items)
    {
        var now = Now;
        var byId = new Dictionary<long, int>();
        for (int k = 0; k < Data.Items.Count; k++) byId[Data.Items[k].Id] = k;
        foreach (var raw in items)
        {
            // The stamp always rises above the version being replaced (which may have come from a phone whose
            // clock is ahead), so an edit made here is the newer copy on every device.
            if (byId.TryGetValue(raw.Id, out var idx))
                Data.Items[idx] = raw with { UpdatedAt = CloudWire.NextStamp(now, Data.Items[idx].UpdatedAt) };
            else { Data.Items.Add(raw with { UpdatedAt = now }); byId[raw.Id] = Data.Items.Count - 1; }
        }
        Commit();
    }

    public Item NewItem(Tab tab, string title)
    {
        var now = Now;
        return new Item { Id = Ids.Next(), Tab = tab, Title = title.Trim(), CreatedAt = now, UpdatedAt = now, Priority = tab == Tab.SHOP ? Priority.MEDIUM : null };
    }

    /// <summary>
    /// The phone's "new item's due date" (approved S14, Android defaultNewDue): quick adds start with it. The editor
    /// also applies the phone's default schedule (none / once / repeat daily).
    /// </summary>
    public Item WithNewDue(Item item, bool editor = false)
    {
        if (item.DueAt != null) return item;
        var schedule = editor ? Phone.NewSchedule(item.Tab) : "ONCE";
        if (schedule == "NONE") return item;
        var (due, timed) = Phone.NewDue(item.Tab, Now);
        var withDue = due is long at ? item with { DueAt = at, DueHasTime = timed } : item;
        return schedule == "REPEAT" ? withDue with { RepeatMode = "DAILY" } : withDue;
    }

    public string Complete(Item item)
    {
        var r = ItemRules.Complete(item, Now);
        Upsert(r.Item);
        return r.Message;
    }

    public void Revive(Item item) => Upsert(ItemRules.Revive(item, Now));

    public void Snooze(Item item, int minutes) => Upsert(item with { SnoozedUntil = Reminders.SnoozeTarget(Now, minutes) });

    public void SoftDelete(IEnumerable<Item> items) => UpsertMany(items.Select(i => i with { DeletedAt = Now }));

    public void RestoreFromBin(Item item) => Upsert(item with { DeletedAt = null });

    public void DeleteForever(Item item)
    {
        if (Data.Settings.CloudSyncSetupComplete)
        {
            // A physical removal would be resurrected by the next Android snapshot.
            // Keep a cloud tombstone but hide it from this device's Bin.
            var now = Now;
            int i = Data.Items.FindIndex(x => x.Id == item.Id);
            if (i >= 0) Data.Items[i] = item with { DeletedAt = now, UpdatedAt = CloudWire.NextStamp(now, Data.Items[i].UpdatedAt) };
            Data.Settings = Data.Settings with
            {
                CloudHiddenDeletedItemIds = Data.Settings.CloudHiddenDeletedItemIds.Append(item.Id).Distinct().ToList()
            };
            Commit();
            return;
        }
        Data.Items.RemoveAll(i => i.Id == item.Id);
        Commit();
    }

    // ───────────────────────── calls ─────────────────────────

    public IEnumerable<CallReminder> LiveCalls() => (Data.Calls ?? new()).Where(c => c.DeletedAt == null);

    public void UpsertCall(CallReminder c)
    {
        Data.Calls ??= new();
        int idx = Data.Calls.FindIndex(x => x.Id == c.Id);
        var rec = c with { UpdatedAt = CloudWire.NextStamp(Now, idx >= 0 ? Data.Calls[idx].UpdatedAt : 0) };
        if (idx >= 0) Data.Calls[idx] = rec; else Data.Calls.Add(rec);
        Commit();
    }

    public string CompleteCall(CallReminder c)
    {
        var r = ItemRules.CompleteCall(c, Now);
        UpsertCall(r.Record);
        return r.Message;
    }

    public void SnoozeCall(CallReminder c, int minutes) => UpsertCall(c with { SnoozedUntil = Reminders.SnoozeTarget(Now, minutes) });

    public void DeleteCallForever(CallReminder c)
    {
        if (Data.Settings.CloudSyncSetupComplete)
        {
            var now = Now;
            Data.Calls = (Data.Calls ?? new()).Select(x => x.Id == c.Id
                ? x with { DeletedAt = now, UpdatedAt = CloudWire.NextStamp(now, x.UpdatedAt) } : x).ToList();
            Data.Settings = Data.Settings with
            {
                CloudHiddenDeletedCallIds = Data.Settings.CloudHiddenDeletedCallIds.Append(c.Id).Distinct().ToList()
            };
            Commit();
            return;
        }
        Data.Calls?.RemoveAll(x => x.Id == c.Id);
        Commit();
    }

    // ───────────────────────── Bin (2.37: its own page in design A; deleted task lists go here too) ─────────────────────────

    /// <summary>
    /// Deleted task lists still in the Bin, newest first: one row each. A list that went to the Bin inside another
    /// list (2.43) is part of that list's row, like its tasks.
    /// </summary>
    public List<TaskList> BinLists => TaskBin.Rows(Data.Settings.TaskLists, Data.Settings.BinHiddenTaskListIds, Now);

    /// <summary>The lists that went to the Bin inside this one.</summary>
    public List<TaskList> BinListsInside(TaskList list) => TaskBin.DeletedInside(list, Data.Settings.TaskLists);

    /// <summary>The tasks that went to the Bin with this list and with the lists inside it.</summary>
    public List<Item> BinTasksInside(TaskList list) => TaskBin.DeletedWithAll(list, Data.Items, Data.Settings.TaskLists);

    /// <summary>Deleted records shown one by one. The tasks of a deleted list stay inside that list's row.</summary>
    public List<Item> BinItems
    {
        get
        {
            var inside = BinLists.SelectMany(BinTasksInside).Select(i => i.Id).ToHashSet();
            return Data.Items.Where(i => i.DeletedAt != null && !Data.Settings.CloudHiddenDeletedItemIds.Contains(i.Id) &&
                !inside.Contains(i.Id)).OrderByDescending(i => i.DeletedAt).ToList();
        }
    }

    public List<CallReminder> BinCalls => (Data.Calls ?? new()).Where(c => c.DeletedAt != null &&
        !Data.Settings.CloudHiddenDeletedCallIds.Contains(c.Id)).OrderByDescending(c => c.DeletedAt).ToList();

    public int BinCount => BinLists.Count + BinItems.Count + BinCalls.Count;

    /// <summary>
    /// The list, the lists inside it (2.43) and all their tasks go to the Bin together. Null when the list is no
    /// longer there to delete. <c>Inside</c> is the number of lists that went with it.
    /// </summary>
    public (TaskList List, List<Item> Tasks, int Inside)? DeleteTaskList(long id)
    {
        var lists = Data.Settings.TaskLists;
        var current = TaskLists.Live(lists).FirstOrDefault(l => l.Id == id);
        if (current == null || TaskLists.IsPending(current, lists)) return null;
        var gone = TaskBin.DeleteTree(current, lists, l => TaskLists.Members(Data.Items, l.Id, lists), Now);
        var ids = gone.Tasks.Select(i => i.Id).ToHashSet();
        var listIds = gone.Lists.Select(l => l.Id).ToHashSet();
        Data.Settings = TaskLists.Mirror(Data.Settings with
        {
            TaskLists = TaskLists.Merge(Data.Settings.TaskLists, gone.Lists),
            BinHiddenTaskListIds = Data.Settings.BinHiddenTaskListIds.Where(x => !listIds.Contains(x)).ToList(),
        });
        UpsertMany(gone.Tasks);   // commits the lists and the tasks together
        return (gone.Lists[0], Data.Items.Where(i => ids.Contains(i.Id)).ToList(), gone.Lists.Count - 1);
    }

    /// <summary>What one Restore brought back, as it was in the Bin, so Undo can put exactly that back.</summary>
    public sealed record BinRestore(List<TaskList> Lists, List<Item> Items, List<CallReminder> Calls, int Rows)
    {
        public bool Empty => Lists.Count == 0 && Items.Count == 0 && Calls.Count == 0;

        /// <summary>The version each record had right after the restore. Undo leaves a record alone once it changed again.</summary>
        public Dictionary<long, long> ListStamps { get; init; } = new();
        public Dictionary<long, long> ItemStamps { get; init; } = new();
        public Dictionary<long, long> CallStamps { get; init; } = new();
    }

    /// <summary>Brings Bin records back into use: lists with the tasks deleted with them, single records and call-backs.</summary>
    public BinRestore RestoreBin(IEnumerable<TaskList> lists, IEnumerable<Item> items, IEnumerable<CallReminder> calls)
    {
        var inBin = BinLists;
        var wasLists = lists.Select(l => inBin.FirstOrDefault(x => x.Id == l.Id)).Where(l => l != null).Select(l => l!).ToList();
        var wasItems = items.Select(i => Item(i.Id)).Where(i => i is { DeletedAt: not null }).Select(i => i!).ToList();
        var wasCalls = calls.Select(c => (Data.Calls ?? new()).FirstOrDefault(x => x.Id == c.Id)).Where(c => c is { DeletedAt: not null }).Select(c => c!).ToList();
        int rows = wasLists.Count + wasItems.Count + wasCalls.Count;
        var back = wasItems.Select(i => i with { DeletedAt = null }).ToList();
        foreach (var list in wasLists.ToList())
        {
            // 2.43: the lists that went to the Bin inside this one come back with it, each with its tasks.
            var listsInside = BinListsInside(list);
            var inside = BinTasksInside(list);
            var restored = TaskBin.RestoreTree(list, Data.Items, Data.Settings.TaskLists, Now);
            Data.Settings = TaskLists.Mirror(Data.Settings with { TaskLists = TaskLists.Merge(Data.Settings.TaskLists, restored.Lists) });
            wasLists.AddRange(listsInside.Where(l => wasLists.All(x => x.Id != l.Id)));
            wasItems.AddRange(inside);
            back.AddRange(restored.Tasks);
        }
        var now = Now;
        var callIds = wasCalls.Select(c => c.Id).ToHashSet();
        if (callIds.Count > 0)
            Data.Calls = (Data.Calls ?? new()).Select(c => callIds.Contains(c.Id)
                ? c with { DeletedAt = null, UpdatedAt = CloudWire.NextStamp(now, c.UpdatedAt) } : c).ToList();
        UpsertMany(back);   // commits everything above with it
        var listIds = wasLists.Select(l => l.Id).ToHashSet();
        var itemIds = wasItems.Select(i => i.Id).ToHashSet();
        return new BinRestore(wasLists, wasItems, wasCalls, rows)
        {
            ListStamps = Data.Settings.TaskLists.Where(l => listIds.Contains(l.Id)).ToDictionary(l => l.Id, l => l.UpdatedAt),
            ItemStamps = Data.Items.Where(i => itemIds.Contains(i.Id)).ToDictionary(i => i.Id, i => i.UpdatedAt),
            CallStamps = (Data.Calls ?? new()).Where(c => callIds.Contains(c.Id)).ToDictionary(c => c.Id, c => c.UpdatedAt),
        };
    }

    /// <summary>
    /// Undo of a Restore: the same records return to the Bin with the day they were first deleted. A record that
    /// changed again since the restore (edited or moved here or on the phone) is left as it is, so Undo never
    /// overwrites newer work. Returns how many records were left alone.
    /// </summary>
    public int ReturnToBin(BinRestore restore)
    {
        var now = Now;
        int skipped = 0;
        foreach (var was in restore.Lists)
        {
            var current = Data.Settings.TaskLists.FirstOrDefault(l => l.Id == was.Id);
            if (current == null || current.DeletedAt != null || !restore.ListStamps.TryGetValue(was.Id, out var at) || current.UpdatedAt != at)
            { skipped++; continue; }
            var again = current with { Name = was.Name, DeletedAt = was.DeletedAt, UpdatedAt = CloudWire.NextStamp(now, current.UpdatedAt) };
            Data.Settings = TaskLists.Mirror(Data.Settings with { TaskLists = TaskLists.Merge(Data.Settings.TaskLists, new[] { again }) });
        }
        var callWas = restore.Calls.ToDictionary(c => c.Id);
        if (callWas.Count > 0)
        {
            bool Untouched(CallReminder c) => c.DeletedAt == null && restore.CallStamps.TryGetValue(c.Id, out var at) && c.UpdatedAt == at;
            var calls = Data.Calls ?? new();
            skipped += callWas.Keys.Count(id => calls.FirstOrDefault(c => c.Id == id) is not { } c || !Untouched(c));
            Data.Calls = calls.Select(c => callWas.TryGetValue(c.Id, out var was) && Untouched(c)
                ? c with { DeletedAt = was.DeletedAt, UpdatedAt = CloudWire.NextStamp(now, c.UpdatedAt) } : c).ToList();
        }
        var back = new List<Item>();
        foreach (var was in restore.Items)
        {
            if (Item(was.Id) is { DeletedAt: null } current && restore.ItemStamps.TryGetValue(was.Id, out var at) && current.UpdatedAt == at)
                back.Add(current with { DeletedAt = was.DeletedAt, ListId = was.ListId, Group = was.Group });
            else skipped++;
        }
        UpsertMany(back);   // commits the lists and call-backs above with it
        return skipped;
    }

    /// <summary>Removes a deleted list from this PC's Bin for good, with the lists and tasks deleted with it.</summary>
    public void DeleteTaskListForever(long id)
    {
        var deleted = BinLists.FirstOrDefault(l => l.Id == id);
        if (deleted == null) return;
        var tasks = BinTasksInside(deleted);
        var gone = BinListsInside(deleted).Select(l => l.Id).Prepend(id);
        // The list records stay as they are: removing one would let the next sync bring the list back.
        Data.Settings = Data.Settings with { BinHiddenTaskListIds = Data.Settings.BinHiddenTaskListIds.Concat(gone).Distinct().ToList() };
        foreach (var task in tasks) ForgetItem(task);
        Commit();
    }

    private void ForgetItem(Item item)
    {
        if (!Data.Settings.CloudSyncSetupComplete) { Data.Items.RemoveAll(i => i.Id == item.Id); return; }
        var now = Now;
        int at = Data.Items.FindIndex(x => x.Id == item.Id);
        if (at >= 0) Data.Items[at] = Data.Items[at] with { DeletedAt = now, UpdatedAt = CloudWire.NextStamp(now, Data.Items[at].UpdatedAt) };
        Data.Settings = Data.Settings with
        { CloudHiddenDeletedItemIds = Data.Settings.CloudHiddenDeletedItemIds.Append(item.Id).Distinct().ToList() };
    }

    public void EmptyBin()
    {
        // A deleted list keeps its record (the deletion has to keep syncing); it only leaves this PC's Bin.
        Data.Settings = Data.Settings with
        {
            BinHiddenTaskListIds = Data.Settings.BinHiddenTaskListIds
                .Concat(BinLists.SelectMany(l => BinListsInside(l).Prepend(l)).Select(l => l.Id)).Distinct().ToList(),
        };
        if (!Data.Settings.CloudSyncSetupComplete)
        {
            Data.Items.RemoveAll(x => x.DeletedAt != null);
            Data.Calls?.RemoveAll(x => x.DeletedAt != null);
            Commit();
            return;
        }
        var now = Now;
        var items = Data.Items.Where(x => x.DeletedAt != null).Select(x => x.Id).ToList();
        var calls = (Data.Calls ?? new()).Where(x => x.DeletedAt != null).Select(x => x.Id).ToList();
        Data.Items = Data.Items.Select(x => x.DeletedAt != null ? x with { UpdatedAt = CloudWire.NextStamp(now, x.UpdatedAt), DeletedAt = now } : x).ToList();
        Data.Calls = (Data.Calls ?? new()).Select(x => x.DeletedAt != null ? x with { UpdatedAt = CloudWire.NextStamp(now, x.UpdatedAt), DeletedAt = now } : x).ToList();
        Data.Settings = Data.Settings with
        {
            CloudHiddenDeletedItemIds = Data.Settings.CloudHiddenDeletedItemIds.Concat(items).Distinct().ToList(),
            CloudHiddenDeletedCallIds = Data.Settings.CloudHiddenDeletedCallIds.Concat(calls).Distinct().ToList(),
        };
        Commit();
    }

    // ───────────────────────── lists (2.11) ─────────────────────────

    public List<ShopList> Lists => ShopLists.Live(Data.Settings.ShopLists);

    public ShopList? List(long id) => Lists.FirstOrDefault(l => l.Id == id);

    public List<Item> ItemsIn(long listId) => ShopLists.ItemsIn(Data.Items, listId, Data.Settings.ShopLists);

    private void SetLists(List<ShopList> lists, bool clearDefault = false)
    {
        var s = Data.Settings with { ShopLists = lists };
        if (clearDefault) s = s with { ShopDefaultListId = null };
        Data.Settings = ShopLists.MirrorIntoSettings(s);
    }

    public ShopList CreateList(ShopList draft)
    {
        var now = Now;
        var list = draft with
        {
            Id = Ids.Next(), Name = ShopLists.UniqueName(draft.Name, Data.Settings.ShopLists),
            Order = ShopLists.NextOrder(Data.Settings.ShopLists), CreatedAt = now, UpdatedAt = now,
        };
        SetLists(Data.Settings.ShopLists.Append(list).ToList());
        Commit();
        return list;
    }

    /// <summary>Saves an edited list: a rename re-labels its items, Private on/off flips their Personal flag.</summary>
    public void UpdateList(ShopList edited)
    {
        var now = Now;
        var old = Data.Settings.ShopLists.FirstOrDefault(l => l.Id == edited.Id);
        if (old == null) return;
        var name = string.Equals(old.Name, edited.Name.Trim(), StringComparison.OrdinalIgnoreCase)
            ? edited.Name.Trim()
            : ShopLists.UniqueName(edited.Name, Data.Settings.ShopLists.Where(l => l.Id != edited.Id));
        var saved = edited with { Name = name, UpdatedAt = now };
        var items = ItemsIn(saved.Id);
        var changed = new Dictionary<long, Item>();
        if (name != old.Name) foreach (var i in ShopLists.ItemsAfterRename(items, saved, name)) changed[i.Id] = i;
        if (saved.Personal != old.Personal)
            foreach (var i in ShopLists.ItemsAfterPrivacy(items.Select(x => changed.TryGetValue(x.Id, out var c) ? c : x), saved.Personal)) changed[i.Id] = i;
        SetLists(Data.Settings.ShopLists.Select(l => l.Id == saved.Id ? saved : l).ToList());
        if (changed.Count > 0) UpsertMany(changed.Values); else Commit();
    }

    public void TogglePin(ShopList l) => UpdateList(l with { Pinned = !l.Pinned });

    public void MoveList(ShopList l, bool up)
    {
        SetLists(ShopLists.MoveOrder(Data.Settings.ShopLists, l.Id, up, Now));
        Commit();
    }

    public void DeleteList(ShopList l, ListDeleteMode mode, ShopList? target)
    {
        var now = Now;
        var items = ItemsIn(l.Id);
        SetLists(Data.Settings.ShopLists.Select(x => x.Id == l.Id ? x with { DeletedAt = now, UpdatedAt = now } : x).ToList(),
            clearDefault: Data.Settings.ShopDefaultListId == l.Id);
        var after = ShopLists.ItemsAfterDelete(items, mode, target);
        if (mode == ListDeleteMode.DELETE_ITEMS) after = after.Select(i => i with { DeletedAt = now }).ToList();
        if (target is { Personal: true } && mode == ListDeleteMode.MOVE_TO) after = after.Select(i => i with { Personal = true }).ToList();
        UpsertMany(after);
    }

    public ShopList DuplicateList(ShopList l)
    {
        var copy = CreateList(l with { Name = ShopLists.UniqueName(l.Name + " copy", Data.Settings.ShopLists), Pinned = false });
        UpsertMany(ShopLists.DuplicateItems(ItemsIn(l.Id), copy, Ids.Next, Now));
        return copy;
    }

    public int RestartList(long listId)
    {
        var targets = ShopLists.RestartTargets(ItemsIn(listId));
        UpsertMany(targets.Select(i => ItemRules.Revive(i, Now)));
        return targets.Count;
    }

    public int MarkAllBought(long listId)
    {
        var targets = ShopLists.MarkAllTargets(ItemsIn(listId));
        var now = Now;
        UpsertMany(targets.Select(i => ItemRules.Complete(i, now).Item));
        return targets.Count;
    }

    /// <summary>Merge: every item moves into [into], then the source list is deleted.</summary>
    public void MergeList(ShopList from, ShopList into) => DeleteList(from, ListDeleteMode.MOVE_TO, into);

    /// <summary>Moves a Buy item: into a Private list it becomes Personal; out of one it stops being Personal.</summary>
    public void MoveItemToList(Item item, ShopList? list)
    {
        var from = ShopLists.ListIdOf(item, Data.Settings.ShopLists) is long f ? List(f) : null;
        bool personal = list?.Personal == true || (item.Personal && from?.Personal != true);
        Upsert(item with { ListId = list?.Id, Group = list?.Name, Personal = personal });
    }

    // ───────────────────────── shops & products ─────────────────────────

    public List<Shop> Shops => Data.Shops.Where(s => s.DeletedAt == null).OrderBy(s => s.Name.ToLowerInvariant()).ToList();
    public List<Product> Products => Data.Products.Where(p => p.DeletedAt == null).OrderBy(p => p.Name.ToLowerInvariant()).ToList();

    public void UpsertShop(Shop s)
    {
        var now = Now;
        if (s.IsDefault) Data.Shops = Data.Shops.Select(x => x.Id != s.Id && x.IsDefault
            ? x with { IsDefault = false, UpdatedAt = CloudWire.NextStamp(now, x.UpdatedAt) } : x).ToList();
        int idx = Data.Shops.FindIndex(x => x.Id == s.Id);
        var rec = s with { UpdatedAt = CloudWire.NextStamp(now, idx >= 0 ? Data.Shops[idx].UpdatedAt : 0) };
        if (idx >= 0) Data.Shops[idx] = rec; else Data.Shops.Add(rec);
        Commit();
    }

    public void DeleteShop(Shop s) => UpsertShop(s with { DeletedAt = Now, IsDefault = false });

    public void UpsertProduct(Product p)
    {
        var rec = p with { UpdatedAt = Now };
        int idx = Data.Products.FindIndex(x => x.Id == p.Id);
        if (idx >= 0) Data.Products[idx] = rec; else Data.Products.Add(rec);
        Commit();
    }

    public void DeleteProduct(Product p) => UpsertProduct(p with { DeletedAt = Now });

    public City CityNamed(string name)
    {
        var n = name.Trim();
        var c = Data.Cities.FirstOrDefault(x => x.DeletedAt == null && string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
        if (c != null) return c;
        c = new City { Id = Ids.Next(), Name = n, UpdatedAt = Now };
        Data.Cities.Add(c);
        return c;
    }

    public Chain ChainNamed(string name)
    {
        var n = name.Trim();
        var c = Data.Chains.FirstOrDefault(x => x.DeletedAt == null && string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
        if (c != null) return c;
        c = new Chain { Id = Ids.Next(), Name = n, UpdatedAt = Now };
        Data.Chains.Add(c);
        return c;
    }

    public string CityName(long? id) => id is long v ? Data.Cities.FirstOrDefault(c => c.Id == v)?.Name ?? "" : "";
    public string ChainName(long? id) => id is long v ? Data.Chains.FirstOrDefault(c => c.Id == v)?.Name ?? "" : "";

    public Dictionary<long, string> ShopNamesById() => Data.Shops.Where(s => s.DeletedAt == null).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Name);

    // ───────────────────────── settings, alerts, import ─────────────────────────

    public void UpdateSettings(Func<AppSettings, AppSettings> f)
    {
        Data.Settings = f(Data.Settings);
        Commit();
    }

    /// <summary>
    /// A change to the Today's Pending alarm (2.45). It is stamped newer than the copy it replaces, so the next
    /// sync sends it to the phone; the open page is drawn again.
    /// </summary>
    /// <param name="redraw">False from the Settings page, which shows the change itself.</param>
    public void ChangePendingAlarm(Func<PendingAlarmSettings, PendingAlarmSettings> change, bool redraw = true)
    {
        var before = Data.Settings.PendingAlarm;
        Data.Settings = Data.Settings with { PendingAlarm = PendingAlarm.Changed(change(before), before, Now) };
        if (redraw) Commit(); else Save();
    }

    /// <summary>Settings that do not redraw anything (update clock, last mode…).</summary>
    public void UpdateSettingsQuiet(Func<AppSettings, AppSettings> f)
    {
        Data.Settings = f(Data.Settings);
        Save();
    }

    public HashSet<string> FiredSet() => Data.FiredKeys.ToHashSet();

    public void MarkFired(IEnumerable<string> keys)
    {
        Data.FiredKeys = Reminders.TrimFired(Data.FiredKeys.Concat(keys).Distinct().ToList());
        Save();
    }

    /// <summary>Walks due recurring items / returning staples back into Active. True when anything changed.</summary>
    public bool Sweep()
    {
        var (clearItems, clearCalls) = ItemRules.AutoClearDue(Data.Items, Data.Calls ?? new(), Phone, Now, lists: Data.Settings.TaskLists);
        if (clearItems.Count > 0 || clearCalls.Count > 0)
        {
            // The phone's Auto-clear Done items: to the Bin, so it syncs and stays undoable for 30 days.
            foreach (var c in clearCalls)
            {
                int idx = Data.Calls!.FindIndex(x => x.Id == c.Id);
                if (idx >= 0) Data.Calls[idx] = c with { DeletedAt = Now, UpdatedAt = Now };
            }
            if (clearItems.Count > 0) SoftDelete(clearItems); else Commit();
            Log.Info($"Auto-cleared {clearItems.Count} done item(s) and {clearCalls.Count} call-back(s) (phone setting)");
        }
        bool reset = ResetRecursiveLists();
        var items = ItemRules.ResurrectDue(Data.Items, Now);
        var calls = ItemRules.ResurrectCallsDue(Data.Calls ?? new(), Now);
        if (items.Count == 0 && calls.Count == 0) return reset || clearItems.Count > 0 || clearCalls.Count > 0;
        foreach (var c in calls)
        {
            int idx = Data.Calls!.FindIndex(x => x.Id == c.Id);
            if (idx >= 0) Data.Calls[idx] = c;
        }
        if (items.Count > 0) UpsertMany(items); else Commit();
        return true;
    }

    /// <summary>
    /// Applies every Recursive list reset that is due (2.32). The records keep the stamps the rule gives them
    /// (from the cycle boundary), so the phone and the PC arrive at the same result. True when anything changed.
    /// </summary>
    public bool ResetRecursiveLists()
    {
        bool any = false;
        // Today's Pending shows references: a cycle it was given before 2.42 never resets tasks of other lists.
        foreach (var list in TaskLists.Live(Data.Settings.TaskLists)
                     .Where(l => TaskListCycle.IsRecursive(l) && !TaskLists.IsPending(l, Data.Settings.TaskLists)).ToList())
        {
            var reset = TaskListCycle.Due(list, TaskLists.Members(Data.Items, list.Id, Data.Settings.TaskLists), Now);
            if (reset == null) continue;
            foreach (var item in reset.Items)
            {
                int idx = Data.Items.FindIndex(x => x.Id == item.Id);
                if (idx >= 0) Data.Items[idx] = item;
            }
            if (reset.List != list)
                Data.Settings = TaskLists.Mirror(Data.Settings with { TaskLists = TaskLists.Merge(Data.Settings.TaskLists, new[] { reset.List }) });
            Log.Info($"Recursive list reset: {reset.Items.Count} task(s) back to Active");
            any = true;
        }
        if (any) Commit();
        return any;
    }

    public ImportSummary Import(RemindlyData blob)
    {
        var r = DataStore.MergeInto(Data, blob, Now);
        Commit();
        return r;
    }

    public void Export(string path)
    {
        var copy = Json.Deserialize(Json.Serialize(Data))!;
        copy.ExportedAt = Now;
        File.WriteAllText(path, Json.Serialize(copy));
    }

    /// <summary>
    /// Login check: keeps a full copy of this PC's data (never rotated away) and then clears the PC's records
    /// and its account link. The copy is written and read back first; if that fails nothing is cleared.
    /// </summary>
    public string SetAside(string? ownerEmail)
    {
        DataStore.Save(Data);
        var path = DataStore.WriteSetAside(Data, ownerEmail, DateTime.Now);
        Data = DataStore.Heal(LoginCheck.Cleared(Data), Now);
        Commit();
        Log.Info($"Login check: this PC's data was set aside as {Path.GetFileName(path)}");
        try { DataSetAside?.Invoke(); }
        catch (Exception ex) { Log.Error("Login check: a listener failed after the set-aside", ex); }
        return path;
    }

    /// <summary>Merge cloud records without changing Windows-only or local sharing preferences.</summary>
    public void ApplyCloud(RemindlyData incoming)
    {
        var before = Json.Serialize(Data);
        var old = Data.Settings;
        DataStore.MergeInto(Data, incoming, Now);
        Data.Settings = Data.Settings with
        {
            ShareIncludeDone = old.ShareIncludeDone,
            ShareIncludeQty = old.ShareIncludeQty,
            ShareUrgentTag = old.ShareUrgentTag,
            ShareBoughtTag = old.ShareBoughtTag,
            ShareHeadingSuffix = old.ShareHeadingSuffix,
        };
        Data.Settings = Data.Settings with
        {
            CloudHiddenDeletedItemIds = old.CloudHiddenDeletedItemIds
                .Where(id => Data.Items.All(x => x.Id != id || x.DeletedAt != null)).ToList(),
            CloudHiddenDeletedCallIds = old.CloudHiddenDeletedCallIds
                .Where(id => (Data.Calls ?? new()).All(x => x.Id != id || x.DeletedAt != null)).ToList(),
            // A list restored on another device comes back into use, so it is no longer hidden from this Bin.
            BinHiddenTaskListIds = old.BinHiddenTaskListIds
                .Where(id => Data.Settings.TaskLists.Any(l => l.Id == id && l.DeletedAt != null)).ToList(),
        };
        if (Json.Serialize(Data) != before) Commit();
    }
}
