# Wino.AI implementation plan

Owner decisions of 9 Dec 2026. This plan is for the agent that implements Wino.AI: a local, CPU-only small-model
layer that Wino Mail and Tuval share. Read it in full before you start. Where it names a file, verify the file
still exists; the code moves.

Read first, in this order: `AGENTS.md` (root), `docs/decisions.md`, `src/Wino.Services/AGENTS.md`,
`src/Wino.Mail.ViewModels/AGENTS.md`, `src/Wino.Mail.WinUI/AGENTS.md`, `src/Wino.Mail.Rendering/AGENTS.md`,
`controls/AGENTS.md`, `docs/harness/development-windows.md`, and in the Tuval repository `D:\Wino-Tuval\AGENTS.md`
and `docs/architecture.md`.

## 1. Owner decisions (binding)

| # | Decision |
| --- | --- |
| D1 | A new repository and package family **Wino.AI** (namespaces `Wino.AI.*`). Do not confuse it with the existing `D:\Wino-Mail-AI` repository (`Wino.Mail.AI.*`, the server-side intelligence packages); nothing goes there. |
| D2 | **Local only.** No server calls for inference. Generative features (draft, summarize, translate, OS models such as Phi Silica or Apple Foundation Models) are deferred: no code, no contracts beyond what this plan lists. |
| D3 | **No consent dialog.** One switch in Settings > General: **AI Features**, description "Wino's own small language model ran on your machine to provide better user experience across the app", ToggleSwitch, **default on**. When the platform or ONNX Runtime is unsupported or fails, the card shows an InfoBar in its header. Since 26 Dec 2026 the switch is "Wino AI features" on Settings > General > On-Device AI (see `docs/decisions.md`). |
| D4 | **Pro only.** The local AI features and **Magika** (attachment content-type checks) are Pro features. On `main` an entitlement seam returns true for everyone. When `feature/business-plan` merges, the seam maps to `IWinoBillingService.HasProAsync()`, which exists on that branch only. |
| D5 | **Models are split by task**, each loaded on demand: `entities`, `search`, `category`, plus `magika`. The app picks a model through a profile, never by file name. |
| D6 | Each text model is **one character-level multilingual model** covering **en, tr, de, ru, es, fr, it**. No per-language models. More languages come later through more data. |
| D7 | **Tuval's DateFinder is removed completely** and never maintained again. Kept: highlight ranges and underline painting, `DetectedDate`, hit-testing, `ContextTargetKind.Date`, and Wino's date menus. Dates come from the host's analyzer. **No rules fallback**: without the model, no dates are found. |
| D8 | Smart text controls live in each app's `controls/` folder, never in the Wino.AI repository. |
| D9 | Platform order: **Windows, then macOS, then Linux.** iOS and Android get no new UI now; Android is not shipped anywhere. |
| D10 | Memory is critical: lazy load, idle unload, at most two models loaded, low-footprint ONNX settings, unload under memory pressure. |
| D11 | Search query understanding is wanted if the dataset makes it practical. It conflicts with "no AI inference" in `docs/advanced-search-decisions.md`; build it last and ask the owner to update that decision first. |

Record D1-D10 in `docs/decisions.md` in the first Wino commit that acts on them (one entry, "Local AI (9 Dec 2026)").

## 2. Architecture

```
D:\Wino-AI  (new private repository, packages on nuget.winomail.app, one version for all)
├─ src/Wino.AI.Abstractions   contracts only; no ONNX, no dependencies beyond the BCL
├─ src/Wino.AI                runtime host, model catalog, tokenizer, decoders, resolvers, Magika
├─ tools/wai                  console tool: run a model on text, evaluate a split, print memory
├─ training/                  Python: tokenizer build, training, export, quantize, eval
├─ scripts/                   publish-models.sh (R2), sign-manifest
└─ docs/                      contracts, model card per model, conventions (copied from the dataset)

D:\Wino-Tuval
├─ references Wino.AI.Abstractions only (a NuGet PackageReference, like any other dependency)
├─ reader: InsightsPass asks an injected ITextAnalyzer (profile Read) instead of DateFinder
└─ composer: an annotator hook beside spelling (debounced, off the owner thread) → underline marks + hit-test

D:\Wino-Mail
├─ Wino.Core.Domain      ILocalAiAvailability, ILocalAiEntitlement, IsLocalAiEnabled preference, models of results
├─ Wino.Services         LocalAiService; ContentTypeDetectionService moves to Wino.AI's classifier; Wino.Core.ML removed
├─ Wino.Mail.ViewModels  To Do quick add, calendar quick event, composer hints and missing-attachment check, reader dates
├─ Wino.Mail.Rendering   passes the analyzer to Tuval's reader and composer sessions
└─ controls/Wino.Mail.Controls.WinUI  WinoSmartTextBox (later AppKit and GTK twins)
```

Dependency rules:

- `Wino.AI.Abstractions` depends on nothing. Tuval and every Wino shared project may reference it.
- `Wino.AI` references `Microsoft.ML.OnnxRuntime.Managed` (managed API only) and no native package. The **apps**
  reference the native `Microsoft.ML.OnnxRuntime` package where it is supported, through `build/` props. At run
  time `Wino.AI` probes the native library and reports `Unsupported` when it cannot load. This replaces the
  platform conditions in today's `src/Wino.Core.ML/Wino.Core.ML.csproj`.
