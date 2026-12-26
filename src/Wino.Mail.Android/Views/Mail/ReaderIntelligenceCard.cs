using System.Globalization;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using AndroidX.Core.View;
using Google.Android.Material.Button;
using Google.Android.Material.ProgressIndicator;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.Android;
using Wino.Presentation.Controls;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>What the reader's Intelligence card shows; built by the reader from the presenter and the ViewModel.</summary>
internal sealed record ReaderIntelligenceCardState(
    WinoIntelligenceHeaderState Header,
    bool IsIntelligenceVisible,
    IReadOnlyList<MailSuggestionViewModel> Suggestions,
    string LeadLabel,
    WinoIconGlyph LeadGlyph,
    string LeadTooltip,
    bool IsLeadStatus,
    bool IsLeadFact,
    string TranslatedFromLanguage,
    string TranslationErrorText,
    string SummaryErrorText)
{
    public bool HasSuggestions => Suggestions.Count > 0;

    public MailSuggestionViewModel? Primary => Suggestions.Count > 0 ? Suggestions[0] : null;

    public bool HasSummary => IsIntelligenceVisible && Header.HasBriefingFact;

    public bool CanTranslate => IsIntelligenceVisible && Header.IsTranslateAvailable;

    public bool CanSummarize => IsIntelligenceVisible && Header.IsSummaryAvailable;

    public bool CanProcess => IsIntelligenceVisible && Header.CanRequestProcessing && !HasSuggestions;

    public string StatusText => IsIntelligenceVisible && !HasSummary && !HasSuggestions ? WinoIntelligenceHeaderText.Subtitle(Header.ProcessingState) : string.Empty;

    public static ReaderIntelligenceCardState Empty { get; } = new(WinoIntelligenceHeaderState.Empty, false, [],
        string.Empty, WinoIconGlyph.None, string.Empty, false, false, string.Empty, string.Empty, string.Empty);
}

/// <summary>
/// The reader's one Wino Intelligence card (Windows WinoIntelligenceHeader with IsCompact, Mac ReaderIntelligenceCard) for
/// touch: a quiet card whose first line holds a grey sparkle, the lead action, and the Translate, Summarize and expand
/// buttons (48 dp each); under it the summary or the first suggestion (two lines at most) and the labels the mail list
/// shows. A tap on the card outside its buttons opens or closes the rest: the whole line when it was cut, one row per
/// further fact with its actions, and the translation and summary forms. Nothing can be dismissed. With nothing to show
/// the card hides and the reader shows Translate and Summarize at the end of the To line (<see cref="CornerButtons"/>).
/// </summary>
internal sealed class ReaderIntelligenceCard : LinearLayout
{
    private readonly LinearLayout _row;
    private readonly MaterialButton _lead;
    private readonly LinearLayout _leadStatus;
    private readonly TextView _leadStatusText;
    private readonly CircularProgressIndicator _statusSpinner;
    private readonly TextView _lineTop;
    private readonly View _spacer;
    private readonly MaterialButton _translate;
    private readonly MaterialButton _summarize;
    private readonly MaterialButton _chevron;
    private readonly LinearLayout _below;
    private readonly TextView _lineBelow;
    private readonly LinearLayout _tiles;
    private readonly LinearLayout _body;
    private readonly TextView _fullLine;
    private readonly LinearLayout _facts;
    private readonly LinearLayout _summaryPanel;
    private readonly LinearLayout _summaryBusy;
    private readonly TextView _summaryText;
    private readonly View _summaryActions;
    private readonly LinearLayout _summaryError;
    private readonly TextView _summaryErrorText;
    private readonly LinearLayout _translatePanel;
    private readonly MaterialButton _source;
    private readonly MaterialButton _target;
    private readonly LinearLayout _translateForm;
    private readonly LinearLayout _translateBusy;
    private readonly LinearLayout _translateResult;
    private readonly TextView _translateResultText;
    private readonly MaterialButton _translateToggle;
    private readonly LinearLayout _translateError;
    private readonly TextView _translateErrorText;
    private readonly MaterialButton _cornerTranslate;
    private readonly MaterialButton _cornerSummarize;

    private ReaderIntelligenceCardState _state = ReaderIntelligenceCardState.Empty;
    private WinoIntelligenceLanguageOption[] _sourceOptions = [];
    private WinoIntelligenceLanguageOption[] _targetOptions = [];
    private string _contentKey = string.Empty;
    private bool _expanded;
    private bool _summaryOpen;
    private bool _translateOpen;
    private bool _lineCut;
    private bool _syncing;

