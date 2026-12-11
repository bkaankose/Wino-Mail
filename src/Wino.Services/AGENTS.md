# Wino.Services

Storage and everything around it: the SQLite database and its schema, the MIME file store, preferences, logging, the Wino account client, and the portable implementations that Mac, iOS and Android share. It references `Wino.Core.Domain` and no platform or UI project.

## Hard stops

- **The database changes only after the server confirms.** A service here writes what a synchronizer's change processor reports after a successful network call. It never writes a guessed result, and there is no offline queue and no retry queue. The one owner-approved exception is `ScheduledSendService`, the local send-later queue for accounts whose server cannot schedule a message. The pipeline is described in [Wino.Core](../Wino.Core/AGENTS.md).
- **Existing installs keep their data.** The schema version is in `DatabaseService.cs` (`CurrentSchemaVersion`, file `Wino210.db`). Upgrades are inline steps in `EnsureSchemaUpgradesAsync`. Ask the owner before a change that renames, drops or rewrites existing data, or that changes a token, credential or settings format.
- **One log file.** Add no log file and no Serilog sink. Log when state changes, never on every timer tick or skipped item. A line that can repeat goes through `Logging/ThrottledLog.cs`.
- **No UI contract below the ViewModels.** `WINOUI001` fails the build when a dialog, navigation, theme or dispatcher contract is used in this project, including through `GetService<T>()`, a local, a return type, a cast or `typeof`. A service that needs a decision returns it to its caller; a notice goes out as `InfoBarMessageRequested` through `IMessenger`.
- **MIME and HTML content comes from the renderer.** Body, attachments, sanitizing, text, trackers and unsubscribe come from the content layer of `Wino.Tuval` (`build/Wino.Tuval.Content.props`); add no HTML parser, regex tag stripper or MIME walk here. HTML strings become text through `Extensions/MailHtmlText.cs`, message previews through `MailkitClientExtensions.GetPreviewText`, unsubscribe information through `MailUnsubscribeReader` (registered for every host) and tracker hosts through `TrackerRules.Default`. A change to derived content applies to new or newly fetched mail only (see [decisions](../../docs/decisions.md)); the one exception is local mail analysis (`LocalAi/LocalMailAnalysisService.cs`), which reads every stored MIME once and again after a model pack change or a wipe.
- **Paths come from `IApplicationConfiguration`.** The database and EML files live under `ApplicationDataFolderPath`; resolve them with `MainDatabasePaths` and `MimeFileService.GetMimeMessagePath()`. The host fills the configuration before it resolves any service.

## Always

- Derive a database service from `BaseDatabaseService`, pass it `IDatabaseService` and `IMessenger`, and send UI messages with `ReportUIChange<TMessage>()`.
- Take dependencies through the constructor, including `IMessenger`, and hold no `static` mutable state. `WINOMSG002` fails the build on a static field that is not `readonly` or `const`, a static auto-property with a setter, and a static that holds a service; a lock or lookup table keyed by a file or a constant stays `static readonly`. `WINOMSG001` fails the build on `WeakReferenceMessenger.Default`; the one allowed use is the registration line in `ServicesContainerSetup.cs`, which the apps need because their views use the global instance.
- Register the service in `RegisterSharedServices` (`ServicesContainerSetup.cs`). A portable implementation of an operating-system contract that `Wino.Hosting`, macOS, iOS and Android all use is registered in `AddPortablePlatformServices` (`Platform/PortablePlatformRegistration.cs`) instead, so the four hosts cannot drift apart. A class that implements several interfaces is registered once, and each interface forwards to that instance.
- Log errors with `IWinoLogger`, and wrap async external operations in try/catch.
- The contracts and models that need MimeKit or MailKit (`IMailService`, `IMimeFileService`, `IMailUnsubscribeReader`, the synchronizer contracts and others) live in `Interfaces/`, `Models/` and `Extensions/`, in the `Wino.Services.*` namespaces. A new MIME-typed contract goes there too.
- Keep JSON source-generated. Reflection-based serialization fails the Windows Release gate.

## Running a change

A storage service runs against a real database in a scratch folder. This script creates the full schema there; it ran in 4 seconds on a warm build:

```csharp
#:project D:/Wino-Mail/src/Wino.Services/Wino.Services.csproj
#:property TargetFramework=net11.0
using Wino.Core.Domain.Entities.Shared;
using Wino.Services;

var root = args[0];   // an empty folder in your scratchpad
var configuration = new ApplicationConfiguration
{
    ApplicationDataFolderPath = root,
    PublisherSharedFolderPath = root,
    ApplicationTempFolderPath = Path.Combine(root, "temp"),
};

var database = new DatabaseService(configuration);
await database.InitializeAsync();

Console.WriteLine("schema version: " + await database.Connection.ExecuteScalarAsync<int>("PRAGMA user_version"));
Console.WriteLine("accounts: " + await database.Connection.Table<MailAccount>().CountAsync());
```

Construct the service you changed on top of `database` with its real dependencies, call it, and print what it stored. How to run a script, and the rules for it, are under "Running backend code without an app" in the [root guidance](../../AGENTS.md).

## Performance

- SQLite accepts a limited number of variables per statement. Split an `IN` list with `SqliteVariableLimit.Batch()`; the cap is 400 per query.
- The client log rolls daily and keeps three files. Log volume is a cost for every user who sends a log.
- `ThrottledLog` writes the first occurrence at once and then a count per window. It tracks at most 512 keys.
