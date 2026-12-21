# Tasks lists first

Approved by Krishna on 8 October 2026 after reviewing the interactive HTML designs. The selected design is **Shop-style cards**; the compact-row alternative remains in [the approved prototype](designs/task-lists-approved.html) for reference.

Tasks opens on a list overview. Create a named list, choose its icon and optional pin, then add tasks inside it. Cards show active/done counts and progress. Lists can be searched and sorted by recent activity or name. List detail keeps the existing task editor, reminders, priority, notes, search and Active/Done views.

Existing Task groups, including empty configured groups, become lists. Ungrouped tasks appear in Unsorted. Unsorted permits editing existing tasks but has no new-task composer. New tasks and duplicates require a live list when lists-first is enabled. Deleting a list on the phone keeps its tasks, reminders and completion status in Unsorted; on Windows 2.37.0 and later the list and its tasks go to the Bin together (see the last section). Task and Buy list records are separate even if they share a name.

Global Settings → Lists → Lists before tasks defaults to On. Tasks settings → Tasks opening view offers Inherit / On / Off. Off retains the classic Tasks view without removing list data. No release/version bump is included.

## Persistence and mutation sweep

| Consumer | Disposition |
|---|---|
| `MainActivity.ListSection` | Routes Tasks through its own list overview/detail; Shop reopening and Buy Now remain scoped to Shop. |
| `ListScreens.ListPage` / `AddEditSheet` | Scopes Task items, prefills list membership and checks every new-task/duplicate save path. Existing Unsorted edits remain available. |
| `ListScreens.GroupMenuSheet` | Task group actions use Task list options, preventing legacy rename/delete from diverging from the registry. |
| `SettingsScreen` | Global and Tasks override; list management uses TaskListStore; combined backup conversion carries list records. |
| `TaskListStore` | Create/edit/pin/move/delete; deletion tombstones a list and clears membership without changing reminder fields. |
| `Stores.init` / `RemindlyApp` | Idempotent group migration; soft-deleted tasks do not seed new lists. |
| `SyncRepo` | Merges Task list data by record timestamp, including empty lists and tombstones, independent of preference-document age. |
| `Backup` | Data, settings and combined imports preserve the registry and reconcile legacy groups. |
| `keepListData` / settings reset | Discard/reset retain Task and Buy list data. |
| Sharing | Shared inbox remains available on Tasks home; pending Android shares wait for a real list before opening the task editor. |

Automated coverage lives in `TaskListsTest.kt`: migration/idempotency, Task/Shop separation, counts/sorting, save gating, real store create/rename/move/delete and reload, backup roundtrip/import, reset/discard and sync deletion convergence. Existing schema expectations advance from 43 to 44. The local machine has no Android SDK or Gradle, so the PR's existing GitHub Actions workflow is the build/test gate.

Physical-device validation and compile-valid negative controls remain required before a release. No device pass or negative-control run is claimed by this document.

## Today's Pending (Windows 2.30.0, approved 12 December 2026)

A task added without a list goes to the standing list **Today's Pending**, replacing the earlier "choose a list or explicitly Unsorted" rule on Windows.

| SrNo. | Rule | Detail |
|---|---|---|
| 1 | Identity | `TaskLists.PendingId = SeedId("Today's Pending")`, the same name-seeded id Android uses for seeded lists, so two devices converge on one record. A live list with that name is used as-is. |
| 2 | Creation | Lazy: `EnsurePending` runs when the first no-list task is saved. A tombstoned record is revived with a newer stamp, never duplicated. |
| 3 | Routing | `TaskWorkspaceRules.QuickAddTarget`: open list → that list; All tasks → chosen list or Today's Pending; overview, command bar, Today Hub, New task window → Today's Pending. |
| 4 | Protection | No Edit list / Delete list for it (menu, header buttons, `TaskListEditor.Remove`). Always the first card. |
| 5 | Day added | Task rows show `Item.CreatedAt` ("Added …"). Nothing in the editor writes `CreatedAt`, so the day never changes. |
| 6 | Android | Unchanged in this version: the phone sees an ordinary pinned list. |

## Recursive lists and list name colour (2.32.0, approved 9-12 December 2026)

