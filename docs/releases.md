# Release packages

Each platform builds its release artifacts with its own scripts on its own host. Publication to the stores or the download website is a separate maintainer task.

| Platform | Artifacts | Host | Guide | Scripts |
| --- | --- | --- | --- | --- |
| Windows | Store upload, Beta and stable sideload bundles, App Installer feeds | Windows | [Windows release packages](releases-windows.md) | `scripts/release/windows` |
| macOS | Notarized stable and beta DMGs with Sparkle feeds, Mac App Store package | Mac | [macOS release packages](releases-macos.md) | `scripts/release/macos` |
| Linux | `.deb`, Arch package and RPM (amd64) and update feed | Ubuntu 26.04 or WSL2 | [Linux release packages](releases-linux.md) | `scripts/release/linux` |
| Android | Release APK for local testing; App Bundle (AAB) for Google Play later | Mac or Windows | [Android release packages](releases-android.md) | None yet (deferred) |

## Before any release

The maintainer's personal `release` Claude Code skill (not part of the repository) runs these steps; `scripts/release/release.ps1` does the mechanical work.

1. Set the new version: `pwsh scripts/release/release.ps1 bump 2.2.6`. Every platform reads it from `src/Wino.Mail.WinUI/Package.appxmanifest`: `2.2.6.0` is the Windows package version and becomes Mac and iOS app version `2.2.6`, Android version name `2.2.6` with version code `2002006`, and Linux app version `2.2.6` with package version `2.2.6-<build>`. The Mac DMG adds its own build number to every build (see the [macOS guide](releases-macos.md#macos-dmg)).
2. Draft the release notes: `pwsh scripts/release/release.ps1 notes`. Claude Code (`claude -p`, run locally) writes `release-notes/<major.minor.build>.md` from every commit since the previous `v*` tag, the issues labeled `pending release`, `Refs: #N` commit trailers, and `release-notes/unreleased.md`. The [format](../release-notes/README.md) separates Highlights from the full lists.
3. Review that file. It is the only text you edit. Keep only major features in Highlights, and resolve the Review section.
4. Add the What's New notes for the Highlights with the maintainer's personal `whatsnew` skill.
   The skill writes `src/Wino.Mail.WinUI/Assets/WhatsNew/<major.minor.build>.json`, a PNG picture per feature for Windows beside it and one each for macOS and Linux in `macos/` and `linux/`, plus an optional animated GIF per feature that only Windows plays. Each feature's `platforms` list names the desktop platforms that have it; each app leaves out the others. The Mac and Linux apps bundle the JSON with their own pictures, and iOS and Android bundle the JSON with the Windows pictures. A release without Highlights has no What's New notes.
5. Run `pwsh -NoProfile -File ./scripts/release/whats-new/validate.ps1`.
6. Render the Store text: `pwsh scripts/release/release.ps1 publish 2.2.6 -DryRun`. `release-notes/.out/2.2.6/store.txt` becomes "What's new in this version" in Microsoft Store and "What's New" in the Mac App Store; `submit-store.ps1` ([Windows](releases-windows.md#submit-to-microsoft-store)) and `submit-macos-appstore.sh` ([macOS](releases-macos.md#submit-for-review)) read it.

## After the Store build is live

Run `pwsh scripts/release/release.ps1 publish 2.2.6` (add `-Ref <commit>` when the build was not made from `HEAD`). It:

1. Tags the build commit `v2.2.6.0` and pushes the tag. The next release's notes start from this tag.
2. Creates the GitHub release, marked Latest, with the Store badge, the App Installer link, Highlights with each feature's Windows, macOS and Linux pictures side by side under its own highlight, and the full lists.
3. For every issue linked in the notes: removes `pending release`, posts a "now available" comment with the release link, and closes the issue.

To rewrite a published release, for example after its What's New pictures changed, push the change and run `publish 2.2.6 -Update` (preview it with `-DryRun`). It replaces only the release text; its picture links point at the pushed `HEAD` (or `-Ref`), because the release's tag has the old pictures. The tag and the issues stay as they are.

While the Store build is still in review, `publish 2.2.6 -Draft` pushes the tag and creates the release as a draft without touching the issues. The later `publish 2.2.6` turns that draft into the Latest release and then updates the issues.

GitHub Releases list stable Windows versions that are live in Microsoft Store, and nothing else. Beta builds (Windows and macOS) reach testers through the beta App Installer feed and the beta Mac DMG only.
Between releases, mark addressed issues with `release.ps1 mark <N>` or the `pending release` label on GitHub, and add work from other repositories with `release.ps1 add "<text>"`. The commit rules in [AGENTS.md](../AGENTS.md#commits-and-release-notes) keep the next draft complete.

Every release script first asks whether to translate missing resources with `scripts/localization/translate_resources.py --apply`. A yes answer requires `WINO_BUILD_TRANSLATIONS_API_KEY` and stops the release if translation fails. Each platform guide describes the switches for unattended runs. A release always includes translations: the translated files are committed and pushed to `main` before the build, and the skip-translation switches are only for builds that follow that run.

## Shared resources

- `scripts/release/release.ps1` sets the version, drafts the release notes, and publishes GitHub releases (PowerShell 7, `gh`, and `claude`).
- `scripts/release/whats-new/validate.ps1` validates What's New notes for both platforms (PowerShell 7).
- `scripts/localization` holds the translation tools (Python 3.10 or later).
- `scripts/release/Assets/Beta` holds the Windows beta artwork.
- `scripts/release/holidayCalendars/manifest.json` is the list of public holiday calendars that the apps read from `https://download.winomail.app/holidayCalendars/manifest.json`. After a change, check that each new link returns an ICS file with `en` in place of `{language}`, upload the file to the `wino-downloads` R2 bucket with the key `holidayCalendars/manifest.json`, the content type `application/json` and `Cache-Control: no-cache`, and purge it from the Cloudflare cache. Raise `version` only for a change that old apps cannot read, and use only Google's `.official` calendars. A Debug build reads the list from the loopback address in `WINO_HOLIDAY_MANIFEST_URL`.
- Fonts, theme wallpapers, and What's New assets live in `src/Wino.Mail.WinUI` and are linked into the Mac bundle by `src/Wino.Mail.MacOS/Wino.Mail.MacOS.csproj`.

Android has no Play Console app, upload key, or release script yet, and Play Billing is out of v1; see the [Android guide](releases-android.md#deferred).

Credentials for each platform are listed in the [local script environment](local-script-environment.md). Dependency publication follows the policy in [AGENTS.md](../AGENTS.md#dependencies) on every platform.
