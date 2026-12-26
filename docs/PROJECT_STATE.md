# Project state

_Overwritten at the end of each working session; the detailed checklist lives in `docs/PHASE_PLAN.md`._

## Current focus

Empty usage bars in reopened old chats (2026-12-27), version 0.1.32. Cause: the tray's bundled `chathistory.exe` was a stale 12/15 build that exits 2 for `usage-turns` on older chats, so the tray had no history for them. Fix: rebuilt and restarted the tray (no code change). The user confirmed history bars in old chats in Exp and the main instance. A transient `history_timeout` alert cleared after a tray refresh; its cause is unconfirmed. Clean 0.1.32 is deployed in Exp (hash-verified). Main install of the current build is still pending approval. No commit or push; the instructions file, `docs/DECISIONS.md` and this file are edited but uncommitted.

## Verification this session

- Full Debug solution build passed: 0 warnings, 0 errors.
- Architecture tests: 828 passed on final full run. One unrelated account-refresh cancellation test failed once; its targeted rerun and the subsequent full run passed.
- `Test-CompactUsageLayout.ps1`: 209 real-view checks passed, including pending/completed first bars across widths and increasing pending target height as live cost grows.
- Exp redeployment succeeded: 0.1.32 identity confirmed and all six packaged assemblies matched the build. Live pulse/growth and completion handoff are not yet verified. Main installation remains pending until Exp validation.

## Open tasks

- Install into main only with explicit approval, without closing running main VS unless explicitly approved; verify the main install first.
- After any CLI republish or toolkit pin bump, rebuild and restart the tray (see `docs/DECISIONS.md`, 2026-12-27).
- Cause of the brief `history_timeout` burst (18:30-18:31Z) is unconfirmed; the alert clearing only after a manual tray refresh is unverified.
- Why the affected chat has no session-index row is unresolved (upstream).
- Phase 5 completion: final whole-phase review, details filters/export/settings live verification.
- Do not infer universal GitHub subscription support, invoice accuracy, or equivalence between local credits and GitHub billing units.

## Recently changed files

`Directory.Build.props`, `scripts/agent/Test-CompactUsageLayout.ps1`, `src/CopilotUsageMeter.Panel.Core/ActiveChatIdentity.cs`, `src/CopilotUsageMeter.Panel.Core/UsageDisplay.cs`, `src/CopilotUsageMeter.Panel.Vsix/ChatUsageIntegration.cs`, `src/CopilotUsageMeter.Panel.Vsix/CompactUsageView.cs`, `src/CopilotUsageMeter.Panel.Vsix/source.extension.vsixmanifest`, `tests/CopilotUsageMeter.Architecture.Tests/ActiveChatIdentityTests.cs`, `tests/CopilotUsageMeter.Architecture.Tests/UsageDisplayTests.cs`, `README.md`, and `docs/*`.