    public ReaderIntelligenceCard(Context context) : base(context)
    {
        Orientation = global::Android.Widget.Orientation.Vertical;
        var fill = new GradientDrawable();
        fill.SetColor(WinoColors.SubtleFill(context));
        fill.SetCornerRadius(WinoUnits.DpF(context, 12));
        Background = fill;
        ClipToOutline = true;

        var sparkle = new WinoIconView(context) { Icon = WinoIconGlyph.Sparkle, GlyphSize = 16, Gravity = GravityFlags.Center, ImportantForAccessibility = ImportantForAccessibility.No };
        sparkle.SetTextColor(WinoColors.SecondaryText(context));
        _lead = TextButton(context, string.Empty);
        _lead.Click += (_, _) => LeadInvoked?.Invoke(this, EventArgs.Empty);
        var statusCheck = new WinoIconView(context) { Icon = WinoIconGlyph.Checkmark, GlyphSize = 14, Gravity = GravityFlags.Center };
        statusCheck.SetTextColor(WinoColors.Success(context));
        _leadStatusText = Label(context, string.Empty, WinoTextStyle.BodySecondary, 1);
        _leadStatus = Row(context, statusCheck, _leadStatusText);
        _leadStatus.SetMinimumHeight(WinoUnits.Dp(context, 48));
        _statusSpinner = Spinner(context);
        _lineTop = Label(context, string.Empty, WinoTextStyle.Body, 2);
        _spacer = new View(context);
        _translate = IconButton(context, WinoIconGlyph.Translate, Translator.WinoIntelligence_Translate);
        _translate.Click += (_, _) => ToggleTranslate();
        _summarize = IconButton(context, WinoIconGlyph.TextDescription, Translator.WinoIntelligence_Summarize);
        _summarize.Click += (_, _) => ToggleSummary();
        _chevron = IconButton(context, WinoIconGlyph.ChevronDown, Translator.WinoIntelligence_HeaderTitle);
        _chevron.Click += (_, _) => ToggleExpanded();

        var top = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        int gap = WinoTokens.Px(context, Resource.Dimension.wino_space_s);
        top.AddView(sparkle, new LayoutParams(WinoUnits.Dp(context, 20), ViewGroup.LayoutParams.WrapContent) { MarginEnd = gap });
        top.AddView(_lead, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        top.AddView(_leadStatus, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        top.AddView(_statusSpinner, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = gap });
        top.AddView(_lineTop, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        top.AddView(_spacer, new LayoutParams(0, 1, 1));
        top.AddView(_translate);
        top.AddView(_summarize);
        top.AddView(_chevron);

        // The line (two lines at most) and the labels sit under the first line, on the text edge after the sparkle.
        _lineBelow = Label(context, string.Empty, WinoTextStyle.Body, 2);
        _tiles = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal };
        _below = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical };
        _below.AddView(_lineBelow, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var tileScroll = new HorizontalScrollView(context) { HorizontalScrollBarEnabled = false };
        tileScroll.AddView(_tiles);
        _below.AddView(tileScroll, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_2xs) });
        int indent = WinoUnits.Dp(context, 28);
        _below.SetPadding(indent, 0, WinoTokens.Px(context, Resource.Dimension.wino_space_m), WinoTokens.Px(context, Resource.Dimension.wino_space_s));

