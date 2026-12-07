using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.VoiceBubble;
using Wino.Presentation.Linux;

namespace Wino.Mail.Controls.Linux.VoiceBubble;

/// <summary>
/// The GTK voice bubble: the Wino icon with live voice bars while listening, three dots while the plan is prepared,
/// then a confirmation card, a question with a picker, a typed request, or a success or failure line in the same card.
///
/// The control only presents. The shared controller sets the text for a state, calls <see cref="Present"/>, feeds
/// <see cref="UpdateBands"/> while listening and reacts to the events. The host puts <see cref="Root"/> into an
/// undecorated, non-resizable window with the <see cref="WindowCssClass"/> class, which then follows the content's
/// natural size (<see cref="TargetSize"/>). Fades, the analyzing dots and the dismiss countdown run on the root's frame
/// clock while it is mapped; hiding the window ends a running exit at once.
/// </summary>
public sealed partial class WinoVoiceBubble : IVoiceBubbleView, IDisposable
{
    /// <summary>The class the host window carries so its background is transparent around the rounded card.</summary>
    public const string WindowCssClass = "wino-voice-bubble-window";

    private const int LogoSize = 32;
    private const int PanelWidth = 300;
    private const int TranscriptWidth = 291;
    private const int TranscriptHeight = 36;
    private const double DimmedOpacity = 0.65;
    private const string MicrophoneGlyph = "\uE0CD";

    private readonly Gtk.Box _root;
    private readonly Gtk.Overlay _card;
    private readonly Gtk.Box _stack;
    private readonly Gtk.Box _header;
    private readonly Gtk.Overlay _logoOverlay;
    private readonly Gtk.Button _logo;
    private readonly Gtk.Button _cancelBadge;
    private readonly Gtk.Label _completionBadge;
    private readonly Gtk.Button _micButton;
    private readonly VoiceBubbleBars _bars;
    private readonly VoiceBubbleDots _dots;
    private readonly Gtk.Box _inlinePanel;
    private readonly Gtk.Label _inlineText;
    private readonly Gtk.Button _inlineConfirm;
    private readonly Gtk.Button _inlineDecline;
    private readonly Gtk.Box _messagePanel;
    private readonly Gtk.Label _messageGlyph;
    private readonly Gtk.Label _messageText;
    private readonly Gtk.Button _retry;
    private readonly Gtk.Button _dismiss;
    private readonly Gtk.Box _transcriptRow;
    private readonly Gtk.ScrolledWindow _transcriptViewport;
    private readonly Gtk.Label _transcriptText;
    private readonly Gtk.Entry _composeEntry;
    private readonly Gtk.Label _noticeText;
    private readonly Gtk.DrawingArea _countdown;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Box _self;

    private VoiceBubbleState _presentedState = VoiceBubbleState.Hidden;
    private string _composedText = string.Empty;
    private bool _settingComposeText;
    private bool _canSwitchToVoice = true;
    private string? _inputNotice;
    private string? _transcript;
    private string? _interimTranscript;
    private int _version;
    private bool _isShown;
    private bool _isExiting;
    private bool _isPointerOver;
    private bool _transcriptVisible;
    private bool _collapsed;
    private bool _disposed;

    private uint _tick;
    private bool _inFrame;
    private bool _stopAfterFrame;
    private long _lastFrameUs;
    private double _fadeFrom;
    private double _fadeTo;
    private double _fadeSeconds;
    private double _fadeElapsed = -1;
    private bool _fadeEndsExit;
    private double _collapseWait = -1;
    private bool _dotsRunning;
    private double _countdownTotal;
    private double _countdownRemaining = -1;
    private int _exitVersion;