| SrNo. | Point | Rule |
|---|---|---|
| 1 | Type | `type` = `RECURSIVE`, or empty for a Normal list. Chosen in New list / Edit list |
| 2 | Cycle | `cycleMode` DAILY, WEEKLY (`cycleDays` 1 = Mon … 7 = Sun), MONTHLY (`cycleDays` 1–31; a day past the month's end is its last day) or EVERY_N (`cycleN` 1–99 with `cycleUnit` D / W / M). `resetMinute` is minutes after midnight |
| 3 | Boundary | The reset time on a cycle day, counted only after `cycleFrom` (when the list became Recursive or its cycle changed) |
| 4 | Scheduled reset | When the newest boundary is later than `lastResetAt`: every task Done before the boundary returns to Active, a due time before the boundary moves to the boundary's date (time kept), a live snooze is cleared. Several missed cycles are one reset. Nothing is written to the missed log |
| 5 | Stamps | Changed tasks and the list are stamped from the boundary (or one above their own stamp), not from the device clock, so both devices produce the same records and a tick made after the boundary on an offline device stays Done |
| 6 | When it runs | Windows: the reminder timer and at start. Android: app open, after each sync, and one alarm for the next reset |
| 7 | Reset now | Every Done task back to Active, with Undo; a due date on another day moves to today; a time already passed does not ring |
| 8 | Task Repeat | Inside a Recursive list the task's own Repeat is off. Windows asks before switching it off; Android says so in the editors |
| 9 | Bulk clear of Done (Android) | A task of a Recursive list counts as repeating and is kept unless "Also delete repeating items" is ticked |
| 10 | Changing the type | To Recursive: tasks are kept, Done ones return at the first reset. To Normal: tasks stay as they are and resets stop |
| 11 | Name colour | `color` = `#RRGGBB`, used for the list name |
| 12 | Older versions | An older Windows keeps the new fields when it edits a list; an older Android drops them, so both devices should be on 2.32 |
| 13 | Auto-clear of Done items | A Done task of a Recursive list is never auto-cleared (Windows and Android) |
| 14 | Reminder at the reset time (Android) | The reset alarm runs one second after the boundary, so a reminder the reset has just made due is rung through the normal due alarm, within 10 minutes of its time |
| 15 | A task that arrives late | After the list's stamp, a task that still shows a tick from before the boundary (it came by sync, or from a backup) is returned to Active on its own; Active tasks are not touched a second time |
| 16 | Widgets (Android) | The launcher widgets are refreshed after a scheduled reset, Reset now and its Undo |

## Buttons on the left, click a name to edit (Windows 2.33.0, design A, approved 12 December 2026)

Step 3 of the round-3 designs. `Designs.ButtonsLeft(design)` is true for design A only; B, C and D keep the earlier
layout until their own drawings are approved (step 7). `WorkspaceUi.ButtonsLeft` reads it for the design in use, and
a page is rebuilt when the design changes.

| SrNo. | Part | Rule | Where |
|---|---|---|---|
| 1 | Action row | New task, New list, Lists / All tasks, Active / Done, Sort, Share in one row under the title, left | `ItemsView.LayoutLeft` |
| 2 | Main button | New task everywhere; on the overview New list is the plain button beside it | `UpdateWorkspaceChrome` |
| 3 | Message strip | Directly under the action row, top left, with Undo beside the text; 8 seconds. A page without the row shows it top left above the page. The other designs keep the bar at the bottom | `MainWindow.PlaceSnack`, `IMessageHost` |
| 4 | Undo after a tick | The countdown is a compact chip with UNDO right after the text, on the row beside the name. With the phone's delay Off the task leaves the row at once, so its Undo is in the message strip | `DoneFlow.Strip`, `ItemsView.ItemCard`, `CallsView` |
| 5 | Row actions | 2.38.0: Done · Snooze · Move to today · Open link · Delete as coloured icons beside the name, no ⋯ (Learn rows keep Snooze, Delete, ⋯); none while the countdown runs | `TaskWorkspaceRules.TaskMenuActions` |
| 6 | Click a name | A list's name opens the list popup (card and open list); a task's name opens the task popup. No "Edit" line in menus and no "Edit list…" button | `TaskWorkspaceRules.ListNameEditable` |
| 7 | Fixed names | Today's Pending is plain text, not a button (2.38.0: there is no Unsorted) | same |
| 8 | List card | The Open button fills the card under the text; only the name and the action icons take clicks, so anywhere else opens the list | `TryShowTaskLists` |
| 8a | List card progress (2.34.0) | The progress bar sits under the list's name, on the left, followed by "x of y done · n active"; only › is at the right edge, and the bar stays in a narrow window. An empty list shows "No tasks yet" and no bar | `TryShowTaskLists` |
| 9 | Popups | Bottom left as Save · Cancel · Delete (any other extra action after Cancel) | `TaskWorkspaceRules.PopupOrder`, `EditorWindow.PlaceButtons` |
| 10 | Recursive banner | Tag, then Reset now, then cycle · progress · next reset (all designs) | `BuildWorkspaceChrome` |
| 11 | Details pane | Removed; Learn uses the same rows as Tasks | `ItemsView.Refresh` |

Built since: search with Sort and Filter (step 4, 2.34.0), the new navigation with Bin and About pages (step 5,
2.37.0), Settings search, text styles and the Buttons side choice (step 6, 2.40.0; the tabs themselves came in 2.39.0). Still to come from round 3: B, C, D
and Android (step 7).

## Search lists and tasks, Sort and Filter (Windows 2.34.0, design A, approved 12 December 2026)

Step 4 of the round-3 designs. The rules are in `Remindly.Core/TaskFind.cs`; the page is `ItemsView` (design A,
Tasks only — `Finding`). B, C and D keep the earlier search and the A–Z / Recent box.

| SrNo. | Part | Rule | Where |
|---|---|---|---|
| 1 | Search | One box for list names and for task names and notes, case ignored; Active and Done; from every list, wherever the search was typed | `TaskFind.Search` |
| 2 | Results | Own page: title "Search", groups Lists · n and Tasks · n; lists keep Today's Pending, then pinned, then A to Z; tasks are Active first (earliest due first) and show their list | `ItemsView.ShowSearchResults` |
| 3 | Show | Lists and tasks / Lists only / Tasks only; not remembered between visits | `TaskFind.Scopes` |
| 4 | While searching | Lists / All tasks, Active / Done, Sort, Filter, Share, quick add, New list and the list's own name controls step aside; New task stays | `UpdateFinding` |
| 5 | Leaving | Opening a result navigates as usual: the search stays with the page it was typed on, so Back returns to the results | `Navigate` |
| 6 | Sort lists | Name, Most active tasks, Progress, Newest list first, Type (Recursive first), Recently changed; Reversed flips; Today's Pending first, pinned next | `TaskFind.SortLists` |
| 7 | Sort tasks | Due date (day groups), Day added (newest first), Priority (Urgent first), Name: the last three are one flat group. With no choice it is the phone's order (shown as its own line when the phone does not sort by date) | `TaskFind.GroupTasks`, `TaskSortChoices` |
| 8 | Filter lists | All / Normal / Recursive | `TaskFind.ListMatches` |
| 9 | Filter tasks | Priority: any / with a priority. Due date: any / has one / has none. Both must hold | `TaskFind.TaskMatches` |
| 10 | Lifetime | Sort and Filter choices are kept for the session (all pages and designs) and start again with the app. Until a sort is picked, the page uses Settings → Tasks & lists → Default sort (2.40.0, step 6) | `ItemsView.ResetSortAndFilter`, `TaskFind.EffectiveListSort`, `TaskFind.ChosenTaskSort` |

Built since: the new navigation with Bin and About pages (step 5, 2.37.0), Settings search, text styles, the Buttons
side choice and the default sort (step 6, 2.40.0). Still to come from round 3: B, C, D and Android (step 7).

## Colourful action icons (Windows 2.35.0, Round 6, approved 14 December 2026)

Round 6 has moved out of the earlier “Remindly task list feature” queue into issue #66 and PR #67,
`ChatGPT-Remindly-Round-6-Colourful-Action-Icons`. That queue must not implement Round 6 a second time after
round-3 steps 5 and 6. Read `claude/pr-index.md` and preserve other chats' entries before changing it.

| Control | Fluent behaviour | Existing behaviour retained |
|---|---|---|
| List card and open-list ⋯ | Left-aligned round Share (blue), Copy (teal), Pin/Unpin (amber), Reset now (violet, Recursive only), Delete (red, last with a gap) | Name click edits; other card clicks open the list; reset and removal keep their existing handlers and Undo |
| Today's Pending / Unsorted ⋯ | Share and Copy only, on both the card and open-list heading | Protected names and membership rules |
| Task ⋯ | Done/Back to Active (green), Snooze (indigo), Move to today (orange), Open link (sky), Delete (red, last) | Snooze only for an active dated task; Move to today only for active tasks; Open link only when a link exists; Delete goes to the Bin with Undo |
| Share ▾ | Six named icon actions in a panel, with counts and shortcut hints | Copy scopes, Personal-item exclusion, choose-items and Share window |
| Sort / Filter | Named icon chips; the selected choice is filled and exposes its checked state | Sort/filter semantics and session lifetime |
| Row visibility | Settings → Appearance → Action icons: Always shown (default) or When you point at a row | The latter also reveals actions on Tab/keyboard focus; layout space and tab stops are retained; a menu remains usable while open |
| Task metadata | Added date/time has its own green text | The stored CreatedAt and due/reminder values are unchanged |
| Right-click | Does nothing on a Fluent task or Task list card | Designs B, C and D retain their menus |

`AppSettings.ActionIcons` is stored locally and excluded from cloud metadata. Backup import keeps the current
PC preference. While Moving to Done counts down, the normal actions step aside and Undo keeps the row.

The Today's Pending date-only display and the removal of Task Unsorted were approved on 15 December 2026 and are
built in 2.38.0 — see the last section of this page.

## New menu, Bin and About pages; deleted lists go to the Bin (Windows 2.37.0, design A, approved 12 December 2026)

Round 3, step 5. `Designs.OwnPages` is true for design A only; B, C and D keep Updates, Bin and About in Settings.

| SrNo. | Point | Rule |
|---|---|---|
| 1 | Menu (design A) | Caption "Work" (or "Shopping"), the mode's entries with counts in pills, **Today's Pending** one step in under Tasks; caption "App" with **Bin**, **Settings**, **About**; the account card at the foot |
| 2 | Tasks in the menu | Opens Tasks as it was left; a click while Tasks is already open goes back to the lists. Today's Pending is marked while that list is open, however it was opened |
| 3 | Account card | The same control as the chip of the other designs (`account-sync`): Google ID on the first line, sync state below. The profile chip and "Update to vx.y.z" stay at the top right |
| 4 | Deleting a task list | The list record gets `DeletedAt` and every task in it gets the **same** `DeletedAt` (`TaskBin.Delete`). Nothing is moved to Unsorted. Same rule in all four designs |
| 5 | A deleted list in the Bin | One row for the list; the tasks deleted with it (same list id, same `DeletedAt`) stay inside that row and are not listed again |
| 6 | Restore a list | The list is live again with a newer `UpdatedAt`, and the tasks deleted with it return to it. A name taken meanwhile gives "Name (restored)" |
| 7 | Delete forever (list) | The list leaves this PC's Bin (`AppSettings.BinHiddenTaskListIds`, kept on this PC) with its tasks. The list record itself stays deleted so the deletion keeps syncing |
| 8 | 30 days | A deleted list shows in the Bin for 30 days from `DeletedAt`, like a deleted task. Days left are shown on each row, in red for the last 14 |
| 9 | Undo | Restore and Restore all have Undo: the same records go back to the Bin with the day they were first deleted. Delete forever and Empty Bin ask first and have no Undo |
| 10 | Today's Pending | Cannot be deleted, so it never appears in the Bin |
| 11 | About | Version, update controls (`UpdatesPanel`, shared with Settings → Updates of B, C and D), release notes, app info, GitHub page, log file |

A list deleted on the phone, or deleted on this PC before 2.37.0, has no tasks with its `DeletedAt` (they
were moved to Unsorted), so its row reads "List · no tasks" and Restore brings back the empty list.

## Today's Pending shows today, no Unsorted, icons on the row (Windows 2.38.0, approved 15 December 2026)

| SrNo. | Rule | Detail | Where |
|---|---|---|---|
| 1 | Today's date on every card | Inside Today's Pending a card reads `Today · ddd, dd MMM`, no time, never red. Display only: `DueAt`, `DueHasTime`, reminders and sync are untouched. A Done task that repeats keeps "Returns …" | `ItemsView.ItemCard(asToday)`, `TaskFind.TodayLabel` |
| 2 | One Today group | The day groups (Overdue, Today, Tomorrow, later, No date) become one group in the same order; other sorts keep their groups. Day Board: everything in the Today column | `TaskFind.AsToday`, `DesktopViews.BoardColumnsAsToday` |
| 3 | No Move to today there | The icon is left out inside Today's Pending | `TaskWorkspaceRules.TaskMenuActions(shownAsToday)` |
| 4 | No Unsorted list | A task whose list is missing is shown and counted in Today's Pending. The task is not rewritten (`ListId` / `Group` stay empty), so nothing new syncs | `TaskLists.HomeIdOf`, `TaskLists.Members` |
| 5 | Today's Pending is created when needed | If a task has no list and the list does not exist yet, it is created right after the Lists page is drawn | `TaskLists.NeedsPending`, `ItemsView.TryShowTaskLists` |
| 6 | Places that named Unsorted | Card, badge, quick-add destination and task popup choice removed; a remembered Unsorted place opens Today's Pending; a list deleted before 2.37.0 left its tasks without a list, so they are shown in Today's Pending (since 2.37.0 a deleted list goes to the Bin with its tasks). An edited task that stays there is not given a list | `ItemsView`, `ItemEditor`, `TaskListEditor.Remove` |
| 7 | Design A: icons on the row | The icon panels of 2.35.0 stay the one definition; their actions are drawn as round buttons beside the name. No ⋯ on a task row, a list card or an open list's name. Ids: `task-<action>-<id>`, `list-<action>-<id>`, `current-list-<action>` | `WorkspaceUi.InlineIcons` |
| 8 | Not changed | Designs B, C, D menus; Share, Sort and Filter panels; Android; the Buy tab's Unsorted | — |

Android has no Today's Pending list of its own: on the phone a task without a list looks as it did before.

## Search in Settings, text styles, buttons side, default sort (Windows 2.40.0, design A, approved 12 December 2026)

Round 3, step 6, on the Settings tabs of 2.39.0 (`SettingsTabs`, all four designs). `Designs.TextStyles` is true for
design A only; B, C and D keep their Settings and their own type until step 7. Every choice below is in `AppSettings`, kept on this PC, never published to the phone, and kept by a
backup import and a cloud merge.

| SrNo. | Point | Rule | Code |
|---|---|---|---|
| 1 | Tabs | The tabs of 2.39.0, unchanged: General · Appearance · Tasks & lists · Alerts · Account & sync, opening on the tab used last. Step 6 adds cards to Appearance (Look, Text) and Tasks & lists (Task lists, Sort and filter) | `SettingsTabs`, `SettingsView.ShowTab` |
| 2 | Search: what is looked at | A setting's name, description, section and tab ("its own words"), then its related words | `SettingsSearch.Catalogue`, `SettingsSearch.Explain` |
| 3 | Search: how a word matches | The start of a word, any letter case. "start" finds "startup"; "tartup" finds nothing | `SettingsSearch.Words` |
| 4 | Search: joining words | Side by side or AND: all must match. OR: either side. NOT word, or -word: must not match. A query with no word to look for finds nothing | `SettingsSearch.Parse` |
| 5 | Search: results | Own-word results first, then related-word results; inside each, the order of the tabs. Each says where it is and why ("In its name" / "Related word: …") | `SettingsSearch.Find` |
| 6 | Search: opening a result | Its tab opens, the search is cleared, the setting is brought into view with a soft accent ground. Bin and About open their pages. The search sits above the tabs and stays in place; opening a tab ends a search | `SettingsView.Open`, `SettingsView.Mark` |
| 7 | Buttons side | Left (default) or Right. Right moves rows of buttons, the message strip, the quick-add row, list icons and task action icons to the right edge; the round-3 layout itself is unchanged | `ButtonSides`, `WorkspaceUi.Side` |
| 8 | Text size for the whole app | 85 / 100 / 115 / 130 / 150%. Multiplies every text size, styled or not | `TextStyleRules.Scales`, `TextStyleRules.Factor` |
| 9 | Text styles: parts | Ten parts. Only changed parts are stored; an empty field keeps what the design draws | `TextStyleRules.Parts`, `TextStyle` |
| 10 | Text styles: following | A part without its own font, colour or bold follows "Everything". A part with its own size uses it; any other text grows with the size of "Everything" against the design's 14 | `TextStyleRules.SizeOf`, `FontOf`, `ColourOf`, `BoldOf` |
| 11 | Text styles: colours | Auto keeps the colour by meaning. "The list's colour" needs a list that has one; without it the app's colour stays | `TextStyleRules.ColourOf` |
| 12 | Text styles: windows | Editors and dialogs are "Popups and forms"; the reminder card and the startup summary are "Reminder popup". Their plain text scales against that part's size. Text built after the window opened (a redrawn row, a wizard's next step) finds its window when shown and takes the same style | `TextLook.Window`, `TextLook.Plain`, `TextStyleRules.WindowFactor` |
| 13 | Applying a change | A change to the side, the size, a style or coloured text rebuilds every page in the same design. Settings returns to the same tab and place; Tasks and Learn keep the open list, the way back, the search and an unfinished draft; Buy keeps its open list. A place waits until its page is opened again, however many changes are made first. A switch to another design starts the pages afresh, as before | `SettingsView.Relook`, `MainWindow.Restyle`, `IKeepsPlace` |
| 13a | Text styles table | Six columns need 880 px; in a narrower window the table scrolls sideways. The mouse wheel scrolls the page and never changes a choice box | `SettingsView.TextSection` |
| 14 | Default sorts | Lists: one of the six list sorts (Name by default). Tasks: as on the phone (default) or one of the four task sorts. Used until a sort is picked in the session | `TaskFind.StartListSort`, `TaskFind.StartTaskSort` |
| 15 | Coloured text | Off: list names, the day added and overdue dates use the plain text colour. A colour chosen in Text styles still applies | `TextLook.Meaning` |
| 16 | Show the day a task was added | Off: no "Added …" line on task cards. The stored day is not changed | `ItemsView.AddedText` |

