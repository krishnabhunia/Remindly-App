# Remindly for Windows — changelog

Each `## X.Y.Z` section is built into the app (ⓘ Info → What's new) and becomes the notes of the update
feed for that version. Write the section for the version a PR releases (beta builds of it show the same
section). Versions 2.12.0 to 2.17.0 shipped without a section here; their notes are on GitHub Releases.

## 2.47.0 — List cards like task cards, the command palette and task keys (21-Dec-2026)

Design 12 (approved 21 December 2026): board 12.2 **B** (list cards match the task cards) and board 12.3 **A and C**
(the command palette, and a key for every task command). Windows, design A. Board 12.1 (round checkboxes and the task
cards) is not in this version: its PR #101 was closed without being merged.

### Changed
- **List cards read like the task cards.** In **A · Compact rows** and **B · Tiles** a list's name fills the card's
  width, up to two lines and then "…" (point at it for the whole name). The pencil, **4 active**, **✓ 2 done**, the
  progress bar and the tags follow right after the last word, and go on to the next line when there is no room.
  The columns of round 9c and the **+n** tag are gone from list cards; the board's column headings keep them.
- **Voice (and Ctrl+Space) opens the command palette.** Say a command: the words land in a box and the **three
  closest commands** are shown, matched against your own task and list names, so "dun pay electric bill" still
  offers **Done · Pay electricity bill**. Nothing runs on a guess: say "one", press 1–3 (Alt+1–3 while typing),
  click, or press Enter for the first. Type in the box to fix a word, or type a command instead of saying it.
  Commands: **Done**, **Move to today**, **Move to another list**, **Delete**, **Open list**, **Add** and **Search**.
  A command that changes a task says so in the message with **Undo**. Recognition stays offline on this PC.
- The mics beside **Add task** and **Search** are unchanged: any words are fine there.

### Added
- **Keys for the task commands:** **D** Done, **T** Move to today, **M** Move to another list, **Del** Delete — on
  the selected task cards, else on the card the keyboard is on. **N** goes to the Add a task box, **Ctrl+Z** is the
  message's Undo, and **?** opens the keyboard shortcut sheet. A letter typed in a box stays a letter.

## 2.46.0 — Four layouts for list and task cards (20-Dec-2026)

Round 9 (designs approved 20 December 2026, "implement everything with options in settings") and round 9c
(approved 20 December 2026: one line of facts, icons below, the box selects, everything left aligned). Windows, design A.

### Added
- **Settings › Appearance › List and task cards** chooses how the Tasks page draws its lists and tasks:
  **A · Compact rows** (the new default), **B · Tiles**, **C · Two panes**, **D · Board**, or **Classic** (the cards
  as they were up to 2.45). The page changes at once. The choice is kept on this PC and found by the Settings search
  ("cards", "tiles", "board", "kanban" …).
- **One line of facts, the icons under it.** In all four layouts a list card and a task card have one line that
  never wraps, with everything left aligned, and their action icons on the line below. The columns line up down
  the page: the same fact starts at the same place on every card. A list reads name, **4 active**, **✓ 2 done**,
  progress, tags; a list without tasks reads **No tasks yet**, and "0 done" is never shown. A task reads name, due
  date, **Added …**, then the other tags. When the line is short of room the progress bar steps aside, then the
  tags fold into **+n** (point at it to read them), and only then is the name shortened with "…". In a very narrow card the
  last value before the tags (the day added, the done count) is shortened too, or joins the **+n**, and the icons go
  on to a second line: nothing is cut off at the card's edge.
- **The box on a task selects it.** Done is the first icon on the line below, so the box now selects the card.
  The line above the cards is always there: it selects everything, counts what is selected, and offers **Done**,
  **Move to today**, **Copy to Today's Pending**, **Move to another list** and **Delete** for all selected tasks,
  and **Clear**. Shift+click takes a range, Ctrl+A takes all, Esc clears. Done for several tasks is one countdown
  with one **UNDO**; every other action has one Undo for all of them.
- **A · Compact rows.** One slim card per list and per task, one under the other.
- **B · Tiles.** Lists are tiles side by side, each starting with its progress ring. Inside a list the tasks are
  cards side by side.
- **C · Two panes.** The list tree stays on the left, with the lists inside a list one step in and the number of
  active tasks in one column after the names. A click opens a list on the right without leaving the page, and the
  open list is marked.
- **D · Board.** Every list is a column: Today's Pending and Un-grouped first, then your lists. A column shows its
  first five active tasks as cards, what is not shown ("+ 16 more · 4 done"), and **+ Add task**. **Open ›**
  shows the whole list. A task that stands in two columns is selected in both.
- **The date of a task is a coloured tag** in the new layouts, with a small calendar in front: red when overdue,
  amber for today, blue for later. Coloured text off keeps it plain.

### Unchanged
- Every rule from before holds in every layout: click a name to edit it, click anywhere else on a list to open it,
  action icons instead of text menus (Always shown or When you point at a row, Buttons side Left or Right), "Added"
  in green, Always here above All lists, the alarm and Recursive tags, lists inside lists, Today's Pending
  references, quick add, search, Sort and Filter, and Moving to Done with UNDO beside the name.
- Designs B, C and D of the app keep their own pages, whatever is chosen here. Learn, Calls and Buy are not
  changed. Android is not changed.

### Good to know
- In **Two panes** the Tasks page starts with "Choose a list"; the lists inside an open list are in the tree, so
  they are not repeated above its tasks.
- In **Board** a list inside another list is a column of its own that says where it is, and a task that is also in
  Today's Pending shows in both columns (it is one task). Inside an open list the tasks are compact rows.
- A search shows its results as rows in Two panes and Board, and as tiles in Tiles.

## 2.45.0 — Today's Pending alarm (19-Dec-2026)

Round 8, part 3 of 3 (designs approved 19 December 2026, "Perfect and Build"). Windows and Android.

### Added
- **Today's Pending rings at a regular gap** while it has pending tasks: every 15, 30 or 45 minutes, or every
  1, 2, 3, 4, 5, 6, 8, 10, 12, 16 or 20 hours. It starts on, every 30 minutes, between 08:00 and 22:00, and it can
  be turned off. The rings sit on fixed times of the day (08:00, 08:30, 09:00 …), so the phone and the PC ring at
  the same moments.
- **The alarm card** on this PC lists the tasks still pending, each with **Done**, and has **Dismiss**,
  **Open Today's Pending** and **Stop for today**. It is stacked with the reminder popups. On the phone it is a
  notification with **Open** and **Stop for today**.
- **The alarm strip** on Today's Pending says "Alarm every 30 min" and when the next ring is, with **Change**
  (opens Settings › Alerts), **Pause for today** / **Resume** and **Show the alarm**. The Today's Pending card on
  the Tasks page says what the alarm does.
- **Settings › Alerts › Today's Pending alarm**: on or off, the gap, the ring hours, what happens to tasks still
  pending the next day (the alarm starts again, or stays quiet for them), which tasks ring (every pending task,
  or only tasks due today or earlier), popup and sound.
- **One setting for the phone and the PC.** A change on one device, including Stop for today, reaches the other
  at the next sync; the newer change wins.

### Good to know
- Tasks still pending when the day ends stay in the list with **Carried over**, and the alarm starts again the
  next day at the start of the ring hours.
- After the PC was asleep or the phone was off, only the latest ring time rings, once. Nothing rings outside the
  ring hours.
- The phone's Alerts switch for Tasks silences this alarm too.
- Both devices need 2.45.0. An older Remindly does not ring and leaves the setting alone.

## 2.44.0 — Lists inside lists (19-Dec-2026)

Round 8, part 2 of 3 (designs approved 19 December 2026, "Perfect and Build"). Windows and Android.
The Today's Pending alarm comes in part 3.

### Added
- **A list can hold lists**, any number of levels. On the Tasks page a list with lists inside has an arrow that
  shows or hides them, and its card says how many lists are inside and how many tasks in all.
- **New list inside this list** (green icon) and **Move this list into another list…** (blue icon) on every list
  card and beside the name of an open list (lines in the ⋯ menu of designs B, C and D). Move shows your lists as a
  tree with **Top level** first; a list cannot go inside itself or a list under it. Only the list's place changes,
  so the lists and tasks inside it move with it. The message has **Undo**.
- **Inside a list** the path names the lists it is inside (Tasks › Lists › Home › Kitchen, each a link), and
  **Lists inside …** shows its lists above its own tasks.
- The list boxes for a task (New task, edit, Move, and quick add in All tasks) show the lists in tree order,
  with the lists a list is inside ("Home › Kitchen").
- Settings → Tasks & lists → **Lists inside lists**: Any number of levels (default) or At most 3 levels.

### Changed
- **Deleting a list** sends the lists inside it and all their tasks to the Bin with it, as one row, for 30 days.
  **Restore** brings all of it back in the same places. A list name is still used once, at any level.
- A Recursive list resets its own tasks only, not the tasks of the lists inside it.
- Today's Pending and Un-grouped stay at the top level: neither can be moved or hold a list.

### Good to know
- On the phone there is no Bin for lists: deleting a list there keeps its tasks in Un-grouped (as before) and
  moves the lists inside it up one level.
- Both devices need 2.44.0. An older Remindly shows every list at the top level, and when it edits a list that
  list loses its place inside another list.

## 2.43.0 — Today's Pending holds references; Un-grouped; copy and move (19-Dec-2026)

Round 8, part 1 of 3 (designs approved 19 December 2026, "Perfect and Build"). Windows and Android.
Lists inside lists and the Today's Pending alarm come in parts 2 and 3.

### Changed
- **Today's Pending shows references.** A task lives in one list. Today's Pending shows it too when it is ticked
  "Also add to Today's Pending": it is the same task in both places, so Done, an edit or a delete in one place is
  the same change in the other. This replaces the rule of 12 December (a task without a list is stored in Today's
  Pending) and the rule of 15 December (no Unsorted list).
- **Un-grouped.** A task saved without a list goes to **Un-grouped**, a standing list that cannot be renamed or
  deleted. The Tasks page shows **Always here** on top: Today's Pending and Un-grouped, then your lists.
- Tasks from before this version are not rewritten: a task that had no list (or was stored in Today's Pending) is
  now in Un-grouped and is still shown in Today's Pending, until you remove it from there.

### Added
- **Also add to Today's Pending** — a checkbox in the New task popup (and when you edit a task) and beside quick
  add. Inside Today's Pending it is always ticked. Settings → Tasks & lists decides whether it starts ticked.
- **Copy to Today's Pending**, **Remove from Today's Pending** and **Move to another list…** on every task row
  (coloured icons in design A, lines in the ⋯ menu of designs B, C and D). Remove takes only the reference away;
  the task stays in its list. Move keeps the reference.
- Inside Today's Pending every row names the list the task lives in (click it to open that list) and a task put
  there on an earlier day says **Carried over**. In its own list a referenced task says **In Today's Pending**.
- **A task marked Done in Today's Pending** stays under Done for that day and leaves the next morning; Settings →
  Tasks & lists can make it leave at once. It stays Done in its own list either way.
- The task popup's list box starts with **Un-grouped (no list)**; Today's Pending is not a list to store a task in.

### Good to know
- Both the phone and the PC need 2.43.0 or newer. An older Remindly does not know the reference and drops it when
  it edits a task.
- Voice: "Add …" with no list named now goes to Un-grouped (and to Today's Pending as the checkbox says).

## 2.42.0 — Spelling and grammar check before a task is added (19-Dec-2026)

Issue #83 (designs approved 19 December 2026, option B: the check is a popup). Design A (Fluent), Tasks, Windows only.
Designs B, C and D and the Android app come later.

### Added
- **The check before adding.** Press **Add task** in quick add and the words are checked first. When there is
  something to ask, a popup opens with what you typed and what will be added, and one row for each finding with
  **Correct** or **Keep mine**. **Correct and add** adds the corrected task, **Add as typed** adds your words
  unchanged, **Keep editing** (or Esc) goes back to the box with your words still in it. Nothing is added until you
  press a button, and the check is a popup every time, also after it was closed.
- **A word that is not in the dictionary** is asked about: **Add to my dictionary** saves it at once so it is never
  marked again, **Ignore once** leaves it for this task.
- **After adding**, the message says how many words were corrected, with **Undo correction** (the task shows your
  typed words again) and **Undo add**.
- **New task and edit popup:** the same check opens inside the popup when you press Save, for the title and the
  notes: **Correct and save**, **Save as typed**, **Keep editing**. Editing a task asks only about words you changed.
- **By voice:** a spoken task is corrected at once; the voice bar says how many words were corrected and offers
  **Use as heard**.
- **Marks while typing:** the words the check will ask about are underlined in the quick-add box and in the task
  popup — a wavy line for spelling, a dashed line for grammar, a dotted line for a word that is not in the
  dictionary. Nothing is changed while you type.
- **Settings → Typing** (a new tab in design A): While typing (Mark mistakes only / Off), When a task is added (Ask
  before adding / Correct and add at once / Off), Check for (Spelling, Grammar), Check in (Quick add, the task popup,
  voice), what to do with a word that is not in the dictionary, and the **Personal dictionary** with Add word and
  remove. The Settings search finds all of them.

### How the check works
- On this PC, with no internet. Spelling uses an English word list built into the app (SCOWL, American and British
  spellings) and your personal dictionary. A correction is offered only when it is a safe one: a known slip
  ("teh", "dont"), two letters swapped ("recieve"), a doubled letter ("tomorow", "untill"), or the only close word of
  a long word. Any other unknown word is asked about as "not in the dictionary" and never changed.
- Grammar is a few simple rules: a capital letter at the start, "a" or "an", the same word twice, "I", and "by"
  typed for "buy" at the start of a task.
- Words in capitals (EMI, KYC), words with a capital inside (MacBook), and anything with a digit, @, / or a dot
  inside (5pm, B2-2604, links, e-mail addresses) are left alone.

### Not in this version
- The personal dictionary is kept on this PC. It will sync with the phone when the Android app has the check.
- "Correct when a word is finished" while typing, list names, Learn and Buy items are not checked.

## 2.41.0 — Voice add and voice search (16-Dec-2026)

Issue #51, part 1 (round 4 designs, accepted 12 December 2026). Design A (Fluent), Tasks page, Windows only.
Designs B, C and D, the Android app, the other voice commands, the Undo popup and auto-correct come in later parts.

### Added
- **Voice** button in the row of buttons on the Tasks page, and **Ctrl+Space**: say "Add" and a task, or "Search"
  and a word. "Add pay rent to Home" or "Add pay rent to the Home list" adds to that list; with no list named the
  task goes where quick add puts it: the open list, or Today's Pending. "Remind me to …" and "New task …" also add.
- A **mic beside quick add**: say just the task ("Buy milk to Groceries"). A **mic beside the search box**: say what
  to search for; the words go into the same search box and show the same Lists / Tasks results.
- A **voice bar** under the buttons shows what was heard and what will happen. A task is added only when you press
  **Add task** (or Enter); **Cancel** or Esc adds nothing. A sentence that isn't a command runs nothing and says what
  you can say, with **Try again**.

### How speech is recognised
- On this PC and offline, with the speech recogniser Windows installs with a speech language: English (India)
  first, then other English. If none is installed, or there is no microphone, the bar says what to change in
  Windows Settings. Nothing that is spoken is recorded, saved, logged or sent anywhere.
## 2.40.2 — An installed copy downgrades by itself; "Pinned" only after a downgrade (16-Dec-2026)

### Fixed
- **An installed Remindly downgrades by itself.** Choose an older version in **Update or downgrade**, answer the
  question, and Remindly installs it and opens again, as the portable copy already did. Before, the installed copy
  only opened the version's page on GitHub and left the installing to you. Your data is still backed up first.
- **A downgrade pauses automatic checks in the installed copy too.** The older version cannot update itself
  straight back, and no **Update to v…** button appears by itself. **Resume updates** in the Update or downgrade
  window turns the checks on again.
- **An ordinary update no longer says "Pinned … automatic checks are paused".** That line and **Resume updates**
  are shown only while updates are really paused. The notice in the notification area for the next new version
  comes back after an update.
- **A downgrade that does not finish puts automatic checks back on** the next time Remindly opens, when the
  downgrade is what had switched them off.

### Unchanged
- A release installs without a question, a beta asks once, a downgrade always asks. Android keeps its own updater.

## 2.40.1 — a test made reliable (15-Dec-2026)

Nothing changes in the app: it works exactly as 2.40.0 does.

### Fixed
- An automated check of the sign-in rule ("another Google ID's records are never uploaded") failed by chance in about
  1 build out of 5, and passed when the build was run again. The stand-in cloud server used by that check now keeps
  what it is sent, as the real one does, so the check gives the same answer every time.

## 2.40.0 — Search in Settings, text styles, buttons side, default sort (15-Dec-2026)

Round 3, step 6, approved 12 December 2026. Design A (Fluent), Windows only. Every choice here is kept on this PC;
nothing is sent to the phone, and your tasks are not changed. It sits on the Settings tabs of 2.39.0. Designs B, C
and D keep their Settings as 2.39.0 made it.

### Added
- **Search in Settings**, above the tabs. Type a word to find a setting by its name or by a related word: "theme" finds Design,
  "trash" finds the Bin, "snooze" finds Follows your phone. Join words with **AND**, **OR** and **NOT** (a "-" before
  a word also means NOT; words side by side mean AND): `font AND size`, `ring OR snooze`, `popup NOT startup`. Each
  result says where the setting is and why it was found. Click a result: its tab opens with the setting in view and
  marked. The Bin and About results open their pages. Esc or Clear ends the search.
- **Buttons side — Left or Right** (Appearance). Right moves the rows of buttons, the message with its Undo, the
  quick-add row, the icons beside a list's name, the icons on a list card and a task's action icons to the right
  edge. In the task popup, Save · Cancel · Delete keep their order and move to the right. Names and text stay on the
  left. Left is the default.
- **Text size for the whole app** (Appearance → Text): 85%, 100%, 115%, 130% or 150%.
- **Text styles** (Appearance → Text): font, size, colour and bold for ten parts — Everything (base text),
  Navigation, Page titles, List names, Task names, Task details, Buttons, Tags and counts, Popups and forms, and the
  Reminder popup. Each row has a preview. A part left on Default follows "Everything". The font list shows the
  fonts installed on this PC. Colours: Auto (by meaning), The list's colour, Black, Indigo, Teal, Green, Red, Purple,
  Slate. **Reset all text to default** puts everything back, with Undo.
- **Default sort for lists** and **Default sort for tasks** (Tasks & lists). The Tasks page starts with them; the
  Sort button on the page still changes the order until Remindly is closed.
- A change of text size, text style, buttons side or coloured text redraws every page at once. The Tasks, Learn and
  Buy pages keep their place: the open list, the way back, the search words and a task you were still typing.
- In a narrow window the Text styles table scrolls sideways, so every column stays reachable.
- **Coloured text** (Appearance). Off draws list names, the day added and overdue dates in the plain text colour.
- **Show the day a task was added** (Tasks & lists). Off hides the "Added …" line on task cards.

### Changed
- Design A: the Appearance tab's first card is now called Look, and the Tasks & lists tab starts with Task lists and
  Sort and filter, above Sharing a list. No setting was removed or moved to another tab.

### Not in this version
- The same for designs B, C and D and for Android (round 3, step 7).
- A colour chosen for Buttons is used on plain buttons only; filled buttons (New task, Save) keep white words so
  they stay readable. Icons are not text and keep their size.

## 2.39.0 — Settings in tabs (15-Dec-2026)

Approved 15 December 2026 (option A: tabs on top). Windows only; no setting changes its meaning and nothing new
syncs to the phone.

### Changed
- **Settings is in tabs.** The one long page is now five tabs across the top. Only the open tab's settings are shown,
  so each one is a short page. The "Settings" title and the tabs stay in place while a tab scrolls.
  - **General**: General, Follows your phone.
  - **Appearance**: the four designs, Action icons.
  - **Tasks & lists**: Sharing a list, with Task lists.
  - **Alerts**: Reminder popups (Popup layout, At Windows startup).
  - **Account & sync**: Account & Sync, Profiles, Backup and your phone.
- **Settings opens on the tab you used last**, also after Remindly is closed and opened again. The first time it
  opens on General. This is remembered on this PC only.
- **Designs B, C and D have two more tabs**, **Bin** and **About & updates**, because those designs keep both inside
  Settings. In design A they are pages in the menu (since 2.37.0), so design A has the five tabs.
- "Manage profiles…" and the sign-in buttons open the Account & sync tab. In designs B, C and D the
  "Update to vx.y.z" button opens the About & updates tab.

All four designs. Searching inside Settings is not part of this version.

## 2.38.0 — Today's Pending shows today, no Unsorted list, icons on the row (15-Dec-2026)

Approved 15 December 2026. Windows only; your tasks, their due dates, reminders and the phone are not changed.

### Changed
- **Today's Pending shows today's date.** Inside Today's Pending every task card reads "Today · Mon, 14 Dec", without a
  time, and the Active tasks are one group, **Today** — there is no Overdue group in this list and no red date. This
  is how the card is shown: the task's stored due date, its reminder and what the phone shows stay as they are. The
  green "Added …" line is still the real day the task was added. A Done task that repeats keeps its "Returns …" date.
  All four designs.
- **The Unsorted list is gone.** A task that has no list is shown in **Today's Pending** and counted there. The
  Unsorted card, the "Unsorted" choice in the task popup and in the quick-add box, and the 📋 Unsorted badge are
  removed. The task itself is not rewritten, so nothing new syncs; an old shortcut to Unsorted opens Today's Pending.
  All four designs. A list deleted before 2.37.0 left its tasks without a list; those tasks are shown in Today's
  Pending too (since 2.37.0 a deleted list goes to the Bin with its tasks). The Buy tab's own "Unsorted" is a
  different list and is unchanged.
- **Design A: no ⋯ — every action is an icon on the row.** A task shows Done · Snooze · Move to today · Open link ·
  Delete as coloured round icons beside its name; a list card and an open list's name show Share · Copy · Pin ·
  Reset now · Delete the same way. Nothing has to be opened first. Delete is still last, with a gap. Settings →
  Appearance → Action icons (Always shown / When you point at a row) now shows or hides these icons. Since 2.35.0 a ⋯
  button opened most of them in a popup.
- Inside Today's Pending a task has no Move to today icon, because every card there already reads today.

Designs B, C and D keep their ⋯ and right-click menus. Share, Sort and Filter keep their icon panels.

## 2.37.0 — New menu, Bin and About pages (15-Dec-2026)

Round 3, step 5, approved 12 December 2026, for Windows Design A (Fluent).

### Added
- **Bin page.** Bin is an entry in the menu with its own page: Restore all, Empty Bin…, the filters
  All · Tasks · Lists, and one row per record with **Restore** and **Delete forever** right beside its
  name, where it came from, the day it was deleted and how many days it has left. Restore has Undo.
- **About page.** About is an entry in the menu: the installed version, the update controls that were in
  Settings → Updates (Check for updates, Update or downgrade…, Release notes, Releases page, Auto update,
  Include beta updates), app info, the GitHub page and the log file.
- **Today's Pending in the menu**, right under Tasks, with its count. It opens that list in one click.

### Changed
- **Deleting a task list sends the list and its tasks to the Bin together**, for 30 days. Before, the list
  was removed and its tasks were moved to Unsorted. Restoring the list from the Bin brings its tasks back
  with it. If another list took its name meanwhile, the restored one is called "(restored)". Delete
  forever removes the list and those tasks for good. This rule is the same in all four designs.
- **The menu** has two parts: the work of the current mode on top, then Bin, Settings and About together.
  Counts are in small pills. A click on Tasks while Tasks is open goes back to the lists.
- **Account and sync** is a card at the foot of the menu (your Google ID and the sync state) instead of
  the chip at the top right. The profile chip and the "Update to vx.y.z" button stay at the top right;
  that button now opens the Update or downgrade window from the About page.
- **Settings** no longer holds Updates, Bin and About in design A. Its other sections are unchanged.

Designs B, C and D keep Updates, Bin and About inside Settings; their Bin shows deleted lists too.
Android is unchanged: it keeps its own way of deleting a list, and a list deleted on the phone shows in
the Windows Bin without tasks.

## 2.36.0 — Update or downgrade as one list with tags (14-Dec-2026)

### Changed
- **Update or downgrade: one list, newest first.** The new versions are on top, your current version is in its place,
  and the old versions are below. Nothing folds any more, and the separate **Current version** card on top is gone.
- **Two tags on every line:** **New**, **Current** or **Old**, then **Release** or **Beta**. The newest release also
  says **Latest**.
- **Your current version's line is light yellow.**
- **"What's changed" is one button at the bottom left.** It opens the release notes of the line you selected; the
  version is shown beside it. The link on every line is gone.
- **You can select your current version's line** to read its notes. The main button then reads **Current version**
  and is off.
- **The filters All, Release and Beta** work on the whole list; your current version always stays.
- **Unchanged:** a line is 36 high, the main button reads **Update to v…** or **Downgrade to v…**, a release installs
  without a question, a beta asks once, and a downgrade always asks and saves a backup of your data first. Android
  keeps its own updater.

## 2.35.0 — Colourful action icons (14-Dec-2026)

Round 6, approved 14 December 2026, for Windows Design A (Fluent).

### Added
- **Action icons** in Settings → Appearance: **Always shown** is the default. **When you point at a row**
  reveals actions on pointer hover and keyboard focus, including Tab. This preference stays on this PC.

### Changed
- **List actions:** the card's ⋯ and the ⋯ beside an open list's name show left-aligned round icons:
  blue Share, teal Copy, amber Pin/Unpin, violet Reset now for Recursive lists, then red Delete with a gap.
  Today's Pending and Unsorted offer Share and Copy only.
- **Task actions:** ⋯ opens green Done/Back to Active, indigo Snooze, orange Move to today, sky Open link,
  then red Delete. Actions keep their existing availability rules; Delete still moves to the Bin with Undo.
- **Share:** six named coloured icons in a panel. **Sort and Filter:** named icon chips with the selected
  option filled. Tooltips, accessible names and keyboard focus identify icon-only actions.
- **Task cards:** Added metadata is green. The name still opens the editor, and Undo takes the row while
  Moving to Done counts down. Right-click does not open a task or task-list-card menu in Fluent.

Designs B, C and D keep their existing menus. Android, stored task dates, list membership and sync are
unchanged. Today's Pending date-only display and removal of Task Unsorted remain separate design proposals.

## 2.34.0 — Search lists and tasks, Sort and Filter (13-Dec-2026)

Design A (Fluent). Designs B, C and D keep their search and their A–Z / Recent box until their own drawings are approved.

### Added
- **One search for lists and tasks.** The search box at the top of Tasks now finds list names and task names (and
  task notes) together, from the overview, from All tasks and from inside a list. Results are grouped
  **Lists · n** and **Tasks · n**; each task shows which list it is in; Active and Done tasks are both found.
  **Show:** Lists and tasks · Lists only · Tasks only. Opening a result leaves the search, and Back returns to it.
  When nothing is found the page says so and offers Clear search.
- **Sort.** A Sort button in the row of buttons. Lists: Name, Most active tasks, Progress, Newest list first,
  Type (Recursive first), Recently changed. Tasks: Due date (grouped), Day added, Priority, Name. Each has
  Normal order and Reversed. Today's Pending and pinned lists stay first whatever the order. Until you choose an
  order here, tasks keep the phone's order.
- **Filter.** A Filter button beside Sort. Lists: all, Normal or Recursive. Tasks: with a priority only; with a
  due date or without one. The button shows how many filters are on ("Filter · 2 on"), and Clear filters brings
  everything back.

### Changed
- The small A–Z / Recent box on the Lists page is replaced by the Sort button (Recent is now "Recently changed").
- Sort and Filter choices last until Remindly is closed; a default sort in Settings comes with the Settings step.

### Fixed
- **List cards: the progress bar is on the left.** It sits directly under the list's name, followed by
  "3 of 7 done · 4 active" (it was in a column of its own at the far right of the card, away from the name and
  the buttons). Only › stays at the right edge, and the bar no longer disappears when the window is narrow.
- Tests only: the login negative-control test read its list of recorded requests while the sync engine could
  still add to it, and failed by chance with "Collection was modified". It now copies the list under its lock.

### Not changed
- Nothing in your data or in sync. Android is unchanged in this release.

## 2.33.0 — Buttons on the left, click a name to edit (13-Dec-2026)

Design A (Fluent). Designs B, C and D keep their layout until their own drawings are approved.

### Changed
- **One row of buttons on the left.** New task, New list, Lists / All tasks, Active / Done, Sort and Share sit in
  one row under the title (they were at the top right). New task is the main button everywhere. The search box
  is the first thing on the page.
- **Messages and Undo under the buttons.** "Added", "Moved to the Bin", "Back to Active" and the other messages
  show in a strip directly under the buttons, top left, with Undo beside the text (they were at the bottom centre
  of the window). On pages without that row of buttons the strip is at the top left of the page.
- **Undo on the ticked row.** After you tick a task, "Moving to Done in 3s · UNDO" sits on that row, right beside
  the name (it was a full-width strip with UNDO at its far end). Call-backs do the same.
- **Row actions beside the name.** Snooze, Delete and ⋯ follow the task's name (they were at the far right of the
  row). While the countdown runs they step aside for UNDO.
- **Click a name to edit.** A list's name opens the list popup, on its card and at the top of the open list; a
  task's name opens the task popup, as before. A small pencil after the name shows this. The separate
  "Edit list…" button and the "Edit" lines in the ⋯ and right-click menus are gone. Today's Pending and Unsorted
  keep their fixed names.
- **List cards:** ⋯ sits beside the list's name, and a click anywhere else on the card opens the list.
- **Popups:** the buttons are at the bottom left, always in the order Save · Cancel · Delete.
- **Recursive list:** Reset now sits right beside the ↻ Recursive tag.
- **Quick add:** Add sits right after a shorter box.
- **Learn** shows the same full-width rows as Tasks; its details pane on the right is gone and the details sit
  under the name.

### Not changed
- Nothing in your data or in sync. Android is unchanged in this release.

## 2.32.0 — Recursive lists and list name colour (12-Dec-2026)

### New
- **List type: Normal or Recursive.** In a Recursive list every task returns to Active at each reset. Choose it in
  New list / Edit list, with the cycle (every day, weekly on chosen days, monthly on chosen day(s), or every N days,
  weeks or months) and the reset time (00:00 unless you change it).
- **The reset** runs by itself. If the PC was off, it is applied when Remindly next starts, and several missed
  cycles count as one reset. A task with a time moves to the new cycle and rings again. A task you tick after the
  reset time stays Done for the new cycle.
- **Reset now** in the banner of a Recursive list and in its ⋯ menu: every Done task goes back to Active at once,
  with Undo. A time that already passed today does not ring again.
- **Recursive lists are marked** with ↻ on their card, in their banner (cycle, this cycle's progress, next reset)
  and on list tags in All tasks.
- **Name colour:** each list can have its own colour for its name, chosen in the list popup.

### Changed
- Inside a Recursive list the list is the repeat. Saving a repeating task into one, or making a list Recursive,
  asks first and then switches the task's own Repeat off.
- The phone's "Auto-clear Done items" setting leaves the tasks of a Recursive list alone: they are waiting for the
  list's next reset.

### Also in this release
- Android has the same list types, cycle, reset, Reset now and name colour, so both devices reach the same result.
  The phone and the PC should both be on 2.32.
## 2.31.0 — Update and downgrade in one window (12-Dec-2026)

### Changed
- **Updating and downgrading are in one window, "Update or downgrade".** The **Update to vx.y.z** button at the top
  right and **Settings → Updates → Update or downgrade…** open it. It replaces the separate Update and Downgrade windows.
- **Your current version is on top**, marked **Current version**. Under it come the newer versions (**Newer versions ·
  update**, newest first) and below them the older ones (**Older versions · downgrade**). Each heading shows how many
  versions it holds, and a click on it folds its part.
- **Three filters for both parts: All, Release and Beta.** They replace the six filters of the two windows and never
  hide the current version.
- **Every version has a "What's changed" link** that opens its release notes on GitHub; the current version has
  **What's in this version**. This replaces the "What's new in this version" button at the bottom.
- **Smaller lines.** A version's line is 36 high, so more versions fit; the text keeps its size.
- **One button follows the version you select:** **Update to v…** for a newer one, **Downgrade to v…** for an older
  one. The newest release is selected when the window opens; an older version is never selected for you.
- **Unchanged:** a release installs without a question, a beta asks once, a downgrade always asks and saves a backup
  of your data first. Android keeps its own updater.

## 2.30.0 — Today's Pending and the day a task was added (12-Dec-2026)

### New
- **Today's Pending**: a task added without choosing a list now goes to the list "Today's Pending". The list is
  created the first time it is needed, is always the first card on the Lists screen, and cannot be renamed or deleted.
- **+ New task beside + New list** on the Lists screen, and the quick-add box is there too.
- **The day a task was added** shows on every task ("Added Tue, 08 Dec, 19:05"). Editing a task never changes it.

### Changed
- All tasks, the command bar, Today Hub and the New task window no longer ask you to choose a list first; with no
  list chosen they use Today's Pending. Unsorted stays only for tasks whose list was deleted.

### Not in this version
- The Android app shows Today's Pending as an ordinary list; its own no-list behaviour changes in a later version.

## 2.29.0 — Reminder popups you control at Windows start-up (04-Dec-2026)

### New
- **Dismiss on every reminder card**, and a larger ✕ (32 px) that turns red under the mouse. Dismiss closes the
  card; the reminder is not marked done and stays in the app.
- **Two popup layouts** in Settings → Reminder popups: **A** puts Done · Snooze · Open · Dismiss in one row;
  **B** (default) puts Done and Snooze on the left, Open and Dismiss on the right, with Esc = Dismiss and
  Enter = Done. **Show a sample popup** and **Show a sample summary card** preview them without changing data.
- **At Windows startup**: turn start-up popups on or off, and choose how the reminders already due are shown:
  **Each popup** (most at once: 1, 3 or 5; the rest go on a "+N more" card), **One summary card** (default:
  Done per reminder, Show all, Snooze all, Dismiss all) or **Tray badge only**. **Wait after sign-in**: right
  away, 1 (default), 2 or 5 minutes. With popups off, the tray says "3 reminders due" until you open Remindly.

### Unchanged
- Reminders that come due while the PC is running still pop up as before. These settings stay on this PC.

## 2.28.0 — Choose the browser for Google sign-in (03-Dec-2026)

### New
- **Open Google sign-in in…** The account window lists the browsers on this PC (the Windows default first) and
  **Other program…** for any other browser. Nothing opens until you press **Open sign-in**.
- **Copy sign-in link.** Copies Remindly's own sign-in link, which works in any browser on this PC while the
  countdown runs. Copy it from Remindly, not from the browser's address bar.
- **Remembered per profile.** Tick "Use this browser … from now on"; next time that profile opens sign-in in it
  directly. Change it in Settings → Account & Sync → **Sign-in browser**.
- **Open in another browser ▾** while waiting, and a countdown with **Get a new link** when the 5 minutes run out.

### Changed
- On a profile's first sign-in the browser no longer opens by itself.
- A chosen browser that cannot be started is reported; the default browser is not opened in its place.

## 2.27.1 — phone and PC stay in step (03-Dec-2026)

### Fixed
- **A change on your phone reaches the PC within seconds**, whatever the two clocks say. The PC now listens
  to the cloud live, like the phone does. Before, it asked every 15 seconds for "anything newer than the
  newest change I have seen" and so skipped a phone change that carried an earlier time.
- **A change on the PC is no longer undone when the phone app starts.** The phone stops uploading every
  record at start-up, and when the cloud does end up with an older copy than the PC has, the PC sends its
  copy again.
- **An edit wins even when that device's clock is behind** the device that changed the record before it
  (both apps).
- **One record the cloud refuses no longer holds the others back.** Settings → Account & Sync says how
  many were refused and why.

### Changed
- **Settings → Account & Sync** shows **Live updates: connected** or **not connected**. While they are
  not connected, Remindly still checks the cloud every 15 seconds and re-reads everything every
  10 minutes, and whenever you press **Sync now**.
- Uploads go through Firestore's commit call (the earlier call was refused by Firestore's test server
  whenever an existing record was updated).

### Still not synced
- Cities, chains and products stay on each device.

## 2.27.0 — Separate Update and Downgrade windows (03-Dec-2026)

### New
- **Update window.** It lists only versions newer than the one you run, with the filters **All**, **New Release** and
  **Beta Updates**; each filter shows how many versions it holds and the newest release is already chosen. The
  **Update to vx.y.z** button at the top right and **Settings → Updates → Update…** open it.
- **Downgrade window.** It lists only older versions, with **All Older Version**, **Old Beta Version** and
  **Old Release Version**. Only **Settings → Updates → Downgrade…** opens it.

### Changed
- **Version history is now two windows.** Updating and going back are separate, so an older version never shows up
  where you look for an update.
- **Fewer questions for a release, more for a step back.** A release update installs once you press
  **Update to vx.y.z**. A beta asks once more, and a downgrade always asks. Your data is backed up first, as before.


## 2.26.0 — Remove any profile; choose the default profile (03-Dec-2026)

### New
- **★ Make default** in Settings → Profiles. The default profile is the one the Start-menu icon, an old shortcut
  and Windows start-up open. The profile menu marks it with ★ and Settings shows a **★ Default** label.

### Changed
- **Any profile can be removed**, the first one too. Its folder is kept for 30 days in `profiles\_removed\`,
  exactly like the others. The Google account and its cloud data are not touched.
- **The profile of this window can be removed** from its own Settings: the window closes and the default profile opens.
- **Removing the default profile** asks which profile becomes the default (the first other one is pre-selected).
- **Removing the last profile** starts Remindly again with one new empty profile called "Profile", not signed in.
- A desktop shortcut of the first profile now always opens that profile, even when another profile is the default.

### Good to know
- Going back to a version older than 2.26.0 after removing the first profile, or with another profile as the
  default, opens the first profile from the Start menu again. The version picker says so before it changes version.
- Android: the active Google ID can now be removed too. The phone signs out of it, keeps a backup of its data,
  removes it and switches to the ID you choose.
## 2.25.0 — Share and copy a task list (03-Dec-2026)

### New
- **Share ▾** inside every task list, on Unsorted, All tasks and Learn. The text is one task per line, for example
  `Pay rent - Done` and `Call the bank - Active`.
- **One-click copies** in the Share ▾ menu: **Copy full list**, **Copy Active only**, **Copy Done only** and
  **Copy item names only**. Paste the result anywhere with Ctrl+V. **Ctrl+Shift+C** copies the full open list.
- **Share window** (Share ▾ → Share… or Choose items…): choose **Full list**, **Active**, **Done** or **Choose items**
  and tick the tasks you want. Three switches set each line: Show status, List name on top, Number the lines.
  The preview shows exactly what is sent. Then **Copy**, **WhatsApp** or **E-mail**.
- **Lists page:** each list card's ⋯ menu has **Share…** and **Copy full list**, so a list can be shared without opening it.
- **Settings → Sharing a list → Task lists:** three switches set how the Share window opens and what the one-click
  copies write.

### Good to know
- Only the task name and its status are written. Notes, due dates, reminders and priority are never shared.
  Personal tasks are left out and the message says how many.
- The order is the page's sort with Done and Active mixed: by due date, then tasks without a date in the order added.
- A very long list cannot be handed to WhatsApp or a mail app as a link. Remindly copies it instead and tells you to paste it.
- Sharing only reads the list. Nothing is changed, moved or synced.
- The design's fourth button, **More apps…** (the Windows Share window), is not in this version: it needs a change to
  how Remindly is built. Shopping lists keep the share they already had.

## 2.24.0 — Android account switcher; no change on Windows (02-Dec-2026)

### Good to know
- This version adds the account switcher to the Android app (up to five Google IDs on one phone, one active at a time).
- Nothing changed in Remindly for Windows. Profiles (one window per Google ID) arrived in 2.23.0.

## 2.23.0 — Profiles: one window per Google ID (02-Dec-2026)

### New
- **Profiles.** Open up to five Remindly windows on this PC, each signed in to a different Google ID. Every profile
  has its own data, its own sign-in, its own backups and its own icon in the notification area.
- **Profile chip** beside the sync state (top right, in all four designs). It opens the profile menu: every profile
  on this PC, whether it is open, **＋ Add profile…** and **Manage profiles…**.
- **Add profile** asks for a name and a colour, then opens an empty window. Sign in there; the browser lets you
  choose the other Google ID. A new profile does not start with Windows unless you tick it.
- **Settings → Profiles:** Start with Windows, Rename, Colour, Create desktop shortcut and Remove, per profile.
- **One Google ID, one profile.** Signing in to an ID that another profile already holds is refused, because two
  profiles on one ID would ring every reminder twice. The dialog offers **Choose another ID** or **Go to** that profile.
- **A different Google ID inside a profile** can now **open in a new profile** (pre-selected), so the profile you
  are in stays exactly as it is. "Keep separate here" and "Merge" are still offered.
- **Reminder cards, balloons and the tray tooltip name their profile** once a second profile exists, and each tray
  icon carries its profile's colour dot.

### Changed
- Starting Remindly for a different profile opens a new window. Starting the same profile again brings its window forward.
- Once a second profile exists the window title reads "Remindly 2.23.0 — <profile name>" and a thin colour stripe runs
  along the top. With one profile the title and the tray look as before.
- An update or Setup closes every open profile, updates, and reopens the same set. Profiles that were hidden in the
  notification area come back hidden. With several profiles open, the update asks first.
- **Start with Windows** moved from Settings → General to Settings → Profiles, one switch per profile. The one Windows
  start-up entry starts every profile that has it on.
- Removing a profile closes its window, signs it out and moves its folder to `profiles\_removed\`, where it is kept for
  30 days. The Google account and its cloud data are not touched. The first profile cannot be removed.

### Good to know
- Your existing data is the first profile, called "Default" until you rename it. It stays in the same folder; nothing moves.
- Other profiles live in `%LOCALAPPDATA%\Remindly\profiles\<name>\`. Downloads for updates are shared.
- Update settings (Auto update, beta updates, a pinned version) are kept per profile, but the program itself is shared:
  an update installed from any profile updates all of them.
- A profile that is signed out keeps its data on this PC and still shows its reminders.

## 2.22.0 — Login check: a new or an existing account (01-Dec-2026)

### New
- **Remindly now checks the account before anything is uploaded.** After you choose your Google account, it looks
  at two things: whether that Google ID already has Remindly data, and whose data is on this PC.
- **New account, empty PC:** starts fresh, no question. **Existing account, empty PC:** your data downloads, no question.
- **This PC has data that is not linked to any Google ID:** Remindly asks. For a new account: copy this PC's data
  in, or start blank. For an existing account: merge both (pre-selected), or use the account's data only.
- **This PC's data belongs to a different Google ID:** Remindly stops and asks. **Keep separate** (pre-selected)
  sets the other ID's data aside in a backup; **Merge** asks once more because it cannot be undone.
- **Set-aside data** stays until you delete it. Bring it back or delete it under Settings → Backup and your phone.
- Settings → Account & Sync shows which Google ID this PC's data belongs to.

### Changed
- Signing in with a different Google ID, or turning sync back on after changing the ID, no longer uploads this
  PC's data into that account without asking.
- If the account cannot be checked (no connection, or the read is refused), nothing is uploaded and sync stays off
  until **Try again** succeeds.
- A PC that was already signed in and syncing is linked to that Google ID automatically after the update. Nothing moves.

### Good to know
- A brand-new Google ID gets its lists in the cloud only after Remindly on your phone has signed in to it with
  Cloud sync on. Until then Windows shows "Cloud list settings are not initialized".

## 2.21.0 — Google sign-in on Windows

### New
- Select **Sign in with Google** in the installed or portable Windows app to open your browser and choose your account. New Windows profiles use Remindly’s included desktop client automatically.
- If this PC already has a saved Google desktop client, Remindly keeps using it. You can switch to the built-in client from the sign-in window.

## 2.20.0 — Done animation and your phone's settings (09-Nov-2026)

### New
- **Tick a task** and it does what the phone does: a green **"Moving to Done in 3s · UNDO"** chip counts down
  (the phone's delay for that tab), then a green tick pops over the card, it shrinks away and the gap closes.
  Nothing is saved until the countdown ends; UNDO or unticking keeps it. Works in all four designs, in Buy, the
  Today Hub and Calls.
- **Untick in Done** and the card slides out and comes back in Active with a short glow. The Active / Done count pops.
- With the phone's delay **Off**, the tick plays at once and a "Moved to Done · Undo" snackbar follows.
- **Settings → Follows your phone** shows the phone's settings Windows now uses: Move-to-Done delay, auto-clear
  Done items (to the Bin on the PC), delete style, card details and the reminder-type chip, the "Medium" tag,
  sort (Date, Group, Priority, None), visible tabs, count badges, call card details, 12/24-hour time, the time
  date-only items ring, snooze length, a new item's due date and schedule, and alerts per tab.

### Changed
- Snooze length and the date-only ring time now come from the phone (90 min and 18:00 by default) instead of the
  PC-only settings.
- When Windows "Animation effects" is off, cards only fade.

## 2.19.0 — task lists, finished (09-Nov-2026)

### New
- **Pinned lists** sit under a **Pinned** heading above **All lists**, with a pin icon instead of the word "Pinned".
- **Inside a list**, a **⋯** button next to **Edit list…** offers Edit list, Pin / Unpin and Delete list.
- **Esc** goes back from a list (as Alt+Left does), unless you are typing in a box.
- **List icons**: Edit list now has an icon picker instead of a text box. An icon set on the phone is kept.
- **Calls, Shops and Products**: one click on the name opens it for editing, like tasks and lists.

### Changed
- The top bar shows sync in plain words (**Up to date**, **Syncing…**, **Paused**, **Sync problem**) with a
  coloured dot and a cloud icon; Settings → Account & Sync and ⓘ Info use the same words.

## 2.18.0 — the Info window (09-Nov-2026)

### New
- **ⓘ Info** next to the version in every design (A Fluent, B Day Board, C Command Dark, D Today Hub),
  also on **F1** and in **Settings → About**. Four tabs:
  - **This build** — version, Beta or Stable, the pull request and commit it was made from, when it was
    built, its GitHub tag, its download and how it is installed. A test build says so at the top.
  - **What's implemented** — every feature with the version that first had it; search it or show only
    what is new in this version.
  - **What's new** — this section.
  - **Under the hood** — what this copy uses: C# on .NET 8 with WPF, the data file and sync, updates,
    the design and its fonts; buttons to open the data folder and the log file.
- **Copy build info** puts two lines on the clipboard for a bug report: version, channel, PR, commit, build
  time, then Windows, how Remindly is installed and .NET.
- A test build shows a small **Beta** chip next to the version.

### Changed
- A test build's number (`x.y.z-betaNNN`) is now reserved as its tag on the pull request's commit, so
  running the same build again keeps its number and a new commit always gets the next one.
- The phone's update notes come from this changelog when the version has a section here.

## Next minor release — four designs to choose from (09-Oct-2026)

**Settings → Appearance** now offers four designs for the Windows app. Design **A** is the default; the
choice is kept on this PC only (Android is unchanged, and importing a backup never changes it).

| SrNo. | Design | Layout | Look |
|---|---|---|---|
| 1 | **A · Fluent** (default) | left menu with the Task/Shop switch and counts; your list with a **details pane** beside it | Windows 11: Segoe UI, light grey ground, indigo / green |
| 2 | **B · Day Board** | top bar with a centred Task/Shop pill and section tabs; Tasks/Learn as **Overdue · Today · Tomorrow · Later columns** (with "Move all to today" and "+ Add to today"); Buy shows your **lists side by side** | Manrope, blue / orange |
| 3 | **C · Command Dark** | dark sidebar with **quick views** (Today, Overdue, Next 7 days, Repeating, Personal) and your lists; a **Ctrl+K command bar** that adds to the open section; dense table rows; Buy opens on **everything to buy, grouped by shop** | dark, IBM Plex, violet / mint |
| 4 | **D · Today Hub** | new **Today** home (due today with overdue, call-backs with Call/WhatsApp, next 7 days, learning progress, today's shopping) and a Shop **Overview** (list progress rings, Buy now by store, cheapest shop seen, next trip) | rounded tiles, Plus Jakarta Sans, violet / green |

- Every design keeps the installed version in the main window and the top-right **Update to vX.Y.Z** button,
  which appears only when GitHub offers a newer eligible version.
- New keyboard shortcuts in every design: **Ctrl+1…4** open the menu entries, **Ctrl+M** switches Task / Shop.
- Right-click a task (board cards, rows, tiles) for Edit · Done · Snooze · **Move to today** · Open link · Delete.
- The UI smoke test now opens every screen in every design.
- Fonts bundled under the SIL Open Font License 1.1: Manrope, IBM Plex Sans / Mono, Plus Jakarta Sans.

## 2.11.0 — first Windows release, in step with Android 2.11 (29-Sep-2026)

**Remindly now runs on Windows 10 and 11**, with the same records as the phone.

- **Task mode** — Tasks · Learn · Calls. Quick add, Active / Done, grouped Overdue · Today · Tomorrow ·
  later days, priorities, repeats (daily, weekly on days, monthly on days or "second Monday / last
  Friday", quarterly, yearly, every N, spaced revision), end after N times, snooze, Personal items.
  Completing a recurring item moves it to Done and it comes back on its next day — exactly like Android.
- **Shop mode** — Buy · Shops · Products. **The Buy tab opens on your Lists (Android 2.11):** each card
  shows what is left to buy, a progress bar, where the items are bought, an estimated total and the
  shopping day. Sort by Recent, A–Z or your own order; pin favourites. New list: name, icon, usual
  shop, shopping day (reminder at 9 AM), Private.
- **List menu** — send to WhatsApp, share (copy), preview what is shared, pin, edit, make default,
  duplicate, restart, mark all bought, merge into another list, delete (keep the items in Unsorted,
  move them, or delete them) — with Undo.
- **Inside a list** — everything you add belongs to it; group by date, shop, category or priority;
  "recently bought in this list" and product suggestions while typing; a warning when the item is
  already on another list. **Buy Now** shows every open item from every list, optionally for one shop,
  with "Bought everything here".
- **Sharing** uses the Android format: `Groceries:-`, a blank line, then `1. Milk - 2 / L - Urgent - Bought`.
- **Reminders** pop up bottom-right (Done · Snooze · Open; Call · WhatsApp for call-backs); Ring keeps
  sounding until you act. Remindly keeps running in the notification area and can start with Windows.
- **Import your phone's data** — Settings → Backup → Import reads the Android backup file
  (`remindly-data-*.json`); records merge by id, the newer copy wins, importing twice changes nothing.
- **Version on the home window** — the header always shows "Version X.Y.Z · Installed / Portable".
- **Auto update** (Settings → Updates, on by default) — checks GitHub once a day, the first time on the
  next day, and installs a new version in the background. An installed copy runs the new Setup
  silently; a portable copy swaps its exe; either way Remindly restarts by itself when you are not
  using it. The download is verified (SHA-256) before anything is installed.
- **Setup detects a running Remindly** — it closes it gracefully, updates it and starts it again.
- **Download** — one zip with two folders: `installer/` (Setup) and `portable/` (Remindly.exe).

Stays on the phone: geofenced shop arrivals, call-log detection of missed calls, maps, the home-screen
widgets and cloud sync.