- The Visual C++ runtime DLLs that `src/Wino.Core.ML/NativeRuntime/` ships for Windows stay in Wino (move them to
  `build/NativeRuntime/` with a `build/Wino.AI.Windows.props`). The version check in `OnnxNativeRuntimeSupport.cs`
  moves into `Wino.AI` as part of the probe. Keep its rule: refuse to load ONNX when the loader would pick a VC++
  runtime older than 14.40, because that crashes the process natively.
- Only `Wino.Services` and the heads reference `Wino.AI`. ViewModels see only `Wino.AI.Abstractions` types or
  Wino domain types.

## 3. Wino.AI contracts (`Wino.AI.Abstractions`)

Keep names; adjust shapes only when implementation proves a need, and update `docs/contracts.md` in the repo.
All collections that cross the contract are concrete types (`List<T>`, arrays) or read-only interfaces backed by
concrete types (Wino's `WINOAOT001` rule applies to consumers).

```csharp
namespace Wino.AI;

public enum AnalyzerProfile : byte { QuickAdd, Compose, Read, Search, Categorize }

public enum EntityKind : byte
{
    Date, Time, DateRange, TimeRange, Duration, Recurrence, Location, Person, Priority, Amount, Code
}

public enum TextIntent : byte { None, Task, Event, Reminder }

public enum TextSignal : byte { AttachmentMention, MeetingRequest, Question, Commitment, Deadline, CodeMessage }

public enum PartOfDay : byte { Morning, Noon, Afternoon, Evening, Night }

public enum DateModifier : byte { None, By, Before, After, Until, From }

public enum CodeKind : byte { Otp, Tracking, Flight, Order }

public sealed record AnalysisContext(
    DateTime ReferenceLocal,          // "now" for typing, the message's sent time for reading
    string TimeZoneId,                // IANA or Windows id; resolvers use TimeZoneInfo
    bool Uses24HourClock,
    DayOfWeek FirstDayOfWeek,
    IReadOnlyList<string> PreferredLanguages); // UI language first; hints only, the model is multilingual

public sealed record TextAnalysisRequest(string Text, AnalyzerProfile Profile, AnalysisContext Context);

public abstract record EntityValue;
public sealed record DateValue(DateOnly Date, DateModifier Modifier, bool YearInferred, bool Ambiguous) : EntityValue;
public sealed record TimeValue(TimeOnly? Time, PartOfDay? Part, bool AmPmInferred) : EntityValue;
public sealed record DateRangeValue(DateOnly Start, DateOnly End) : EntityValue;
public sealed record TimeRangeValue(TimeOnly Start, TimeOnly End) : EntityValue;
public sealed record DurationValue(TimeSpan Duration) : EntityValue;
public sealed record RecurrenceValue(string RRule) : EntityValue;           // RFC 5545
public sealed record AmountValue(decimal Amount, string Currency) : EntityValue; // ISO 4217
public sealed record CodeValue(CodeKind Kind, string Code) : EntityValue;

// Start/End are UTF-16 offsets into the request text, End exclusive.
public sealed record TextEntity(int Start, int End, EntityKind Kind, string Text, string? Normalized,
    float Confidence, EntityValue? Value);

public sealed record TextAnalysis(
    IReadOnlyList<TextEntity> Entities,
    TextIntent Intent,                 // QuickAdd only; None elsewhere
    IReadOnlyList<TextSignal> Signals, // Compose and Read only
    string? CleanTitle,                // QuickAdd only: text without temporal, priority and recurrence spans
    string ModelVersion)               // empty when no model ran
{
    public static TextAnalysis Empty { get; } = new([], TextIntent.None, [], null, string.Empty);
}

public interface ITextAnalyzer
{
    // Never throws on content. Returns TextAnalysis.Empty when unavailable or cancelled by a newer request.
    ValueTask<TextAnalysis> AnalyzeAsync(TextAnalysisRequest request, CancellationToken cancellationToken = default);
}

public sealed record SearchFilter(
    List<string> From, List<string> To, List<string> Subject, List<string> Keywords,
    bool? HasAttachment, List<string> AttachmentTypes, DateOnly? After, DateOnly? Before,
    string? Folder, bool? Unread, bool? Flagged, int? SizeGreaterThanKb);

public sealed record SearchAnalysis(IReadOnlyList<TextEntity> Spans, SearchFilter Filter, float Confidence, string ModelVersion);

public interface ISearchQueryAnalyzer
{
    ValueTask<SearchAnalysis?> AnalyzeAsync(string query, AnalysisContext context, CancellationToken cancellationToken = default);
}

public enum MailCategory : byte { Personal, Work, Newsletter, Promotion, Transactional, Notification, Security }

public interface IMailCategoryClassifier
{
    ValueTask<IReadOnlyList<(MailCategory Category, float Confidence)>> ClassifyAsync(
        IReadOnlyList<(string Subject, string Body)> messages, CancellationToken cancellationToken = default);
}

// Magika, moved from Wino.Core.ML; same result shape as today's ContentTypeClassificationResult.
public interface IContentTypeClassifier
{
    ValueTask<ContentTypeClassification> ClassifyAsync(Stream content, CancellationToken cancellationToken = default);
}

public enum AiRuntimeState : byte { NotLoaded, Ready, Unsupported, Failed }
public enum AiModelState : byte { NotDownloaded, Downloading, Ready, Failed }

public interface IAiRuntime
{
    AiRuntimeState State { get; }
    string? StateReason { get; }                 // for logs, never shown verbatim
    AiModelState GetModelState(string modelId);
    event EventHandler? StateChanged;
    ValueTask TrimAsync();                       // unload every idle session (memory pressure, switch turned off)
}
```

Model ids: `entities`, `search`, `category`, `magika`. Profiles map to models inside `Wino.AI`:
QuickAdd, Compose and Read → `entities`; Search → `search`; Categorize → `category`.

## 4. Wino.AI runtime (`Wino.AI`)

### 4.1 Host and sessions

- One `OrtEnv` per process, created on first use. Nothing loads at app start.
- One `InferenceSession` per model, created on first request for that model.
- `SessionOptions`: `EnableCpuMemArena = false`, `EnableMemoryPattern = false`, `IntraOpNumThreads = 1`,
  `InterOpNumThreads = 1`, `ExecutionMode = ORT_SEQUENTIAL`, `GraphOptimizationLevel = ORT_ENABLE_ALL`.
  Load from the file path, not from a byte array (no second copy of the weights in managed memory).
- At most **two** sessions loaded; the least recently used is disposed when a third is needed.
- A session idle for **90 seconds** is disposed. `category` is disposed right after its batch.
- One inference at a time per session (a `SemaphoreSlim`). Callers pass a cancellation token; a newer request
  from the same caller cancels the older one before it runs.
- `TrimAsync()` disposes every session that is not running. Hosts call it on memory pressure and when the switch
  is turned off.
- Report the process working set before and after each load and unload to the host logger at Debug level
  (transition lines only, no per-request lines; see the logging rules in `src/Wino.Services/AGENTS.md`).

### 4.2 Native runtime probe

`AiRuntimeState` starts `NotLoaded`. On first use, probe:

1. The RID is one Wino supports for ONNX: win-x64, win-arm64, osx-arm64, linux-x64. Anything else → `Unsupported`.
2. On Windows, the VC++ runtime check moved from `OnnxNativeRuntimeSupport.cs`.
3. `NativeLibrary.TryLoad` of the ONNX Runtime library, then creating `OrtEnv`. Any failure → `Failed`, and
   the native exception message goes to `StateReason`.

Never retry a failed probe within the same process.

### 4.3 Model catalog and download

- Text models (`entities`, `search`, `category`) are downloaded on demand. **Magika stays bundled** in the
  `Wino.AI` package as content (today's `src/Wino.Core.ML/Models/Magika/standard_v3_3`, with its LICENSE and
  THIRD-PARTY-NOTICES), so attachment checks work offline.
- Manifest: `https://download.winomail.app/ai/manifest.json` plus `manifest.json.sig`. The signature is ECDSA P-256 /
  SHA-256 over the manifest bytes. The public key is a constant in `Wino.AI`. The private key is the owner's and
  never enters any repository, log or reply.
- Manifest entry per model: `id`, `version`, `minRuntimeVersion` (the Wino.AI package version that can run it),
  `languages`, `files` (name, size, sha256), `url` prefix.
- Storage: `<app data>/Models/<id>/<version>/`. The host passes the folder in `WinoAiOptions`. Write to `*.part`,
  check SHA-256, then move into place atomically. Keep only the newest ready version of each model.
- A model is downloaded the first time its profile is requested while the feature is available. The request that
  triggered it returns `Empty`; later requests use the model once it is ready.
- On failure, the model state becomes `Failed`. It is tried again on a later request, at most once an hour per
  process. There is no background retry loop.
- The manifest is fetched at most once a day and when a model is first needed. A newer compatible version is
  downloaded in the background and swapped in at the next load.
- `HttpClient` comes from the host (`WinoAiOptions.HttpClient`). Stop downloading below 500 MB free disk space.

### 4.4 Model files and I/O contract

Each model folder holds `model.onnx` (int8), `vocab.json`, `labels.json` and `model.json`. The training pipeline
(section 6) writes them.

- `vocab.json`: map from a UTF-16 code unit (as a string of one char) to an id. Id 0 = PAD, 1 = UNK, 2 = BOS, 3 = EOS.
  The tokenizer maps text char by char with **no normalization that changes length**. Lowercasing a char is
  allowed when it stays one UTF-16 unit, so offsets stay 1:1 with the request text.
- Inputs: `input_ids` int64 [B, T] and `attention_mask` int64 [B, T]. T is at most `max_len` from `model.json`
  (256 for entities and search, 512 for category).
- `entities` outputs: `span_logits` [B, T, L] (BIO over the 11 entity kinds), `noise_logits` [B, T, 1] (char is
  typo noise inside a span), `intent_logits` [B, 4], `signal_logits` [B, 6] (sigmoid).
- `search` outputs: `span_logits` [B, T, L] over the search span kinds (see section 6.1).
- `category` outputs: `category_logits` [B, 7].
- `labels.json`: label names in output order, plus a per-label confidence threshold.

### 4.5 Decoding

- BIO argmax per char → spans. A span's confidence is the mean probability of its chars. Drop spans below the
  label threshold.
- Long text (reader bodies) is cut at block breaks (`\n`, `\r`, `\t`, U+2029, U+FFFC; the same blocks as Tuval's
  flat text) and then into windows of `max_len` with 32 chars of overlap. Spans in an overlap are merged, keeping
  the higher confidence. Cap one call at 64 KB of text and 200 entities.
- `Normalized` = the span text with the chars the noise head marked removed. When nothing was removed it is null.

### 4.6 Resolvers (deterministic C#)

- One resolver engine plus one data file per language (`Resources/<lang>.json`), built from the dataset's
  `resources/<lang>/` lexicons: month and day names with inflections and abbreviations, relative day words,
  part-of-day words, number words, duration units, recurrence phrases, prepositions and suffix rules.
- Input: kind, `Normalized ?? Text`, `AnalysisContext`. Output: an `EntityValue`, or null when the text cannot be
  resolved. A null value keeps the span but no action uses it.
- Resolution rules are exactly the dataset's `conventions.md`. Copy it into `docs/conventions.md` in the repo; it is
  the specification.
- Lexicon lookups allow edit distance 1 for words of 4 or more letters ("tomorow", "Freitg"), and accept missing
  diacritics.
- `CleanTitle` for QuickAdd removes Date, Time, DateRange, TimeRange, Duration, Recurrence and Priority spans, then
  tidies spaces and dangling punctuation. Location and Person stay.
- Language for a span: try the context's preferred languages first, then the others. The first language whose
  lexicon resolves the span wins.

### 4.7 Checks

There are no test projects in any Wino repository. Checks are runs of real code:

- `tools/wai run --model entities --text "Lunch at Restaurant tomorrow 8 PM" --ref 2026-12-09T14:30 --tz Europe/Istanbul`
  prints the spans, values, intent and title.
- `tools/wai eval --model entities --split <dataset>/data/<lang>/quickadd.test.jsonl` prints span precision,
  recall and F1 per kind, and value accuracy (resolver output equal to the dataset's `value`).
- `tools/wai eval --resolver --split ...` checks only the resolvers against gold spans. This is the resolver's
  acceptance check.
- `tools/wai mem` loads each model in turn and prints the working set before, after load, after 100 requests, and
  after unload.
- AOT: `dotnet publish tools/wai -r win-x64 -p:PublishAot=true` must build with zero trim or AOT warnings.

## 5. Tuval changes (`D:\Wino-Tuval`)

Follow Tuval's `AGENTS.md`: workstream ownership, contract files under `docs/contracts/`, the gate
(`wr focus --quick`), no tests, Native AOT, never throw on content, commits named `WS-xx: ...`. Contract changes
go through Tuval's contract process; name the workstream that owns insights (WS-70) and the composer
(WS-32 spelling) in the commit subjects.

### 5.1 Remove DateFinder

Delete:

- `src/Wino.Tuval.Extraction/Dates/` (CulturePatterns, DateScanner, PatternMatcher, PatternText).
- `src/Wino.Tuval.Extraction/Contracts/Dates.cs` (DateFinder, DateMatch).
- `MailExtractOptions.DateLanguages` and `MaxDates`, `MailExtract.Dates`, and `MessageReader.FindDates` with its
  `s_finders` cache (`src/Wino.Tuval.Extraction.Mime`).
- `ReaderOptions.Languages`; keep `ReaderOptions.TimeProvider` only if something else reads it.
- The date parts of `tools/wr` (`Dump/InsightsDump.cs`, `Metrics/ScoreboardVerb.cs`, `Render/SessionFeatures.cs`,
  `Render/OwnerSteps.cs`) and any date fixtures under `data/`.

Keep `InsightKinds.Dates`, `DetectedDate`, `MailInsights.Dates`, `HighlightRanges`, `HighlightStyle.Underline`,
hit-testing (`HitTest(...).Date`) and `ContextTargetKind.Date`.

### 5.2 Reader analyzer

- `ReaderOptions.TextAnalyzer` (`Wino.AI.ITextAnalyzer?`) and `ReaderOptions.AnalysisContext` (or a factory that
  takes the message's sent time).
- `InsightsPass` with `InsightKinds.Dates`: build the flat text as today. Call the analyzer with profile `Read`
  on the pass's worker thread; this needs a synchronous wait or an async pass, so pick whichever fits the pass
  design and say why in the contract. Keep entities of kind Date, Time, DateRange and TimeRange, and map them to
  `DetectedDate`.
- Extend `DetectedDate` to carry what the reader needs: `(TextRange Range, string Text, EntityKind Kind,
  EntityValue? Value, float Confidence)`. Drop `Culture` and `HasYear`; the value carries `YearInferred`.
- With no analyzer, or when it returns empty, `Dates` is empty and `LimitsHit` is unchanged.
- Keep `MaxDates` (500) and `MaxDateText` (4 MB) as limits on what is passed in.

### 5.3 Composer annotator

- New contract beside spelling: `MailComposerSession.TextAnalyzer` (`ITextAnalyzer?`) and
  `MailComposerSession.AnalysisContextProvider` (`Func<AnalysisContext>?`).
- Timing copies spelling (`Contracts/Composer.Spelling.cs`): blocks that changed are analyzed after a pause in
  typing (400 ms; spelling uses 200), their text is taken on the owner thread, the analyzer runs on a pool thread,
  and the marks are applied back on the owner context.
- Only the user's own content: the compose root without islands (quoted original) and without the signature
  block, the same scope as `DraftChecker`.
- Marks: Date, Time, DateRange and TimeRange entities become underline marks in the frame's marks overlay, in their
  own list beside the spelling marks. They follow edits as tracked ranges.
- Hit-testing reports the entity (`HitTest(...).Entity`), and right click adds a `ContextTargetKind.Entity` target
  that the host turns into menu items, as with spelling suggestions.
- `MailComposerSession.AnalyzeOwnTextAsync()` returns the whole analysis of the user's own content (for the
  missing-attachment check at send time). It never runs on the owner thread.
- `MailComposerSession.EntitiesChanged` event (owner thread) with the current list, for hosts that show a chip.

### 5.4 Release

- Pack all packages (`dotnet pack packaging/<Platform> -c Release`), publish the new version to nuget.winomail.app
  with `scripts/publish-packages.ps1` (see Wino's "Dependencies" rules).
- **Wino bumps the renderer package versions (`WinoTuvalVersion` and the others in `Directory.Packages.props`) to this release only in the same change that brings in Wino.AI with a ready
  `entities` model.** Otherwise the reader loses its dates in between.

## 6. Training pipeline (`D:\Wino-AI\training`)

The dataset is generated by another agent (the prompt is with the owner). Its layout is
`dataset/data/<lang>/<task>.<train|dev|test>.jsonl`, plus `resources/`, `conventions.md` and `stats.json`.
Offsets in the dataset are Python code points. Convert them to UTF-16 offsets when building labels; they differ
only for characters outside the Basic Multilingual Plane.

### 6.1 Tasks to models

| Model | Dataset tasks | Heads |
| --- | --- | --- |
| entities | quickadd (A), email (B) | spans (BIO over 11 kinds), noise, intent (A rows), signals (B rows) |
| search | search (D) | spans over Q_FROM, Q_TO, Q_SUBJECT, Q_KEYWORD, Q_HAS_ATTACHMENT, Q_ATTACHMENT_TYPE, Q_DATE, Q_FOLDER, Q_UNREAD, Q_FLAGGED, Q_SIZE; the filter comes from spans plus resolvers |
| category | category (C) | category over subject + "\n" + body |

Heads without labels in a row are masked out of that row's loss.

### 6.2 Labels

- Spans → per-char BIO labels on the noisy text.
- Noise labels: align `normalized` with the span `text` (character diff). Chars present in the text but not in
  the normalized form are noise=1. Substitutions are noise=0; the resolvers' fuzzy lookup handles those.

### 6.3 Model

- Char embedding (vocabulary from the training texts of all 7 languages, chars seen at least 20 times, the rest UNK)
  → 4 to 6 Transformer encoder layers, hidden 256, 4 heads, learned positions up to `max_len`. Total size:
  `entities` about 4 to 8 MB int8, the others smaller.
- Optional speed path: start with 2 convolution layers before the Transformer if quality allows a smaller encoder.
- PyTorch, mixed precision on the RTX 5060 Ti (16 GB). Batch size by memory. Early stopping on dev span F1.

### 6.4 Export

- `torch.onnx.export` with the I/O names in section 4.4, opset 17, dynamic axes for batch and sequence.
- Dynamic int8 quantization with `onnxruntime.quantization`. Compare fp32 and int8 on dev; int8 may lose at most
  1 point of span F1.
- Write `vocab.json`, `labels.json` (with thresholds tuned on dev for 0.9 precision) and `model.json` (id,
  version, max_len, languages, training data version, vocabulary hash).
- Check with `tools/wai eval` (the C# runtime) that the exported model gives the same spans as PyTorch on 1,000
  dev rows.

### 6.5 Acceptance per language (test split, hand-checked rows)

- `entities`: span F1 at least 0.92 on Date, Time and Duration and 0.85 on the other kinds. Value accuracy at least
  0.95 on temporal spans. Hard negatives: no more than 2% of them get a span.
- `search`: exact filter match at least 0.85.
- `category`: macro F1 at least 0.85.
- Latency on a mid-range laptop CPU: under 5 ms per 120-char input for `entities`.

Report the numbers per language. A model below target is not published; report which language and kind failed.

### 6.6 Publishing models

`scripts/publish-models.sh` uploads a model folder to R2 bucket `wino-downloads` under `ai/<id>/<version>/`, then
updates and signs `ai/manifest.json`. Use the same SigV4-over-curl method as
`D:\Wino-Mail\scripts\release\linux\publish-linux-release.sh`, with credentials `WINO_R2_ACCOUNT_ID`,
`WINO_R2_ACCESS_KEY_ID` and `WINO_R2_SECRET_ACCESS_KEY`, and add a `--dry-run` option. Signing reads the
private key from a path the owner passes. Uploading is outward-facing: ask the owner before the first real upload.

## 7. Wino changes (`D:\Wino-Mail`)

Work on a branch. First run `gh issue list --search "AI features" --state all` and similar searches, and ask the
owner to confirm a matching issue. Name the branch after it (`feature/<N>-wino-ai`), or `feature/wino-ai` when
there is confirmedly none.

### 7.1 Replace Wino.Core.ML

- Remove `src/Wino.Core.ML` and its entries in `WinoMail.slnx`, `WinoMail.MacOS.slnx`, `WinoMail.Linux.slnx`,
  `WinoMail.iOS.slnx`, `WinoMail.Android.slnx`, `build/Wino.Android.targets` and the comments and targets in
  `src/Wino.Mail.iOS/Wino.Mail.iOS.csproj` that name it (the `Models/` bundling target must now bundle Wino.AI's
  Magika content).
- Add `Wino.AI.Abstractions` and `Wino.AI` to `Directory.Packages.props`, and reference them from `Wino.Services`.
- Native ONNX Runtime: keep the `Microsoft.ML.OnnxRuntime` package reference in the heads that ship it (Windows,
  macOS arm64, Linux x64, and iOS as today). Add `build/Wino.AI.Windows.props` for the VC++ runtime DLLs.
- `ContentTypeDetectionService` (`src/Wino.Services/ContentTypeDetectionService.cs`): depend on
  `IContentTypeClassifier` and `ILocalAiAvailability`. When the feature is not available, return
  `ContentTypeDetectionResult.Unavailable` without logging each time (keep `ReportUnavailabilityOnce`). Callers
  (`AttachmentFileService`) already handle `Unavailable`; check that no warning or badge appears in that case.
- `ServicesContainerSetup`: register Wino.AI through one `services.AddWinoAi(options)` extension that `Wino.AI`
  provides. Options: model folder (app data `Models`), `HttpClient`, logger adapter, manifest URL.
- `Wino.Hosting`: register the same, and check `src/Wino.Hosting/AGENTS.md` for contracts a host must supply.

### 7.2 Availability, entitlement and the switch

- `Wino.Core.Domain`:
  - `IPreferencesService.IsLocalAiEnabled` (default true), implemented in `PreferencesService` like
    `IsVoiceControlEnabled`.
  - `ILocalAiEntitlement` with `ValueTask<bool> IsEntitledAsync(CancellationToken)`. On main it is implemented by
    `AllUsersLocalAiEntitlement` (always true). The business branch replaces it with `HasProAsync()` at merge;
    leave a one-line comment at the registration that says so, because it is an uncommon decision.
  - `ILocalAiAvailability`: `LocalAiState State` (`Available`, `TurnedOff`, `NotEntitled`, `Unsupported`,
    `RuntimeFailed`), `event StateChanged`, `bool IsAvailable`. Model download state is not part of it; a missing
    model only means empty results.
  - `IPlatformCapabilities.LocalAi` (default false; true on Windows, macOS and Linux heads). Apple Silicon only on
    the Mac: report false on osx-x64.
- `Wino.Services`: `LocalAiAvailability` combines the preference, the entitlement, the capability and
  `IAiRuntime.State`. `LocalAiService : ILocalAiService` wraps `ITextAnalyzer`, `ISearchQueryAnalyzer` and
  `IMailCategoryClassifier`, returns empty results when unavailable, and builds `AnalysisContext` from Wino's
  preferences (24-hour clock, first day of week, time zone, UI language). Turning the switch off calls
  `IAiRuntime.TrimAsync()`.
- Settings > General (`AppPreferencesPage`, `AppPreferencesPageViewModel`):
  - A `SettingsCard` titled **AI Features** with the owner's description and a ToggleSwitch bound to
    `IsLocalAiEnabled`.
  - An `InfoBar` in the card's header area. Severity Warning for `Unsupported` ("AI Features aren't supported on
    this device.") and Error for `RuntimeFailed` ("AI Features couldn't start on this device."). When either
    shows, the ToggleSwitch is disabled.
  - Hidden when `IPlatformCapabilities.LocalAi` is false and the head has no General page.
  - Add the strings to `src/Wino.Core.Domain/Translations/en_US/resources.json` only
    (`SettingsAppPreferences_AiFeatures_Title`, `_Description`, `_Unsupported`, `_Failed`), and add "ai" and
    "artificial intelligence" to `SettingsSearch_General_Keywords`.
- Memory pressure: Windows `MemoryManager.AppMemoryUsageIncreased` (when usage level is High or OverLimit) calls
  `IAiRuntime.TrimAsync()`. macOS (a dispatch memory-pressure source) and Linux (the GLib memory monitor) do the
  same in their phases.

### 7.3 WinoSmartTextBox (`controls/Wino.Mail.Controls.WinUI`)

- A `TextBox` subclass or templated control with:
  - `Profile` (AnalyzerProfile)
  - `Analyzer` (`ILocalAiService` or a delegate the page sets)
  - `ContextProvider`
  - `DebounceMilliseconds` (250)
  - read-only `Analysis`
  - an `AnalysisChanged` event
  - `DismissedKinds`, plus `Dismiss(TextEntity)`
- After a pause in typing it analyzes the whole text. A newer keystroke cancels the running request.
- It shows recognized values as chips in a row under the text (for example "Tomorrow · 20:00", "Every Monday",
  "!!"). Each chip has a dismiss button; a dismissed chip stays dismissed for that text session.
- Underline inside the box: use `TextBox.TextHighlighters` if the Windows App SDK version in
  `Directory.Packages.props` (2.6.5) supports it on `TextBox`. If not, chips only. Do not switch to RichEditBox.
- The control decides nothing. The ViewModel reads `Analysis` and decides what to fill.
- Add it to the controls playground (`controls/Wino.Mail.Controls.Playground.WinUI`) with a stub analyzer that
  calls the real `LocalAiService`, following `controls/AGENTS.md`.
- Accessibility: chips are buttons with automation names ("Due tomorrow at 20:00, remove"). The text box
  announces "2 details recognized" through a live region when the count changes.

### 7.4 Features (Windows first)

1. **To Do quick add** (`ToDoPageViewModel.AddTaskCommand`, `Views/ToDo/ToDoPage.xaml` quick add box):
   - Replace the box with `WinoSmartTextBox` (profile QuickAdd).
   - On add: title = `CleanTitle` (fall back to the raw text when empty); due date and time from the first Date
     and Time; reminder from Time; recurrence from Recurrence; importance from Priority.
   - Fill only fields the selected list's provider supports. Check each provider's task model (Microsoft To Do,
     Google Tasks, CalDAV VTODO) in code; for example, Google Tasks has no due time. Never send a field the
     provider drops.
   - The "My Day" placeholder behaviour stays.
2. **Calendar quick event** (`CalendarPageViewModel` quick event flyout):
   - The title box becomes `WinoSmartTextBox`.
   - Date, Time, TimeRange and Duration fill `SelectedQuickEventDate`, start and end times; Location fills
     location; `CleanTitle` is the title.
   - Values the user already changed by hand are not overwritten.
3. **Composer date hints** (Windows composer host in `Wino.Mail.Rendering` and `Views/Mail/Compose*`):
   - Set Tuval's `MailComposerSession.TextAnalyzer` when available.
   - Right click or tap on an underlined date opens *Add to calendar* (prefilled event compose) and *Create task*,
     reusing the reader's commands (`AddDateToCalendarCommand`, `CreateTaskForDateCommand` in
     `MailRenderingPageViewModel`; move them to a shared helper if both pages need them).
4. **Missing attachment check** (`ComposePageViewModel.DraftChecks.cs`, `IComposeDraftChecks.cs`):
   - Add `ComposeDraftCheckKind.MissingAttachment`. At send, when the draft has no attachments and the user's own
     text has the `AttachmentMention` signal, report it with the issue action "Attach files" (opens the picker)
     and "Send anyway".
   - It runs only when the feature is available and `IsDraftCheckEnabled` is on.
   - Inline images do not count as attachments for this check.
5. **Reader dates** (`EngineMailMessageReader.Insights.cs`, `MailInsights.cs`, `MailRenderingPage.Insights.cs`
   and the Mac, Linux, iOS and Android context menus):
   - Pass the analyzer and a context with the message's sent time as reference.
   - Remove `DateLanguages`.
   - Extend `MailDetectedDate` with the time range and part of day, and update `FormatDetectedDate` and
     *Add to calendar* to use a time or range when present.
6. **One-time codes in notifications** (`src/Wino.Mail.WinUI/Services/NotificationBuilder.cs`):
   - For a new-mail toast, analyze subject + preview with profile Read. When a `Code` entity of kind `Otp` has
     confidence of at least 0.9, add a *Copy code* button that copies the code without opening the app.
   - Find out whether toasts are built in-app or in `Wino.NotificationHost`. If in the host process, do not load
     ONNX there; analyze in the app before the toast is raised, or skip the feature and report why.
7. **Search query understanding** (last, after the owner updates `docs/advanced-search-decisions.md`):
   - In `src/Wino.Mail.Search/Querying/QueryParser.cs`, when `ISearchQueryAnalyzer` returns a filter with
     confidence of at least 0.8, merge it into `ParsedQuery`. Filters the user typed in Wino's own syntax win.
   - Show the recognized filters as removable chips in the search box (`WinoSmartTextBox`, profile Search).
8. **Mail category**: build and publish the model and the `IMailCategoryClassifier`; no UI. The owner decides the
   UI later.

### 7.5 Other heads

- Shared code compiles on all five heads. The macOS, iOS, Android and Linux Debug builds run on the Mac and in
  WSL/VM per `AGENTS.md`, or are handed off.
- **macOS phase:**
  - `WinoSmartTextField` in `controls/Wino.Mail.Controls.AppKit`, the Settings > General card, To Do and calendar
    quick add, composer hints and the reader dates.
  - Memory pressure through a dispatch source.
  - `IPlatformCapabilities.LocalAi` true on arm64 only.
- **Linux phase:**
  - `WinoSmartEntry` in `controls/Wino.Mail.Controls.Linux` and the same features.
  - ONNX Runtime native packaging in the .deb, Arch and RPM packages (see `docs/releases-linux.md`).
- **iOS and Android:** no new UI. Magika keeps working on iOS through Wino.AI under the same availability rules.
  Android reports `LocalAi` false.

### 7.6 Docs in the same commits

- `docs/decisions.md`: the Local AI entry (D1-D10).
- `docs/feature-map.md`: rows for AI Features, To Do quick add, calendar quick event, composer date hints,
  missing attachment check, reader dates (now model-based), code copy in notifications; mark attachment content
  checks as Pro.
- `docs/feature-guide.md`: where each lives, its labels, that it needs Pro and AI Features, and its code.
- `AGENTS.md` (root): replace `Wino.Core.ML` in the shared backend list with the Wino.AI packages, with a short
  paragraph like the Tuval one (repository, packages, version property).
- Tuval: `docs/contracts/` for the reader analyzer and composer annotator; `docs/architecture.md` project table
  for the new package reference (`wr deps` enforces it).

### 7.7 Local mail analysis (11 Dec 2026)

Every stored MIME is analysed once; see "Local mail analysis" in [decisions](decisions.md) and "Local store" in
[mail intelligence](mail-intelligence.md).

- **Wino.AI API (0.1.0-preview.7):** `IMailAnalyzer.AnalyzeAsync(IReadOnlyList<MailAnalysisInput>, bool unloadWhenDone)`
  returns `MailAnalysis(Labels, Insights)` per message from one model pass per window ("mail windows v1": header +
  body chunk); insight offsets point into `MailAnalysisInput.Body`. `TextAnalysisJson` stores a `TextAnalysis`;
  `IAiRuntime.WarmUpAsync` loads the model for a typing feature. The pool drops a session 30 s after its last use and
  everything (tokenizer, lexicons) when none is left.
- **App:** `ILocalAiService.AnalyzeMailAsync` (behind the availability check) replaces
  `ClassifyMailLabelsAsync`. `LocalMailAnalysisService` (`Wino.Services/LocalAi`, registered for every head) is told
  about every non-draft MIME save by `MimeFileService`, drains its queue 10 s after the last save (at most 60 s after
  the first) in calls of 16 mails with the model unloaded after the last call, and runs a catch-up sweep 3 minutes
  after start and when the AI Features become available, per account whose `SweptPackVersion` differs from the
  bundled pack, newest first in pages of 200 with a pause as long as the page took. The body is the whole current
  message from `MailContentProcessor.PrepareForLocalAnalysis` (Intelligence's hash unchanged), the reference date the
  message's own. One run per file id, one row per copy. Only Windows, macOS and Linux (`IPlatformCapabilities.LocalSearch`)
  queue and sweep.
- **Reader:** `MailMessageRenderRequest` carries the account and file id of stored mail; the engine's analyser asks
  `GetInsightsAsync` (stored, or analysed now and stored) and places the stored entities into the shown text by text
  search (`StoredInsightPlacement`). A message opened from a file keeps the live analysis.
- **Typing features:** no warm-up since 25 Dec 2026. The To Do quick add, the quick event popup and the composer load the
  model when typed text is read; the app no longer calls `WarmUpAsync`.

## 8. Order of work and milestones

| # | Milestone | Repository | Depends on | Done when |
| --- | --- | --- | --- | --- |
| M1 | Wino.AI repo skeleton: solution, packages, CI pack, contracts, Magika moved, runtime host and probe, catalog with a local folder | Wino-AI | owner creates the repo | `tools/wai` runs Magika on a file and prints memory; AOT publish has 0 warnings |
| M2 | Resolvers for 7 languages | Wino-AI | dataset pilot (resources, conventions) | `wai eval --resolver` at least 0.95 value accuracy on pilot rows of each language |
| M3 | Training pipeline + pilot model | Wino-AI | dataset pilot | a pilot `entities` model runs end to end in `wai run` (quality not judged) |
| M4 | Wino integration on Windows against the pilot model from a local folder | Wino-Mail | M1-M3 | switch, InfoBar, To Do quick add, calendar quick event, Magika under the switch, verified in the Debug app |
| M5 | Tuval: DateFinder removed, reader analyzer, composer annotator; preview packages published | Wino-Tuval | M1 contracts | `wr focus --quick` clean; `wr dump insights` shows analyzer dates with a stub analyzer that calls Wino.AI |
| M6 | Full dataset → `entities`, `search`, `category` v1 trained and meeting section 6.5 | Wino-AI | full dataset | numbers per language reported |
| M7 | Models on R2, signed manifest, download path in Wino | Wino-AI + Wino-Mail | M6, owner approves upload | a clean Debug install downloads `entities` on first quick add |
| M8 | Wino on the new Tuval: composer hints, missing attachment check, reader dates, code copy | Wino-Mail | M5, M7 | lab check of each feature with `winapp ui` screenshots |
| M9 | macOS phase | Wino-Mail (Mac over SSH) | M8 | Mac Debug arm64 and x64 builds, manual check on the Mac |
| M10 | Linux phase | Wino-Mail | M8 | Linux Debug build, check in the GNOME VM |
| M11 | Search query understanding | Wino-Mail + Wino-AI | owner decision update, `search` model | search with recognized filter chips verified in the lab |

Publish Wino.AI and Tuval packages to nuget.winomail.app when a consumer needs them. Never use a local feed or project
reference across repositories.

## 9. Verification (what to report)

- **Wino.AI:** `tools/wai` outputs for run, eval and mem, and the AOT publish result.
- **Tuval:** the gate, plus dumps of reader insights with an analyzer.
- **Wino on Windows:** Debug x64 build with 0 errors. Lab check through `winapp ui` (lease accounts per
  `AGENTS.md`; refuse if `%USERPROFILE%\.wino-lab\fixtures.json` is missing) with screenshots of:
  - the AI Features card on and off, with the InfoBar forced by renaming the ONNX DLL in the Debug output
  - To Do quick add in en and tr with a typo ("at t8 PM")
  - a calendar quick event
  - composer date underline and menu
  - the missing attachment dialog
  - reader date underline and *Add to calendar* with a time
  - the code copy toast
- **Memory:** working set of the Debug app idle, after the first quick add, and 2 minutes later (model unloaded).
- **Other platforms:** builds, or exact handoff commands when the machine can't run them.
- Report what was not verified.

## 10. Owner actions and open questions

1. Create the private GitHub repository for Wino.AI (the agent must not create repositories on its own).
2. Generate the ECDSA P-256 manifest signing key and keep the private key. The agent embeds only the public key.
3. Approve the first R2 upload under `ai/`.
4. Confirm or name the GitHub issue for the branch.
5. Update `docs/advanced-search-decisions.md` before M11.
6. The UI for mail categories (M6 builds the model only).