        _row = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical, Clickable = true, Focusable = true };
        _row.Background = new RippleDrawable(ColorStateList.ValueOf(WinoColors.SubtleFill(context)), null, new ColorDrawable(Color.White));
        _row.SetPadding(WinoTokens.Px(context, Resource.Dimension.wino_space_m), 0, 0, 0);
        _row.AddView(top, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        _row.AddView(_below, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        _row.Click += (_, _) => ToggleExpanded();
        AddView(_row, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _fullLine = Label(context, string.Empty, WinoTextStyle.Body);
        _fullLine.SetTextIsSelectable(true);
        _facts = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical };

        // Summary form: busy with Cancel, the text with Copy, Regenerate and Close, or the failure with Try again.
        var summaryCancel = TextButton(context, Translator.Buttons_Cancel);
        summaryCancel.Click += (_, _) => SummaryCancelRequested?.Invoke(this, EventArgs.Empty);
        _summaryBusy = Row(context, Spinner(context), Label(context, Translator.WinoIntelligence_Summarizing, WinoTextStyle.BodySecondary), summaryCancel);
        _summaryText = Label(context, string.Empty, WinoTextStyle.Body);
        _summaryText.SetTextIsSelectable(true);
        var summaryCopy = TextButton(context, Translator.WinoIntelligence_Copy, WinoIconGlyph.Copy);
        summaryCopy.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(_state.Header.SummaryText)) CopyRequested?.Invoke(this, _state.Header.SummaryText); };
        var summaryRegenerate = TextButton(context, Translator.WinoIntelligence_Regenerate, WinoIconGlyph.ArrowClockwise);
        summaryRegenerate.Click += (_, _) => SummaryRequested?.Invoke(this, EventArgs.Empty);
        var summaryClose = TextButton(context, Translator.WinoIntelligence_CloseSummary, WinoIconGlyph.Dismiss);
        summaryClose.Click += (_, _) => { _summaryOpen = false; Sync(); };
        _summaryActions = Wrap(context, summaryCopy, summaryRegenerate, summaryClose);
        _summaryErrorText = Label(context, string.Empty, WinoTextStyle.Body);
        _summaryErrorText.SetTextColor(WinoColors.Critical(context));
        var summaryRetry = TextButton(context, Translator.WinoIntelligence_RetryProcess, WinoIconGlyph.ArrowClockwise);
        summaryRetry.Click += (_, _) => SummaryRequested?.Invoke(this, EventArgs.Empty);
        _summaryError = Column(context, _summaryErrorText, summaryRetry);
        _summaryPanel = Column(context, Heading(context, Translator.WinoIntelligence_Summary), _summaryBusy, _summaryText, _summaryActions, _summaryError);
        _summaryPanel.ContentDescription = Translator.WinoIntelligence_Summary;

        // Translation form: languages and Translate, busy with Cancel, the result with Show original and Remove, or the failure.
        _source = SettingsBinder.CreateDropdown(context, 0);
        _source.ContentDescription = Translator.WinoIntelligence_SourceLanguage;
        _source.Click += (_, _) => PickLanguage(Translator.WinoIntelligence_SourceLanguage, _sourceOptions, _state.Header.SelectedSourceLanguage, SourceLanguageChanged);
        _target = SettingsBinder.CreateDropdown(context, 0);
        _target.ContentDescription = Translator.WinoIntelligence_TargetLanguage;
        _target.Click += (_, _) => PickLanguage(Translator.WinoIntelligence_TargetLanguage, _targetOptions, _state.Header.SelectedTargetLanguage, TargetLanguageChanged);
        // The two languages stack, so their names fit on a phone.
        var pickers = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical };
        pickers.AddView(_source, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        pickers.AddView(_target, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_xs) });
        var translateRun = SettingsBinder.CreateButton(context, Translator.WinoIntelligence_Translate, outlined: false);
        translateRun.Click += (_, _) => TranslateRequested?.Invoke(this, EventArgs.Empty);
        var translateClose = TextButton(context, Translator.WinoIntelligence_ClosePanel, WinoIconGlyph.Dismiss);
        translateClose.Click += (_, _) => { _translateOpen = false; Sync(); };
        _translateForm = Column(context, pickers, Wrap(context, translateRun, translateClose));
        var translateCancel = TextButton(context, Translator.Buttons_Cancel);
        translateCancel.Click += (_, _) => TranslationCancelRequested?.Invoke(this, EventArgs.Empty);
        _translateBusy = Row(context, Spinner(context), Label(context, Translator.WinoIntelligence_Translating, WinoTextStyle.BodySecondary), translateCancel);
        _translateResultText = Label(context, string.Empty, WinoTextStyle.BodySecondary);
        _translateToggle = TextButton(context, Translator.WinoIntelligence_ShowOriginal);
        _translateToggle.Click += (_, _) => TranslationToggleRequested?.Invoke(this, EventArgs.Empty);
        var translateRemove = TextButton(context, Translator.WinoIntelligence_RemoveTranslation, WinoIconGlyph.Dismiss);
        translateRemove.Click += (_, _) => TranslationRemoveRequested?.Invoke(this, EventArgs.Empty);
        _translateResult = Column(context, _translateResultText, Wrap(context, _translateToggle, translateRemove));
        _translateErrorText = Label(context, string.Empty, WinoTextStyle.Body);
        _translateErrorText.SetTextColor(WinoColors.Critical(context));
        var translateRetry = TextButton(context, Translator.WinoIntelligence_RetryProcess, WinoIconGlyph.ArrowClockwise);
        translateRetry.Click += (_, _) => TranslateRequested?.Invoke(this, EventArgs.Empty);
        _translateError = Column(context, _translateErrorText, translateRetry);
        _translatePanel = Column(context, Heading(context, Translator.WinoIntelligence_TranslateMessage), _translateForm, _translateBusy, _translateResult, _translateError);
        _translatePanel.ContentDescription = Translator.WinoIntelligence_TranslateMessage;

        _body = Column(context, _fullLine, _facts, _translatePanel, _summaryPanel);
        _body.SetPadding(indent + WinoTokens.Px(context, Resource.Dimension.wino_space_m), 0, WinoTokens.Px(context, Resource.Dimension.wino_space_m), WinoTokens.Px(context, Resource.Dimension.wino_space_m));
        AddView(_body, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _cornerTranslate = IconButton(context, WinoIconGlyph.Translate, Translator.WinoIntelligence_Translate);
        _cornerTranslate.Click += (_, _) => ToggleTranslate();
        _cornerSummarize = IconButton(context, WinoIconGlyph.TextDescription, Translator.WinoIntelligence_Summarize);
        _cornerSummarize.Click += (_, _) => ToggleSummary();
        CornerButtons = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal, Visibility = ViewStates.Gone };
        CornerButtons.AddView(_cornerTranslate);
        CornerButtons.AddView(_cornerSummarize);

        Sync();
    }

    /// <summary>Translate and Summarize for the end of the To line, shown while the card has nothing else to show.</summary>
    public LinearLayout CornerButtons { get; }

    public event EventHandler? LeadInvoked;
    public event EventHandler<MailSuggestionAction>? ActionInvoked;
    public event EventHandler? SummaryRequested;
    public event EventHandler<string>? CopyRequested;
    public event EventHandler? SummaryCancelRequested;
    public event EventHandler? TranslateRequested;
    public event EventHandler? TranslationToggleRequested;
    public event EventHandler? TranslationRemoveRequested;
    public event EventHandler? TranslationCancelRequested;
    public event EventHandler<string>? SourceLanguageChanged;
    public event EventHandler<string>? TargetLanguageChanged;

    public void Update(ReaderIntelligenceCardState state)
    {
        bool languagesChanged = !state.Header.Languages.SequenceEqual(_state.Header.Languages);
        if (!string.Equals(state.Header.ContentKey, _contentKey, StringComparison.Ordinal))
        {
            _contentKey = state.Header.ContentKey;
            _expanded = false;
            _summaryOpen = false;
            _translateOpen = false;
            _lineCut = false;
        }
        _state = state;
        if (languagesChanged)
        {
            _sourceOptions = [.. state.Header.Languages];
            _targetOptions = [.. state.Header.Languages.Where(static language => language.Code.Length > 0)];
        }
        Sync();
    }

    /// <summary>One line for the debug commands.</summary>
    public string Dump()
        => $"visible={Visibility} row={_row.Visibility} expanded={_expanded} lead=\"{_lead.Text}\" line=\"{_fullLine.Text}\" tiles={_tiles.ChildCount} facts={_facts.ChildCount} " +
           $"translate={_translate.Visibility} summarize={_summarize.Visibility} chevron={_chevron.Visibility} corner={CornerButtons.Visibility}";

    private void ToggleExpanded()
    {
        if (!CanExpand) return;
        _expanded = !_expanded;
        if (!_expanded) { _summaryOpen = false; _translateOpen = false; }
        Sync();
    }

    private void ToggleTranslate()
    {
        _translateOpen = !_translateOpen || !_expanded;
        if (_translateOpen) { _summaryOpen = false; _expanded = true; }
        Sync();
    }

    private void ToggleSummary()
    {
        bool opening = !_summaryOpen || !_expanded;
        _summaryOpen = opening;
        if (opening)
        {
            _translateOpen = false;
            _expanded = true;
        }
        Sync();
        if (opening && _state.Header.SummaryState is WinoIntelligenceFeatureState.Idle && string.IsNullOrEmpty(_state.SummaryErrorText))
            SummaryRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool HasFactRows => _state.Suggestions.Count > 1 || (_state.Primary is { } primary && primary.Actions.Count > 1);

    private bool CanExpand => _lineCut || HasFactRows || _summaryOpen || _translateOpen;

    private bool HasLead => _state.HasSuggestions || _state.CanProcess;

    private void Sync()
    {
        if (_syncing || Context is not { } context) return;
        _syncing = true;
        try
        {
            var state = _state;
            SyncLead(context, state);
            var line = SyncLine(context, state);
            SyncTiles(context, state);

            bool running = state.IsIntelligenceVisible && state.Header.IsProcessingRunning && !state.HasSummary && !state.HasSuggestions;
            Show(_statusSpinner, running);

            bool rowEmpty = !HasLead && line.Length == 0 && _tiles.ChildCount == 0;
            bool hasPanel = (_summaryOpen && state.CanSummarize) || (_translateOpen && state.CanTranslate) || state.Header.HasTranslationResult;
            bool hasContent = !rowEmpty || hasPanel;
            Show(_row, !rowEmpty);
            Show(_below, _lineBelow.Visibility == ViewStates.Visible || _tiles.ChildCount > 0);
            Show(_spacer, _lineTop.Visibility != ViewStates.Visible);

            Show(_translate, state.CanTranslate);
            Show(_summarize, state.CanSummarize);
            _translate.Checked = _translateOpen && _expanded;
            _summarize.Checked = _summaryOpen && _expanded;
            bool inCorner = rowEmpty && (state.CanTranslate || state.CanSummarize);
            Show(CornerButtons, inCorner);
            Show(_cornerTranslate, state.CanTranslate);
            Show(_cornerSummarize, state.CanSummarize);

            if (rowEmpty && hasPanel) _expanded = true;
            bool expanded = _expanded && CanExpand;
            Show(_chevron, CanExpand && !rowEmpty);
            SetGlyph(_chevron, expanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown);
            _chevron.ContentDescription = WinoIntelligenceHeaderText.ExpansionText(expanded);
            _row.Clickable = CanExpand;
            _row.ContentDescription = $"{(state.IsIntelligenceVisible ? Translator.WinoIntelligence_HeaderTitle : Translator.MailSuggestion_Header)}, {line}";
            if (CanExpand) ViewCompat.SetStateDescription(_row, WinoIntelligenceHeaderText.ExpansionText(expanded));
            else ViewCompat.SetStateDescription(_row, (string?)null);

            Show(_body, expanded);
            _fullLine.Text = line;
            Show(_fullLine, expanded && _lineCut);
            SyncFacts(context, state, expanded);
            SyncSummary(state, expanded);
            SyncTranslate(state, expanded);
            Show(this, hasContent);
        }
        finally { _syncing = false; }
    }

    private void SyncLead(Context context, ReaderIntelligenceCardState state)
    {
        if (state.Primary is not null)
        {
            Show(_lead, !state.IsLeadStatus);
            Show(_leadStatus, state.IsLeadStatus);
            _leadStatusText.Text = state.LeadLabel;
            _lead.Text = state.LeadLabel;
            SetIcon(_lead, state.LeadGlyph);
            _lead.ContentDescription = string.IsNullOrWhiteSpace(state.LeadTooltip) ? state.LeadLabel : $"{state.LeadLabel}, {state.LeadTooltip}";
            AndroidX.AppCompat.Widget.TooltipCompat.SetTooltipText(_lead, state.LeadTooltip);
            return;
        }

        Show(_leadStatus, false);
        Show(_lead, state.CanProcess);
        if (state.CanProcess)
        {
            bool retry = state.Header.ProcessingState == WinoIntelligenceProcessingState.Failed;
            _lead.Text = WinoIntelligenceHeaderText.ProcessTitle(state.Header.ProcessingState);
            SetIcon(_lead, retry ? WinoIconGlyph.ArrowClockwise : WinoIconGlyph.None);
            _lead.ContentDescription = Translator.WinoIntelligence_ProcessAutomation;
        }
    }

    /// <summary>The summary, else the first suggestion ("Kind  Value  place"), else the status; under the lead when there is one.</summary>
    private string SyncLine(Context context, ReaderIntelligenceCardState state)
    {
        Java.Lang.ICharSequence text;
        string plain;
        if (state.HasSummary)
        {
            plain = state.Header.BriefingFactText;
            text = new Java.Lang.String(plain);
        }
        else if (state.Primary is { } primary && !state.IsLeadFact)
        {
            var builder = new SpannableStringBuilder();
            Append(builder, primary.KindLabel + "  ", WinoColors.SecondaryText(context), false);
            Append(builder, primary.Title, WinoColors.PrimaryText(context), true);
            if (!string.IsNullOrWhiteSpace(primary.Location)) Append(builder, "  " + primary.Location, WinoColors.TertiaryText(context), false);
            text = builder;
            plain = builder.ToString();
        }
        else
        {
            plain = state.StatusText;
            var builder = new SpannableStringBuilder();
            Append(builder, plain, WinoColors.SecondaryText(context), false);
            text = builder;
        }

        var shown = HasLead ? _lineBelow : _lineTop;
        var other = HasLead ? _lineTop : _lineBelow;
        shown.TextFormatted = text;
        Show(shown, plain.Length > 0);
        other.Text = string.Empty;
        Show(other, false);
        shown.Post(() => CheckCut(shown));
        return plain;
    }

    private void CheckCut(TextView line)
    {
        bool cut = line.Visibility == ViewStates.Visible && line.Layout is { } layout && layout.LineCount > 0 && layout.GetEllipsisCount(layout.LineCount - 1) > 0;
        if (cut == _lineCut) return;
        _lineCut = cut;
        Sync();
    }

    private void SyncTiles(Context context, ReaderIntelligenceCardState state)
    {
        _tiles.RemoveAllViews();
        if (!state.IsIntelligenceVisible) return;
        int gap = WinoTokens.Px(context, Resource.Dimension.wino_space_m);
        foreach (var tile in state.Header.Tiles)
        {
            var color = tile.IsWarning ? WinoColors.Caution(context) : WinoColors.TertiaryText(context);
            var item = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal, Focusable = true };
            item.SetGravity(GravityFlags.CenterVertical);
            item.ContentDescription = string.IsNullOrWhiteSpace(tile.AccessibleText) ? tile.Text : tile.AccessibleText;
            AndroidX.AppCompat.Widget.TooltipCompat.SetTooltipText(item, tile.AccessibleText);
            if (!string.IsNullOrWhiteSpace(tile.Glyph))
            {
                var glyph = new ImageView(context) { ImportantForAccessibility = ImportantForAccessibility.No };
                glyph.SetImageDrawable(new WinoGlyphDrawable(context, tile.Glyph, 12, color));
                item.AddView(glyph, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = WinoUnits.Dp(context, 4) });
            }
            if (!tile.IsAlwaysIconOnly)
            {
                var label = Label(context, tile.Text, WinoTextStyle.Caption, 1);
                label.SetTextColor(tile.IsWarning ? WinoColors.SecondaryText(context) : WinoColors.TertiaryText(context));
                label.ImportantForAccessibility = ImportantForAccessibility.No;
                item.AddView(label);
            }
            _tiles.AddView(item, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = gap });
        }
    }

    private void SyncFacts(Context context, ReaderIntelligenceCardState state, bool expanded)
    {
        _facts.RemoveAllViews();
        if (!expanded) { Show(_facts, false); return; }
        for (int index = 0; index < state.Suggestions.Count; index++)
        {
            var suggestion = state.Suggestions[index];
            // The lead fact has a row only when it offers more than the lead's action, and then lists only the others.
            var actions = index == 0 ? suggestion.Actions.Skip(1).ToList() : suggestion.Actions.ToList();
            if (actions.Count == 0) continue;
            _facts.AddView(FactRow(context, suggestion, actions), new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = _facts.ChildCount == 0 ? 0 : WinoTokens.Px(context, Resource.Dimension.wino_space_s)
            });
        }
        Show(_facts, _facts.ChildCount > 0);
    }

    /// <summary>"icon Kind  Value  place" on one line, then the fact's actions as buttons.</summary>
    private View FactRow(Context context, MailSuggestionViewModel suggestion, IReadOnlyList<MailSuggestionAction> actions)
    {
        var builder = new SpannableStringBuilder();
        Append(builder, suggestion.KindLabel + "  ", WinoColors.SecondaryText(context), false);
        Append(builder, suggestion.Title, WinoColors.PrimaryText(context), true);
        if (!string.IsNullOrWhiteSpace(suggestion.Location)) Append(builder, "  " + suggestion.Location, WinoColors.TertiaryText(context), false);
        var text = Label(context, string.Empty, WinoTextStyle.Body, 2);
        text.TextFormatted = builder;
        var icon = new WinoIconView(context) { Icon = suggestion.Glyph, GlyphSize = 14, Gravity = GravityFlags.Center, ImportantForAccessibility = ImportantForAccessibility.No };
        icon.SetTextColor(WinoColors.SecondaryText(context));
        var line = Row(context, icon, text);
        ((LayoutParams)text.LayoutParameters!).Weight = 1;
        text.LayoutParameters.Width = 0;

        var buttons = new List<View>();
        foreach (var action in actions)
        {
            bool done = suggestion.IsChecked && (action.Kind == MailSuggestionActionKind.Copy || suggestion.DoneText is not null);
            string label = done ? suggestion.DoneText ?? Translator.MailSuggestion_Copied : action.Label;
            var button = TextButton(context, label, done ? WinoIconGlyph.Checkmark : action.Glyph);
            button.ContentDescription = $"{label}, {suggestion.AccessibleName}";
            AndroidX.AppCompat.Widget.TooltipCompat.SetTooltipText(button, suggestion.SourceText);
            button.Click += (_, _) => ActionInvoked?.Invoke(this, action);
            buttons.Add(button);
        }
        return Column(context, line, Wrap(context, [.. buttons]));
    }

    private void SyncSummary(ReaderIntelligenceCardState state, bool expanded)
    {
        bool open = expanded && _summaryOpen && state.CanSummarize;
        Show(_summaryPanel, open);
        bool busy = state.Header.SummaryState == WinoIntelligenceFeatureState.Busy;
        Show(_summaryBusy, busy);
        bool done = state.Header.SummaryState == WinoIntelligenceFeatureState.Done && !string.IsNullOrWhiteSpace(state.Header.SummaryText);
        _summaryText.Text = state.Header.SummaryText ?? string.Empty;
        Show(_summaryText, done);
        Show(_summaryActions, done);
        bool failed = !busy && !done && !string.IsNullOrEmpty(state.SummaryErrorText);
        _summaryErrorText.Text = state.SummaryErrorText;
        Show(_summaryError, failed);
    }

    private void SyncTranslate(ReaderIntelligenceCardState state, bool expanded)
    {
        var header = state.Header;
        bool open = expanded && (_translateOpen || header.HasTranslationResult) && state.CanTranslate;
        Show(_translatePanel, open);
        Show(_translateBusy, header.IsTranslationBusy);
        bool hasResult = header.HasTranslationResult && !header.IsTranslationBusy;
        Show(_translateForm, !header.IsTranslationBusy && !hasResult);
        Show(_translateResult, hasResult);
        _translateResultText.Text = header.IsTranslationApplied
            ? string.Format(CultureInfo.CurrentCulture, Translator.WinoIntelligence_TranslatedFromFormat, state.TranslatedFromLanguage)
            : Translator.WinoIntelligence_OriginalShown;
        _translateToggle.Text = header.IsTranslationApplied ? Translator.WinoIntelligence_ShowOriginal : Translator.WinoIntelligence_ShowTranslation;
        _translateErrorText.Text = state.TranslationErrorText;
        Show(_translateError, !string.IsNullOrEmpty(state.TranslationErrorText) && !header.IsTranslationBusy);
        _source.Text = LanguageLabel(_sourceOptions, header.SelectedSourceLanguage);
        _target.Text = LanguageLabel(_targetOptions, header.SelectedTargetLanguage);
    }

    private static string LanguageLabel(WinoIntelligenceLanguageOption[] options, string code)
    {
        int index = WinoIntelligenceHeaderViewState.LanguageIndex(options, code);
        return index >= 0 ? options[index].Label : string.Empty;
    }

    private void PickLanguage(string title, WinoIntelligenceLanguageOption[] options, string code, EventHandler<string>? changed)
    {
        if (options.Length == 0 || Context is not { } context) return;
        WinoChoiceSheet.Show(context, title, [.. options.Select(static option => option.Label)], WinoIntelligenceHeaderViewState.LanguageIndex(options, code),
            index => { if (index >= 0 && index < options.Length) changed?.Invoke(this, options[index].Code); });
    }

    // ---- helpers --------------------------------------------------------------------------------------------------

    private static void Show(View view, bool visible)
    {
        var state = visible ? ViewStates.Visible : ViewStates.Gone;
        if (view.Visibility != state) view.Visibility = state;
    }

    private static void Append(SpannableStringBuilder builder, string text, Color color, bool medium)
    {
        int start = builder.Length();
        builder.Append(text);
        builder.SetSpan(new ForegroundColorSpan(color), start, builder.Length(), SpanTypes.ExclusiveExclusive);
        if (medium) builder.SetSpan(new TypefaceSpan("sans-serif-medium"), start, builder.Length(), SpanTypes.ExclusiveExclusive);
    }

    private static TextView Label(Context context, string text, WinoTextStyle style, int maxLines = 0)
    {
        var label = WinoTokens.Style(new TextView(context) { Text = text }, style);
        if (maxLines > 0)
        {
            label.SetMaxLines(maxLines);
            label.Ellipsize = TextUtils.TruncateAt.End;
        }
        return label;
    }

    private static TextView Heading(Context context, string text)
    {
        var heading = Label(context, text, WinoTextStyle.CaptionStrong);
        heading.SetTextColor(WinoColors.SecondaryText(context));
        ViewCompat.SetAccessibilityHeading(heading, true);
        return heading;
    }

    private static CircularProgressIndicator Spinner(Context context)
    {
        var spinner = new CircularProgressIndicator(context) { Indeterminate = true, IndicatorSize = WinoUnits.Dp(context, 16), TrackThickness = WinoUnits.Dp(context, 2) };
        spinner.SetIndicatorColor(WinoColors.Accent(context));
        return spinner;
    }

    private static LinearLayout Row(Context context, params View[] views)
    {
        var row = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        int gap = WinoTokens.Px(context, Resource.Dimension.wino_space_s);
        foreach (var view in views)
            row.AddView(view, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = gap });
        return row;
    }

    private static LinearLayout Column(Context context, params View[] views)
    {
        var column = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical };
        int gap = WinoTokens.Px(context, Resource.Dimension.wino_space_xs);
        foreach (var view in views)
            column.AddView(view, new LayoutParams(view is Button ? ViewGroup.LayoutParams.WrapContent : ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = column.ChildCount == 0 ? 0 : gap
            });
        return column;
    }

    /// <summary>Buttons that wrap to the next line when the width runs out.</summary>
    private static View Wrap(Context context, params View[] views)
    {
        var flow = new Google.Android.Material.Chip.ChipGroup(context);
        flow.ChipSpacingHorizontal = WinoTokens.Px(context, Resource.Dimension.wino_space_xs);
        flow.ChipSpacingVertical = 0;
        foreach (var view in views) flow.AddView(view, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        return flow;
    }

    private static MaterialButton TextButton(Context context, string text, WinoIconGlyph glyph = WinoIconGlyph.None)
    {
        var button = new MaterialButton(context, null, Resource.Attribute.borderlessButtonStyle) { Text = text };
        button.SetAllCaps(false);
        button.SetTextColor(WinoColors.Accent(context));
        button.SetMinHeight(WinoUnits.Dp(context, 48));
        button.IconGravity = MaterialButton.IconGravityTextStart;
        int horizontal = WinoTokens.Px(context, Resource.Dimension.wino_space_s);
        button.SetPadding(horizontal, button.PaddingTop, horizontal, button.PaddingBottom);
        SetIcon(button, glyph);
        return button;
    }

    private static void SetIcon(MaterialButton button, WinoIconGlyph glyph)
    {
        if (button.Context is not { } context) return;
        button.Icon = glyph == WinoIconGlyph.None ? null : new WinoGlyphDrawable(context, WinoIcons.Glyph(glyph), 16, WinoColors.Accent(context));
        button.IconTint = ColorStateList.ValueOf(WinoColors.Accent(context));
        button.IconPadding = WinoUnits.Dp(context, 6);
    }

    private static MaterialButton IconButton(Context context, WinoIconGlyph glyph, string label)
    {
        var button = new MaterialButton(context, null, Resource.Attribute.materialIconButtonStyle)
        {
            ContentDescription = label,
            Checkable = true,
            Icon = new WinoGlyphDrawable(context, WinoIcons.Glyph(glyph), 18, WinoColors.SecondaryText(context)),
            IconTint = ColorStateList.ValueOf(WinoColors.SecondaryText(context)),
            IconGravity = MaterialButton.IconGravityTextStart,
            IconPadding = 0
        };
        AndroidX.AppCompat.Widget.TooltipCompat.SetTooltipText(button, label);
        int size = WinoUnits.Dp(context, 48);
        button.LayoutParameters = new LayoutParams(size, size);
        return button;
    }

    private static void SetGlyph(MaterialButton button, WinoIconGlyph glyph)
    {
        if (button.Context is not { } context) return;
        button.Icon = new WinoGlyphDrawable(context, WinoIcons.Glyph(glyph), 18, WinoColors.SecondaryText(context));
    }
}
