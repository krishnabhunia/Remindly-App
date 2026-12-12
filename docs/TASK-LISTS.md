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
