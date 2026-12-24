#if DEBUG
using System.Text;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.Controls.Linux.Intelligence;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-intelligence-gallery</c> <c>s</c>: <c>'all'</c> (or <c>''</c>) opens the window <c>Intelligence gallery</c>
/// with the reader's intelligence header in every state, built from hand-made <see cref="WinoIntelligenceHeaderState"/>s
/// (the real control renders them; nothing reaches a presenter), plus the progress ring at two sizes; a state name opens
/// the window with that state only; <c>'list'</c> logs the names; <c>'close'</c> closes it; a path writes each header's
/// state and whether its rings tick. Header events are logged.
/// </summary>
internal static class IntelligenceGalleryDebugActions
{
    private const string WindowTitle = "Intelligence gallery";
    private static Adw.Window? _window;
    private static readonly List<(string Name, WinoIntelligenceHeader Header)> Headers = [];
    private static readonly List<WinoIntelligenceProgressRing> Rings = [];

    private static readonly string[] Names =
    [
        "not-processed", "queued", "processing", "processed", "processed-expanded", "summary-waiting", "summary-text",
        "translate-idle", "translate-busy", "translate-applied", "failed", "unavailable", "lead-fact", "lead-pay",
        "lead-required", "lead-done", "suggestions-expanded", "empty", "ring"
    ];

    public static void Register(Adw.Application application)
    {
        var action = Gio.SimpleAction.New("debug-intelligence-gallery", GLib.VariantType.New("s"));
        action.OnActivate += (_, args) =>
        {
            var argument = args.Parameter?.GetString(out var _) ?? string.Empty;
            try
            {
                if (argument == "close") Close();
                else if (argument == "list") Serilog.Log.Information("Debug action: intelligence gallery states {States}.", string.Join(", ", Names));
                else if (argument.Contains('/')) DebugActions.WriteText(argument, Describe());
                else Show(application, argument is "" or "all" ? null : argument);
                Serilog.Log.Information("Debug action debug-intelligence-gallery {Argument}: done", argument);
            }
            catch (Exception exception)
            {
                Serilog.Log.Error(exception, "Debug action debug-intelligence-gallery failed.");
            }
        };
        application.AddAction(action);
    }

    private static WinoIntelligenceHeaderState Base(string key) => WinoIntelligenceHeaderState.Empty with
    {
        ContentKey = key,
        IsSummaryAvailable = true,
        IsTranslateAvailable = true,
        IsProcessingAvailable = true,
        Languages = Languages,
        SelectedSourceLanguage = string.Empty,
        SelectedTargetLanguage = "de-DE",
    };

    private static readonly WinoIntelligenceLanguageOption[] Languages =
    [
        new(string.Empty, "Detect language"), new("en-US", "English"), new("de-DE", "German"), new("tr-TR", "Turkish"), new("ja-JP", "Japanese"),
    ];

    private static readonly WinoIntelligenceTile[] Tiles =
    [
        new(WinoIntelligenceTileKind.SmartLabel, string.Empty, "Needs reply", "Needs reply"),
    ];

