using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Presentation.Controls;
using Wino.Presentation.Linux;

namespace Wino.Mail.Controls.Linux.Intelligence;

/// <summary>
/// What the reader adds to the Wino Intelligence card besides the presenter state: whether Wino Intelligence is on for the
/// message, whether the host shows a lead action (<see cref="WinoIntelligenceHeader.LeadContent"/>) and suggestions for the
/// opened card (<see cref="WinoIntelligenceHeader.ExpandedContent"/>), and the first suggestion's line for a row without a
/// summary.
/// </summary>
public sealed record WinoIntelligenceHostState(bool IsIntelligenceVisible, bool HasLead, bool HasExpandedContent,
    string LineKind, string LineValue, string LineDetail)
{
    public static WinoIntelligenceHostState Intelligence { get; } = new(true, false, false, string.Empty, string.Empty, string.Empty);
}

/// <summary>
/// The reader's Wino Intelligence card (Windows WinoIntelligenceHeader in its compact layout). Closed it is one row: a
/// quiet sparkle, the host's lead action or Process, the summary (or the first suggestion's line, or the status), the
/// same labels as the mail list, the Translate and Summarize icon buttons and, at the far end, the chevron. A click
/// anywhere on the row that is not a button opens or closes the card; opened it adds the whole line, the deadline, the
/// host's suggestions and the open feature's panel. With nothing to show the card is not drawn and the two icon buttons
/// move to <see cref="CornerRoot"/>, which the reader places at the end of the To line. Nothing here depends on hover.
/// </summary>
/// <remarks>
/// Passive: <see cref="Apply"/> takes the presenter state and <see cref="SetHost"/> the reader's; user actions are raised
/// as events. The open panel lives in the shared <see cref="WinoIntelligenceHeaderViewState"/>; a new content key closes
/// the card.
/// </remarks>
public sealed partial class WinoIntelligenceHeader : IDisposable
{
    private readonly WinoIntelligenceHeaderViewState _view = new();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.Box _row = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
    private readonly Gtk.Box _leadHost = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    private readonly Gtk.Button _process = Gtk.Button.New();
    private readonly Gtk.Label _summaryLine = RowLabel();
    private readonly Gtk.Box _factLine = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly Gtk.Label _factKind = RowLabel("dim-label");
    private readonly Gtk.Label _factValue = RowLabel("heading");
    private readonly Gtk.Label _factDetail = RowLabel("dim-label");
    private readonly Gtk.Box _statusLine = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly WinoIntelligenceProgressRing _processingRing = new(14);
    private readonly Gtk.Label _status = RowLabel("dim-label");
    private readonly Gtk.Box _tiles = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
    private readonly Tools _rowTools;
    private readonly Tools _cornerTools;
    private readonly Gtk.Box _corner = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    private readonly Gtk.Button _chevron = Gtk.Button.New();
    private readonly Gtk.Label _chevronGlyph = WinoIcons.Label(WinoIconGlyph.ChevronDown, 12);
    private readonly Gtk.Separator _bodySeparator = Gtk.Separator.New(Gtk.Orientation.Horizontal);
    private readonly Gtk.Box _body = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
    private readonly Gtk.Label _fullLine = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _deadline = Gtk.Label.New(string.Empty);
    private readonly Gtk.Widget _deadlineCard;
    private readonly Gtk.Box _expandedHost = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
    private readonly Gtk.DrawingArea _widthProbe = Gtk.DrawingArea.New();
    private WinoIntelligenceHostState _host = WinoIntelligenceHostState.Intelligence;
    private WinoIntelligenceTile[] _shownTiles = [];
    private string _contentKey = string.Empty;
    private bool _expanded;
    private bool _lineCut;
    private bool _lineCheckQueued;
    private bool _rowEmpty;
    private bool _synchronizing;
    private bool _disposed;

