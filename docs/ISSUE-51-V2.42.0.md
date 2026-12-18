# Issue #51 — v2.42.0 implementation draft

## Source and release contract

The development branch starts from the exact v2.40.2 commit `e010dfbd3ed98c86ce2480c7452fb78070af7d99`. The basic voice parser, microphone glyph, System.Speech reference and task-toolbar hooks from reviewed main `fae7e9cb33772e581e1294acb15886e7488929e7` are carried forward explicitly. Existing release-feed metadata is preserved; it is not a fabricated v2.42.0 binary. The source target is 2.42.0. PR builds use the existing automatic beta numbering; stable publication remains a main-branch operation after review and merge.

This is a draft, not a claim that every requirement of #51 is complete. Do not close the issue or release as stable until the outstanding checks below are resolved.

## Implemented in the Windows source

- Fluent Tasks: offline, one-shot English recognition with en-IN preferred; Voice, quick-add/search microphones and Ctrl+Space. No cloud recognition fallback, wake word, audio recorder or saved command history.
- Strict command parsing for task add/rename/delete/done/active/move/date, list creation/rename/delete/restore/reset, search, navigation, sorting, filtering and supported settings switches/choices. Ambiguous names and stale records are rejected instead of guessed.
- An unnamed spoken task always targets Today's Pending, even while another list is open. This intentionally supersedes the open-list default and confirmation-only flow of 2.41.
- Heard/intended preview before execution. Each command has its own monotonic deadline; allowed Undo durations are 3, 5, 7, 10, 15, 30, 45 and 60 seconds.
- Window-local corner popup, individual Undo/Cancel, Undo all, collapse to Undo last, four corners and gear options. The default is bottom-left inside the page, not over the navigation menu.
- Permanent task deletion, Empty Bin, update/downgrade and sign-out are held until expiry. Closing/hiding the window, disabling voice or changing accounts cancels pending callbacks rather than executing them.
- Task/list Undo uses field-level conditional reversal with fresh synchronization timestamps. Unrelated later edits survive. A conflicting later change to the same field is kept and reported; undo newer commands first to reverse a chain of dependent edits.
- Update commands retain the existing exact-version picker and its confirmations. Checking for updates can undo navigation, not an already-sent network request.
- Separate Voice/Typing settings, offline conservative spelling/simple grammar, old-to-new correction previews, Undo correction, native spelling suggestions and a protected personal dictionary.

## Incomplete / release blockers

- Personal dictionary words are currently saved only in this Windows profile. The approved phone synchronization is not implemented. Do not describe it as synced.
- Voice controls remain Windows Fluent/Tasks-first. Android voice and designs B/C/D are not implemented; macOS remains the repository's existing placeholder.
- Permanent list deletion by voice and complex text-entry/color/font-editor settings are not covered by the strict switch/choice command bridge.
- Real microphone permission, missing-recognizer and en-IN accuracy checks require Windows hardware. UI layout, high-DPI, keyboard access, recognition cancellation and cloud round-trip behavior still need device verification.
- Native Windows/.NET builds cannot run in the editing container. CI results, rather than the presence of tests, determine build readiness.

## Tests and review

Core regression tests cover timer boundaries, independent countdowns, held actions, cancellation on shutdown, at-most-once execution, reverse-order Undo all, capacity, parser families, list ambiguity, Indian date ordering, typo/dictionary rules, conditional field reversal and independent navigation snapshots. Existing basic parser tests are retained. Settings-tab tests now include Voice and Typing.

The original 2.41 UI voice assertions expected manual Add confirmation and the open-list default. Those expectations are obsolete under #51. The v2.40.2 task-workspace regression suite remains intact; replacement voice UI coverage must exercise the new automatic/undoable path rather than retaining contradictory assertions.

Manual acceptance should include two commands with different deadlines, cancelling every held category, adding from an open non-Pending list, Undo after an unrelated cloud edit, sign-out/window-close cancellation, all popup corners in a narrow/high-DPI window, and saved-name/URL protection during typing.
