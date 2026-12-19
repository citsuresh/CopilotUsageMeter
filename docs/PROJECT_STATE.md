# Project state

_Overwritten at the end of each working session; the detailed checklist lives in `docs/PHASE_PLAN.md`._

## Current focus

First-reply live-response bar fix (2026-12-19), version 0.1.32. The user observed a static 4-DIP blue pending bar in Exp. `CompactUsageView.Rebuild` did not call `UpdatePendingBarAnimation`; the worktree now updates the timer after each row rebuild. Corrected 0.1.32 is installed in Exp and hash-verified; new Exp PID 40216 launched. Live pulse/growth/completion handoff and main installation remain pending user validation. Main remains on 0.1.31. No commit or push.

## Verification this session

- Full Debug solution build passed: 0 warnings, 0 errors.
- Architecture tests: 828 passed on final full run. One unrelated account-refresh cancellation test failed once; its targeted rerun and the subsequent full run passed.
- `Test-CompactUsageLayout.ps1`: 209 real-view checks passed, including pending/completed first bars across widths and increasing pending target height as live cost grows.
- Exp redeployment succeeded: 0.1.32 identity confirmed and all six packaged assemblies matched the build. Live pulse/growth and completion handoff are not yet verified. Main installation remains pending until Exp validation.

## Open tasks

- Ask the user to verify live animation/height update/completion handoff in Exp; install into main only after acceptance, without closing running main VS unless explicitly approved.
- Why the affected chat has no session-index row is unresolved (upstream).
- Phase 5 completion: final whole-phase review, details filters/export/settings live verification.
- Do not infer universal GitHub subscription support, invoice accuracy, or equivalence between local credits and GitHub billing units.

## Recently changed files

`Directory.Build.props`, `scripts/agent/Test-CompactUsageLayout.ps1`, `src/CopilotUsageMeter.Panel.Core/ActiveChatIdentity.cs`, `src/CopilotUsageMeter.Panel.Core/UsageDisplay.cs`, `src/CopilotUsageMeter.Panel.Vsix/ChatUsageIntegration.cs`, `src/CopilotUsageMeter.Panel.Vsix/CompactUsageView.cs`, `src/CopilotUsageMeter.Panel.Vsix/source.extension.vsixmanifest`, `tests/CopilotUsageMeter.Architecture.Tests/ActiveChatIdentityTests.cs`, `tests/CopilotUsageMeter.Architecture.Tests/UsageDisplayTests.cs`, `README.md`, and `docs/*`.