    public WinoIntelligenceHeader()
    {
        WinoLiveObjects.Track(this);
        _root.AddCssClass("wino-intelligence-card");
        _root.AccessibleRole = Gtk.AccessibleRole.Group;
        WinoA11y.Label(_root, Translator.WinoIntelligence_HeaderTitle);

        var sparkle = WinoIcons.Label(WinoIconGlyph.Sparkle, 16);
        sparkle.AddCssClass("dim-label");
        sparkle.AddCssClass("wino-intelligence-card-sparkle");
        sparkle.SetValign(Gtk.Align.Center);
        sparkle.SetTooltipText(Translator.WinoIntelligence_HeaderTitle);

        _process.AddCssClass("flat");
        _process.AddCssClass("wino-link");
        _process.AddCssClass("wino-intelligence-link");
        _process.SetValign(Gtk.Align.Center);
        _process.SetTooltipText(Translator.WinoIntelligence_ProcessAutomation);
        _subscriptions.Add(GtkSignals.OnClicked(_process, () =>
        {
            if (_view.State.CanRequestProcessing) ProcessRequested?.Invoke();
        }));
        _leadHost.SetValign(Gtk.Align.Center);

        _factValue.SetMaxWidthChars(28);
        _factLine.Append(_factKind);
        _factLine.Append(_factValue);
        _factLine.Append(_factDetail);
        _statusLine.Append(_processingRing.Root);
        _statusLine.Append(_status);
        _tiles.SetValign(Gtk.Align.Center);

        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        line.SetHexpand(true);
        line.SetValign(Gtk.Align.Center);
        line.Append(_summaryLine);
        line.Append(_factLine);
        line.Append(_statusLine);
        line.Append(_tiles);

        _rowTools = new Tools(this);
        _cornerTools = new Tools(this);
        _corner.Append(_cornerTools.Root);
        _corner.SetValign(Gtk.Align.Center);
        _corner.SetVisible(false);

        _chevron.AddCssClass("flat");
        _chevron.AddCssClass("circular");
        _chevron.AddCssClass("wino-intelligence-card-chevron");
        _chevron.SetChild(_chevronGlyph);
        _chevron.SetValign(Gtk.Align.Center);
        _subscriptions.Add(GtkSignals.OnClicked(_chevron, ToggleExpanded));

        _row.AddCssClass("wino-intelligence-card-row");
        foreach (var part in (Gtk.Widget[])[sparkle, _leadHost, _process, line, _rowTools.Root, _chevron]) _row.Append(part);
        var click = Gtk.GestureClick.New();
        _subscriptions.Add(GtkSignals.Connect<Gtk.GestureClick, Gtk.GestureClick.ReleasedSignalArgs>(
            h => click.OnReleased += h, h => click.OnReleased -= h, (_, args) =>
            {
                // The row's buttons act on their own; the rest of the row opens and closes the card, as on Windows.
                if (IsOnButton(_row.Pick(args.X, args.Y, Gtk.PickFlags.Default))) return;
                ToggleExpanded();
            }));
        _row.AddController(click);

        _fullLine.SetXalign(0);
        _fullLine.SetWrap(true);
        _fullLine.SetWrapMode(Pango.WrapMode.WordChar);
        _fullLine.SetSelectable(true);
        _deadline.SetXalign(0);
        _deadline.SetWrap(true);
        _deadline.SetWrapMode(Pango.WrapMode.WordChar);
        _deadline.SetHexpand(true);
        var deadlineIcon = WinoIcons.Label(WinoIconGlyph.Clock, 14);
        deadlineIcon.AddCssClass("warning");
        var deadlineRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        deadlineRow.Append(deadlineIcon);
        deadlineRow.Append(_deadline);
        _deadlineCard = InnerCard(deadlineRow);

        BuildPanels();
        foreach (var part in (Gtk.Widget[])[_fullLine, _deadlineCard, _expandedHost, _summaryCard, _translateCard]) _body.Append(part);
        _body.AddCssClass("wino-intelligence-card-body");

        // GTK has no size-changed signal on a box; a zero-height drawing area reports the card's width, which decides
        // whether the row's line is cut.
        _widthProbe.SetHexpand(true);
        _widthProbe.SetContentHeight(0);
        _subscriptions.Add(GtkSignals.Connect<Gtk.DrawingArea, Gtk.DrawingArea.ResizeSignalArgs>(
            h => _widthProbe.OnResize += h, h => _widthProbe.OnResize -= h, (_, _) => QueueLineCheck()));

        _root.Append(_row);
        _root.Append(_bodySeparator);
        _root.Append(_body);
        _root.Append(_widthProbe);
        Sync();
    }

    public Gtk.Widget Root => _root;