## Today's Pending holds references; Un-grouped (2.43.0, round 8 part 1, approved 19 December 2026)

Designs: https://claude.ai/artifact/HSP4R9uXqRkrTYhFBKKhNh (screens 1, 3 to 7, 9 and 10). Windows and Android. Lists inside lists and the alarm are parts 2 and 3.

| SrNo. | Rule | Detail |
|---|---|---|
| 1 | One home | A task lives in exactly one list (`listId`), or in **Un-grouped** when it has none. Un-grouped has no record: it is list 0 on Windows and `UNSORTED_LIST_ID` on Android, as the old Unsorted was. Its name, "Ungrouped" and "Unsorted" cannot be used for a list |
| 2 | Reference | `inPending` (true / false / unset) on the task shows it in Today's Pending as well. It is one record, so Done, edits and deletes are the same change in both places. `pendingAt` is when it was put there |
| 3 | Tasks from before 2.43 | Not rewritten. Unset `inPending` means: referenced when the task has no list of its own. A task that Windows 2.30 to 2.41 stored in Today's Pending (`listId` = that list) lives in Un-grouped by rule and is referenced. The first change of its list or of the tick writes both down (`Settle`) |
| 4 | Today's Pending | The default list, always there (created on first run, same seeded id on both devices), pinned, cannot be renamed, deleted or chosen as a task's list |
| 5 | New task | New task / edit popup: list box starts with "Un-grouped (no list)"; checkbox **Also add to Today's Pending**. Quick add: checkbox beside Add on Windows; on Android quick add follows the setting. Inside Today's Pending a new task is always referenced and is saved in Un-grouped |
| 6 | Row actions | Copy to Today's Pending, Remove from Today's Pending (the reference only), Move to another list… (keeps the reference). Windows: icons in design A, ⋯ lines in B, C, D. Android: the checkbox and the List field in the task's sheet |
| 7 | Done | A Done task stays in Today's Pending for the day it was done and leaves the next morning; setting "Leaves at once". It stays Done in its own list. Back to Active shows it again |
| 8 | Labels | Inside Today's Pending: the task's own list on every row, **Carried over** when `pendingAt` (else the day added) is before today. Elsewhere: **In Today's Pending** |
| 9 | Settings | "Start with Also add to Today's Pending ticked" (default on) and "A task marked Done in Today's Pending". On Windows they are kept on that PC. On Android they are part of the phone's settings, so they sync between the phones of one account like the phone's other settings; a PC does not follow them |
| 10 | Older versions | A Remindly older than 2.43 ignores `inPending` and drops it when it edits the task; both devices need 2.43 |
| 11 | Names that are now reserved | "Un-grouped" and "Ungrouped" are refused for a new list or a rename. A list that already had such a name (only "Unsorted" was refused before 2.43) stays a list with its tasks (`StoredName` / `storedTaskListName`) and is renamed when it is next edited |