    /// <param name="logoIconName">The icon name of the Wino Mail logo (the application id).</param>
    public WinoVoiceBubble(string logoIconName)
    {
        WinoLiveObjects.Track(this);
        _self = new Box(this);
        var self = _self;

        _logo = Gtk.Button.New();
        var logoImage = Gtk.Image.NewFromIconName(logoIconName);
        logoImage.SetPixelSize(LogoSize);
        _logo.SetChild(logoImage);
        _logo.AddCssClass("flat");
        _logo.AddCssClass("wino-voice-bubble-logo");
        _logo.SetValign(Gtk.Align.Center);
        WinoA11y.LabelWithTooltip(_logo, Translator.Buttons_Send);
        _subscriptions.Add(GtkSignals.OnClicked(_logo, () =>
        {
            if (_presentedState is VoiceBubbleState.Listening or VoiceBubbleState.Composing)
                SendRequested?.Invoke(this, EventArgs.Empty);
        }));

        _cancelBadge = WinoIcons.Button(WinoIconGlyph.Dismiss, Translator.Buttons_Cancel, 8);
        _cancelBadge.AddCssClass("wino-voice-bubble-badge");
        _cancelBadge.SetHalign(Gtk.Align.Start);
        _cancelBadge.SetValign(Gtk.Align.Start);
        _cancelBadge.SetVisible(false);
        _subscriptions.Add(GtkSignals.OnClicked(_cancelBadge, () => CancelRequested?.Invoke(this, EventArgs.Empty)));

        _completionBadge = WinoIcons.Label(WinoIconGlyph.CheckmarkCircleFilled, 14);
        _completionBadge.AddCssClass("wino-voice-bubble-success");
        _completionBadge.AddCssClass("wino-voice-bubble-completion");
        _completionBadge.SetHalign(Gtk.Align.End);
        _completionBadge.SetValign(Gtk.Align.End);
        _completionBadge.SetVisible(false);

        _logoOverlay = Gtk.Overlay.New();
        _logoOverlay.SetChild(_logo);
        _logoOverlay.AddOverlay(_cancelBadge);
        _logoOverlay.AddOverlay(_completionBadge);
        _logoOverlay.SetValign(Gtk.Align.Center);

        _micButton = Gtk.Button.New();
        _micButton.SetChild(WinoIcons.Label(MicrophoneGlyph, 14));
        _micButton.AddCssClass("flat");
        _micButton.SetValign(Gtk.Align.Center);
        _micButton.SetVisible(false);
        WinoA11y.LabelWithTooltip(_micButton, Translator.VoiceBubble_SpeakInstead);
        _subscriptions.Add(GtkSignals.OnClicked(_micButton, () => SwitchToVoiceRequested?.Invoke(this, EventArgs.Empty)));

        _bars = new VoiceBubbleBars();
        _bars.Root.AccessibleRole = Gtk.AccessibleRole.Img;
        WinoA11y.Label(_bars.Root, Translator.VoiceBubble_Listening);
        _dots = new VoiceBubbleDots();
        _dots.Root.AccessibleRole = Gtk.AccessibleRole.Img;
        WinoA11y.Label(_dots.Root, Translator.VoiceBubble_Analyzing);

        _inlineText = InlineLabel();
        _inlineConfirm = TextButton(suggested: true, () => ConfirmRequested?.Invoke(this, EventArgs.Empty));
        _inlineDecline = TextButton(suggested: false, () => CancelRequested?.Invoke(this, EventArgs.Empty));
        _inlinePanel = HStack(8, Glyph(GlyphKind.Question), _inlineText, _inlineDecline, _inlineConfirm);

        _messageGlyph = Glyph(GlyphKind.Success);
        _messageText = InlineLabel();
        _retry = TextButton(suggested: false, () => RetryRequested?.Invoke(this, EventArgs.Empty));
        _dismiss = WinoIcons.Button(WinoIconGlyph.Dismiss, Translator.Buttons_Dismiss, 10);
        _dismiss.SetValign(Gtk.Align.Center);
        _subscriptions.Add(GtkSignals.OnClicked(_dismiss, DismissSelf));
        _messagePanel = HStack(8, _messageGlyph, _messageText, _retry, _dismiss);

        BuildStepsPanel();
        BuildQuestionPanel();

        _header = HStack(8, _logoOverlay, _micButton, _bars.Root, _dots.Root, _inlinePanel, _messagePanel, _stepsPanel, _questionPanel);

        _transcriptText = Gtk.Label.New(string.Empty);
        _transcriptText.SetWrap(true);
        _transcriptText.SetWrapMode(Pango.WrapMode.WordChar);
        _transcriptText.SetMaxWidthChars(1);
        _transcriptText.SetHexpand(true);
        _transcriptText.SetXalign(0);
        _transcriptText.SetYalign(0);
        _transcriptText.AddCssClass("wino-voice-bubble-transcript");
        _transcriptViewport = Gtk.ScrolledWindow.New();
        _transcriptViewport.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.External);
        _transcriptViewport.SetSizeRequest(TranscriptWidth, TranscriptHeight);
        _transcriptViewport.SetChild(_transcriptText);
        var adjustment = _transcriptViewport.GetVadjustment();
        _subscriptions.Add(GtkSignals.OnNotify(adjustment, "upper", () => adjustment.SetValue(Math.Max(0, adjustment.GetUpper() - adjustment.GetPageSize()))));