    /// <summary>The Translate and Summarize buttons while the card has nothing to show; the reader puts it at the end of the To line.</summary>
    public Gtk.Widget CornerRoot => _corner;

    /// <summary>The card is not drawn: it has nothing to show, and its buttons are in <see cref="CornerRoot"/>.</summary>
    public bool IsRowEmpty => _rowEmpty;

    /// <summary>The host's lead action at the start of the row, shown while <see cref="WinoIntelligenceHostState.HasLead"/>.</summary>
    public Gtk.Widget? LeadContent
    {
        set
        {
            while (_leadHost.GetFirstChild() is { } child) _leadHost.Remove(child);
            if (value is not null) _leadHost.Append(value);
        }
    }

    /// <summary>The host's suggestions in the opened card, shown while <see cref="WinoIntelligenceHostState.HasExpandedContent"/>.</summary>
    public Gtk.Widget? ExpandedContent
    {
        set
        {
            while (_expandedHost.GetFirstChild() is { } child) _expandedHost.Remove(child);
            if (value is not null) _expandedHost.Append(value);
        }
    }

    /// <summary>Process (or Try again) was clicked.</summary>
    public event Action? ProcessRequested;

    /// <summary>A summary was requested (first open or Regenerate).</summary>
    public event Action? SummaryRequested;

    public event Action? SummaryCancelRequested;

    /// <summary>The summary text was copied to the clipboard.</summary>
    public event Action? SummaryCopied;

    /// <summary>Translate, Translate again or Show original was clicked.</summary>
    public event Action? TranslateRequested;

    public event Action? TranslationCancelRequested;

    /// <summary>The source language changed; the argument is its code (empty means detect).</summary>
    public event Action<string>? SourceLanguageChanged;

    public event Action<string>? TargetLanguageChanged;

    /// <summary>The card was drawn or hidden, or its buttons moved between the row and the corner.</summary>
    public event Action? LayoutChanged;

    public WinoIntelligenceHeaderState State => _view.State;

    public bool IsExpanded
    {
        get => _expanded && CanExpand;
        set
        {
            _expanded = value;
            Sync();
        }
    }

    public WinoIntelligenceHeaderPanel OpenPanel => _view.OpenPanel;

    /// <summary>Applies the presenter state. A new content key closes the card and any panel.</summary>
    public void Apply(WinoIntelligenceHeaderState state)
    {
        if (_disposed) return;
        if (!string.Equals(state.ContentKey, _contentKey, StringComparison.Ordinal))
        {
            _contentKey = state.ContentKey;
            _expanded = false;
            _lineCut = false;
        }
        var (_, languagesChanged) = _view.Update(state);
        if (languagesChanged) RebuildLanguagePickers();
        Sync();
    }

    public void SetHost(WinoIntelligenceHostState host)
    {
        if (_disposed || host == _host) return;
        _host = host;
        Sync();
    }

    /// <summary>Opens the card on the summary panel, requesting a summary when none exists yet.</summary>
    public void ShowSummary()
    {
        _expanded = true;
        var request = _view.ShowSummary();
        Sync();
        if (request) SummaryRequested?.Invoke();
    }

    public void ShowTranslation()
    {
        _expanded = true;
        _view.ShowTranslation();
        Sync();
    }

    /// <summary>One line describing the visible state, for Debug actions.</summary>
    public string Describe()
    {
        var state = _view.State;
        return $"drawn={_root.GetVisible()} rowEmpty={_rowEmpty} corner={_corner.GetVisible()} expanded={IsExpanded} canExpand={CanExpand} panel={_view.OpenPanel} "
            + $"state={state.ProcessingState} lead={_leadHost.GetVisible()} process={_process.GetVisible()} summaryLine={_summaryLine.GetVisible()}:\"{_summaryLine.GetText()}\" cut={_lineCut} "
            + $"fact={_factLine.GetVisible()}:\"{_factKind.GetText()} {_factValue.GetText()} {_factDetail.GetText()}\" status={_statusLine.GetVisible()}:\"{_status.GetText()}\" "
            + $"tiles=[{string.Join(", ", _shownTiles.Select(static t => t.Text))}] tools={_rowTools.Describe()} cornerTools={_cornerTools.Describe()} "
            + $"deadline={_deadlineCard.GetVisible()} expandedHost={_expandedHost.GetVisible()} summary={state.SummaryState} "
            + $"translation=busy:{state.IsTranslationBusy},result:{state.HasTranslationResult},applied:{state.IsTranslationApplied} run=\"{_translateRun.GetLabel()}\"";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ProcessRequested = null;
        SummaryRequested = null;
        SummaryCancelRequested = null;
        SummaryCopied = null;
        TranslateRequested = null;
        TranslationCancelRequested = null;
        SourceLanguageChanged = null;
        TargetLanguageChanged = null;
        LayoutChanged = null;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _rowTools.Dispose();
        _cornerTools.Dispose();
        _processingRing.Dispose();
        _summaryRing.Dispose();
        _translationRing.Dispose();
    }

