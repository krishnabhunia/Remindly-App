# Issue #51 — v2.42.0 implementation draft

## Baseline and release contract

Branch `cgpt-issue-51-v2.42.0` starts at the exact v2.40.2 commit `e010dfbd3ed98c86ce2480c7452fb78070af7d99`. The basic voice parser, microphone glyph, System.Speech reference and task-toolbar hooks from reviewed main `fae7e9cb33772e581e1294acb15886e7488929e7` were integrated explicitly. Existing release-feed metadata is preserved, not rewritten to invent a v2.42 binary. The source target is 2.42.0; the existing combined workflow assigns PR beta versions. Stable publication remains a main-branch operation after review and merge.

This PR is a draft and does not close all of #51. Do not release it as stable before the outstanding requirements and checks below are resolved.

## Implemented Windows source

- Fluent Tasks: offline, one-shot English recognition with en-IN preferred, Voice and quick-add/search microphones, Ctrl+Space. No cloud recognition fallback, wake word, audio recorder or saved command history.
- Strict task add/rename/delete/done/active/move/date commands; Normal/Recursive list creation, rename/delete/restore/reset; search, navigation, sorting, filtering and supported settings switches/choices. Ambiguous names and stale records are rejected.
- An unnamed spoken task always targets Today's Pending, even while another list is open. This supersedes the open-list default and confirmation-only flow of 2.41.
- Heard/intended preview before execution; independent monotonic deadlines beginning when understood; 3, 5, 7, 10, 15, 30, 45 or 60 seconds.
- Window-local corner popup, individual Undo/Cancel, Undo all, collapse to Undo last, four corners and gear options. Default bottom-left is inside the page, not over the navigation menu.
- Permanent task deletion, Empty Bin, update/downgrade and sign-out are held until expiry. Closing/hiding the window, disabling voice and account changes cancel pending callbacks rather than executing them.
- Task/list Undo is field-level conditional reversal with fresh synchronization timestamps. Unrelated later edits survive; a conflicting later edit to the same field is kept and reported. Undo newer dependent commands first.
- Update commands retain the existing exact-version picker and confirmations. Undo of an update check restores navigation, not an already-sent network request.
- Separate searchable Voice/Typing settings tabs, conservative offline spelling/simple grammar, old-to-new previews, correction Undo, native spelling suggestions and a protected personal dictionary. Session Ignore remains in memory, not in the on-disk spelling lexicon.

## Outstanding requirements / release blockers

- Personal dictionary words are saved only in this Windows profile. Approved phone synchronization is not implemented and is not described as working in the UI.
- Windows Fluent/Tasks-first only: Android voice and designs B/C/D voice controls are not implemented. macOS remains the repository's existing placeholder.
- Permanent list deletion by voice and complex text-entry/color/font editor settings are not covered by the switch/choice bridge.
- Real microphone permission, missing-recognizer and en-IN accuracy checks require Windows hardware. High-DPI, keyboard access, microphone cancellation and cloud round trips require device acceptance.
- The exact latest commit must pass the full combined CI workflow before a usable beta package is claimed. Passing core tests and compiling the executable are not sufficient by themselves.

## Automated coverage and observed results

Core regression tests cover independent timers, deadline boundaries, held-action cancellation, at-most-once execution, reverse-order Undo all, capacity, parser families, ambiguity, Indian date ordering, protected words, typo rules, conditional field reversal and navigation snapshots. The existing basic parser tests remain.

The new `VoiceWorkspaceSmoke` drives the actual recognized-command UI path without microphone/network access. It tests Pending routing from another list, explicit destinations, independent Undo, correction Undo followed by command Undo, done/move/rename/date operations, unrelated later edits, invalid commands, held Empty Bin cancellation, restore, search, navigation, settings changes and window-hide cancellation.

CI at commit `bf871bccddccfd23dfc668861ba56e082bb7503c` passed all 659 core tests, release-policy/ZIP checks and the portable Windows compile, but failed UI regression checks. Follow-up changes copy the list before clearing the working collection returned by EnsurePending, and populate new Settings panels during the owner layout pass rather than depending on a collapsed child's Loaded event.

The complete v2.40.2 task-workspace harness is retained. Its four historical five/seven-tab assertions are adapted explicitly by `SettingsTabRegression` to recheck the actual complete seven/nine-tab labels, order, visibility, current design and SettingsTabs model. No other baseline assertion is intercepted or suppressed. The workflow, nonzero failure exit and packaging gates remain unchanged.

## Manual acceptance

Test two commands with different deadlines; cancel every held category; add repeatedly from a non-Pending list and verify all lists survive; Undo after an unrelated cloud edit; sign out/hide/close with pending actions; use each corner in a narrow/high-DPI window; verify saved names/URLs and session-only Ignore; complete phone dictionary sync before claiming all approved issue requirements.
