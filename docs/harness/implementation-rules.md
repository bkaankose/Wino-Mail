# Wino implementation rules

Read the relevant section before changing C#, XAML, translations, storage, or editor assets.
The architecture, core, localization, and storage rules apply to all four applications. The WinUI and XAML rules apply to the Windows application only.
Build and runtime commands are in the [Windows](development-windows.md), [macOS](development-macos.md), [iOS](development-ios.md), and [Android](development-android.md) development guides.

## Architecture

```text
src/Wino.Core.Domain       Contracts, entities, enums, translations, messenger records (Messaging/, Wino.Messaging.*); no MVVM or MIME dependency
src/Wino.Services          Database and schema, MIME store, mail, folder, account, preference and logging services, portable platform services
src/Wino.Core              Synchronizer base, request pipeline, provider registry, application runtime, account setup, autodiscovery
src/Wino.Authentication    Sign-in contracts that hosts implement, shared Google and MSAL helpers
src/Wino.Providers.Outlook Microsoft Graph synchronizer and MSAL authenticator
src/Wino.Providers.Gmail   Gmail synchronizer and hand-written Google REST clients
src/Wino.Providers.Imap    IMAP and POP3 synchronizers
src/Wino.Providers.Exchange  EWS and MAPI over HTTP synchronizers, MAPI protocol layer
src/Wino.Providers.Dav     CalDAV and CardDAV engines
src/Wino.Agent.Runtime     Wino Assistant runtime
src/Wino.PushRelay.Socket  Push relay socket client
src/Wino.SourceGenerators  Translator generator and repository analyzers
src/Wino.Mail.ViewModels   ViewModels for every mode and the shell, menu items, shell contracts, request coordinator, lifecycle
src/Wino.Hosting           Runs the backend and ViewModels without an app, for single-file scripts
src/Wino.Platform.Windows  Windows platform services
src/Wino.Platform.Apple    Apple platform services shared by macOS and iOS (Foundation, Keychain, StoreKit, notifications)
src/Wino.Platform.MacOS    macOS (AppKit-only) platform services
src/Wino.Platform.iOS      iOS (UIKit-only) platform services
src/Wino.Platform.Android  Android platform services
src/Wino.Core.Apple.Bindings  StoreKit 2 (macOS and iOS) and Sparkle (macOS only) native bindings
src/Wino.Mail.WinUI        Windows application (WinUI 3)
src/Wino.NotificationHost  Windows toast activation host (contracts in Wino.NotificationHost.Contracts)
src/Wino.WidgetHost        Windows widget provider host
src/Wino.Mail.MacOS        macOS application (AppKit)
src/Wino.Mail.UIKit        Idiom-neutral UIKit infrastructure and pages for iPhone and iPad
src/Wino.Mail.UIKit.Phone  Shell and pages for iPhone and iPad
src/Wino.Mail.iOS          Universal iOS and iPadOS application head
src/Wino.Mail.Android      Android application head (Views, XML layouts, AndroidX, Material)
controls                   Shared control contracts and presentation helpers, WinUI, AppKit, UIKit, Android and GTK controls, playground
```

