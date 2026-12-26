# Wino Mail agent guidance

Wino Mail is a native mail, calendar, contacts, and To Do client with four applications in one repository:

| Platform | Application | Solution | Guide |
| --- | --- | --- | --- |
| Windows | `src/Wino.Mail.WinUI` (WinUI 3, MSIX, Native AOT) | `WinoMail.slnx` | [Windows development](docs/harness/development-windows.md) |
| macOS | `src/Wino.Mail.MacOS` (AppKit, CoreCLR in Debug, Native AOT in Release) | `WinoMail.MacOS.slnx` | [macOS development](docs/harness/development-macos.md) |
| iOS and iPadOS | `src/Wino.Mail.iOS` (UIKit, CoreCLR), UI projects `Wino.Mail.UIKit` and `.Phone` (the shell for iPhone and iPad) | `WinoMail.iOS.slnx` | [iOS development](docs/harness/development-ios.md) |
| Android | `src/Wino.Mail.Android` (Android Views with XML layouts, AndroidX, Material, CoreCLR) | `WinoMail.Android.slnx` | [Android development](docs/harness/development-android.md) |

A fifth head, Linux (issue #1216), is the GTK 4 and libadwaita application `src/Wino.Mail.Linux` (Gir.Core, CoreCLR) with Mail, Calendar, Contacts, To Do and Settings, solution `WinoMail.Linux.slnx`, guide [Linux development](docs/harness/development-linux.md). It is released as a beta for amd64 as a `.deb`, an Arch Linux package (also for Omarchy) and a Fedora RPM ([Linux release guide](docs/releases-linux.md)).

All applications use the shared backend: `Wino.Core.Domain` (contracts, entities and the message records under `Messaging/`), `Wino.Services`, `Wino.Core`, `Wino.Authentication`, the five provider projects `Wino.Providers.Outlook`, `.Gmail`, `.Imap`, `.Exchange` and `.Dav`, `Wino.Mail.ViewModels`, `controls/Wino.Mail.Controls.Core`, and `controls/Wino.Editor.Abstractions` (the reader and editor contracts).
Every app reads, prints and composes mail with the native mail renderer (`Wino.Tuval`), a separate repository that ships as NuGet packages: `Wino.Tuval` (the engine and its MIME layer) and one view and backend package per platform (`Wino.Tuval.Windows`, `.Android`, `.iOS`, `.macOS`, `.Linux`), each at its own version in `Directory.Packages.props` (`WinoTuvalVersion`, `WinoTuvalMimeVersion`, `WinoTuvalExtractionVersion`, `WinoTuvalWindowsVersion` and so on); a platform package works with a newer `Wino.Tuval` than the one it names. `Wino.Tuval` depends on `Wino.Tuval.Extraction`, the engine-free content layer (body, attachments and inline resources, outgoing MIME, sanitizing, preview, readable and intelligence text, trackers and unsubscribe), which depends on `Wino.Tuval.Mime`, the MIME walk that decides a message's attachments. `Wino.Services` references only the content layer, through `build/Wino.Tuval.Content.props`, so every service, provider, view model and `Wino.Hosting` uses the same content rules as the readers; Wino has no HTML parsing library of its own (`Wino.Services/Extensions/MailHtmlText.cs` is the helper for HTML strings). `build/Wino.Tuval.props` (Windows), `build/Wino.Tuval.Apple.props` (macOS and iOS), `build/Wino.Tuval.Android.props` (Android) and `build/Wino.Tuval.Linux.props` (Linux) reference them. The glue between the renderer and the shared seams is in `src/Wino.Mail.Rendering`, which every head uses; the Apple heads add `src/Wino.Mail.Rendering.Apple`. To build against a renderer checkout instead of the packages, set `WinoRendererRoot` (or the environment variable `WINO_RENDERER_ROOT`), or pass `-p:WinoRendererSource=Project`, which on Windows falls back to `D:\Wino-Tuval.worktrees\wino-integration`. `build/Wino.Tuval.Root.props` makes that choice; `Wino.Tuval.Engine.props` (engine only), `Wino.Tuval.Content.props` (content layer only), `Wino.Tuval.props` (Windows) and `Wino.Tuval.Apple.props` (macOS and iOS) import it; `Wino.Tuval.Android.props` and `Wino.Tuval.Linux.props` import it through `Wino.Tuval.Engine.props`. The Linux app keeps WebKitGTK only for two real web pages: the Exchange organisation sign-in and the Wino Intelligence consent page. See "Mail renderer" in [src/Wino.Mail.WinUI/AGENTS.md](src/Wino.Mail.WinUI/AGENTS.md).
Wino's local, CPU-only models (attachment content checks with Magika, and the small text models behind the AI Features switch) come from Wino.AI, a separate repository (`D:\Wino-AI`, GitHub `bkaankose/Wino-AI`) that ships as NuGet packages: `Wino.AI.Abstractions` (the contracts, no dependencies; ViewModels and controls see only these) and `Wino.AI` (the ONNX Runtime host, model catalog and downloader, resolvers and Magika with its model bundled), both at the version `WinoAiVersion` in `Directory.Packages.props`. Only `Wino.Services` and the heads reference `Wino.AI`; `Wino.Services/LocalAi` registers it and gates it with `ILocalAiAvailability` (Pro, the switch, `IPlatformCapabilities.LocalAi`, the runtime state). `Wino.AI` uses the managed ONNX Runtime API only: the Windows head, `Wino.Hosting` and the controls playground get the native library and the Visual C++ runtime from `build/Wino.AI.Windows.props` (`build/NativeRuntime/`), and the macOS (Apple silicon), Linux (x64) and iOS heads reference `Microsoft.ML.OnnxRuntime` themselves. Android ships neither ONNX Runtime nor Magika. `Wino.Services` takes the two packages through `build/Wino.AI.props` and `Wino.Hosting` takes the contracts through `build/Wino.AI.Abstractions.props`. To build against a Wino-AI checkout instead of the packages, pass `-p:WinoAiRoot=<path to the checkout>`; `build/Wino.AI.Root.props` makes that choice and turns both package references into project references in that checkout. Unlike the renderer, no environment variable selects the checkout, so a stale machine-wide value cannot switch a build away from the packages. The native ONNX Runtime from `build/Wino.AI.Windows.props` is the same in both modes. In checkout mode the bundled models come as content of the `Wino.AI` project, so `WinoAiBundleModels=false` (Android) does not leave them out. The plan is [docs/wino-ai-implementation-plan.md](docs/wino-ai-implementation-plan.md).
Platform services live in `Wino.Platform.Windows`, `Wino.Platform.MacOS`, `Wino.Platform.iOS`, `Wino.Platform.Android`, and `Wino.Platform.Linux` (freedesktop services). The Apple apps share `Wino.Platform.Apple` (Foundation-level services: paths, configuration, Keychain, StoreKit, notifications), and `Wino.Core.Apple.Bindings`; `Wino.Platform.MacOS` and `Wino.Platform.iOS` hold only AppKit-only and UIKit-only services.

## Guidance map

Before you edit under one of these folders, read its `AGENTS.md`. It is binding for that folder and holds what this file does not: the project's hard stops, how its code is run and checked, and its performance rules.

| You edit | Read first |
| --- | --- |
| `src/Wino.Core.Domain` (contracts, entities, translations, client ids) | [src/Wino.Core.Domain/AGENTS.md](src/Wino.Core.Domain/AGENTS.md) |
| `src/Wino.Services` (database, schema, MIME store, logging, preferences) | [src/Wino.Services/AGENTS.md](src/Wino.Services/AGENTS.md) |
| `src/Wino.Core` (request pipeline, provider registry, sync schedule, account setup) | [src/Wino.Core/AGENTS.md](src/Wino.Core/AGENTS.md) |
| `src/Wino.Providers.Outlook` (Graph synchronizer, MSAL sign-in) | [src/Wino.Providers.Outlook/AGENTS.md](src/Wino.Providers.Outlook/AGENTS.md) |
| `src/Wino.Providers.Gmail` (Gmail synchronizer, Google REST clients) | [src/Wino.Providers.Gmail/AGENTS.md](src/Wino.Providers.Gmail/AGENTS.md) |
| `src/Wino.Providers.Imap` (IMAP and POP3) | [src/Wino.Providers.Imap/AGENTS.md](src/Wino.Providers.Imap/AGENTS.md) |
| `src/Wino.Providers.Exchange` (EWS, MAPI and ActiveSync) | [src/Wino.Providers.Exchange/AGENTS.md](src/Wino.Providers.Exchange/AGENTS.md) |
| `src/Wino.Providers.Dav` (CalDAV and CardDAV) | [src/Wino.Providers.Dav/AGENTS.md](src/Wino.Providers.Dav/AGENTS.md) |
| `src/Wino.Mail.ViewModels` | [src/Wino.Mail.ViewModels/AGENTS.md](src/Wino.Mail.ViewModels/AGENTS.md) |
| `src/Wino.Mail.Search` (full-content search, always on with no settings page: the local full-text index, mail graph and query parser; Windows, macOS and Linux) | [src/Wino.Mail.Search/AGENTS.md](src/Wino.Mail.Search/AGENTS.md) |
| `src/Wino.Hosting` (the host that runs the backend without an app), or you add a contract a host must supply | [src/Wino.Hosting/AGENTS.md](src/Wino.Hosting/AGENTS.md) |
| `src/Wino.Mail.Rendering` (the native renderer glue every head on the renderer shares) | [src/Wino.Mail.Rendering/AGENTS.md](src/Wino.Mail.Rendering/AGENTS.md) |
| `src/Wino.Mail.WinUI`, `src/Wino.Platform.Windows` (XAML, dialogs, Native AOT) | [src/Wino.Mail.WinUI/AGENTS.md](src/Wino.Mail.WinUI/AGENTS.md) |
| `src/Wino.Mail.MacOS`, `src/Wino.Platform.MacOS`, Apple signing or entitlements | [src/Wino.Mail.MacOS/AGENTS.md](src/Wino.Mail.MacOS/AGENTS.md) |
| `src/Wino.Mail.UIKit`, `src/Wino.Mail.UIKit.Phone`, `src/Wino.Mail.iOS`, `src/Wino.Platform.iOS` | [src/Wino.Mail.UIKit/AGENTS.md](src/Wino.Mail.UIKit/AGENTS.md) |
| `src/Wino.Mail.Android`, `src/Wino.Platform.Android` | [src/Wino.Mail.Android/AGENTS.md](src/Wino.Mail.Android/AGENTS.md) |
| `src/Wino.Mail.Linux` | [src/Wino.Mail.Linux/AGENTS.md](src/Wino.Mail.Linux/AGENTS.md) |
| `src/Wino.Platform.Linux` | [src/Wino.Platform.Linux/AGENTS.md](src/Wino.Platform.Linux/AGENTS.md) |
| `controls/Wino.Presentation.Linux` | [controls/Wino.Presentation.Linux/AGENTS.md](controls/Wino.Presentation.Linux/AGENTS.md) |
| `controls/Wino.Mail.Controls.Linux` | [controls/Wino.Mail.Controls.Linux/AGENTS.md](controls/Wino.Mail.Controls.Linux/AGENTS.md) |
| `src/Wino.Platform.Apple` | [src/Wino.Platform.Apple/AGENTS.md](src/Wino.Platform.Apple/AGENTS.md) |
| `controls/Wino.Editor.Abstractions` (reader and editor session and command contracts) | [controls/Wino.Editor.Abstractions/AGENTS.md](controls/Wino.Editor.Abstractions/AGENTS.md) |
| `controls/` | [controls/AGENTS.md](controls/AGENTS.md) |

A change that crosses folders follows every file it touches. When you add a project, add its `AGENTS.md` and a row here in the same change.

## Platform routing

Each platform has a project file in the guidance map and a development guide. Read both.

- **Windows change** (WinUI head, Windows platform services, WinUI controls, XAML, MSIX, `build/Wino.Windows.*`, Windows scripts): read the [Windows guide](docs/harness/development-windows.md) before editing. Its Native AOT and build safety section is release-blocking.
- **macOS change** (AppKit head, Mac platform services, AppKit controls, entitlements, `build/Wino.MacOS.*`, Mac scripts): read the [macOS guide](docs/harness/development-macos.md).
- **iOS change** (iOS head, `Wino.Mail.UIKit*`, iOS platform services, UIKit controls, `Info.plist`, entitlements, `build/Wino.iOS.*`): read the [iOS guide](docs/harness/development-ios.md).
- **Android change** (Android head, `Wino.Platform.Android`, `controls/*.Android`, `AndroidManifest.xml`, Android resources and layouts, `build/Wino.Android.*`): read the [Android guide](docs/harness/development-android.md).
- **Linux change** (Linux head, `Wino.Platform.Linux`, `controls/Wino.Presentation.Linux`, `controls/Wino.Mail.Controls.Linux`, the `.desktop` file, `build/Wino.Linux.*`, `scripts/development/linux`): read the [Linux guide](docs/harness/development-linux.md).
- **Apple shared change** (`Wino.Platform.Apple`, `Wino.Core.Apple.Bindings`, `src/Wino.Mail.Rendering.Apple`): it affects the macOS and iOS applications. Read both Apple guides.
- **Shared change** (shared projects above, translations, `Directory.Build.*`, `Directory.Packages.props`, `global.json`): it affects all five applications. Read every guide's verification section, and keep shared code free of platform UI references.

## Scope and completion

- Start with the requested behavior and named files. Preserve unrelated worktree changes.
- Read [docs/decisions.md](docs/decisions.md) before you plan. It holds the owner's product rules and ways of working; do not re-propose an option it rules out.
- Complete implementation and the applicable verification in the current task.
- If the user requests review only or prohibits launch, obey that boundary and report the remaining verification.
- After a passing check, repeat it only for changed inputs, new failures, or unresolved concerns.
- Report the result, verification evidence, and remaining limits. A build alone does not prove runtime behavior.
- Run checks on the available host. Report the other platform's exact pending checks as a handoff; do not claim cross-platform completion without that evidence.
- Any machine may change any code, including a head it cannot build. Verify everything the machine allows, follow that project's `AGENTS.md` for the rest, and report its build and UI check as pending.
- Contributors work on a branch and open a pull request. Never force-push a shared branch. Organization members' machine setup, sync rules and workflow skills come from the `wino-team` Claude plugin, not from this repository.

## Commits and release notes

The maintainer commits straight to `main`, and release notes are drafted from those commits (`scripts/release/release.ps1 notes`). Every commit you make must carry what the notes need:

- Write the subject as the user-visible change ("Show an info bar when creating a draft fails"), not the implementation. Internal work says so plainly ("Build: …", "Docs: …").
- Add one `Refs: #N` trailer per GitHub issue the commit addresses. The maintainer also runs `scripts/release/release.ps1 mark N` for each, which adds the `pending release` label; it needs write access to the repository.
- When the user describes a bug without an issue number, search `gh issue list --search "<keywords>" --state all` and ask the user to confirm the matches before adding them.
- Add `Highlight: yes` only when the user calls the change a headline feature.
- Never use closing keywords (`Fixes #N`, `Closes #N`). Issues close when the release is published, not when the fix reaches `main`.
- Commit one issue per commit, also during bug bashes, so each fix becomes its own release-notes entry.
- Name every worktree branch after the issue it works on, so the branch shows which `Refs: #N` its commits will carry: `<type>/<N>-<short-slug>` with `fix` or `feature` as the type, for example `fix/1073-sync-range-backfill`. Work on several issues lists each number (`fix/1186-1199-context-menu`). Work without an issue first goes through the issue search above; only work that confirmedly has none gets a plain descriptive name (`build/…`, `docs/…`, `feature/…`).
- Maintainer only: for user-visible work in another repository (API, relay, website), run `scripts/release/release.ps1 add "<user-facing text>"` when the user asks for it in the notes.

## User docs

Two documents describe the user-visible features:

- [docs/feature-map.md](docs/feature-map.md) is the feature matrix: one short line per feature and whether each platform has it. A change that adds, removes or renames a feature, or changes which platforms have it, updates the matrix in the same commit.
- [docs/feature-guide.md](docs/feature-guide.md) is the detailed guide: where each feature is on every platform, its UI labels, what it needs and its code. A change that moves a feature or changes its labels or requirements updates the guide in the same commit.

The website docs (`content/docs` in the Wino-Account-Web repository) are written from both; the two repositories share no code. The website is brought up to date periodically from `git diff <last synced commit>..main -- docs/feature-map.md docs/feature-guide.md`.

## Shared coding rules

- Treat nullable diagnostics as real defects. Guard missing items and owners explicitly; two null account IDs comparing equal does not make either account safe to dereference. Do not hide errors with null-forgiving operators, warning suppressions, disabled analyzers, or weakened Release settings.
- Give collection expressions that target read-only interfaces an explicit concrete backing type. Collections that reach an items source need a concrete static type, not an interface; `WINOAOT001` enforces it. See the [implementation rules](docs/harness/implementation-rules.md#core-implementation-rules).
- Write no comments in source code unless one identifies a potential risk, explains an uncommon decision behind the code, or is needed for everyone to understand it. Do not restate member names, describe what the code plainly does, or narrate the feature.
- Verify which source file the active project compiles before editing. Legacy and active files can share a namespace and type name.
- A file's namespace is its project's `RootNamespace` plus its folder path; `IDE0130` is an error in `.editorconfig`, so the build fails on a mismatch. Move a file or rename a namespace together with every `using`, XAML `using:` prefix, `x:Class`, trimming root (`ILLink*.xml`) and type name written in a string.
- Keep business rules in shared services and ViewModels. Platform heads adapt them; they do not re-implement them.
- The database changes only after the server confirms a change. The UI change is applied in memory and reverted on failure, through the request pipeline in [src/Wino.Core/AGENTS.md](src/Wino.Core/AGENTS.md). Add no offline queue and no retry queue. The one owner-approved exception is the send-later queue (`IScheduledSendService`) for accounts whose server cannot schedule a message; it never retries.
- Add English strings only to `src/Wino.Core.Domain/Translations/en_US/resources.json`.
- Shared Release builds keep their Native AOT, trimming, and warnings-as-errors gates. Only projects that target `-macos`, `-ios`, or `-android` (the AppKit, UIKit, and Android projects and the Apple shared layer) are exempt from the AOT analyzer gate. The macOS app itself is still published with Native AOT in Release.
- `WinoTargetPlatform` (`Windows`, `MacOS`, `iOS`, `Android`, or `Linux`) and `WinoTargetRuntimeIdentifier` are the build interface. An explicit value wins; otherwise the host decides. The host never selects `iOS`, `Android` or `Linux`; the iOS and Android builds pass it explicitly, and the Linux projects set it in their project files. Platform build policy lives in `build/`; root `Directory.Build.*` holds only shared policy.

## Running backend code without an app

There are no test projects, written tests, mocks or fakes in this repository or in any other Wino repository, and none are added. Verify a change by running the real code and reporting what it printed.

- Write one C# file in your scratchpad, outside the repository, and run it with `dotnet run <file>.cs`. A first line `#:project <absolute path to a .csproj>` references a repository project, so the script needs no project file.
- Add `#:property TargetFramework=net11.0` below it. Outside the repository `global.json` does not apply, and the newest installed SDK would build the script for a newer .NET than the apps run on.
- Use the real services, the real network and a real database in an empty scratch folder. Replace nothing with a stand-in.
- A script disables reflection-based JSON. To print an object as JSON, add the line `#:property JsonSerializerIsReflectionEnabledByDefault=true`.
- Keep scripts out of the repository, and never point one at the installed app's data folder.
- Report the command, its output, and what the run did not cover.

Working samples: a storage service in [src/Wino.Services/AGENTS.md](src/Wino.Services/AGENTS.md), a network service in [src/Wino.Core/AGENTS.md](src/Wino.Core/AGENTS.md), and the whole backend with synchronization and ViewModels in [src/Wino.Hosting/AGENTS.md](src/Wino.Hosting/AGENTS.md).

## Discovery and references

Use CodeGraph first for code discovery when `.codegraph/` exists:

```powershell
codegraph explore "named symbol or affected behavior"
```

If the result is unrelated or omits the requested script, use a targeted file read or `rg` search.
Use the changed behavior to select additional checks.
Read only references that apply to the task:

| Task | Reference |
| --- | --- |
| C#, XAML, translations, storage, or editor changes | Relevant sections of [implementation rules](docs/harness/implementation-rules.md) |
| Windows build, deployment, F5, or runtime verification | [Windows development](docs/harness/development-windows.md) |
| macOS build, signing, F5, or runtime verification | [macOS development](docs/harness/development-macos.md) |
| iOS build, signing, Simulator, or runtime verification | [iOS development](docs/harness/development-ios.md) |
| Android build, emulators, sign-in registration, or runtime verification | [Android development](docs/harness/development-android.md) |
| Linux build, the Secret Service, headless GNOME sessions, or runtime verification | [Linux development](docs/harness/development-linux.md) |
| New Windows UI feature or visual pattern | [Wino design guideline](docs/wino-design-guideline.md) |
| New macOS UI feature or visual pattern | [macOS design decisions](docs/macos-design-decisions.md), then the [Wino design guideline](docs/wino-design-guideline.md) for shared naming and order |
| New iOS or iPadOS UI feature or visual pattern | [iOS design decisions](docs/ios-design-decisions.md), then the [macOS design decisions](docs/macos-design-decisions.md) and the [Wino design guideline](docs/wino-design-guideline.md) |
| New Android UI feature or visual pattern | [Android design decisions](docs/android-design-decisions.md), then the [iOS design decisions](docs/ios-design-decisions.md) and the [Wino design guideline](docs/wino-design-guideline.md) |
| New Linux UI feature or visual pattern | [Linux design decisions](docs/linux-design-decisions.md), then the [macOS design decisions](docs/macos-design-decisions.md) and the [Wino design guideline](docs/wino-design-guideline.md) |
| Moving duplicated Mac or iOS logic into shared code | [macOS shared-logic roadmap](docs/macos-shared-logic-roadmap.md) |
| Reusable controls or playground | [controls/AGENTS.md](controls/AGENTS.md) |
| Icons, icon fonts, or the colorful icon style | [icons/README.md](icons/README.md) and the Icons section of the [implementation rules](docs/harness/implementation-rules.md) |
| Intelligence jobs, artifacts, or the daily briefing | [mail intelligence](docs/mail-intelligence.md) |
| Calendar period navigation, the rail model, or the loaded event window | [calendar rail navigation](docs/calendar-rail-navigation.md) |
| Push relay, live notifications, sync method, or relay privacy acceptance | [push relay design](docs/push-relay-design.md) |
| Linux port status, skipped features, open handoffs and packages | [Linux port plan](docs/linux-port-plan.md) |
| Release packaging | [release guide](docs/releases.md); Android in the [Android release guide](docs/releases-android.md); Linux in the [Linux release guide](docs/releases-linux.md) |
| Release notes, GitHub releases, or marking issues for a release (maintainer only) | [release guide](docs/releases.md) and [release notes format](release-notes/README.md); the maintainer's personal `release` and `whatsnew` skills live outside the repository |
| Lab accounts, endpoints, or the lab password (organization members only) | [mail lab](tools/lab/README.md) |
| Scripts | [script index](scripts/README.md) |

Repository commands and package rules take precedence over stale personal skill instructions.
Use focused skills for the affected subsystem. Avoid loading overlapping general workflows for the same operation.

## Development loop

Use plain `dotnet`, `winapp`, and platform tools. Build and run commands restore dependencies by default; use the SDK's normal incremental behavior.
The Windows F5 helper is described in [src/Wino.Mail.WinUI/AGENTS.md](src/Wino.Mail.WinUI/AGENTS.md); it is the only development wrapper.
Mac F5 prepares the debugger, then runs a plain `dotnet build`. The iOS workspace has build tasks only; install and launch in the Simulator with `xcrun simctl`. The Android workspace has build and emulator tasks; deploy with `-t:Install` or `-t:Run`, never `adb install` of a Debug APK.

## Verification scope

| Change | Required evidence |
| --- | --- |
| Documentation or tooling | Valid links, command configuration, and affected script checks |
| Domain or service logic | Affected project build and manual checks in the running app when the behavior is user-visible |
| ViewModel behavior | Affected project build and manual checks for UI behavior on each affected platform |
| Windows XAML, navigation, activation, windows, or controls | Windows Debug build and manual checks in the lab (outside contributors: their own accounts) |
| AppKit views, navigation, activation, or controls | Native Debug arm64 and x64 builds and manual checks on the Mac |
| UIKit views, navigation, activation, or controls | iOS Debug Simulator build and manual checks on iPhone and iPad simulators |
| Android views, navigation, activation, or controls | Android Debug build and manual checks on the phone and tablet emulators |
| GTK views, navigation, activation, or the reader and composer on the native renderer | Linux Debug build and manual checks in a GNOME Wayland session |
| Apple shared layer (`Wino.Platform.Apple`, `Wino.Core.Apple.Bindings`, `Wino.Mail.Rendering.Apple`) | Mac native Debug arm64 and x64 builds and the iOS Debug Simulator build |
| Localization | English source only, generated output build, other locales changed only by `scripts/localization/translate_resources.py` |
| macOS signing, entitlements, or release inputs | Native Release arm64 and x64 builds and bundle identity, signature, and entitlement checks |
| iOS signing, entitlements, or `Info.plist` | Signed device build and bundle identity, signature, and entitlement checks |
| Android release inputs (manifest, signing, trimming, ReadyToRun) | Release `android-arm64` build and the 16 KB page-size check |
| Shared production code, dependencies, or build configuration | Windows Debug x64 build, and the Android, macOS and iOS builds on a Mac, or as a handoff when no Mac is available (Android is never built on Windows) |

The Windows Release gate runs only when the apps are released to the stores, and the maintainer runs it then. Its command, XAML formatting and the UI check commands are in [src/Wino.Mail.WinUI/AGENTS.md](src/Wino.Mail.WinUI/AGENTS.md).
Backend code is checked by running it from a scratchpad script; see "Running backend code without an app" above. The remote [mail lab](tools/lab/README.md) is the application testing environment for Wino organization members only. Outside contributors have no lab access: they test with their own accounts or local servers, never with lab credentials, and the pull request says what they tested, on which provider and platform, and what they could not test. For organization members, `scripts/lab/windows/lab.ps1 install-app` leases its accounts and puts them into the Windows Debug app. Agents lease accounts (`lab.ps1 lease` or `install-app`) instead of using the shared baseline accounts, and `lab.ps1 release` the lease when done. Before any lab test, check that the lab manifest `~/.wino-lab/fixtures.json` exists (on Windows `%USERPROFILE%\.wino-lab\fixtures.json`). If it does not exist, refuse the lab test: do not run it, do not fetch or create the manifest, and do not look for the lab password anywhere else; report that the lab is not set up on this machine and that the owner sets it up with `lab.ps1 manifest`. When the manifest exists, take the lab accounts, endpoints, password and control token from it or from a lease file, and never write the password or the token into the repository, a commit, a log, or a reply. On Windows, agents verify UI behavior themselves in the running Debug app with `winapp ui` (inspect, invoke, send-keys, screenshot, record) against the lab accounts (outside contributors use their own); see the Windows guide. Do not add UI test projects or scripts to the repository; each check is run ad hoc and reported with its screenshots.
A passing build does not prove UI behavior. Report a UI check as done only when it was performed, by an agent through `winapp ui` or by a person, and say which.

## Accounts, OAuth clients and signing (hard rules)

Binding for every agent. Backend counterpart: `AGENTS.md` and `docs/social-sign-in-setup.md` in Wino-Mail-API.

- Client ids live in three places only. Outlook, Gmail and Wino Account clients for every platform are in
  `WinoAuthenticationClientIds` (`Wino.Core.Domain/Models/Authentication`); the iOS notification extension links that
  file, so it stays dependency-free. OAuth registrations for IMAP providers are in
  `src/Wino.Services/Configuration/known-imap-providers.json`. Android's Firebase setup reads `google-services.json`.
  Do not add client ids anywhere else. `.claude/settings.json` denies agent edits to `WinoAuthenticationClientIds.cs`,
  `ExchangeOAuthDefaults.cs`, `google-services.json` and every non-English translation folder; a change to the first three is made by a person. For the translation folders the rule forbids manual edits of the `resources.json` files only: the other locales are written by `python scripts/localization/translate_resources.py --apply`, which agents run. Every release includes that run, and the translated files are committed and pushed to `main` before the build.
  `known-imap-providers.json` and the iOS `Info.plist` hold client ids next to other settings, so agents may edit them. Any
  change to either file is reported to the user in the session and listed in the pull request description, saying
  whether a client id or URL scheme changed.

- **Never touch the Google UWP OAuth client `973025879644-s7b4ur9p3rlgop6a22u7iuptdc0brnrn`.** It is the Windows
  app's Gmail mailbox client. Do not change, rotate, replace or repurpose it, and never use it for Wino Accounts
  sign-in. Ask the user if a task seems to need it.
- Outlook mailboxes sign in with the verified Microsoft Entra app `497b333d-c689-4b27-8f59-7dace624111a`
  (`WinoAuthenticationClientIds.Outlook.Current` in `Wino.Core.Domain`), which new accounts record before their first sign-in. Only
  Windows keeps the legacy app `b19c2035-d740-49ff-b297-de6ec561b208` (`WinoAuthenticationClientIds.Outlook.Legacy`)
  for accounts whose `MailAccount.OutlookClientId` is NULL; never migrate those accounts. Never delete or disable the
  legacy app: Windows users depend on it and the API uses its secret for Store collections.
- Gmail mailboxes on macOS and iOS use the Wino Mail iOS client (`WinoAuthenticationClientIds.Google.Apple`) in an
  `ASWebAuthenticationSession` (`WebSessionGoogleAuthorizationCodeReceiver`). Each stored Google token records the client
  that issued it and refreshes with that client; tokens without one came from the UWP client. Android uses Play
  services' `AuthorizationClient` and falls back to the UWP client's loopback flow. Linux, like Android's fallback, uses the UWP
  client's loopback flow through the shared `WinoGmailCodeReceiver`; the client itself is never modified.
- Wino Account sign-in with Microsoft, Google and Apple on Windows always uses the API's browser flow: the shared
  `WinoAccountExternalSignInService` (`Wino.Services`) opens `WinoAccountExternalAuth.StartUri` in the default browser
  through `WindowsBrowserAuthBroker` (`Wino.Platform.Windows`), and the `wino://auth-complete` protocol activation
  hands the completion code back through `WindowsExternalAuthCallbacks`. No native provider SDK is involved on Windows.
- Wino Accounts Google sign-in: Windows uses the API's browser flow; iOS and
  macOS use the iOS client `973025879644-qlc58h7f2gepqgu3ocvlr7mqvd3fff1c` (`WinoAuthenticationClientIds.Google.Apple`,
  an `ASWebAuthenticationSession` with PKCE in `GoogleWebSessionSignInProvider`) and post the ID token to
  `/api/v1/auth/google/native`; Android uses Credential Manager (`AndroidGoogleSignInProvider`) with `serverClientId`
  = the web client `973025879644-92h0mdbvgaiq0p6efdv16hpiop65er6a.apps.googleusercontent.com`
  (`WinoAuthenticationClientIds.Google.AndroidServer`). The Android client ids are never named in code; Google
  matches package `com.winomail.android` and the signing certificate.
- Apple App ID, Sign in with Apple entitlements, the Developer ID (DMG) rule, provisioning profile names and Apple
  build and signing rules are hard stops in [src/Wino.Mail.MacOS/AGENTS.md](src/Wino.Mail.MacOS/AGENTS.md). They
  bind the iOS app too. Read them before you touch an entitlement, a profile or `build-macos-release.sh`.
- Android always uses the browser flow for Apple.
- The browser flow's callback address (`wino://auth-complete`, the API's `Secrets:ExternalAuth:AppCallbackUri`)
  is spelled once on the client, in `WinoAccountExternalAuth` (`Wino.Core.Domain`); the Android intent filter and
  the Mac web session read it from there. Change it there and in the API together.
- The production API starts the flow on `https://winomail.app/auth/{provider}`; a local API is opened directly at
  `api/v1/auth/{provider}/authorize` (`WinoAccountApiClient.GetExternalSignInAuthorizationUri`).

## Dependencies

All applications share `Directory.Packages.props`, `global.json`, and `nuget.config`.
Published cross-repository dependencies (the renderer, Wino.AI and the other Wino packages) are package references at the versions in `Directory.Packages.props`.
`Wino.Tuval*`, `Wino.AI*` and `Wino.Mail.Contracts` come only from Wino's own feed, `https://nuget.winomail.app/index.json`; the source mapping in `nuget.config` sends them there and everything else to nuget.org. Restore needs no sign-in. The versions that older commits use stay on nuget.org, unlisted; they still restore.
If a dependency change requires publication, audit and publish the version, then update every consumer.
To test a change in the renderer or Wino.AI before it is published, build against a checkout of that repository with the switches above (`-p:WinoRendererRoot`, `-p:WinoAiRoot`, or the `-RendererRoot` and `-AiRoot` parameters of `start-wino.ps1`). This is allowed on a branch for testing only and is never committed: no committed project reference to another repository, no local feed or local package source, and no version change that points at an unpublished build. Before the work reaches `main`, publish the version and build against the packages: `main` references only published package versions. Each renderer package has its own version, so a change updates only the versions of the packages that were published for it.
Publish with `scripts/publish-packages.ps1` in the repository that owns the package (Wino-Tuval, Wino-AI, or Wino-Mail-API for `Wino.Mail.Contracts`); its `AGENTS.md` has the steps. The script refuses a version that is on the feed and ends with a clean restore, so consumers can restore as soon as it succeeds. Never publish these packages to nuget.org, and never print or log the `WINO_R2_*` keys.