Code: `TaskLists.cs` (InPending, ShownInPending, CarriedOver, AddToPending, RemoveFromPending, MoveTo, Place, Settle, Members),
`TaskNavigation.cs` (QuickAddTarget, QuickAddReferenced, TaskMenuActions), `Views/MoveTaskWindow.cs`, `ItemsView.cs`, `TaskListNavigation.cs`,
`ItemEditor.cs`; Android `TaskLists.kt` (the same rules), `TaskListStore.kt`, `TaskListsUi.kt`, `ListScreens.kt`, `Components.kt`.
Tests: `PendingReferenceTests.cs`, `PendingRulesTests.cs`, `PendingReferenceTest.kt`, `TaskListsTest.kt`.

## Lists inside lists (2.44.0, round 8 part 2, approved 19 December 2026)

Designs: https://claude.ai/artifact/HSP4R9uXqRkrTYhFBKKhNh (screens 4, 5, 6, 9 and 10). Windows and Android. The alarm is part 3.

| SrNo. | Rule | Detail |
|---|---|---|
| 1 | Parent | `parentId` on the list record names the list it is inside; unset = the top level. Any number of levels. It syncs with the list, and settles an otherwise equal pair of records last (the same order on both platforms) |
| 2 | Read, not rewritten | The tree is worked out from the live lists each time (`TaskTree` / `TaskListTree`). A parent that is deleted or missing, or a loop made by two devices moving lists into each other, leaves the list at the top level; a list under a loop keeps its own parent. Nothing is rewritten until the user moves a list |
| 3 | Standing lists | Today's Pending and Un-grouped stay at the top level: neither can be moved or hold a list |
| 4 | Move | A list cannot go inside itself or a list under it. Moving writes only that list's record, so everything inside moves with it. Undo on Windows |
| 5 | Tasks | A task lives in its own list only; the lists around it do not list it. Counts on a card are the list's own tasks, plus "n lists inside · m tasks in all" when it holds lists. A Recursive list resets its own tasks only |
| 6 | Names | A list name is still used once among all lists, at every level (the name is the key older versions and "Add … to Home" by voice use) |
| 7 | Delete on Windows | The list, every list inside it and all their tasks go to the Bin with one moment of deletion: one row in the Bin. Restore brings the whole branch back; a restored list whose parent is still in the Bin shows at the top level. A list inside that was deleted earlier on its own keeps its own row |
| 8 | Delete on Android | The phone has no Bin for lists. The list is removed, its tasks stay in Un-grouped (as before), and the lists directly inside it move up one level with everything in them |
| 9 | Levels setting | "Lists inside lists": Any number of levels (default) or At most 3. Checked when a list is made inside another or moved; lists that already go deeper stay as they are. On Windows it is kept on that PC; on Android it is part of the phone's settings, which sync between the phones of one account |
| 10 | Older versions | A Remindly older than 2.44 shows every list at the top level. Windows keeps the unknown field when it edits a list; an older Android drops it, so that list returns to the top level |