Mail requests flow from the ViewModel through `WinoRequestCoordinator` (`Wino.Mail.ViewModels`, which asks the user's questions), `WinoRequestDelegator`, `WinoRequestProcessor`, `SynchronizationManager`, the provider synchronizers, change processors, the local SQLite database, and messenger events. The database changes only after the server confirms; [src/Wino.Core/AGENTS.md](../../src/Wino.Core/AGENTS.md) describes the pipeline. Initial synchronization queues identifiers and downloads MIME content on demand.

Shared code never switches on the provider type: it asks `IMailProviderRegistry` for the provider's `IMailProviderModule` and `MailProviderTraits`. No project below `Wino.Mail.ViewModels` uses a dialog, navigation, theme, or dispatcher contract (`WINOUI001`), and no shared project keeps an assignable static or a static service instance (`WINOMSG002`). Exemptions exist only as named entries with a reason in `AnalyzerAllowList.cs` in `Wino.SourceGenerators`.

Register core services in `CoreContainerSetup` (`RegisterCoreServices`) and shared services in `ServicesContainerSetup` (`RegisterSharedServices`). A service only one provider needs is registered in that provider's `Add...Provider` method; every host calls all five (`AddGmailProvider`, `AddOutlookProvider`, `AddImapProvider`, `AddExchangeProvider`, `AddDavProvider`) after `RegisterCoreServices()`. Portable implementations of operating-system contracts that macOS, iOS, Android, and `Wino.Hosting` share are registered in `AddPortablePlatformServices` (`src/Wino.Services/Platform/PortablePlatformRegistration.cs`); Windows registers its own in `AddWindowsPlatformServices` (`Wino.Platform.Windows`). Each application registers its platform services and views in its own composition root: `App.xaml.cs` on Windows, `src/Wino.Mail.MacOS/Composition.cs` on macOS, `src/Wino.Mail.iOS/Composition.cs` on iOS, and `src/Wino.Mail.Android/AndroidComposition.cs` on Android; `WinoHost` does the same for `Wino.Hosting`. All of them call `RegisterWinoViewModels()` (`Wino.Mail.ViewModels`), the single list of shared ViewModels and their lifetimes. Add a shared ViewModel there, not in a head; a head registers only its platform-only ViewModels and its views.

Published cross-repository dependencies are package references at the versions in `Directory.Packages.props`. A build may take the renderer or Wino.AI from a checkout through `-p:WinoRendererRoot` or `-p:WinoAiRoot` to test a branch; that switch is never committed, and nothing committed points at a checkout.

If a change to a published cross-repository dependency requires a new version, run the security audit and publish that version during the task. Then update the centrally managed package version in every consumer. Do not commit a local NuGet feed, a sibling-project reference or a version that points at an unpublished build.

## Core implementation rules

- Give collection expressions an explicit concrete backing type when the target is a non-mutable interface such as `IReadOnlyList<T>`, `IReadOnlyCollection<T>`, or `IEnumerable<T>`. Never assign an uncast collection expression directly to these interfaces: the compiler-generated collection type can fail WinRT trimming and Native AOT checks with `CsWinRT1032`. Preserve the interface API with an explicit array cast, for example `public IReadOnlyList<Option> Options { get; } = (Option[])[new(...), new(...)];`, or construct an array or `List<T>` explicitly. Apply this rule to properties, fields, return values, and arguments. A collection that reaches an items source (`ItemsSource`, `MenuItemsSource`, `CollectionViewSource.Source`) is the exception: expose its concrete type (an array, `List<T>`, `ObservableCollection<T>`, or a concrete collection class listed in the head's `WinRTExposedTypes.cs`), because an interface static type hides the runtime collection from CsWinRT and the list control rejects it in Release. The `WINOAOT001` analyzer enforces this. When changing these expressions in WinRT-facing code, run `dotnet build src/Wino.Mail.WinUI/Wino.Mail.WinUI.csproj -c Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64`. A successful Debug build does not prove AOT compatibility.
- Use public partial properties with `[ObservableProperty]`.
- Do not annotate private backing fields.
- Register messenger handlers in `RegisterRecipients()` and unregister them in `UnregisterRecipients()`.
- Messenger recipients run on background threads by default. Marshal UI-bound state, collections, navigation, windows, and platform UI APIs (WinRT, AppKit, UIKit, or Android Views) through `ExecuteUIThread(...)` or the appropriate dispatcher.
- Treat code after `ConfigureAwait(false)` as background-thread code until explicitly dispatched.
- Keep ViewModels limited to UI state and interaction. Put authentication, account API, token, preferences, and other business operations in services.
- Avoid new NuGet packages when existing platform or repository libraries are sufficient.
- Use `IWinoLogger` for errors and wrap async external operations in `try`/`catch`.
- Use logical vertical spacing (code paragraphing) in C#: separate distinct guard clauses, retrievals, transformations, UI updates, and returns with a blank line; keep expressions that form one operation together. Do not add blank lines merely to isolate every individual statement.

## WinUI and XAML rules (Windows)

- Before designing a new user-facing Wino feature or changing a visual pattern, read `docs/wino-design-guideline.md`. Apply its Wino-specific layout, surfaces, command, state, accessibility, and verification decisions; update the guide when establishing a reusable new pattern.

- Do not add XAML-backed controls, flyouts, templates, or visual composition in `.xaml.cs`. Keep code-behind for handlers and view glue.
- `DataTemplate` and `ControlTemplate` do not support visual states in this project. Never put visual states inside these templates.
- Wire XAML-backed `Loaded`, `Unloaded`, and input events in XAML, not constructors.
- Give every element using `x:Load` an `x:Name`.
- Do not introduce `IValueConverter` classes. Use direct WinUI conversion or existing `XamlHelpers` methods.
- `x:Bind` does not convert `double` to `GridLength`. Use an existing helper.
- Use typed `ItemTemplate` bindings and explicit `SelectedItem` for `ComboBox`.
- Do not use `DisplayMemberPath` or `SelectedValuePath`.
- Keep every shell navigation `DataTemplate` in `Styles/ShellMenu/ShellMenuTemplates.xaml` and its existing code-behind. Expose templates as public selector properties and wire them with `{StaticResource}`; do not resolve XAML resources through `Application.Current.Resources` or mutate its merged dictionaries at runtime.
- Prefer `[GeneratedDependencyProperty]` over manual dependency-property registration.
- Use command `CanExecute` and `[NotifyCanExecuteChangedFor]` instead of binding a command button's `IsEnabled` when possible.
- Use `{ThemeResource}` for visual resources and preserve Light, Dark, High Contrast, keyboard, pointer, touch, and automation behavior.
- Follow `controls/AGENTS.md` for reusable control templates, parts, playground samples, automation peers, and lifecycle rules.

### Icons

Every icon comes from the WinoIcons fonts. Their source is `icons/manifest.json` plus `icons/svg`; see [icons/README.md](../../icons/README.md).

- In app XAML, use `<coreControls:WinoFontIcon Icon="Name" />`. Use `WinoFontIconSource` where an `IconSource` is expected.
- Never add `SymbolIcon`, `PathIcon`, a `FontIcon` with a Segoe glyph, or `Icon="Symbol"` shorthand on `AppBarButton`, `NavigationViewItem`, `SettingsCard` and similar hosts.
- `WinoIconGlyph` is generated into `Wino.Core.Domain.Enums`. Models and ViewModels expose `WinoIconGlyph`, or a glyph string from `WinoIconGlyphs.GetGlyph(...)` when a controls-library API takes a string. Never expose Segoe codepoints.
- Inside `Wino.Core.Domain`, do not put `[ObservableProperty]` on a `WinoIconGlyph` property. The enum is generated in that assembly, so the MVVM generator cannot resolve it. Use a plain property.
- Do not set `FontSize` on a `WinoFontIcon` hosted in an `Icon` or `HeaderIcon` slot or a `Viewbox`. The host sizes it.
- The icon style (monochrome or colorful) is applied by `NewThemeService`. It rewrites `WinoIconFontFamily` in the theme dictionaries of `Styles/WinoIcons.xaml`, the same way it applies accent colors. Never give a `WinoFontIcon` another font.
- **Inside every `DataTemplate` and `ControlTemplate`, and in every dialog and flyout, write `FontFamily="{ThemeResource WinoIconFontFamily}"` on the `WinoFontIcon`.** The implicit style that supplies the font does not reach those places, so an icon without it draws as an empty box. The build and the icon audit do not catch this. Directly in a page's own tree, outside a template, the implicit style applies and the attribute is not needed.
- Each platform draws one fixed icon set; users cannot switch sets. Windows uses Classic (`manifest.json`), macOS and iOS Framework7, Android Material Rounded. Every set keeps the manifest's codepoints, and a new icon also gets an entry in `icons/sets.json`; see [Icon sets](../../icons/README.md#icon-sets).
- To add an icon, follow [Add an icon](../../icons/README.md#add-an-icon). From an SVG file, run `python icons/tools/add_svg_icon.py <Name> --svg <file>`. From Fluent UI System Icons, run `python icons/tools/add_fluent_icon.py <fluent_name> <Name> [--accent <palette key>]`. Then run `python icons/tools/build_fonts.py`. Commit the manifest, the SVGs and every regenerated font. Never copy an SVG into `icons/svg` by hand; the font build ignores files that are not in the manifest. Only use `--accent` where color carries meaning. Toolbar and menu commands stay monochrome.
- Check with `.\scripts\maintenance\windows\audit-xaml-icons.ps1` and `python icons/tools/build_fonts.py --check`.
- Toast button icons cannot use the font. They are PNG files in `Assets/NotificationIcons`: 16 px at 100% scale, in five scales and five variants (`theme-dark`, `theme-light`, `contrast-black`, `contrast-white`, neutral). Create every toast button through `CreateButton` in `NotificationBuilder`, which requires an icon. Windows switches all buttons of a toast to icon style once one has an icon. To add an icon, map its name to an `icons/svg` source in `scripts/maintenance/windows/build-notification-icons.ps1` and run the script.

Format changed XAML with the repository-pinned XAML Styler before the build. Passive mode must pass before handoff:

```powershell
.\scripts\maintenance\windows\format-xaml.ps1 -Changed
.\scripts\maintenance\windows\format-xaml.ps1 -Changed -Check
```

The editor extension is a convenience. The pinned command-line result is the formatting source of truth.

## Localization, storage, and rendering

- Add English source strings only to `src/Wino.Core.Domain/Translations/en_US/resources.json`.
- Use generated `Translator` properties. XAML translation bindings use `Mode=OneTime` because `Translator` does not implement `INotifyPropertyChanged`.
- Do not edit non-English resource files by hand. `scripts/localization/translate_resources.py --apply` writes them; every release runs it and pushes the translated files to `main`.
- The main SQLite database and EML files live under `IApplicationConfiguration.ApplicationDataFolderPath`: the package LocalState folder on Windows, the sandbox container's Application Support folder on macOS, and the app container's `Library/Application Support/com.winomail.macos` on iOS, and `NoBackupFilesDir/data` on Android. Resolve them through `MainDatabasePaths` and `MimeFileService.GetMimeMessagePath()`; never build platform paths in shared code. The Windows publisher cache is read only as a legacy migration source.
- Every app reads, prints and composes mail with the native mail renderer through `src/Wino.Mail.Rendering`; no app has an HTML, CSS or JavaScript reader or editor bundle. Preserve on-demand MIME loading.


