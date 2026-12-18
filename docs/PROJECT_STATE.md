# Project state

_Overwritten at the end of each working session; the detailed checklist lives in `docs/PHASE_PLAN.md`._

## Current focus

Pre-commit cleanup of the live session-cost work (2026-12-18). Temporary identity/session-folder diagnostics and `Get-MeterIdentityDiagnostics.ps1` were removed; version 0.1.30 is installed in Exp (prototype build, hashes verified) for the user's final check. Phase 5 completion is still open and not authorised to advance.

## Verification this session

- 823 architecture tests pass. VSIX builds with and without `EnableLiveSessionCostPrototype`. The Release solution build could not overwrite the shared tray's locked output (PID 55528, not stopped), so it was not verified.
- `Deploy-ExpVsix.ps1 -Version 0.1.30 -BuildProperty EnableLiveSessionCostPrototype=true -CloseExp -VerifyHashes`: all six packaged DLLs match.

## Open tasks

- Manual commit review (user confirmed 0.1.30 in Exp; no commit yet).
- Why the affected chat has no session-index row is unresolved (upstream).
- Phase 5 completion: final whole-phase review, details filters/export/settings live verification.
- Do not infer universal GitHub subscription support, invoice accuracy, or equivalence between local credits and GitHub billing units.

## Recently changed files

`UsageDisplay.cs`, `ActiveChatIdentity.cs`, `ChatUsageIntegration.cs`, `CompactUsageView.cs`, the Panel VSIX csproj/manifest, `Directory.Build.props` (0.1.30), `Deploy-ExpVsix.ps1`, `Test-VsixAssemblyHashes.ps1`, `Test-CompactUsageLayout.ps1`, `docs/*` and the related tests.
