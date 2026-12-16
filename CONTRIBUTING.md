# Contributing to Glimbar

[简体中文](CONTRIBUTING.zh-CN.md) · English

Glimbar brings media, notifications, files, and desktop controls into an island and an optional taskbar. Contributions should make those everyday interactions clearer, faster, or more reliable.

## Report a problem

Use the [bug report form](https://github.com/A1mAssist/Glimbar/issues/new?template=bug_report.yml) with:

- the Glimbar version or commit, Windows build, display scale, and number of monitors;
- steps to reproduce, expected behavior, and what actually happened;
- the affected feature and relevant settings; for tray issues, the other application's version too;
- a cropped screenshot or recording when the issue is visual.

**Settings → Advanced → Save report** writes a diagnostic ZIP to your desktop. Review it before attaching it; logs can contain local paths, app titles, and error context. Exporting a report does not upload it. See [Privacy](PRIVACY.md).

## Make a change

Read the [development guide](docs/DEVELOPMENT.md) for commands and the [architecture map](docs/ARCHITECTURE.md) for source entry points. Discuss a new integration or a large behavior change using the [feature request form](https://github.com/A1mAssist/Glimbar/issues/new?template=feature_request.yml) before committing to an implementation. Small fixes and documentation improvements can go straight to a pull request.

- Keep one change focused on a user-visible outcome. Explain the trigger, resulting behavior, and validation in the pull request.
- Keep shared models and logic in `src/Glimbar.Core`; Windows UI, rendering, and platform integration belong in `src/Glimbar`.
- Put user-visible text in both `Glimbar.Localization.strings.en.json` and `Glimbar.Localization.strings.zh-Hans.json`. Reuse the existing localization accessors.
- Preserve the configured reduce-motion behavior, DPI scaling, keyboard access, and English/Chinese layout.
- For tray, taskbar, or window changes, check focus, dismissal, and shutdown with the affected type of external application.
- Put new network requests, persisted data, or listening endpoints in the privacy policy alongside the setting that controls them.

## Validate the affected behavior

Build in Release, then run the smallest relevant tests. For visual changes, inspect an actual render at the affected scale and exercise the interaction. The [development guide](docs/DEVELOPMENT.md) covers offscreen images, optional desktop graphics checks, and browser-script tests.

Before submitting:

```powershell
git diff --check
git status --short
```

Include the test commands and results in the pull request. State any relevant check you could not run and the environment it needs. Avoid unrelated reformatting or generated changes.

## Files and artwork

Commit source, project configuration, tests, documentation, product artwork, and required license files. Keep builds, archives, caches, logs, reports, recordings, credentials, and personal settings out of Git. The bundled Everything SDK library is an existing runtime dependency, not a place for other build outputs.

Use [Glimbar.svg](src/Glimbar/Assets/Branding/Glimbar.svg) as the product-logo master and [the small-size master](src/Glimbar/Assets/Branding/tray/Glimbar.svg) for the tray. Keep README previews under `docs/images/`, use language suffixes where text is visible, and remove personal content before adding images. Mark sample-data renders as previews.

Keep the English and Chinese READMEs aligned. When adding or replacing fonts, icons, or other resources, include their license and update the relevant documentation.

## License

Glimbar is licensed under [AGPL-3.0-only](LICENSE). By submitting a contribution, you agree to make it available under that license. Third-party components retain their own licenses; keep their required notices and attribution with the component.
