# Wino.Mail.ViewModels

The one ViewModel library for all four apps. A ViewModel holds the state a screen shows and the commands it invokes. The WinUI, AppKit, UIKit and Android views consume the same classes, so a change here changes four apps.

## Hard stops

- **No UI framework type.** Nothing from WinUI, AppKit, UIKit or Android, and no hook for one platform. There is no platform copy of a production ViewModel.
- **A ViewModel holds UI state only.** Business rules and data access go in a service. A mail, folder or calendar action that changes server data goes through `WinoRequestCoordinator`, which asks the user's questions and shows backend errors in one place for every caller; a ViewModel never writes the database. The pipeline is described in [Wino.Core](../Wino.Core/AGENTS.md).
- **No CsWinRT here.** The project has one `net11.0` target on every operating system and no CsWinRT reference or attribute. When WinUI receives a type from this project (an items source, an item in it, a value stored in a WinUI property), list the type in `src/Wino.Mail.WinUI/WinRTExposedTypes.cs`; the Windows head generates its marshalling code.
- **App lock rules for notification and widget actions live in `NotificationResponseService`** (`IsActionRefusedByAppLock`). Heads call it; they do not re-check the lock themselves.
- **Register shared ViewModels only in `RegisterWinoViewModels`** (`WinoViewModelRegistration.cs`). Every head calls it.

## The contract with a view

Every head drives a ViewModel the same way, so write the ViewModel to this contract and it works in all four:

1. The page resolves the ViewModel from the container and assigns `Dispatcher`.
2. `OnNavigatedTo(mode, parameter)` runs. The base class registers messenger recipients here.
3. `OnPageLoaded()` runs when the view is on screen.
4. The view observes `[ObservableProperty]` properties and observable collections, and invokes commands.
5. `OnNavigatedFrom(mode, parameter)` runs. The base class unregisters recipients.

How each framework binds to this is in the head's file: [WinUI](../Wino.Mail.WinUI/AGENTS.md), [macOS](../Wino.Mail.MacOS/AGENTS.md), [iOS](../Wino.Mail.UIKit/AGENTS.md), [Android](../Wino.Mail.Android/AGENTS.md). When you add or rename a property or command that a view uses, update the view in every head, including the ones you cannot build, and report those as pending.

## Always

- Declare state as a public partial property with `[ObservableProperty]`. Do not annotate a private field.
- The types that moved out of Domain (`MenuItems/`, `Shell/Contracts`, `Messages/NavigateMailFolderEvent*`, `Models/Accounts`, `Models/Printing`) are in the `Wino.Mail.ViewModels.*` namespace of their folder, like every other file here.
- Register messenger handlers in `RegisterRecipients()` and remove them in `UnregisterRecipients()`.
- Recipients run on background threads. Change UI state, collections and navigation inside `ExecuteUIThread(...)` or `ExecuteUIThreadAsync(...)`. Code after `ConfigureAwait(false)` is background-thread code too.
- Give a collection that reaches an items source a concrete static type (`List<T>`, `ObservableCollection<T>`, an array). `WINOAOT001` fails the build otherwise.
- Take services through the constructor as interfaces. A ViewModel takes `IMessenger` as its first constructor parameter and passes it to its base class. Never use the parameterless `ObservableRecipient` constructor: it binds the global messenger without any warning. `WINOMSG001` fails the build on `WeakReferenceMessenger.Default`, and `WINOMSG002` on an assignable static or a static that holds a service: a host runs these ViewModels from a script, and state that one host instance writes must not reach another.
- Take every user-visible string from `Translator`.
- Tie a command's availability to state with `CanExecute` and `[NotifyCanExecuteChangedFor]`.

## Running a change

Build the project. It has one portable target on every operating system:

```powershell
dotnet build src/Wino.Mail.ViewModels/Wino.Mail.ViewModels.csproj
```

A ViewModel runs from a script through the host: [Wino.Hosting](../Wino.Hosting/AGENTS.md) resolves it with the real services and drives it on a real dispatcher thread, the way a page does. Use that on any machine to check state and commands. What only a screen shows (layout, bindings, input) is checked in a running app; on Windows that is the Debug app with `winapp ui` against leased lab accounts (outside contributors: their own accounts).

Logic that needs no ViewModel instance, such as a static helper or a model, runs from a single-file script; see "Running backend code without an app" in the [root guidance](../../AGENTS.md).