    private bool IntelligenceOn => _host.IsIntelligenceVisible;

    private bool HasInsights => IntelligenceOn && _view.State.HasInsights;

    private bool ShowsSummaryLine => IntelligenceOn && _view.State.HasBriefingFact;

    private bool ShowsFactLine => !ShowsSummaryLine && !string.IsNullOrWhiteSpace(_host.LineValue);

    private bool CanProcess => IntelligenceOn && _view.State.CanRequestProcessing;

    private bool IsTranslateAvailable => IntelligenceOn && _view.State.IsTranslateAvailable;

    private bool IsSummaryAvailable => IntelligenceOn && _view.State.IsSummaryAvailable;

    /// <summary>The opened card would show something the row does not: a cut line, the deadline, suggestions or a panel.</summary>
    private bool CanExpand => _host.HasExpandedContent
        || (_lineCut && (ShowsSummaryLine || ShowsFactLine))
        || (HasInsights && _view.State.HasDeadline)
        || _view.OpenPanel != WinoIntelligenceHeaderPanel.None;

    /// <summary>A Translate or Summarize panel, progress or result is showing; it needs the card, so the row is drawn.</summary>
    private bool HasInlineActivity
    {
        get
        {
            var state = _view.State;
            return (IsTranslateAvailable && (_view.OpenPanel == WinoIntelligenceHeaderPanel.Translate || state.IsTranslationBusy || state.HasTranslationResult))
                || (IsSummaryAvailable && (_view.OpenPanel == WinoIntelligenceHeaderPanel.Summary || state.SummaryState == WinoIntelligenceFeatureState.Busy));
        }
    }

    private string StatusText => !ShowsSummaryLine && !ShowsFactLine && IntelligenceOn
        ? WinoIntelligenceHeaderText.Subtitle(_view.State.ProcessingState)
        : string.Empty;

    private void ToggleExpanded()
    {
        if (!CanExpand) return;
        _expanded = !IsExpanded;
        if (!_expanded)
        {
            _view.Close(WinoIntelligenceHeaderPanel.Summary);
            _view.Close(WinoIntelligenceHeaderPanel.Translate);
        }
        Sync();
    }

    private void ClosePanel(WinoIntelligenceHeaderPanel panel)
    {
        _view.Close(panel);
        Sync();
    }

    private void TranslateClicked()
    {
        if (!IsTranslateAvailable) return;
        if (_view.OpenPanel == WinoIntelligenceHeaderPanel.Translate && IsExpanded) _view.Close(WinoIntelligenceHeaderPanel.Translate);
        else
        {
            _view.Open(WinoIntelligenceHeaderPanel.Translate);
            _expanded = true;
        }
        Sync();
    }

    private void SummarizeClicked()
    {
        if (!IsSummaryAvailable) return;
        if (_view.OpenPanel == WinoIntelligenceHeaderPanel.Summary && IsExpanded)
        {
            _view.Close(WinoIntelligenceHeaderPanel.Summary);
            Sync();
            return;
        }
        var request = _view.ClickSummary();
        _expanded = true;
        Sync();
        if (request) SummaryRequested?.Invoke();
    }

