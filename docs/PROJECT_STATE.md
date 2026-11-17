# Project state

_Overwritten at the end of each working session; the detailed checklist lives in `docs/PHASE_PLAN.md`._

## Current focus

Compact row width fix (2026-11-17): replaced the left-packed row with flexible GitHub/local meter columns, preserving natural-sized figures, actions and bounded turn bars. The content-size event now recalculates chart capacity after layout. VSIX build and 80 focused presentation/version tests passed. Saved `Test-CompactUsageLayout.ps1`: 145 offscreen checks of the actual built view passed across 280-1024 DIP growing/shrinking widths, short/capped chats, stable updates and six additional states at roomy widths. The same check rejects the previous installed Exp build for trailing space (14.73 DIP at width 394 with four turns). Direct diff review completed. User-authorised deployment: bumped shared/manifest version to 0.1.22, ran Deploy-ExpVsix.ps1, verified installed VSIX/Panel.Core assembly hashes and opened a responsive Exp window (PID 36760). Layout appearance not checked live; existing main Visual Studio and tray processes were untouched. Last full solution build/all 774 tests: 2026-11-14. No other Phase 5 work started.

Phase 5 item "details filters, export and a persisted settings page" is built as Parts A-E (user-authorised, run on autopilot). Each part had an independent audit and its in-scope findings were fixed; Part E was the docs sync and whole-change review. Verified: Tray build 0 errors/0 warnings, 760 `CopilotUsageMeter.Architecture.Tests` passed. The parent checklist item stays open because nothing new was run live in the tray or Exp (Save As dialog, tray menu items, Settings window in the tray, remembered pause/placement across a real restart, Open data folder, Run registry write).

## Open tasks / known issues

- Live verification of the new UI in the tray and the Exp instance (above); resource measurements of the new code.
- Out-of-scope notes: the privacy wording ("repository paths") vs the user's `owner/repo` decision; three copies of the owner/repo validation rule; `RowsCapped` is true at exactly 500 rows; the model filter disallows spaces; `ChatHistoryReader.Dimension` validates model text only by length/control characters; no UI tests for the export flow; `StopAsync` does not explicitly close the Settings window; an unreachable UNC export folder could stall Save As; a newer-version `settings.json` is replaced by defaults on the next save.
- Other Phase 5 items: secure authorization/privacy/failure-state validation; longer-duration handle growth and multi-client measurements; remove leftover Tools-menu test commands; supported Visual Studio range and main-instance install; packaging (VSIX, packaged exe, no-runtime machine, signing); `global.json` pin decision; final whole-phase review and README sync.
- Deferred by the user: theme/DPI/screen-reader validation (`ROADMAP.md`), registry/startup verification and a proper installer. Do not install into main Visual Studio.

## Current changes

Commit/push authorised on 2026-11-17: width follow-up (`CompactUsageView.cs`, new `scripts\agent\Test-CompactUsageLayout.ps1`), shared/manifest version 0.1.22, related docs and the approved GitHub CLI bundling roadmap (planned only). Manual diff review completed. Final pre-commit verification: VSIX build succeeded, all 774 tests passed (zero failed/skipped), 145 offscreen layout checks passed and diff whitespace checks passed. No live appearance verification or other Phase 5 work. Further changes require fresh commit/push approval.