    private static (WinoIntelligenceHeaderState State, Action<WinoIntelligenceHeader>? Arrange) Build(string name)
    {
        var processed = Base(name) with
        {
            ProcessingState = WinoIntelligenceProcessingState.Processed,
            BriefingFactText = "Carol asks for the signed contract by Friday",
            DeadlineText = "Friday, 28 November",
            DeadlineDetailText = "Contract signature",
            VerificationCode = "482913",
            Tiles = Tiles,
        };
        const string summary = "Carol shares the revised contract and asks you to sign and return it by Friday. The payment terms moved to 45 days; legal approved the change. She also proposes a call on Monday at 10:00 to walk through the remaining open points.";
        return name switch
        {
            "not-processed" => (Base(name), null),
            "queued" => (Base(name) with { ProcessingState = WinoIntelligenceProcessingState.Queued }, null),
            "processing" => (Base(name) with { ProcessingState = WinoIntelligenceProcessingState.Processing }, null),
            "processed" => (processed, null),
            "processed-expanded" => (processed, static h => h.IsExpanded = true),
            "summary-waiting" => (processed with { SummaryState = WinoIntelligenceFeatureState.Busy }, static h => h.ShowSummary()),
            "summary-text" => (processed with { SummaryState = WinoIntelligenceFeatureState.Done, SummaryText = summary }, static h => h.ShowSummary()),
            "translate-idle" => (processed, static h => h.ShowTranslation()),
            "translate-busy" => (processed with { IsTranslationBusy = true, TranslationStatusText = "Translating to German…" }, static h => h.ShowTranslation()),
            "translate-applied" => (processed with { HasTranslationResult = true, IsTranslationApplied = true, TranslationStatusText = "Translated from English to German" }, static h => h.ShowTranslation()),
            "failed" => (Base(name) with { ProcessingState = WinoIntelligenceProcessingState.Failed }, static h => h.IsExpanded = true),
            "unavailable" => (WinoIntelligenceHeaderState.Empty with { ContentKey = name, ProcessingState = WinoIntelligenceProcessingState.Unavailable, IsProcessingAvailable = true }, null),
            "lead-fact" => (processed with { DeadlineText = string.Empty }, static h => Host(h, Lead(null, "Meeting", "Mon 10:00", fact: true), false, string.Empty, string.Empty, string.Empty)),
            "lead-pay" => (processed with { BriefingFactText = string.Empty, DeadlineText = string.Empty, Tiles = [] },
                static h => Host(h, Lead(WinoIconGlyph.Payment, "Pay 120.00 EUR", null), false, "Payment", "120.00 EUR", "Due 30 Dec")),
            "lead-required" => (processed with { DeadlineText = string.Empty, Tiles = [] }, static h => Host(h, Lead(WinoIconGlyph.Reply, "Reply", null, required: true), false, string.Empty, string.Empty, string.Empty)),
            "lead-done" => (processed with { DeadlineText = string.Empty }, static h => Host(h, Done("Task created"), false, string.Empty, string.Empty, string.Empty)),
            "suggestions-expanded" => (processed, static h =>
            {
                Host(h, Lead(null, "Meeting", "Mon 10:00", fact: true), true, string.Empty, string.Empty, string.Empty);
                h.IsExpanded = true;
            }),
            "empty" => (Base(name) with { ProcessingState = WinoIntelligenceProcessingState.Processed }, null),
            _ => throw new ArgumentException($"Unknown intelligence gallery state '{name}'.")
        };
    }

    private static void Show(Adw.Application application, string? only)
    {
        Close();
        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        column.SetMarginTop(12);
        column.SetMarginBottom(12);
        column.SetMarginStart(12);
        column.SetMarginEnd(12);
        // debug-screenshot finds the gallery by this label.
        WinoA11y.Label(column, WindowTitle);
        foreach (var name in Names)
        {
            if (only is not null && only != name) continue;
            var caption = Gtk.Label.New(name);
            caption.AddCssClass("caption");
            caption.AddCssClass("dim-label");
            caption.SetXalign(0);
            column.Append(caption);
            if (name == "ring")
            {
                var rings = Gtk.Box.New(Gtk.Orientation.Horizontal, 16);
                foreach (var size in (int[])[24, 32])
                {
                    var ring = new WinoIntelligenceProgressRing(size) { Active = true };
                    Rings.Add(ring);
                    rings.Append(ring.Root);
                }
                column.Append(rings);
                continue;
            }
            var header = new WinoIntelligenceHeader();
            var (state, arrange) = Build(name);
            header.Apply(state);
            arrange?.Invoke(header);
            var captured = name;
            header.ProcessRequested += () => Log(captured, "process");
            header.SummaryRequested += () => Log(captured, "summary");
            header.SummaryCancelRequested += () => Log(captured, "summary-cancel");
            header.SummaryCopied += () => Log(captured, "summary-copied");
            header.TranslateRequested += () => Log(captured, "translate");
            header.TranslationCancelRequested += () => Log(captured, "translate-cancel");
            header.SourceLanguageChanged += code => Log(captured, "source " + code);
            header.TargetLanguageChanged += code => Log(captured, "target " + code);
            Headers.Add((name, header));
            column.Append(header.Root);
            if (name == "empty")
            {
                // The reader puts the corner at the end of the To line; the gallery draws a stand-in To line.
                var to = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
                var label = Gtk.Label.New("To: Alex Doe <alex@example.test>");
                label.AddCssClass("dim-label");
                label.SetHexpand(true);
                label.SetXalign(0);
                to.Append(label);
                to.Append(header.CornerRoot);
                column.Append(to);
            }
        }
        var scroller = Gtk.ScrolledWindow.New();
        scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroller.SetChild(column);
        var toolbar = Adw.ToolbarView.New();
        toolbar.AddTopBar(Adw.HeaderBar.New());
        toolbar.SetContent(scroller);
        var window = Adw.Window.New();
        window.SetTitle(WindowTitle);
        window.SetDefaultSize(640, 736);
        window.SetContent(toolbar);
        window.SetApplication(application);
        window.OnCloseRequest += (_, _) =>
        {
            Release();
            return false;
        };
        _window = window;
        window.Present();
    }

