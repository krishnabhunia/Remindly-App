# Tasks lists first

Approved by Krishna on 8 October 2026 after reviewing the interactive HTML designs. The selected design is **Shop-style cards**; the compact-row alternative remains in [the approved prototype](designs/task-lists-approved.html) for reference.

Tasks opens on a list overview. Create a named list, choose its icon and optional pin, then add tasks inside it. Cards show active/done counts and progress. Lists can be searched and sorted by recent activity or name. List detail keeps the existing task editor, reminders, priority, notes, search and Active/Done views.

Existing Task groups, including empty configured groups, become lists. Ungrouped tasks appear in Unsorted. Unsorted permits editing existing tasks but has no new-task composer. New tasks and duplicates require a live list when lists-first is enabled. Deleting a list keeps its tasks, reminders and completion status in Unsorted. Task and Buy list records are separate even if they share a name.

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

## Buttons on the left, click a name to edit, Undo on the ticked row (2.33.0, approved 12 December 2026)

Round 3, build step 3. Windows only. `WorkspaceLayout.ButtonsLeft(design)` is true for design A · Fluent; designs B, C
and D keep their button places until their own designs are approved.

| SrNo. | Control | Before | From 2.33.0 | Designs |
|---|---|---|---|---|
| 1 | New task, New list, Share | Top right | Action bar under the title, on the left. New task is always the main button | A |
| 2 | Lists / All tasks, Active / Done, search, sort | A second row | The same action bar | A |
| 3 | Quick add "Add task" | Far end of a full-width box | Right after a box of at most 440 px | A |
| 4 | Row actions | ✎ and ⋯ at the far end of the row | Pencil, Snooze (task with a time), Delete and ⋯ beside the name | A |
| 5 | Undo after a tick | Far end of the "Moving to Done" strip | Right after the message, in a chip beside the checkbox. A task of a Recursive list adds "returns at the next reset (day, time)" | A |
| 6 | Undo after add, delete, reset, restore | Bar at the bottom centre of the window | Strip under the action bar on Tasks and Learn (`IMessageHost`). Other pages keep the bottom bar; a message still showing follows when the page changes | A |
| 7 | List card ⋯ menu | Far edge of the card | Beside the list's name | A |
| 8 | Popup buttons | Cancel and Save bottom right, Delete before them | Bottom left: Save · Cancel · Delete (also the confirm, Info and release-notes windows) | A |
| 9 | Learn details pane | Pane on the right | Removed; details are under the item's name | A |
| 10 | Edit a list | "Edit list…" button and menu line | Click the list's name: on its card (`edit-task-list-{id}`) or the title inside the list (`edit-current-list`). Not for Today's Pending or Unsorted | A, B, C, D |
| 11 | Update to vx.y.z | Top right | Not moved (release rule) | all |

