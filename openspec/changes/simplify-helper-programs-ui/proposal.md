## Why
Helper programs are hard to find in the wizard today. The list sits behind a mode choice that defaults to "Blocked", then behind the button "Helper programs…", then in a separate window. Learning mode is one level deeper and only works after the wizard has been finished once. Installers do not find it.

## What Changes
- The main application stays selected as it is today (step 1, "Add EXE…"). Only the main application gets the AppStart shortcut.
- Helper programs stay separate from the main application. They are only allowed, they get no shortcut and are never started by the launcher.
- Under "Protection for <application>", the wizard shows the list of allowed helper programs directly, in the same view. No mode switch has to be changed first, no extra button, no separate window.
- Two ways to fill the list, side by side above it: "Add EXE…" (file dialog, multi-select) and "Learn…" (learning mode).
- Rule stays: every program the main application starts that is not on the list is ended by the service.
- Learning mode no longer requires a second pass through the wizard (see design.md, decision D2).
- The verification report (service report) lists every approved application and its helper programs with verification type and state, not only deviations.
- Test applications (main TestApp, allowed TestHelper, never-allowed TestHelper.Blocked) probe the protected areas; the e2e suite runs every probe through AppStart and directly as operator and asserts the results automatically.
- Repository hardening: only the maintainer can release (protected `v*` tags, environment `release` with approval, signing secrets only there, approval for workflows of outside contributors). The test VM runs only as release gate, never for pull requests.
- Manual, docs (how it works, security model) and UI designs are updated.
- Command line, apps.json format, service behaviour and event IDs stay unchanged.

## Impact
- Affected: AppStart.Setup (WizardView, WizardViewModel, AppItemViewModel, HelpersViewModel merged into the wizard, SetupTexts), docs/ui-designs/Main and Verify, VerifyReportWriter and Verifier (report section), AppStart.TestApp, AppStart.TestHelper, new AppStart.TestHelper.Blocked, tests/e2e, manual chapters 04, 06 and 09, docs/funktionsweise.md and docs/sicherheitsmodell.md, render and ViewModel tests.
- HelpersWindow is removed; LearnWindow and LearnResultWindow stay as dialogs.
- Depends on add-allowed-child-processes (modifies its requirement "Other programs in the wizard"). Archive after it.
