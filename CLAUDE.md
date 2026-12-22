# Working on Rewrite Wizard

A native Windows app (C#, WPF, .NET 10). `src/RewriteWizard.Core` holds logic that runs anywhere. `src/RewriteWizard` holds everything that touches Windows.

## Fixing a bug

1. Write a test that fails because of the bug, before changing the code. Use `tests/RewriteWizard.Tests` for logic, and `tests/RewriteWizard.DesktopTests` for anything about shortcuts, the clipboard, windows or focus.
2. Fix the bug.
3. Add a row to `tests/BUGS.md`: the version that fixes it, what went wrong, and the name of the test.
4. Add a line under `### Fixed` in `CHANGELOG.md`, and its Hebrew in `CHANGELOG.he.md`.

Read `tests/BUGS.md` before changing an area it mentions. Never delete or weaken a test listed there to get a build to pass. The unit tests fail when a fix has no row, or when a row names a test that doesn't exist.

## Rules

- Never put the user's text in logs, error files or command lines.
- Write release notes and messages in the app in plain words.
- Every text in the app is written in English inside `Tr("...")`, or in a layout file, and needs its Hebrew in `src/RewriteWizard.Core/Hebrew.json`. Release notes go in both `CHANGELOG.md` and `CHANGELOG.he.md`. The unit tests fail when one is missing.
- Releases: raise `<Version>` in `Directory.Build.props`, add notes to `CHANGELOG.md` and `CHANGELOG.he.md`, then run the Release workflow. It makes a draft to try out. The Publish workflow then publishes and tags that draft. Tick `publish` in the Release workflow to do both in one go. Publish a version only when the owner has said yes to that version.

## Roadmap

`ROADMAP.md` holds every idea, from the owner or from Claude.

- When an idea comes up, add it there in plain words, in the same turn if possible. Check first that it isn't already listed or decided against.
- When a release ships an idea, remove it from the roadmap and describe it in `CHANGELOG.md`.
- When the owner drops an idea, move it to "Decided against" with the reason.
- The owner decides what goes into the next version.
- The repository is public, so leave out personal details.
