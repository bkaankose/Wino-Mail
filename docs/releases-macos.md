# macOS release packages

This guide explains how to build the macOS DMG and Mac App Store package on a Mac.
The [release index](releases.md) lists the shared steps and the Windows guide.
Development setup, signing identities, and entitlements are in the [macOS development guide](harness/development-macos.md).

## Translations

Both scripts first ask whether to run `scripts/localization/translate_resources.py --apply` with `python3`.
Yes translates every missing key, then continues. The run requires `WINO_BUILD_TRANSLATIONS_API_KEY`; if it is missing or translation fails, the script stops before compilation.
Translated files remain uncommitted changes, and the build packages them. Uncommitted changes do not block a release.
Pass `--translate` or `--skip-translation` to answer without the prompt. With `--non-interactive` and neither flag, translation is skipped.

## Channels

The DMG has two channels. `--channel` selects one in `build-macos-release.sh` and `publish-macos-release.sh`; the
default is `stable`. The Mac App Store has only the stable app.

| | Stable | Beta |
| --- | --- | --- |
| Local folder | `<a.b.c.0>/macOS/<build>/` | `<a.b.c.0>/macOS-Beta/<build>/` |
| DMG | `WinoMail_<a.b.c>_<build>_<arch>.dmg` | `WinoMail_Beta_<a.b.c>_<build>_<arch>.dmg` |
| Folder on `download.winomail.app` | `macos/` | `macos/beta/` |
| Link for the website | `macos/WinoMail.dmg` | `macos/beta/WinoMailBeta.dmg` |
| Sparkle feed | `macos/appcast.xml` | `macos/beta/appcast.xml` |

The beta is the same app to macOS: the same name, bundle ID (`com.winomail.macos`), signing profile and data. It
**replaces** the stable app and keeps the accounts and mail; the two cannot be installed side by side, unlike on Windows.
A separate bundle ID would need its own App ID, push and sign-in registrations. Settings › About shows "(Beta)".

A beta copy updates only from the beta feed, so it stays on the beta until the user installs the stable DMG or the
Mac App Store app over it. Because both share the data, a beta must not change the database in a way the stable app of the
same time cannot open. A stable copy never gets a beta.

## macOS DMG

`scripts/release/macos/build-macos-release.sh` builds the macOS app as a signed, notarized, and stapled DMG.
It runs on a Mac and uses the same manifest version as Windows: `2.0.55.0` becomes app version `2.0.55`.
It does not change `Info.plist` or any other source file.

Every build also gets its own build number, the UTC time as `yyDDDHHMM` (for example `262981530`), like the Mac App
Store package. It becomes `CFBundleVersion` and the appcast's `sparkle:version`, which Sparkle and macOS compare, so a
rebuild of the same version still reaches installed copies. Pass `--build-number <n>` to choose one; it must be
larger than every build already published. Users see only the app version.

One-time setup on the Mac:

1. Install Xcode and the .NET SDK selected by `global.json`, then run `dotnet workload install macos` (see the [development guide](harness/development-macos.md#requirements)).
2. Import the **Developer ID Application: Burak Kaan Kose (4VB7YWRAQ9)** certificate with its private key into the login keychain.
3. Install the **Wino Mail macOS Developer ID** provisioning profile (type Developer ID, App ID `com.winomail.macos`, Push Notifications). The script picks the newest unexpired one; without it the build stops.
4. Set the notarization variables in [Local script environment](local-script-environment.md).
5. Have the Sparkle update signing key in the login keychain (account `com.winomail.macos`).
   It was created on the release Mac on 2026-10-10. Keep an offline backup:
   `generate_keys --account com.winomail.macos -x <file>`, then store the file securely.
   On another Mac, import it with `generate_keys --account com.winomail.macos -f <file>`.
   The tools are in `~/Library/Caches/WinoMail/sparkle-<version>/bin` after the first run.
   If the key is lost, installed DMG builds can no longer verify updates, so keep the backup.
   Sparkle's tools refuse the keychain over SSH. For SSH builds, export the key once in Terminal to a file that only
   you can read, and set `WINO_SPARKLE_KEY_FILE` to it (see [Local script environment](local-script-environment.md)).
   The script checks the file's public key against `SUPublicEDKey` before it signs.

Run from the repository root in Terminal:

```bash
bash scripts/release/macos/build-macos-release.sh
```

After the translation question, select **Apple silicon only** or **Universal**. Universal is the default and also runs on Intel Macs.
For a beta, add `--channel beta`. For unattended runs, use `--non-interactive --arch universal` or `--arch arm64`, plus `--translate` or `--skip-translation`.

The script checks the tools, signing identity, and credentials before it compiles.
It publishes Release with the Developer ID identity and profile, the hardened runtime, and the app's sandbox entitlements plus `com.apple.developer.aps-environment = production` for live notifications.
Debug builds keep the Apple Development identity and profile.
It verifies the signature, entitlements (including the APNs entitlement and the embedded profile), bundle ID, version, and architectures.
It then notarizes the app on its own and staples the ticket to it, so a copy in Applications opens without reaching Apple, even offline. Only then does it create and sign the DMG.
It also verifies Sparkle: the framework and its helpers carry the Developer ID signature, and the feed URL and public key match `Sparkle.plist`.
The DMG is notarized as a second submission. Each submission usually takes a few minutes; when Apple rejects one, the script prints the issues from its notarization log.
After acceptance, it staples the DMG's ticket, requires Gatekeeper to report `source=Notarized Developer ID` for the DMG and the app, and checks that the app inside the DMG carries its own ticket.

Outputs appear under `~/Wino Releases`, or `WINO_RELEASES_ROOT` or `--output-root`:

```text
2.0.55.0/
  macOS/                                          (macOS-Beta/ for a beta)
    262981530/                                    (one folder per build)
      WinoMail_2.0.55_262981530_universal.dmg
      WinoMail_2.0.55_262981530_universal.dmg.sha256
      appcast.xml                                 (Sparkle feed for this DMG)
      release.json                                (channel, version, build, architecture and the commit it was built from)
      WinoMail_2.0.55_262981530_universal.notarization.json       (DMG submission log)
      WinoMail_2.0.55_262981530_universal.app-notarization.json   (app submission log)
      Symbols/universal/                          (dSYM and PDB files, when produced)
```

`release.json` records the commit for the release tag, and whether the tree had uncommitted changes such as
translations. A checkout copied with `git archive` has no repository, so its record has no commit.

The script stops if the DMG already exists. Failed runs keep their logs under `.staging/macos-<run>` in the output root.
The DMG opens a window with the app, an Applications link, and the background from `scripts/release/macos/dmg`, which
shows dragging the app onto Applications. Finder lays out that window itself, so run the script in a logged-in desktop
session, not over SSH. The first run asks to let Terminal control Finder; allow it, or turn it on later in
System Settings > Privacy & Security > Automation. To change the artwork, edit `dmg/background.html`, render it at 1x
and 2x, and combine both with `tiffutil` as its header comment describes. The icon positions are in the script.

Codesign needs the login keychain, which is locked in SSH sessions (`errSecInternalComponent`). To build over SSH,
copy the signing identities into a separate keychain with its own password, put it first in the user keychain search
list, and unlock it in the SSH login shell. Then run the scripts through a login shell (`zsh -lc '...'`), so the
profile variables are set. Set `WINO_SPARKLE_KEY_FILE` for the appcast signature, as above.
This is not required when the script runs in Terminal.

### DMG updates (Sparkle)

DMG builds update through [Sparkle](https://sparkle-project.org) 2. Mac App Store builds do not contain it.
The app checks `https://download.winomail.app/macos/appcast.xml` (a beta: `macos/beta/appcast.xml`) daily, and users can choose **Check for Updates…** in the app menu.
Settings › General turns automatic checks and automatic installation on or off.

After a successful run, the script signs the stapled DMG with the Sparkle key and writes `appcast.xml`.
It lists only this version and points at `https://download.winomail.app/macos/<DMG name>`.
Do not modify the DMG after the script signs it; Sparkle rejects a changed file.
See `src/Wino.Core.Apple.Bindings/README.md` for the integration and for testing an update locally.

### Publishing

`scripts/release/macos/publish-macos-release.sh` uploads a built release to the `wino-downloads` Cloudflare R2 bucket
behind `https://download.winomail.app`. It needs the R2 variables in [Local script environment](local-script-environment.md)
on the Mac, and uses the system `curl` (7.86 or later) to sign requests for R2's S3-compatible API.

```bash
bash scripts/release/macos/publish-macos-release.sh
bash scripts/release/macos/publish-macos-release.sh --version 2.2.7.0 --dry-run
bash scripts/release/macos/publish-macos-release.sh --version 2.2.7.0 --build 262981530
bash scripts/release/macos/publish-macos-release.sh --channel beta --version 2.2.24.0
```

The script lists the builds under the release root and the build the live appcast serves. It publishes the newest
build of the chosen version unless you pass `--build`. It checks that the appcast is valid and signed, that its
`sparkle:version` is the folder's build, that the DMG exists with the signed length and the `.sha256` checksum, that
`release.json` describes the same DMG, and that it is not an arm64-only build. An arm64 appcast carries `arm64`
hardware requirements, so Intel Macs would never see an update again. It refuses to replace a newer live build unless
you pass `--allow-older`.

It then uploads, all with `Cache-Control: no-cache` (a beta goes to `macos/beta/`, with the alias `WinoMailBeta.dmg`):

1. `macos/<DMG name>` and its `.sha256`, then checks that the DMG downloads with the right size.
2. `macos/WinoMail.dmg`, a copy of the same DMG that the website links to.
3. `macos/appcast.xml`, last, so the feed never points at a DMG that is not online yet.

Finally it downloads the appcast again and confirms that it serves the new version. `--dry-run` runs every check and
lists the uploads without credentials or changes; `--non-interactive` publishes the newest release without asking.

## Mac App Store package

`scripts/release/macos/build-macos-appstore.sh` builds the Mac App Store `.pkg`.
It uses the manifest version like the DMG, so `2.2.0.0` becomes app version `2.2.0`.
It signs with `Entitlements.AppStore.plist` and fails if the app contains Sparkle or its settings, because App Store apps update only through the App Store.
It defines `WINO_APPSTORE` through `-p:WinoMacDistribution=AppStore`.

App Store Connect rejects a build number it has already received, so the build number (`CFBundleVersion`) doesn't follow the version.
The default build number is the UTC time as `yyDDDHHMM`, for example `262821953`, which increases with every run. Pass `--build-number <n>` to choose one.

One-time setup on the Mac, in addition to the DMG setup:

1. The **Apple Distribution** and **Mac Installer Distribution** certificates of team 4VB7YWRAQ9, with private keys, in the login keychain.
   The Mac Installer Distribution certificate appears in the keychain as **3rd Party Mac Developer Installer**.
2. The **Wino Mail macOS App Store** provisioning profile (type Mac App Store Connect, App ID `com.winomail.macos`) installed.
   The script picks the newest unexpired App Store profile for the bundle ID, so a renewed profile needs no script change.
3. The App Store Connect API variables in [Local script environment](local-script-environment.md). Validation and upload use the same key as notarization.

Run from the repository root in Terminal:

```bash
bash scripts/release/macos/build-macos-appstore.sh
bash scripts/release/macos/build-macos-appstore.sh --upload
```

The script publishes Release with the Apple Distribution identity, the App Store profile, and the sandbox entitlements.
It then verifies the signature, the application and team identifier entitlements, the embedded profile, the signature on each framework, and the bundle values.
It wraps the app in a package signed with the installer certificate and validates the package with App Store Connect.
`--upload` uploads after validation. The build appears in App Store Connect after Apple processes it.
`--skip-validation` builds without contacting App Store Connect.

### Submit for review

`scripts/release/macos/submit-macos-appstore.sh` submits the uploaded build for Mac App Review through the App Store
Connect API, with the same key as the upload. It needs `python3` and `openssl` and runs on the Mac or any host that
has the key file. iOS is not submitted.

```bash
bash scripts/release/macos/submit-macos-appstore.sh --dry-run
bash scripts/release/macos/submit-macos-appstore.sh
bash scripts/release/macos/submit-macos-appstore.sh --version 2.2.19 --notes-file release-notes/.out/2.2.19/store.txt --non-interactive
```

The version defaults to the manifest version, and "What's New" to `release-notes/.out/<x.y.z>/store.txt` from
`release.ps1 publish <x.y.z> -DryRun` (at most 4,000 characters). The script:

1. Uses the macOS App Store version with that version string. Without one, it renames the version that is still being
   prepared, or creates a new version with manual release.
2. Waits until the newest upload of the version, or `--build <n>`, has processed (`--wait-minutes`, default 90), answers
   export compliance with no non-exempt encryption when it is unanswered, and attaches the build.
3. Sets "What's New" in every localization of the version and submits it for review.

It stops when a Mac review submission is already waiting or in review. After approval, press **Release** in App Store
Connect. `--dry-run` reads the app, its versions, builds and review submissions and prints the plan without changes.

Outputs appear beside the DMG:

```text
2.2.0.0/
  macOS-AppStore/
    WinoMail_2.2.0_262821953_universal.pkg
    WinoMail_2.2.0_262821953_universal.pkg.sha256
    WinoMail_2.2.0_262821953_universal.validate.log
    Symbols/262821953-universal/
```

## Failures and repeated builds

The scripts stop before compilation when the output already exists. Failed runs keep their logs under `.staging/macos-<run>` in the output root.
Do not notarize or publish only to validate a development change.