Screens. Windows: the Tasks page draws the top level, an arrow opens a list's branch (kept for the session), Sort orders each level, and a
filter or a name search shows the matches on one level with "in Home › Kitchen". Inside a list: the path in the breadcrumb and
"Lists inside …" above the tasks. Icons **New list inside this list** (`list-sub`) and **Move this list into another list…** (`list-move`).
Android: the same tree with an arrow on the card, ⋮ → New list inside this list / Move this list into another list…, chips "Lists inside …"
on a list's page, and Back from a list goes to the list it is inside.

Code: `TaskTree.cs`, `TaskBin.cs` (DeleteTree, RestoreTree, DeletedInside, Rows), `Views/MoveListWindow.cs`, `TaskListNavigation.cs`,
`ItemsView.cs` (WithListsInside), `AppState.cs` (Bin); Android `TaskListTree.kt`, `TaskListStore.kt` (create, moveList, delete),
`TaskListsUi.kt`, `ListScreens.kt`, `MainActivity.kt`. Tests: `TaskTreeTests.cs`, `TaskListTreeTest.kt`.

## Today's Pending alarm (2.45.0, round 8 part 3, approved 19 December 2026)

Designs: https://claude.ai/artifact/HSP4R9uXqRkrTYhFBKKhNh (screens 1, 2, 8 and 10). Windows and Android.

