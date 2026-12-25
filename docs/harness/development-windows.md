# Windows development

This is the authoritative guide for the WinUI 3 application in `src/Wino.Mail.WinUI` and its solution `WinoMail.slnx`.
Use plain `dotnet` and WinApp CLI commands from the repository root. The app always runs with MSIX package identity.
The deprecated UWP project is frozen; do not change it.

Shared rules for every platform are in [AGENTS.md](../../AGENTS.md) and the [implementation rules](implementation-rules.md).
The macOS application has its own [macOS development guide](development-macos.md).

## Requirements

- Windows with Developer Mode enabled
- The .NET SDK selected by `global.json`
- WinApp CLI 0.7 or later on `PATH`
- VS Code with Microsoft's C# extension for F5 debugging
- PowerShell 7.2 or later (`pwsh`) for the F5 helper

NuGet restore supplies the Windows App SDK. The app targets .NET 11 and defaults to x64 for development.
Microsoft documents [WinApp project mode](https://github.com/microsoft/WinAppCli/blob/main/docs/usage.md#project-mode-net-sdk-projects) and [VS Code C# debugging](https://code.visualstudio.com/docs/csharp/debugger-settings).

## Native AOT and build safety — critical

Native AOT compatibility is a release-blocking correctness requirement. A binding that works in Debug can fail when users open a page in Release. Prevent these failures during implementation; do not rely on users or Sentry to discover them.

- Prefer compiled `x:Bind` for application properties and commands, including `CopyClipboardCommand`. Do not introduce runtime `{Binding}` paths where compiled bindings suffice.
- When runtime bindings are necessary, audit every custom CLR object traversed by the path. For `ViewModel.Property`, both the page's `ViewModel` getter and the ViewModel's property need generated binding support. Use narrowly scoped `WinRT.GeneratedBindableCustomProperty` annotations on partial types in the Windows head only. The portable projects (`Wino.Mail.ViewModels`, `Wino.Mail.Controls.Core`) carry no CsWinRT attribute, so a runtime binding must not pass through one of their types: use `x:Bind`, or mirror the value onto a dependency property of the view. Framework and dependency-property bindings do not require blanket annotations.
- Include bindings inside templates and bindings created with `SetBinding` in the audit. For new or changed generated binding support, inspect the generated accessors as well as the build result. Annotating only the first object in a multi-part path is insufficient.
- Give WinRT-facing collections explicit concrete backing types. Use an array or `List<T>`, or an explicit array cast such as `(Option[])[...]`; never leave collection expressions targeting read-only interfaces with an implicit compiler-generated backing type. See the [implementation rules](implementation-rules.md#core-implementation-rules).
- Give every value that reaches an items source a concrete static type: `ItemsSource`, `MenuItemsSource`, `FooterMenuItemsSource`, `TabItemsSource`, and `CollectionViewSource.Source`, whether set by `x:Bind`, a function binding, or code. CsWinRT generates WinRT vector support only for concrete collection types it sees crossing into WinRT. A property typed `IReadOnlyList<T>`, `IEnumerable<T>`, `object`, or a generic `T[]` hides the runtime collection, and the control throws `Argument 'source' is not a supported vector` in Release while Debug works. The `WINOAOT001` analyzer in `Wino.SourceGenerators` fails the build at the binding and names the XAML line. Fix the source type; do not suppress the diagnostic.
  - Expose an array, `List<T>`, `ObservableCollection<T>`, or a concrete collection class such as `AliasManagementItemList`. A shared type that WinUI receives is listed with `[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(T))]` in `src/Wino.Mail.WinUI/WinRTExposedTypes.cs` (types from `Wino.Mail.ViewModels`) or `controls/Wino.Mail.Controls.WinUI/WinRTExposedTypes.cs` (types from `Wino.Mail.Controls.Core`). When implementations of a shared interface return different collection types, give the interface member one concrete type.
  - A public collection property on a XAML page, dialog, or control registers its element type in the generated XAML metadata, which fails to compile for records with `init` setters (`CS8852`). Make such code-behind properties `internal`; `x:Bind` still reaches them.
  - A polymorphic source that cannot have one concrete type can root each runtime type with `[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(List<Item>))]`, but prefer a concrete static type, which the analyzer can verify.
- Release builds run every trim, AOT, single-file, and CsWinRT analyzer with warnings as errors: the Roslyn analyzers during compilation and ILC during the Native AOT link. CsWinRT runs at `CsWinRTAotWarningLevel` 3, its strictest level. A cast or `as` to a WinRT runtime class (`FrameworkElement`, `Button`, `DataTemplate`, …) or an unboxing of a WinRT enum (`Visibility`, `Orientation`) reports `CsWinRT1034`/`CsWinRT1035`. Fix it with `[WinRT.DynamicWindowsRuntimeCast(typeof(T))]` on the containing method, accessor, constructor, or field. Do not suppress the warning. CsWinRT's code fixer applies the attribute in bulk: set `Configuration=Release`, `Platform=x64`, and `RuntimeIdentifier=win-x64` in the environment, then run `dotnet format analyzers <project> --diagnostics CsWinRT1034 CsWinRT1035 --severity info`.
- Do not add `IL*` or `WMC1510` codes to `NoWarn`. ILC reports every assembly's warnings in detail. The only exception is the upstream allowlist in `build/Wino.Windows.targets` (`WinoCollapseUpstreamTrimWarnings`): Ical.Net collapses to a single summary warning that is ignored, and the WinUI project roots the whole assembly. A package that declares itself trimmable always reports in detail. Remove an unreachable unsafe path with a trimmer substitution (`ILLink.AotSubstitutions.xml`); the MimeKit default S/MIME context is removed this way. Fix a new package warning at the call site, by updating the package, or with a trimmer root. Add a package to the allowlist only with a comment explaining why it is safe at runtime.
- DataTemplates in a library's `Themes/Generic.xaml` cannot declare `x:DataType`, because that dictionary has no `x:Class`. Put item templates in a class-backed dictionary such as `Themes/WinoItemTemplates.xaml`, bind them with `x:Bind`, and merge that dictionary into `Generic.xaml`. Inside a `ControlTemplate`, use `TemplateBinding` instead of `{Binding …, RelativeSource={RelativeSource TemplatedParent}}`.
- Register event handlers in XAML wherever XAML can express them, including `Loaded`, `Unloaded`, and input events. Do not subscribe with `+=`/`-=` in code-behind when a XAML attribute works; reserve code subscriptions for events XAML cannot reach, such as `XamlRoot.Changed`, and prefer a XAML-only design over adding them.
- Changes to production C#, XAML, bindings, WinRT-facing models, dependencies, or build configuration require the Debug x64 build. Documentation-only changes do not require builds. Fix introduced errors and related build blockers before handoff; if an unrelated blocker prevents verification, report the failed check. Release/AOT validation is not claimed from a Debug build.

The Release x64 gate runs only when the apps are released to the stores, and the maintainer runs it then, without launching or deploying:

```powershell
dotnet build src/Wino.Mail.WinUI/Wino.Mail.WinUI.csproj -c Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:GenerateAppxPackageOnBuild=false
```

Keep manual lab verification separate: successful compilation and generated accessors do not prove runtime behavior.

## Package and runtime boundaries

- Keep the app packaged as MSIX with the checked-in manifest identity and publisher.
- Use WinApp CLI 0.7+ project mode for development deployment and activation.
- Preserve application data. Do not use `--clean`, unregister packages, or create another development identity.
- Before deployment, compare the installed package identity and publisher with the manifest. Stop on a mismatch or a signed non-development installation.
- Close the Debug application, including its tray process, before deployment if it holds package files open.
- Never launch the packaged executable directly. Release validation compiles and packages without launching.
- The package declares no `Microsoft.VCLibs` dependency, and only `onnxruntime.dll` needs the Visual C++ runtime. `build/Wino.AI.Windows.props` ships that runtime (`build/NativeRuntime/<rid>`) into the package root next to `onnxruntime.dll`, and Wino.AI's runtime probe refuses to load ONNX when the copy the loader would use is older than 14.40, because an older `msvcp140.dll` crashes the process natively instead of throwing. Keep the bundled files at least as new as the toolset `onnxruntime.dll` was built with; see [NativeRuntime/README.md](../../build/NativeRuntime/README.md).
- Verify UI behavior in the running Debug app with `winapp ui` (see [Agent UI checks](#agent-ui-checks)). Do not add UI test scripts or suites to the repository.

## VS Code F5

1. Open the repository folder in VS Code. It selects `WinoMail.slnx`.
2. Select **Debug Wino Mail (packaged, x64)** in Run and Debug.
3. Press **F5**.

The launch configuration runs the **Run Wino Mail (packaged, x64)** task.
That task invokes [start-wino.ps1](../../scripts/development/windows/start-wino.ps1), the single approved development helper.
The helper checks input contents, tool versions, and output files against the last successful run.
Changed inputs or missing output trigger `winapp run` with Debug, x64, and `--detach`.
Unchanged inputs and output use `winapp run --no-build --detach`.
WinApp registers the MSIX development layout and activates the application.
VS Code then attaches the C# debugger to `Wino.Mail.WinUI`.

The configuration supplies the build output as a symbol search path because the deployed layout can omit PDB files.
Attach occurs after activation, so startup code can run before the debugger connects.
There are no custom debug build targets.

**Ctrl+Shift+B** runs the separate **Build Wino Mail (Debug, x64)** task without deployment.
The helper hashes files under `src`, `controls`, `icons`, `build`, and `.config`, plus root build configuration and the user NuGet configuration.
It excludes generated output directories such as `bin`, `obj`, `AppPackages`, and `artifacts`.
File additions, deletions, and content changes invalidate saved state, including changes that preserve timestamps.
It checks output file names, sizes, and timestamps, including dependencies and the deployed layout.
State is stored in the ignored `artifacts/f5/last-success.json` file.
The first run builds. Failed runs and edits during a run force a build on the next F5.
Concurrent helper runs are rejected.

The helper checks the installed package identity before stopping processes from that development package.
It closes those processes before deployment, including the tray process. Application data is preserved.

After changing external build inputs or environment settings, force a build:

```powershell
pwsh -NoProfile -File scripts/development/windows/start-wino.ps1 -ForceBuild
```

To build against checkouts, pass `-RendererRoot <Wino-Tuval checkout>` and `-AiRoot <Wino-AI checkout>` (with either target). The helper passes them to the build as `-p:WinoRendererRoot` and `-p:WinoAiRoot`, and to the Sandbox lab generator. A run with a checkout, including one named by `WINO_RENDERER_ROOT`, always builds, because the saved state does not cover the checkout's files. The checkout values are part of the saved state, so the next run without them builds against the packages again:

```powershell
pwsh -NoProfile -File scripts/development/windows/start-wino.ps1 -AiRoot D:\Wino-AI.worktrees\my-branch
```

The cache covers the repository inputs listed above. It does not track arbitrary external imports or changes inside installed tool packages.

## Terminal commands

Build without deployment:

```powershell
dotnet build src/Wino.Mail.WinUI/Wino.Mail.WinUI.csproj -c Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64
```

Build against a renderer or Wino-AI checkout instead of the packages, to test a branch of that repository (never committed):

```powershell
dotnet build src/Wino.Mail.WinUI/Wino.Mail.WinUI.csproj -c Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:WinoRendererRoot=<Wino-Tuval checkout> -p:WinoAiRoot=<Wino-AI checkout>
```

Either property works alone. The renderer also reads `WINO_RENDERER_ROOT`; Wino.AI reads only `-p:WinoAiRoot`.

Build, deploy, and activate the Debug package:

```powershell
winapp run src/Wino.Mail.WinUI/Wino.Mail.WinUI.csproj --arch x64 --detach
```

Deploy an existing build without compilation:

```powershell
winapp run src/Wino.Mail.WinUI/Wino.Mail.WinUI.csproj --arch x64 --no-build --detach
```

### Debug package identity

Debug builds install as their own package, `WinoMail.Debug` (publisher `CN=51FBDAF3-E212-4149-89A2-A2636B3BC911`), so they
run beside the Microsoft Store, Beta and Sideload installations without replacing them.
Before manifest and PRI generation, `WinoGenerateDebugManifest` applies `src/Wino.Mail.WinUI/release-profile.Debug.json` to
`Package.appxmanifest` through `scripts/release/windows/WinoPackageProfile.ps1`, the same rewrite the release packager uses.
The profile sets the display names (Wino Mail (Debug), Wino Calendar (Debug), Wino People (Debug), Wino To Do (Debug)) and
its own notification, session-start and widget COM class IDs, and is packaged as `release-profile.json`.
`WinoUseDebugArtwork` packages the plum (#6D214F) artwork from `scripts/development/windows/DebugAssets` in place of the stable branding files.
`build/Wino.Windows.targets` sets `ApplicationIcon` for the app and its two host programs, with the plum icon in Debug. Task Manager shows this icon.
After the stable artwork changes, regenerate it with `python scripts/development/windows/generate-debug-artwork.py` (requires Pillow).

The Debug package has its own LocalState, so it starts without accounts and never migrates publisher data.
It does not check for Store updates. Shared protocols (`wino:`, `mailto:`, `google.pw.oauth2:`) and file types are
registered by every installed Wino package, so Windows may ask which app opens a sign-in redirect.
To build Debug under the Store identity, for example to test Store add-ons, pass `-p:WinoDebugIdentity=false`;
that build replaces a Store installation, so only use it on a machine without one.

WinApp activates the registered package. It does not launch an unpackaged executable.
A development layout provides MSIX identity without creating an installer on every run.

Build commands restore packages by default. MSBuild decides which outputs need rebuilding.
WinUI can repeat XAML compilation without source changes. The F5 helper skips the entire build when its saved state still matches.

### Why an unchanged F5 build can be slow

Diagnostic logs captured on 2026-10-01 used .NET SDK 10.0.301, WinApp CLI 0.7.0, and WinUI package 2.3.9.
The second unchanged build took 60.7 seconds. All 20 `CoreCompile` targets were skipped, and final DLL timestamps stayed unchanged.
The build still spent 39.1 seconds in `MarkupCompilePass2` and 6.3 seconds in `XamlPreCompile` across the WinUI projects.

MSBuild reported that generated `App.g.cs` was newer than `Wino.Mail.WinUI.pdb`.
WinUI temporarily empties generated pass-2 source files during pass 1, then restores their contents.
The SDK's `XamlPreCompile` target lists the final PDB as an output, although its C# invocation uses `DebugType="none"`.
That target therefore repeats intermediate compilation while the final app assembly can remain current.
See the [Microsoft MSBuild target](https://github.com/dotnet/msbuild/blob/main/src/Tasks/Microsoft.CSharp.CurrentVersion.targets) and [WinUI compiler implementation](https://github.com/microsoft/microsoft-ui-xaml/blob/main/src/XamlCompiler/BuildTasks/CompileXamlInternal.cs).

WinApp also restores the solution without `Platform=x64`, then builds the app with that property.
The second restore rewrites dependency assets and causes dependency JSON files to regenerate.
Passing `-p Platform=x64` to WinApp 0.7.0 did not change its solution restore command.
A build with `--no-restore` still took 54.4 seconds and repeated the XAML work.

The F5 helper avoids these steps when its inputs and output are unchanged.
Changed inputs still use the normal SDK build. The helper does not replace any SDK compilation targets.

## Package troubleshooting

Before deployment, inspect the installed package:

```powershell
Get-AppxPackage -Name WinoMail.Debug | Select-Object Name, Publisher, IsDevelopmentMode, InstallLocation
```

The publisher must match `release-profile.Debug.json`. An existing installation must permit development deployment.
Debug deployment never touches the Store, Beta or Sideload packages. Preserve those installations and their data.
A development registration that still uses the Store identity, from a build before the Debug identity, blocks installing
the Store package. Its owner removes it with `Get-AppxPackage -Name 58272BurakKSE.WinoMailPreview | Where-Object IsDevelopmentMode | Remove-AppxPackage`.

If deployment reports a locked file, exit Wino and its notification hosts before retrying.
The [historical deployment investigation](debug-deployment-investigation.md) describes notification-host file locks.
Do not use `--clean`, unregister the package, or change its identity to solve a launch error.

For startup diagnostics without the VS Code debugger:

```powershell
winapp run src/Wino.Mail.WinUI/Wino.Mail.WinUI.csproj --arch x64 --debug-output
```

Only one debugger can attach to a process. Exit this diagnostic session before F5 debugging.

## Windows Sandbox with WinApp CLI

Use WinApp CLI 0.7.1 or later and an enabled Windows Sandbox on Windows 11 24H2 or newer.
Builds run on the host; package registration and activation run in the guest.
See Microsoft's [Sandbox prerequisites and execution guide](https://github.com/microsoft/WinAppCli/blob/main/docs/sandbox-execution.md).

In VS Code, select **Run Wino Mail (Sandbox, Debug x64)** in Run and Debug and press **F5**.
The same named task is available through **Tasks: Run Task**. Both invoke the existing helper:

```powershell
pwsh -NoProfile -File scripts/development/windows/start-wino.ps1 -Target sandbox
```

The helper closes the host's Debug app and tray processes (they run from the build output that the Sandbox
deployment also rewrites), checks the guest package identity and development status, closes the guest's app and
tray processes, prepares WebView2 (below), registers the build with `winapp run -c Debug --arch x64 --on sandbox --no-launch`,
seeds the lab accounts, and only then starts Wino, so every Sandbox launch opens with accounts and WebView2.

Seeding needs the lab manifest `~/.wino-lab/fixtures.json`; without it the helper warns and starts Wino without
accounts. The first launch in a new Sandbox releases any earlier lease of the holder `<computer>/sandbox`, leases
freshly reset pool accounts for it through the lab's control API (see the [lab guide](../../tools/lab/README.md#leases)),
publishes `tools/lab/DatabaseGenerator` self-contained to `artifacts/sandbox/generator`, copies it and the lease file
into the guest, generates `Wino210.db` and the DPAPI `secure\` items there (DPAPI binds them to the guest user), puts
them in the package's LocalState, and deletes the lease file and the generator output from the guest. When the lease
fails (control API unreachable, or a manifest older than schema 2) it warns and seeds the shared baseline accounts
instead. A `wino-lab.seeded` marker keeps later launches from replacing the guest's data; they renew the lease. Pass
`-Reseed` to release the lease and start again from newly leased accounts.

To work on the welcome window or account setup, select **Run Wino Mail (Sandbox, no accounts)** or pass
`-NoAccounts`. It skips seeding, releases the Sandbox lease, and removes the guest's Wino database, credentials and
seeding marker before Wino starts, so the next launch without the switch leases and seeds lab accounts again.

Windows Sandbox has no WebView2 Runtime. Mail is read and composed with the native renderer and does not need one;
the Exchange sign-in dialog and the policy dialogs do, so they need a fixed-version runtime, and the guest never
downloads one. Download the x64 fixed-version `.cab` once from Microsoft's
[WebView2 page](https://developer.microsoft.com/microsoft-edge/webview2/) and extract it on the host:

```powershell
expand.exe Microsoft.WebView2.FixedVersionRuntime.<version>.x64.cab -F:* "$HOME\.wino-lab\sandbox\webview2"
```

Before every Sandbox launch the helper copies the newest runtime folder under `~/.wino-lab/sandbox/webview2`
(or `WINO_SANDBOX_WEBVIEW2`) to `C:\WinApp\work\webview2\<version>` in the guest, skipping unchanged files, grants
app packages read access, and sets the machine variable `WEBVIEW2_BROWSER_EXECUTABLE_FOLDER` to it. Without a
runtime it warns and launches anyway.
It shares the host build cache with local F5; add `-ForceBuild` to bypass that cache.
Guest preflight failure stops deployment. The helper preserves application data after the first seeding (unless `-Reseed` or `-NoAccounts`) and leaves Sandbox running.
This F5 option uses VS Code's built-in terminal launcher to run the Debug build; it does not attach a C# debugger.
For managed debugging on the host, select **Debug Wino Mail (packaged, x64)**.

Before deployment, inspect the guest installation:

```powershell
winapp target exec sandbox --json -- powershell.exe -NoProfile -Command "Get-AppxPackage -Name WinoMail.Debug | Select-Object Name,Publisher,IsDevelopmentMode,InstallLocation | ConvertTo-Json"
```

If installed, its publisher must match `CN=51FBDAF3-E212-4149-89A2-A2636B3BC911` and `IsDevelopmentMode` must be true.
Stop on a mismatch or a signed non-development installation. Close the guest Debug app and its tray process before redeployment.

Build, deploy, and activate the checked-in package in Sandbox:

```powershell
winapp run src/Wino.Mail.WinUI/Wino.Mail.WinUI.csproj --arch x64 --on sandbox --detach --json
```

After a successful Debug x64 build, add `--no-build` to deploy that output.
The run result must identify the Sandbox target and include the guest process ID.
Preserve guest application data: do not use `--clean`, unregister the package, or stop an existing Sandbox to retry.
Use manual interaction for UI verification; successful activation alone does not verify mail behavior.

## XAML formatting

Format changed XAML with the repository-pinned XAML Styler before building, and run the passive check before handoff. Claude Code does the formatting itself: the PostToolUse hook in `.claude/settings.json` runs [format-xaml-hook.ps1](../../scripts/maintenance/windows/format-xaml-hook.ps1) on every `.xaml` file an agent writes.

```powershell
pwsh -File scripts/maintenance/windows/format-xaml.ps1 -Changed
pwsh -File scripts/maintenance/windows/format-xaml.ps1 -Changed -Check
```

The editor extension is a convenience. The pinned command-line result is the formatting source of truth.

## Manual lab checks

The repository has no automated test projects. Verify behavior with builds and manual checks in the running application.

The remote [mail lab](../../tools/lab/README.md) is the application testing environment for Wino organization members: IMAP/SMTP/DAV servers (QRESYNC, CONDSTORE-only, UID-only and Cyrus variants), a POP3 server, a fault-injection host and certificate test hosts, with generated mail, calendars and contacts, on public names with TLS, and a control API that changes and inspects mailboxes.
Its client script is `scripts/lab/windows/lab.ps1`; everything it needs is the manifest `~/.wino-lab/fixtures.json`.
Outside contributors have no lab access. They run the same checks with their own accounts or local servers, never with lab credentials, and say in the pull request what they tested, on which provider, and what they could not test.

1. `lab.ps1 status` checks the endpoints, the manifest schema and the control API.
2. `lab.ps1 install-app` leases pool accounts for this worktree (holder `<computer>/<worktree folder>`; a still-valid lease of the same holder is reused), generates the account data, installs it into the registered Debug package and launches Wino. Close Wino first. `-Servers dovecot,stalwart` limits the servers, `-Pop3` adds a POP3 account, `-Shared` installs the shared baseline accounts instead.
3. Reproduce with `lab.ps1 act` (deliver, flag, move, delete, rename a folder, bump UIDVALIDITY, send an invitation), `import` and `corpus`, or break the connection with `fault` on `flaky.lab.winomail.app`.
4. Verify against the server with `lab.ps1 inspect` and read the protocol log with `lab.ps1 trace`.
5. `lab.ps1 release` when done.
Report UI checks separately from compilation results.

## Agent UI checks

Agents check user-visible behavior themselves with WinApp CLI's UI Automation commands against the lab accounts (outside contributors: their own accounts), on the interactive, unlocked desktop. Typical sequence:

```powershell
winapp ui status -a Wino.Mail.WinUI
winapp ui search "Inbox" -a Wino.Mail.WinUI
winapp ui invoke <slug> -a Wino.Mail.WinUI
winapp ui wait-for <slug> -a Wino.Mail.WinUI
winapp ui screenshot -a Wino.Mail.WinUI --json
winapp ui record -a Wino.Mail.WinUI --duration-sec 20
```

`inspect` and `search` resolve element slugs from the accessibility tree, so every interactive control needs an accessible name (`scripts/maintenance/windows/audit-xaml-accessibility.ps1` reports the gaps). Use `send-keys --via send-input` for text boxes and the editor, and set `WINAPP_UI_WORKFLOW_ID` so a burst of commands counts as one workflow. Keep the checks ad hoc: no test scripts or suites in the repository, and no `winapp ui` audits as a build gate. Attach the screenshots or recording to the report, and say what was clicked and what was observed. Sandbox execution (`--on sandbox`) is optional and not required for routine checks.

## Wino Account sign-in with Microsoft, Google and Apple

The Wino Account login and registration dialogs offer Sign in with Microsoft, Google and Apple under an "or" rule, Microsoft first. Every provider runs the API's browser flow on Windows; the app never embeds a provider SDK.

1. The dialog calls `IWinoAccountExternalSignInService` (`WinoAccountExternalSignInService` in `Wino.Services`), which asks `IWinoAccountApiClient.GetExternalSignInAuthorizationUri` for the start page: `https://winomail.app/auth/{provider}` against the production API, or `api/v1/auth/{provider}/authorize` against a local API.
2. `WindowsBrowserAuthBroker` (`Wino.Platform.Windows/Authentication`) registers a wait in `WindowsExternalAuthCallbacks` and opens that page with `IExternalLauncher`, the same launcher the Gmail sign-in uses.
3. The API finishes with the provider and redirects to `wino://auth-complete?code=…` (or `?errorCode=…`). The existing `wino` protocol registration in `Package.appxmanifest` activates the app; single-instancing redirects the activation to the running instance, and `AppActivationHandler` routes it as `WinoAccountAuthCallbackProtocol` to `App.WinoAccountAuthActivation`, which delivers the address to the waiting broker. A callback with nothing waiting (a stale browser tab) just shows the shell.
4. The service parses the callback with `WinoAccountExternalAuth.ParseCallback` and finishes with `IWinoAccountProfileService.CompleteExternalSignInAsync`, which persists and announces the account exactly like a password login.

The wait gives up after `WinoAccountExternalAuth.CompletionCodeLifetime` (two minutes, the API's completion-code lifetime). Closing the dialog cancels the wait; the browser tab stays open. A dismissed or cancelled flow shows no error (`WinoAccountClientErrorCodes.SignInCancelled`). Error codes map to text in `WinoAccountAuthErrorTranslator` (`Wino.Core.Domain`), shared with the other heads.

Verify manually in the lab: each button opens the default browser, the redirect returns to the running app and the dialog closes signed in, and Cancel during the wait leaves no stuck busy state. The protocol is only registered for the packaged app, so an unpackaged run cannot complete the flow.

## Release and maintenance

Use the [Windows release guide](../releases-windows.md) to create distribution artifacts.
Its scripts, profiles, and payload export targets live under `scripts/release/windows`; beta artwork lives under `scripts/release/Assets/Beta`.
Shared release analyzer and Native AOT rules remain in `Directory.Build.targets`; Windows-only CsWinRT settings and MSIX payload handling live in `build/Wino.Windows.targets`.

```powershell
pwsh -File scripts/release/windows/build-releases.ps1
```

The [script index](../../scripts/README.md) describes every retained script category.