        _composeEntry = Gtk.Entry.New();
        _composeEntry.AddCssClass("flat");
        _composeEntry.AddCssClass("wino-voice-bubble-compose");
        _composeEntry.SetSizeRequest(TranscriptWidth, -1);
        _composeEntry.SetVisible(false);
        WinoA11y.Label(_composeEntry, Translator.VoiceBubble_ComposePlaceholder);
        _subscriptions.Add(GtkSignals.OnChanged(_composeEntry, ComposeEntryChanged));
        _subscriptions.Add(GtkSignals.Connect<Gtk.Entry>(h => _composeEntry.OnActivate += h, h => _composeEntry.OnActivate -= h, (_, _) =>
        {
            if (_presentedState == VoiceBubbleState.Composing)
                SendRequested?.Invoke(this, EventArgs.Empty);
        }));

        _transcriptRow = HStack(0, _transcriptViewport, _composeEntry);
        _transcriptRow.SetMarginStart(4);

        _noticeText = Gtk.Label.New(string.Empty);
        _noticeText.SetWrap(true);
        _noticeText.SetMaxWidthChars(1);
        _noticeText.SetSizeRequest(TranscriptWidth, -1);
        _noticeText.SetXalign(0);
        _noticeText.SetMarginStart(4);
        _noticeText.AddCssClass("caption");
        _noticeText.AddCssClass("dim-label");
        _noticeText.SetVisible(false);

        _stack = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        _stack.Append(_header);
        _stack.Append(_transcriptRow);
        _stack.Append(_noticeText);

        _countdown = Gtk.DrawingArea.New();
        _countdown.AddCssClass("wino-voice-bubble-bars");
        _countdown.SetContentHeight(2);
        _countdown.SetValign(Gtk.Align.End);
        _countdown.SetCanTarget(false);
        _countdown.SetVisible(false);
        _countdown.SetDrawFunc((_, cr, width, height) => self.Value?.DrawCountdown(cr, width, height));

        _card = Gtk.Overlay.New();
        _card.SetChild(_stack);
        _card.AddOverlay(_countdown);
        _card.AddCssClass("wino-voice-bubble");
        _card.SetOverflow(Gtk.Overflow.Hidden);
        _card.SetFocusable(true);
        _card.SetHalign(Gtk.Align.Start);
        _card.SetValign(Gtk.Align.Start);
        _card.SetOpacity(0);
        WinoA11y.Label(_card, Translator.VoiceControlSettings_Title);

        _root = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        _root.AddCssClass("wino-voice-bubble-host");
        _root.Append(_card);