    private void Sync()
    {
        if (_synchronizing || _disposed) return;
        _synchronizing = true;
        try
        {
            var state = _view.State;
            var wasEmpty = _rowEmpty;
            var wasDrawn = _root.GetVisible();

            var showSummary = ShowsSummaryLine;
            var showFact = ShowsFactLine;
            var status = StatusText;
            var showStatus = !string.IsNullOrWhiteSpace(status);
            WinoIntelligenceTile[] tiles = HasInsights ? [.. (state.Tiles ?? []).Where(static tile => tile is not null)] : [];
            var hasLead = _host.HasLead;
            var canProcess = CanProcess;
            _rowEmpty = IntelligenceOn && !showSummary && !showFact && !showStatus && !hasLead && !canProcess
                && !_host.HasExpandedContent && !HasInlineActivity && tiles.Length == 0;

            _summaryLine.SetText(state.BriefingFactText ?? string.Empty);
            _summaryLine.SetVisible(showSummary);
            _factKind.SetText(_host.LineKind);
            _factKind.SetVisible(!string.IsNullOrWhiteSpace(_host.LineKind));
            _factValue.SetText(_host.LineValue);
            _factDetail.SetText(_host.LineDetail);
            _factDetail.SetVisible(!string.IsNullOrWhiteSpace(_host.LineDetail));
            _factLine.SetVisible(showFact);
            _status.SetText(status);
            _statusLine.SetVisible(showStatus);
            _processingRing.Root.SetVisible(showStatus && state.IsProcessingRunning);
            _processingRing.Active = showStatus && state.IsProcessingRunning;
            SyncTiles(tiles);

            _leadHost.SetVisible(hasLead);
            var processTitle = WinoIntelligenceHeaderText.ProcessTitle(state.ProcessingState);
            _process.SetLabel(processTitle);
            WinoA11y.Rename(_process, processTitle);
            _process.SetVisible(canProcess);

            _rowTools.Sync(IsTranslateAvailable, IsSummaryAvailable, state);
            _cornerTools.Sync(IsTranslateAvailable, IsSummaryAvailable, state);
            _rowTools.Root.SetVisible(!_rowEmpty && (IsTranslateAvailable || IsSummaryAvailable));
            _corner.SetVisible(_rowEmpty && (IsTranslateAvailable || IsSummaryAvailable));
            _root.SetVisible(!_rowEmpty);

            var canExpand = CanExpand;
            var expanded = _expanded && canExpand;
            _view.SetExpanded(expanded);
            _chevron.SetVisible(canExpand);
            WinoIcons.SetGlyph(_chevronGlyph, WinoIcons.Glyph(expanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown));
            WinoA11y.Rename(_chevron, WinoIntelligenceHeaderText.HeaderAccessibility(state, expanded));
            _chevron.SetTooltipText(WinoIntelligenceHeaderText.ExpansionText(expanded));
            if (canExpand) _row.AddCssClass("wino-intelligence-card-row-toggle");
            else _row.RemoveCssClass("wino-intelligence-card-row-toggle");

            _body.SetVisible(expanded);
            _bodySeparator.SetVisible(expanded);
            var fullLine = !_lineCut ? string.Empty
                : showSummary ? state.BriefingFactText ?? string.Empty
                : showFact ? string.Join("  ", new[] { _host.LineKind, _host.LineValue, _host.LineDetail }.Where(static x => !string.IsNullOrWhiteSpace(x)))
                : string.Empty;
            _fullLine.SetText(fullLine);
            _fullLine.SetVisible(fullLine.Length > 0);
            _deadline.SetText(WinoIntelligenceHeaderText.Deadline(state));
            _deadlineCard.SetVisible(HasInsights && state.HasDeadline);
            _expandedHost.SetVisible(_host.HasExpandedContent);

            SyncPanels();
            QueueLineCheck();
            if (wasEmpty != _rowEmpty || wasDrawn != _root.GetVisible()) LayoutChanged?.Invoke();
        }
        finally { _synchronizing = false; }
    }

    private void SyncTiles(WinoIntelligenceTile[] tiles)
    {
        if (tiles.SequenceEqual(_shownTiles)) return;
        _shownTiles = tiles;
        while (_tiles.GetFirstChild() is { } child) _tiles.Remove(child);
        foreach (var tile in tiles)
        {
            var item = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
            item.AddCssClass("wino-intelligence-card-label");
            if (!string.IsNullOrEmpty(tile.Glyph))
            {
                var glyph = WinoIcons.Label(tile.Glyph, 12);
                glyph.SetValign(Gtk.Align.Center);
                item.Append(glyph);
            }
            var text = Gtk.Label.New(tile.Text);
            text.AddCssClass("caption");
            text.SetEllipsize(Pango.EllipsizeMode.End);
            item.Append(text);
            item.AddCssClass(tile.IsWarning ? "warning" : "dim-label");
            var name = string.IsNullOrEmpty(tile.AccessibleText) ? tile.Text : tile.AccessibleText;
            item.SetTooltipText(name);
            WinoA11y.Label(item, name);
            _tiles.Append(item);
        }
        _tiles.SetVisible(tiles.Length > 0);
    }