| SrNo. | Rule | Detail |
|---|---|---|
| 1 | The record | `pendingAlarm` in the settings document: `on`, `gapMin`, `fromMin`, `toMin`, `nextDay` (CARRY / QUIET), `ringFor` (ALL / DUE), `popup`, `sound`, `stoppedDay` ("2026-12-19"), `updatedAt`. Defaults: on, 30 minutes, 08:00 to 22:00, CARRY, ALL, popup and sound on |
| 2 | Gaps | 15, 30, 45 minutes; 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20 hours. Any other stored value is read as the nearest of these |
| 3 | Ring times | Fixed times of the day: the start of the ring hours, then every gap, up to the end of the hours (08:00, 08:30 … 22:00). A gap longer than the hours rings once a day. Fixed times make both devices ring at the same moments without talking to each other |
| 4 | When it rings | At a ring time, when the alarm is on, not stopped for today, inside the hours, and at least one task counts. Each device remembers the last time it rang (never synced). After a pause only the latest time rings, once |
| 5 | Which tasks count | The Active tasks Today's Pending shows now. DUE keeps tasks due today or earlier (a task without a due date does not ring). QUIET leaves out tasks carried over from an earlier day |
| 6 | Next day | Tasks still pending stay in the list with "Carried over"; with CARRY the alarm rings for them again from the start of the hours |
| 7 | Stop for today | Writes today's date in `stoppedDay`; the alarm starts again the next day by itself. Pause for today on the strip is the same thing; Resume clears it |
| 8 | One setting, two devices | Every change is stamped (`updatedAt`); the newer copy wins on both sides, whatever the settings document's own stamp says. Windows writes only this key and the lists into the document; the phone's own settings stay untouched |
| 9 | Showing it | Windows: a card stacked with the reminder popups (Dismiss · Open Today's Pending · Stop for today, Done per task); with popup off, a Windows notification. A ring while the card is open refreshes that card. Android: one notification (Open · Stop for today) that lists up to six tasks |
| 10 | Silenced by | The phone's Alerts switch for Tasks, on both devices. On Windows nothing rings during the wait after a Windows start |
| 11 | Discard on Android | Discarding a Settings page puts the alarm back as a change made now, so the copy the PC already received does not come back |
| 12 | Older versions | A Remindly older than 2.45 does not ring and keeps the key as it is (Windows) or drops it when it uploads its settings (an older Android); the next change on a 2.45 device writes it again |

Code: `PendingAlarm.cs` (rules and words), `Sync/CloudListSettings.cs`, `Storage.cs` (merge), `Services/ReminderService.cs` (TickPendingAlarm),
`Views/PendingAlarmWindow.cs`, `TaskListNavigation.cs` (strip), `SettingsView.cs` (PendingAlarmSection); Android `PendingAlarm.kt` (rules and
`PendingAlarmEngine`), `AlarmScheduler.kt` (TYPE_PENDING_ALARM), `Receivers.kt`, `Sync.kt`, `ListScreens.kt` (strip), `SettingsScreen.kt`.
Tests: `PendingAlarmTests.cs`, `PendingAlarmTest.kt`.

## Four layouts for list and task cards (Windows 2.46.0, design A, rounds 9 and 9c, approved 20 December 2026)

Designs: round 9 https://claude.ai/artifact/1hFozyXveXcHx2ksMeLh7n (the 2.45 cards, then options A to D); round 9c
https://claude.ai/artifact/4cq4Ra5qaF7tagRG3k8PL3 (one line of facts, icons below, the box selects, left aligned).
Windows only.

| SrNo. | Rule | Detail |
|---|---|---|
| 1 | The choice | `AppSettings.CardLayout`, one of `CardLayouts`: `ROWS` (A, default), `TILES` (B), `PANES` (C), `BOARD` (D), `CLASSIC`. An unknown value is read as `ROWS` |
| 2 | Where it is kept | On this PC only: not in the synced settings document, and a backup import keeps the PC's own choice (like Action icons) |
| 3 | Where it applies | The Tasks page of design A. `CardLayouts.Effective` gives Classic for designs B, C and D, and Learn always draws the Classic card |
| 4 | One line of facts (9c) | Every card of the four layouts has one line that never wraps, left aligned. List: name, `ActiveText` ("4 active", the list's colour), `DoneText` ("✓ 2 done", green; nothing for 0), progress, tags; a list without tasks reads `NoTasks` and has no bar. Task: name, due tag, "Added …", then the list badge, the other tags and the note |
| 5 | Columns (9c) | `DeckAlign` makes every column as wide as its widest value on the page, within limits (`CardLayouts.Column`), so the same fact starts at the same place on every card of a deck. A list one level in starts 24 px further right; its name column is 24 px narrower |
| 6 | Short of room (9c) | `CardLayouts.Fit`: the progress bar steps aside, then tags fold from the end into "+n" (`MoreTags`; its tooltip names them), then the name is trimmed with "…", not below `MinName` = 96 px. The counts, the due date and the day added stay; a line that is still too long with the name at its least lets its cells give way from the end (`LineFit.Short`, `CardLayouts.Squeeze`): the day added or the done count is cut with "…" while 40 px of it stay, else it steps aside and the "+n" tag counts it and names it in its tooltip; then the cell before it; last the name, never below 48 px. The same on every card it lines up with. The icon lines of list and task cards are wrap panels (`Wrapping`), so in a card too narrow for them the icons go on to a second line. A tile is 560 px wide, or as wide as the page when the page is narrower (`FitTiles`). When one card's name is trimmed, the cards it lines up with give the same room away |
| 7 | Icons (9c) | On the line below the facts, left aligned under the name (Buttons side Right: at the right edge). Action icons › When you point at a row keeps the line's place and hides the icons; a selected card always shows them. While Done counts down the line shows "Moving to Done … UNDO" |
| 8 | The box selects (9c) | A task card's box (`select-task-{id}`) selects it; Done is the first icon. `CardSelection`: click toggles, Shift+click takes the range from the last box clicked, Ctrl+A all, Esc none (inside an open list the first Esc clears the selection and only the next one goes back; `HandleWorkspaceShortcut`). In a pane too narrow for one line the select line wraps, so every action stays in reach. Undo of Done-at-once and of Back to Active for a selection writes the tasks again with `UpsertMany`, as a newer change. A selection belongs to its page (list, Active or Done, search) and only holds tasks the page shows. Card details › checkbox (phone) does not hide this box |
| 9 | The select line (9c) | Always above the task cards, so no card moves when the first is ticked: the box for all (empty, in between, ticked), `CardSelection.Text`, then `CardSelection.Actions` as icons — Done (or Back to Active when only done tasks are selected), Move to today, Copy to Today's Pending (while one is not there), Move to another list, Delete — and Clear. Done uses the phone's countdown for all at once, with one UNDO on the line; without a countdown, and for every other action, one Undo in the bar at the bottom restores all |
| 10 | A · Compact rows | List: icon, the line, the icons. Task: box, the line, the icons |
| 11 | B · Tiles | List tile 560 px: progress ring (`CardLayouts.Percent`), the line, the icons; "Show the lists inside" stands after the icons. A list inside a list is a tile with "in {path}". Task card 560 px. Runs of tiles between headings wrap side by side |
| 12 | C · Two panes | A 270 px tree beside every Tasks page (not beside search results): Always here, then All lists in the order of Sort, every level however deep, one step in per level; the active count stands in one column after the names; the open list is marked. The Tasks page itself says "Choose a list". "Lists inside {name}" is not drawn, because the tree shows them |
| 13 | D · Board | The Tasks page is columns of 520 px: Today's Pending, Un-grouped, then every list in the order of Sort (a list inside a list has "in {path}"). Heading: one line (symbol, name, counts, tags), then the icons and Open ›, then the progress as a thin line. A column shows `BoardPreview` = 5 active tasks, earliest date first, then `CardLayouts.MoreLabel`, then + Add task. Its cards show the day added without the time (`AddedDay`) and no pencil. The select line is above the board; a task in two columns is selected in both. Inside a list the tasks are compact rows |
| 14 | Sort and Filter | The list-type filter and the list sort of the Tasks page apply to the tree of C and the columns of D as they do to cards |
| 15 | The date tag | `CardLayouts.DueTone`: overdue (red), today (amber), later (blue), none; a small calendar stands in front; a Done task is plain; inside Today's Pending every card reads today (2.38). Coloured text off draws all plain |
| 16 | Kept from before | Name = edit, card = open, action icons with the Always / on-hover setting and Buttons side, Added in green, Today's Pending references and Carried over, the Done countdown with UNDO, automation ids of the shared parts |
| 17 | Other card styles | Search results and "Lists inside" use the row for A, C and D, and the tile for B. Classic keeps the tick box that marks Done |

Automation ids added: `task-list-card-{id}`, `task-list-active-{id}`, `task-list-done-{id}`, `task-list-empty-{id}`,
`task-list-more-{id}`, `task-list-count-{id}`, `task-due-{id}`, `task-more-{id}`, `task-icon-line-{id}`, `select-task-{id}`,
`deck-select-bar`, `deck-select-all`, `deck-select-text`, `deck-select-hint`, `deck-select-clear`, `deck-bulk-actions`,
`deck-bulk-{done|active|today|topending|move|delete}`, `deck-bulk-undo`, `list-pane`, `panes-choose`, `panes-new-list`,
`two-panes`, `board-deck`, `board-column-{id}`, `board-more-{id}`, `board-add-{id}`, `board-empty-{id}`,
`settings-card-layout`, `settings-card-layout-{code}`, `settings-card-layout-about`.

## Round checkboxes and task card actions (Windows 2.47.0)

These changes apply to task cards in Fluent's four layouts, Day Board, Command Dark and Today Hub.
Fluent Classic keeps its earlier layout and checkbox completion behaviour. List cards retain their columns.

- Select a task with its round checkbox. Use **Done** to complete it. **Select all** shows a dash when
  some tasks are selected and a tick when all are selected. Radio buttons still use a dot.
- The name uses up to two lines across the card. Dates and tags follow the text wherever there is room
  and can wrap to a new line. Point at a name to read it in full or click it to edit.
- In **Settings → Appearance → Action icons**, choose **Popup on hover** (default) or **Always shown**.
  The first reveals actions on hover or keyboard focus and leaves no space for a hidden row.
  The second keeps the icons under the text. These preferences stay on this PC.
- In Fluent, the open list heading follows the same action settings. The toolbar aligns with the
  list name. In **Icons in place of the labels**, the actions temporarily replace the task counts.
  The name and edit pencil stay visible. Search hides list actions.

| Icon popup style | What happens when the actions appear |
|---|---|
| Floating bar (default) | A bar opens below or above the task text. Other cards stay in place. |
| Row opens below the text | The card expands and moves the following cards down. |
| Icons in place of the labels | Icons temporarily replace the dates and tags. Other cards stay in place. |

By default the icons wait 150 ms before appearing and 300 ms before hiding. The fade lasts 150 ms
on the way in and 200 ms on the way out. Each time is adjustable. Set **Animation** to **None** to skip
the fade. Turning off Windows animation effects also disables fading.
