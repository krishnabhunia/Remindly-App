# Pull request index

Read this file and the current remote version before editing; append or update only the rows owned by your work. Preserve other chats' rows. Never merge a PR from this index without the user's direct instruction.

| PR | Title | Branch | Issue | Status | Scope / ownership |
|---|---|---|---|---|---|
| [#67](https://github.com/krishnabhunia/Remindly-App/pull/67) | ChatGPT-Remindly-Round-6-Colourful-Action-Icons | `chatgpt-round6-colourful-action-icons` | [#66](https://github.com/krishnabhunia/Remindly-App/issues/66) | See live PR; Draft first, Ready only after every check is green; never merge | Windows Design A only; target 2.35.0 minor release. Single owner of Round 6 approved 14 Dec 2026. The earlier “Remindly task list feature” queue must not implement Round 6 again. |
| [#69](https://github.com/krishnabhunia/Remindly-App/pull/69) | Claude : Feature: new menu, Bin and About as their own pages, deleted lists go to the Bin, on Windows (R3 A, step 5) — 2.37.0 | `cld-windows-navigation-bin-about` | [#68](https://github.com/krishnabhunia/Remindly-App/issues/68) | See live PR; Draft first, Ready only after every check is green; never merge | Windows Design A; round-3 step 5, approved 12 Dec 2026. Owner: the chat that built round-3 steps 1–4 (PRs #50, #53, #61, #63). Steps 6 and 7 are not started. |
| [#75](https://github.com/krishnabhunia/Remindly-App/pull/75) | Claude : Feature: Settings in tabs with a search, text styles, buttons side and default sort, on Windows (R3 A, #74) — 2.40.0 | `cld-windows-settings-tabs-search-text` | [#74](https://github.com/krishnabhunia/Remindly-App/issues/74) | See live PR; Draft first, Ready only after every check is green; never merge | Windows Design A; round-3 step 6 approved 12 Dec 2026, build approved 15 Dec 2026. Search in Settings, text styles, buttons side, default sort, on the Settings tabs of PR #73 (2.39.0). B, C, D and Android are step 7. |
| [#77](https://github.com/krishnabhunia/Remindly-App/pull/77) | Claude : Test: the sign-in check tests give the same result every run (#76) — 2.40.1 | `cld-windows-login-check-test-race` | [#76](https://github.com/krishnabhunia/Remindly-App/issues/76) | See live PR; Draft first, Ready only after every check is green; never merge | Test only, approved 15 Dec 2026: the stand-in server of LoginCheckTests keeps what it is sent, so two tests no longer fail by chance. No app change. |

## Separate design review

Today's Pending date-only display and removal of Task Unsorted are proposals awaiting Krishna's approval. They are excluded from Round 6 implementation and must use a separate future PR after approval. Earlier design canvases remain unchanged.