        var motion = Gtk.EventControllerMotion.New();
        _card.AddController(motion);
        _subscriptions.Add(GtkSignals.Connect<Gtk.EventControllerMotion, Gtk.EventControllerMotion.EnterSignalArgs>(h => motion.OnEnter += h, h => motion.OnEnter -= h, (_, _) => SetPointerOver(true)));
        _subscriptions.Add(GtkSignals.Connect<Gtk.EventControllerMotion>(h => motion.OnLeave += h, h => motion.OnLeave -= h, (_, _) => SetPointerOver(false)));

        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _root.AddController(keys);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) => HandleKey(args.Keyval), false));

        _subscriptions.Add(GtkSignals.Connect<Gtk.Widget>(h => _root.OnMap += h, h => _root.OnMap -= h, (_, _) => OnMapped()));
        _subscriptions.Add(GtkSignals.Connect<Gtk.Widget>(h => _root.OnUnmap += h, h => _root.OnUnmap -= h, (_, _) => OnUnmapped()));

        ApplyContent(VoiceBubbleState.Listening);
        ResetToHidden();
    }

    /// <summary>The widget the host window shows.</summary>
    public Gtk.Widget Root => _root;

    /// <summary>The window size the content needs, shadow margin included; raised with <see cref="TargetSizeChanged"/>.</summary>
    public VoiceBubbleSize TargetSize { get; private set; }

    /// <summary>Raised after the content changed size, for a host that sizes its window itself.</summary>
    public event EventHandler<VoiceBubbleSize>? TargetSizeChanged;

    public event EventHandler? SendRequested;

    public event EventHandler? CancelRequested;

    public event EventHandler? ConfirmRequested;

    public event EventHandler? RetryRequested;

    public event EventHandler? Dismissed;

    public event EventHandler? ExitCompleted;

    public event EventHandler<string>? QuestionFilterChanged;

    public event EventHandler<VoiceBubbleChoice>? ChoiceSelected;

    public event EventHandler<string>? ComposedTextChanged;

    public event EventHandler? SwitchToVoiceRequested;

    public VoiceBubbleState State { get; private set; } = VoiceBubbleState.Hidden;

    public VoiceBubbleInputMode InputMode { get; set; }

    public int SuccessDismissMilliseconds { get; set; } = 3000;

    public int FailureDismissMilliseconds { get; set; } = 6000;

    public bool IsCountdownVisible { get; set; } = true;

    public bool CanRetry { get; set; } = true;

    public bool ShowsTranscript { get; set; }

    public string ListeningText { get; set; } = string.Empty;

    public string ConfirmText { get; set; } = string.Empty;

    public string DeclineText { get; set; } = string.Empty;

    public string RetryText { get; set; } = string.Empty;

    public string ConfirmSelectedText { get; set; } = string.Empty;

    public string NoticeTitle { get; set; } = string.Empty;

    public string QuestionSearchPlaceholder { get; set; } = string.Empty;

    public string QuestionEmptyText { get; set; } = string.Empty;

    public string QuestionCancelText { get; set; } = string.Empty;

    public string? QuestionText { get; set; }

    public string? QuestionCaption { get; set; }

    public bool IsQuestionSearchable { get; set; } = true;

    public VoiceBubbleText? Message { get; set; }

    public VoiceBubbleText? ConfirmationText { get; set; }

    public IReadOnlyList<VoiceBubbleStep>? ConfirmationSteps { get; set; }

    public IReadOnlyList<VoiceBubbleStepGroup>? ConfirmationGroups { get; set; }

    public string? Transcript
    {
        get => _transcript;
        set
        {
            _transcript = value;
            RefreshTranscript();
        }
    }

    public string? InterimTranscript
    {
        get => _interimTranscript;
        set
        {
            _interimTranscript = value;
            RefreshTranscript();
        }
    }

    public string ComposedText
    {
        get => _composedText;
        set
        {
            _composedText = value ?? string.Empty;
            if (_composeEntry.GetText() != _composedText)
            {
                _settingComposeText = true;
                _composeEntry.SetText(_composedText);
                _composeEntry.SetPosition(-1);
                _settingComposeText = false;
            }
        }
    }

    public string ComposePlaceholder
    {
        get => _composeEntry.GetPlaceholderText() ?? string.Empty;
        set => _composeEntry.SetPlaceholderText(value ?? string.Empty);
    }

    public bool CanSwitchToVoice
    {
        get => _canSwitchToVoice;
        set
        {
            _canSwitchToVoice = value;
            UpdateComposeChrome();
        }
    }

    public string? InputNotice
    {
        get => _inputNotice;
        set
        {
            _inputNotice = value;
            UpdateComposeChrome();
            if (_isShown && _presentedState == VoiceBubbleState.Composing) Resize();
        }
    }

    private static bool AnimationsEnabled => Gtk.Settings.GetDefault()?.GtkEnableAnimations != false;

    private bool HasSteps => ConfirmationGroups is { Count: > 0 } || ConfirmationSteps is { Count: > 0 };

    private bool HasWords => !string.IsNullOrWhiteSpace(Transcript) || !string.IsNullOrWhiteSpace(InterimTranscript);

    public void Present(VoiceBubbleState state)
    {
        State = state;
        _version++;
        _countdownRemaining = -1;
        _collapseWait = -1;
        _countdown.SetVisible(false);

        if (state == VoiceBubbleState.Hidden)
        {
            var previous = _presentedState;
            _presentedState = VoiceBubbleState.Hidden;
            _dotsRunning = false;
            if (_isShown && !_isExiting) PlayExit(previous == VoiceBubbleState.Success);
            UpdateBadges();
            return;
        }

        var wasShown = _isShown && !_isExiting;
        _presentedState = state;
        _collapsed = false;
        _completionBadge.SetVisible(false);
        ApplyContent(state);
        Resize();
        _isShown = true;
        _isExiting = false;
        _fadeEndsExit = false;
        PlayEnter(wasShown);
        UpdateBadges();
        StartCountdown(state);
        Focus(state);
    }

    public void UpdateBands(ReadOnlySpan<float> bands)
    {
        if (_presentedState == VoiceBubbleState.Listening) _bars.SetBands(bands);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopTick();
        _self.Value = null;
        _bars.Detach();
        _dots.Detach();
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        DisposeStepSubscriptions();
        DisposeChoiceSubscriptions();
    }

    /// <summary>One line per part for diagnostics.</summary>
    public string Describe()
        => $"state={State} presented={_presentedState} shown={_isShown} exiting={_isExiting} collapsed={_collapsed} opacity={_card.GetOpacity():0.00} " +
           $"size={TargetSize.Width}x{TargetSize.Height} transcript={_transcriptRow.GetVisible()} countdown={(_countdownRemaining < 0 ? "off" : _countdownRemaining.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))} " +
           $"choices={_choices.Count} selected={_selectedChoice} ticking={_tick != 0}";

    private void ApplyContent(VoiceBubbleState state)
    {
        var isCard = state == VoiceBubbleState.Question || (state == VoiceBubbleState.Confirmation && HasSteps);

        _logoOverlay.SetVisible(!isCard);
        _logo.SetSensitive(state is VoiceBubbleState.Listening or VoiceBubbleState.Composing);
        _bars.Root.SetVisible(state == VoiceBubbleState.Listening);
        _dots.Root.SetVisible(state == VoiceBubbleState.Analyzing);
        _inlinePanel.SetVisible(state == VoiceBubbleState.Confirmation && !HasSteps);
        _stepsPanel.SetVisible(state == VoiceBubbleState.Confirmation && HasSteps);
        _messagePanel.SetVisible(state is VoiceBubbleState.Success or VoiceBubbleState.Failed);
        _questionPanel.SetVisible(state == VoiceBubbleState.Question);
        if (isCard) SetMargins(_stack, 8, 12, 12, 12);
        else ApplyCompactLayout(state);

        if (state == VoiceBubbleState.Listening) _bars.Reset();
        _dotsRunning = state == VoiceBubbleState.Analyzing && AnimationsEnabled;
        _dots.Time = _dotsRunning ? 0 : -1;
        if (_dotsRunning) EnsureTick();

        switch (state)
        {
            case VoiceBubbleState.Confirmation when HasSteps:
                BuildSteps();
                break;
            case VoiceBubbleState.Confirmation:
                _inlineText.SetMarkup(Markup(ConfirmationText));
                SetButtonText(_inlineConfirm, ConfirmText);
                SetButtonText(_inlineDecline, DeclineText);
                break;
            case VoiceBubbleState.Success or VoiceBubbleState.Failed:
                ApplyGlyph(_messageGlyph, state == VoiceBubbleState.Success ? GlyphKind.Success : GlyphKind.Error);
                _messageText.SetMarkup(Markup(Message));
                SetButtonText(_retry, RetryText);
                _retry.SetVisible(state == VoiceBubbleState.Failed && CanRetry);
                _dismiss.SetVisible(state == VoiceBubbleState.Failed);
                break;
            case VoiceBubbleState.Question:
                ApplyQuestion();
                break;
        }

        _transcriptVisible = IsTranscriptVisible(state);
        _bars.SetWide(_transcriptVisible);
        UpdateTranscriptText();
        UpdateComposeChrome();
    }

    private void ApplyCompactLayout(VoiceBubbleState state)
        => SetMargins(_stack, 5, state is VoiceBubbleState.Success or VoiceBubbleState.Failed or VoiceBubbleState.Confirmation ? 10 : 5, 5, 5);

    private void UpdateComposeChrome()
    {
        var composing = _presentedState == VoiceBubbleState.Composing;
        _micButton.SetVisible(composing && _canSwitchToVoice);
        _noticeText.SetText(_inputNotice ?? string.Empty);
        _noticeText.SetVisible(composing && !string.IsNullOrWhiteSpace(_inputNotice));
    }

    private void ComposeEntryChanged()
    {
        if (_settingComposeText) return;
        _composedText = _composeEntry.GetText();
        ComposedTextChanged?.Invoke(this, _composedText);
    }

    private void Focus(VoiceBubbleState state)
    {
        if (state == VoiceBubbleState.Composing) _composeEntry.GrabFocusWithoutSelecting();
        else FocusTarget(state).GrabFocus();
    }

    private Gtk.Widget FocusTarget(VoiceBubbleState state) => state switch
    {
        VoiceBubbleState.Composing => _composeEntry,
        VoiceBubbleState.Question when IsQuestionSearchable => _questionSearch,
        VoiceBubbleState.Question when FirstChoiceButton() is { } button => button,
        _ => _card,
    };

    private void Resize()
    {
        _root.Measure(Gtk.Orientation.Horizontal, -1, out _, out var width, out _, out _);
        _root.Measure(Gtk.Orientation.Vertical, width, out _, out var height, out _, out _);
        var size = new VoiceBubbleSize(width, height);
        if (size == TargetSize) return;
        TargetSize = size;
        TargetSizeChanged?.Invoke(this, size);
    }

    private void PlayEnter(bool wasShown)
    {
        if (wasShown && _card.GetOpacity() >= 1 && _fadeElapsed < 0) return;
        if (!AnimationsEnabled)
        {
            _fadeElapsed = -1;
            _card.SetOpacity(1);
            return;
        }
        StartFade(1, 0.16, endsExit: false);
    }

    /// <summary>A finished command shrinks to the Wino icon with a check before it fades; every other state just fades.</summary>
    private void PlayExit(bool collapse)
    {
        _isExiting = true;
        _exitVersion = _version;

        if (!_root.GetMapped() || !AnimationsEnabled)
        {
            FinishExit(_exitVersion);
            return;
        }

        if (!collapse)
        {
            StartFade(0, 0.18, endsExit: true);
            return;
        }

        _collapsed = true;
        _logoOverlay.SetVisible(true);
        _logo.SetSensitive(false);
        foreach (var widget in (Gtk.Widget[])[_bars.Root, _dots.Root, _inlinePanel, _stepsPanel, _messagePanel, _questionPanel, _micButton, _noticeText])
            widget.SetVisible(false);
        _transcriptVisible = false;
        _transcriptRow.SetVisible(false);
        SetMargins(_stack, 5, 5, 5, 5);
        _completionBadge.SetVisible(true);
        Resize();
        _collapseWait = 0.52;
        EnsureTick();
    }

    private void FinishExit(int version)
    {
        if (version != _version) return;
        ResetToHidden();
        ExitCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void ResetToHidden()
    {
        _isShown = false;
        _isExiting = false;
        _collapsed = false;
        _fadeElapsed = -1;
        _collapseWait = -1;
        _dotsRunning = false;
        _completionBadge.SetVisible(false);
        _card.SetOpacity(0);
    }

    private void DismissSelf()
    {
        if (State == VoiceBubbleState.Hidden) return;
        Present(VoiceBubbleState.Hidden);
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private void SetPointerOver(bool over)
    {
        _isPointerOver = over;
        UpdateBadges();
        _countdown.QueueDraw();
    }

    private void UpdateBadges()
    {
        var showCancel = _isPointerOver && !_collapsed && _presentedState is VoiceBubbleState.Listening or VoiceBubbleState.Composing or VoiceBubbleState.Analyzing;
        _cancelBadge.SetVisible(showCancel);
    }

    private bool HandleKey(uint keyval)
    {
        if (keyval == Gdk.Constants.KEY_Escape)
        {
            switch (_presentedState)
            {
                case VoiceBubbleState.Listening or VoiceBubbleState.Composing or VoiceBubbleState.Analyzing or VoiceBubbleState.Confirmation or VoiceBubbleState.Question:
                    CancelRequested?.Invoke(this, EventArgs.Empty);
                    return true;
                case VoiceBubbleState.Success or VoiceBubbleState.Failed:
                    DismissSelf();
                    return true;
            }
            return false;
        }

        if (keyval is Gdk.Constants.KEY_Return or Gdk.Constants.KEY_KP_Enter && _presentedState == VoiceBubbleState.Listening)
        {
            SendRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }

        return false;
    }

    private void StartCountdown(VoiceBubbleState state)
    {
        if (state is not (VoiceBubbleState.Success or VoiceBubbleState.Failed)) return;
        var delay = (state == VoiceBubbleState.Success ? SuccessDismissMilliseconds : FailureDismissMilliseconds) / 1000.0;
        if (delay <= 0) return;
        _countdownTotal = delay;
        _countdownRemaining = delay;
        _countdown.SetVisible(IsCountdownVisible);
        _countdown.QueueDraw();
        EnsureTick();
    }

    private void DrawCountdown(Cairo.Context cr, int width, int height)
    {
        if (_countdownRemaining < 0 || _countdownTotal <= 0) return;
        _countdown.GetColor(out var color);
        cr.SetSourceRgba(color.Red, color.Green, color.Blue, color.Alpha * 0.75);
        cr.Rectangle(0, 0, width * Math.Clamp(_countdownRemaining / _countdownTotal, 0, 1), height);
        cr.Fill();
    }

    private bool IsTranscriptVisible(VoiceBubbleState state)
        => state == VoiceBubbleState.Composing
           || (ShowsTranscript && (state == VoiceBubbleState.Listening || (state == VoiceBubbleState.Analyzing && HasWords)));

    /// <summary>New words only scroll the transcript; the bubble resizes only when the transcript row appears or goes.</summary>
    private void RefreshTranscript()
    {
        if (!_isShown || _collapsed || _presentedState is not (VoiceBubbleState.Listening or VoiceBubbleState.Analyzing)) return;

        var visible = IsTranscriptVisible(_presentedState);
        if (visible != _transcriptVisible)
        {
            _transcriptVisible = visible;
            _bars.SetWide(visible);
            UpdateTranscriptText();
            Resize();
            return;
        }

        UpdateTranscriptText();
    }

    private void UpdateTranscriptText()
    {
        _transcriptRow.SetVisible(_transcriptVisible);
        var composing = _presentedState == VoiceBubbleState.Composing;
        _composeEntry.SetVisible(composing);
        _transcriptViewport.SetVisible(!composing);
        if (!_transcriptVisible || composing) return;

        var heard = Transcript?.Trim() ?? string.Empty;
        var pending = InterimTranscript?.Trim() ?? string.Empty;
        string markup;
        if (heard.Length == 0 && pending.Length == 0) markup = "<span alpha=\"55%\">" + Escape(ListeningText) + "</span>";
        else
        {
            markup = Escape(heard);
            if (pending.Length > 0) markup += "<span alpha=\"45%\">" + (heard.Length > 0 ? " " : string.Empty) + Escape(pending) + "</span>";
        }
        _transcriptText.SetMarkup(markup);
        _transcriptText.SetOpacity(_presentedState == VoiceBubbleState.Analyzing ? DimmedOpacity : 1);
    }

    private void StartFade(double to, double seconds, bool endsExit)
    {
        _fadeFrom = _card.GetOpacity();
        _fadeTo = to;
        _fadeSeconds = seconds;
        _fadeElapsed = 0;
        _fadeEndsExit = endsExit;
        EnsureTick();
    }

    private void OnMapped()
    {
        EnsureTick();
        if (_isShown && !_isExiting) Focus(_presentedState);
    }

    private void OnUnmapped()
    {
        StopTick();
        if (_isExiting) FinishExit(_exitVersion);
        else if (_fadeElapsed >= 0)
        {
            _fadeElapsed = -1;
            _card.SetOpacity(_fadeTo);
        }
    }

    private bool HasAnimation => _fadeElapsed >= 0 || _collapseWait >= 0 || _dotsRunning || _countdownRemaining >= 0;

    private void EnsureTick()
    {
        if (_tick != 0 || _disposed || !HasAnimation || !_root.GetMapped()) return;
        var self = _self;
        _lastFrameUs = 0;
        _tick = _root.AddTickCallback((_, clock) => self.Value is { } bubble && bubble.OnFrame(clock.GetFrameTime()));
    }

    private void StopTick()
    {
        if (_tick == 0) return;
        if (_inFrame)
        {
            _stopAfterFrame = true;
            return;
        }
        _root.RemoveTickCallback(_tick);
        _tick = 0;
    }

    private bool OnFrame(long frameUs)
    {
        _inFrame = true;
        try
        {
            Step(frameUs);
        }
        finally
        {
            _inFrame = false;
        }

        if (!_stopAfterFrame && HasAnimation && !_disposed) return true;
        // The id is cleared before returning false: removing a finished callback logs a GTK critical.
        _stopAfterFrame = false;
        _tick = 0;
        return false;
    }

    private void Step(long frameUs)
    {
        var delta = _lastFrameUs == 0 ? 0 : Math.Clamp((frameUs - _lastFrameUs) / 1_000_000.0, 0, 0.1);
        _lastFrameUs = frameUs;

        if (_fadeElapsed >= 0)
        {
            _fadeElapsed += delta;
            var t = Math.Min(1, _fadeElapsed / _fadeSeconds);
            var eased = _fadeTo > _fadeFrom ? 1 - Math.Pow(1 - t, 3) : t * t * t;
            _card.SetOpacity(_fadeFrom + (_fadeTo - _fadeFrom) * eased);
            if (t >= 1)
            {
                _fadeElapsed = -1;
                if (_fadeEndsExit) FinishExit(_exitVersion);
            }
        }

        if (_collapseWait >= 0)
        {
            _collapseWait -= delta;
            if (_collapseWait < 0) StartFade(0, 0.26, endsExit: true);
        }

        if (_dotsRunning) _dots.Time += delta;

        if (_countdownRemaining >= 0)
        {
            if (!_isPointerOver) _countdownRemaining = Math.Max(0, _countdownRemaining - delta);
            _countdown.QueueDraw();
            if (_countdownRemaining <= 0)
            {
                _countdownRemaining = -1;
                DismissSelf();
            }
        }
    }

    private static void SetMargins(Gtk.Widget widget, int top, int end, int bottom, int start)
    {
        widget.SetMarginTop(top);
        widget.SetMarginEnd(end);
        widget.SetMarginBottom(bottom);
        widget.SetMarginStart(start);
    }

    private sealed class Box(WinoVoiceBubble value)
    {
        public WinoVoiceBubble? Value { get; set; } = value;
    }
}

/// <summary>The window size a <see cref="WinoVoiceBubble"/> needs, in logical pixels.</summary>
public readonly record struct VoiceBubbleSize(int Width, int Height);