    /// <summary>After layout: a cut row line is shown whole in the opened card, which makes the card openable.</summary>
    private void QueueLineCheck()
    {
        if (_lineCheckQueued || _disposed) return;
        _lineCheckQueued = true;
        MainLoop.Post(() =>
        {
            _lineCheckQueued = false;
            if (_disposed) return;
            var cut = (_summaryLine.GetVisible() && _summaryLine.GetLayout().IsEllipsized())
                || (_factLine.GetVisible() && (_factValue.GetLayout().IsEllipsized() || _factDetail.GetLayout().IsEllipsized()));
            if (cut == _lineCut) return;
            _lineCut = cut;
            Sync();
        });
    }

    private bool IsOnButton(Gtk.Widget? picked)
    {
        for (var current = picked; current is not null && !ReferenceEquals(current, _row); current = current.GetParent())
        {
            if (current is Gtk.Button or Gtk.DropDown) return true;
        }
        return false;
    }

    private static Gtk.Label RowLabel(params string[] classes)
    {
        var label = Gtk.Label.New(string.Empty);
        label.SetXalign(0);
        label.SetEllipsize(Pango.EllipsizeMode.End);
        label.SetSingleLineMode(true);
        label.SetValign(Gtk.Align.Center);
        foreach (var css in classes) label.AddCssClass(css);
        return label;
    }

    /// <summary>A fact or panel card: subtle fill and a hairline border.</summary>
    private static Gtk.Widget InnerCard(Gtk.Widget content)
    {
        var card = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        card.AddCssClass("wino-intelligence-inner-card");
        card.Append(content);
        return card;
    }

    private static Gtk.Button IconButton(WinoIconGlyph glyph, string label)
    {
        var button = WinoIcons.Button(glyph, label, 13);
        button.SetTooltipText(label);
        button.SetValign(Gtk.Align.Center);
        return button;
    }

    /// <summary>The Translate and Summarize icon buttons; the card has one set in its row and one for the To line.</summary>
    private sealed class Tools : IDisposable
    {
        private readonly List<IDisposable> _subscriptions = [];

        public Tools(WinoIntelligenceHeader owner)
        {
            Translate = IconButton(WinoIconGlyph.Translate, Translator.WinoIntelligence_Translate);
            Summarize = IconButton(WinoIconGlyph.TextDescription, Translator.WinoIntelligence_Summarize);
            Translate.AddCssClass("wino-intelligence-card-tool");
            Summarize.AddCssClass("wino-intelligence-card-tool");
            _subscriptions.Add(GtkSignals.OnClicked(Translate, owner.TranslateClicked));
            _subscriptions.Add(GtkSignals.OnClicked(Summarize, owner.SummarizeClicked));
            Root.SetValign(Gtk.Align.Center);
            Root.Append(Translate);
            Root.Append(Summarize);
        }

        public Gtk.Box Root { get; } = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);

        public Gtk.Button Translate { get; }

        public Gtk.Button Summarize { get; }

        public void Sync(bool translate, bool summarize, WinoIntelligenceHeaderState state)
        {
            Translate.SetVisible(translate);
            Summarize.SetVisible(summarize);
            WinoA11y.Rename(Translate, WinoIntelligenceHeaderText.TranslateChipAccessibility(state, null));
            WinoA11y.Rename(Summarize, WinoIntelligenceHeaderText.SummaryChipAccessibility(state.SummaryState));
        }

        public string Describe() => $"{(Translate.GetVisible() ? "T" : "-")}{(Summarize.GetVisible() ? "S" : "-")}";

        public void Dispose()
        {
            foreach (var subscription in _subscriptions) subscription.Dispose();
            _subscriptions.Clear();
        }
    }

#if DEBUG
    public void DebugToggle() => ToggleExpanded();

    public void DebugTranslate() => TranslateClicked();

    public void DebugSummarize() => SummarizeClicked();
#endif
}
