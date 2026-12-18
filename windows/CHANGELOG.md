# Windows changelog

## 2.42.0 — Voice and Typing (preview)

This preview starts from the v2.40.2 source and explicitly carries forward the basic voice toolbar, parser and speech dependency from v2.41. Stable publication requires review and merge; a PR package is a beta, not a completed stable release.

- Offline, one-shot English voice commands in Fluent Tasks, preferring English (India). Voice, quick-add/search microphones and Ctrl+Space remain available without a wake word or cloud recognition fallback.
- Spoken tasks without a named list always go to Today's Pending, even from inside another list. Named destinations must resolve unambiguously. Adding again preserves every existing task list.
- Task/list commands, navigation, search, sort/filter and supported settings switches/choices show their intended action before execution.
- Each command has an independent Undo countdown. Choose 3, 5, 7, 10, 15, 30, 45 or 60 seconds, four popup corners, individual Undo/Cancel, Undo all or collapsed Undo last.
- Permanent task deletion, Empty Bin, update/downgrade and sign-out are held until expiry. Pending actions are cancelled when the window hides/closes, the account changes or voice is disabled. Update/downgrade still uses the existing version picker and confirmations.
- Undo reverses only fields changed by that command and preserves unrelated later edits. Conflicting later edits are kept and reported.
- Conservative offline spelling/simple grammar corrections, correction previews and Undo, protected personal words, native spelling suggestions and session-only Ignore. No audio or command history is saved.
- Dedicated, searchable Voice and Typing settings tabs.

### Known preview limitations

Personal dictionary words are currently local to the Windows profile; the approved phone dictionary synchronization is not implemented. Permanent list deletion by voice and complex text/color/font editors are not covered. Android voice and Windows designs B/C/D voice controls are not implemented. Real microphone accuracy, permissions, high-DPI layout and cloud round trips still need device validation. See `docs/ISSUE-51-V2.42.0.md` in the repository for the full acceptance checklist.

The complete earlier changelog is preserved without alteration in [CHANGELOG-2.41-and-earlier.md](CHANGELOG-2.41-and-earlier.md).