    private static void Host(WinoIntelligenceHeader header, Gtk.Widget lead, bool expanded, string kind, string value, string detail)
    {
        header.LeadContent = lead;
        if (expanded) header.ExpandedContent = Suggestions();
        header.SetHost(new WinoIntelligenceHostState(true, true, expanded, kind, value, detail));
    }

    private static Gtk.Widget Lead(WinoIconGlyph? glyph, string text, string? value, bool fact = false, bool required = false)
    {
        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        if (glyph is { } icon) content.Append(WinoIcons.Label(icon, 14));
        var label = Gtk.Label.New(text);
        if (fact) label.AddCssClass("dim-label");
        if (required) label.AddCssClass("heading");
        content.Append(label);
        if (value is not null)
        {
            var bold = Gtk.Label.New(value);
            bold.AddCssClass("heading");
            content.Append(bold);
        }
        var button = Gtk.Button.New();
        button.AddCssClass("flat");
        button.AddCssClass("wino-intelligence-lead");
        if (fact) button.AddCssClass("wino-intelligence-lead-fact");
        button.SetChild(content);
        return button;
    }

    private static Gtk.Widget Done(string text)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        var check = WinoIcons.Label(WinoIconGlyph.Checkmark, 14);
        check.AddCssClass("success");
        var label = Gtk.Label.New(text);
        label.AddCssClass("dim-label");
        label.AddCssClass("caption");
        box.Append(check);
        box.Append(label);
        return box;
    }

    private static Gtk.Widget Suggestions()
    {
        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        var title = Gtk.Label.New(Wino.Core.Domain.Translator.MailSuggestion_Header);
        title.AddCssClass("caption-heading");
        title.AddCssClass("dim-label");
        title.SetXalign(0);
        column.Append(title);
        foreach (var (glyph, kind, value, actions) in ((WinoIconGlyph, string, string, string[])[])
                 [(WinoIconGlyph.Calendar, "Meeting", "Mon 10:00", ["Add to calendar", "Copy"]), (WinoIconGlyph.Document, "Contract", "Sign by Friday", ["Create task"])])
        {
            var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 16);
            var what = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            var icon = WinoIcons.Label(glyph, 12);
            icon.AddCssClass("dim-label");
            var kindLabel = Gtk.Label.New(kind);
            kindLabel.AddCssClass("dim-label");
            var valueLabel = Gtk.Label.New(value);
            valueLabel.AddCssClass("heading");
            what.Append(icon);
            what.Append(kindLabel);
            what.Append(valueLabel);
            row.Append(what);
            foreach (var action in actions)
            {
                var link = Gtk.Button.NewWithLabel(action);
                link.AddCssClass("flat");
                link.AddCssClass("wino-intelligence-link");
                row.Append(link);
            }
            column.Append(row);
        }
        return column;
    }

    private static void Log(string name, string what) => Serilog.Log.Information("Debug action: intelligence gallery {State} raised {Event}.", name, what);

    private static string Describe()
    {
        var text = new StringBuilder();
        foreach (var (name, header) in Headers) text.Append(name).Append(": ").AppendLine(header.Describe());
        text.Append("rings=").AppendLine(string.Join(",", Rings.Select(static r => r.IsTicking)));
        return text.ToString();
    }

    private static void Close()
    {
        var window = _window;
        Release();
        window?.Destroy();
    }

    private static void Release()
    {
        _window = null;
        foreach (var (_, header) in Headers) header.Dispose();
        Headers.Clear();
        foreach (var ring in Rings) ring.Dispose();
        Rings.Clear();
    }
}
#endif
