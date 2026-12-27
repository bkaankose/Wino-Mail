using System.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Editor;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Rendering;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Mcp;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using MailView = Wino.Tuval.Gtk.MailView;

namespace Wino.Mail.Linux.Views.Mcp;

/// <summary>
/// The small window that asks about one request of an AI app (Windows McpApprovalView): the title, the mail as it goes
/// out or the facts, warnings, the PIN step while Wino is locked, and the answer buttons. It belongs to no other window,
/// so it shows while the main window is hidden, and it does not join the application, so the app's accelerators do not
/// run in it. Closing it refuses the request; the owner hides it. Main thread only.
/// </summary>
internal sealed class McpApprovalWindow : IDisposable
{
    private const int ContentWidth = 416;
    private const int MailHeight = 240;

    // The parts outside the scroll area with their largest content: header bar, warnings, PIN step and buttons.
    private const int ChromeHeight = 380;
    private const int MinimumContentHeight = 160;
    private const int FallbackScreenHeight = 768;

    private readonly McpApprovalViewModel _viewModel;
    private readonly IPreferencesService _preferences;
    private readonly LinuxEngineSystemSettings _systemSettings;
    private readonly BindingScope _scope = new();
    private readonly SettingsBinder _bind;
    private readonly Adw.Window _window = Adw.Window.New();
    private readonly Gtk.Box _titleArea = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    private readonly Gtk.ScrolledWindow _scroll = Gtk.ScrolledWindow.New();
    private readonly Gtk.Grid _facts = Table();
    private readonly Gtk.Box _attachments = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
    private readonly Gtk.Box _warnings = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
    private readonly Gtk.PasswordEntry _pin = Gtk.PasswordEntry.New();
    private readonly Adw.Bin _mailHost = Adw.Bin.New();
    private readonly MailView _mailView = new();
    private readonly EngineReaderPresentation _presentation = new();
    private readonly EngineHtmlReaderSession _session;
    private readonly List<WinoInfoBar> _warningBars = [];
    private bool _correctingPin;
    private bool _isRenderWaiting;
    private bool _disposed;

    public McpApprovalWindow(McpApprovalViewModel viewModel, IDispatcher dispatcher, MailEngineHost engineHost, IPreferencesService preferences,
        LinuxEngineSystemSettings systemSettings)
    {
        WinoLiveObjects.Track(this);
        _viewModel = viewModel;
        _preferences = preferences;
        _systemSettings = systemSettings;
        _bind = new SettingsBinder(_scope, dispatcher, static exception => Serilog.Log.Error(exception, "The approval window failed."));
        _session = new EngineHtmlReaderSession(_mailView, engineHost, _presentation);

        _window.SetResizable(false);
        _window.SetContent(Build());

        _scope.Own(GtkSignals.OnNotify(_window, "is-active", () => ActiveChanged?.Invoke()));
        _scope.Own(GtkSignals.OnNotify(Adw.StyleManager.GetDefault(), "dark", ApplyPresentation));
        EventHandler settingsChanged = (_, _) => ApplyPresentation();
        _systemSettings.Changed += settingsChanged;
        _scope.Own(new ActionDisposable(() => _systemSettings.Changed -= settingsChanged));
        _scope.Own(GtkSignals.ConnectReturning<Gtk.Window, bool>(h => _window.OnCloseRequest += h, h => _window.OnCloseRequest -= h, (_, _) =>
        {
            _viewModel.DeclineCommand.Execute(null);
            return true;
        }, true));
        _viewModel.RequestChanged += OnRequestChanged;
        _viewModel.PropertyChanged += OnPropertyChanged;
        OnRequestChanged(this, EventArgs.Empty);
    }

    public Adw.Window Window => _window;

    public bool IsShown => !_disposed && _window.GetVisible();

    public event Action? ActiveChanged;

    /// <summary>Shows the window without asking for the focus: the compositor decides, as for any new window.</summary>
    public void Show()
    {
        if (_disposed) return;
        _scroll.SetMaxContentHeight(Math.Max(MinimumContentHeight, ScreenHeight() - ChromeHeight));
        _window.SetVisible(true);
    }

    public void Hide()
    {
        if (!_disposed) _window.SetVisible(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _viewModel.RequestChanged -= OnRequestChanged;
        _viewModel.PropertyChanged -= OnPropertyChanged;
        ActiveChanged = null;
        _scope.Dispose();
        foreach (var bar in _warningBars) bar.Dispose();
        _ = _session.DisposeAsync();
        _window.Destroy();
        _mailView.Dispose();
    }

    private Gtk.Widget Build()
    {
        var vm = _viewModel;
        // The first focus rests on the title, so a Return or Space typed for another app presses no button here. A label
        // that cannot be selected refuses the focus, so the box around it takes it.
        var title = Label("title-4");
        _titleArea.SetFocusable(true);
        _titleArea.Append(title);
        _bind.Bind(vm, nameof(vm.Title), static s => s.Title, value =>
        {
            title.SetText(value);
            WinoA11y.Label(_titleArea, value);
            _window.SetTitle(value.Length > 0 ? value : Translator.McpApproval_WindowName);
        });

        var detail = Label("dim-label");
        _bind.Bind(vm, nameof(vm.Detail), static s => s.Detail, detail.SetText);
        _bind.Visible(detail, vm, nameof(vm.HasDetail), static s => s.HasDetail);

        _bind.Collection(vm.Facts, ShowFacts);
        _bind.Collection(vm.Attachments, ShowAttachments);
        _bind.Collection(vm.Warnings, ShowWarnings);

        var details = Column();
        foreach (var part in (Gtk.Widget[])[detail, _facts, Mail(), _attachments]) details.Append(part);
        _scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _scroll.SetPropagateNaturalHeight(true);
        _scroll.SetChild(details);

        var separately = Gtk.CheckButton.NewWithLabel(Translator.McpApproval_SendSeparately);
        _bind.Bind(vm, nameof(vm.SendsSeparately), static s => s.SendsSeparately, separately.SetActive);
        _bind.Own(GtkSignals.OnToggled(separately, () => vm.SendsSeparately = separately.GetActive()));
        _bind.Visible(separately, vm, nameof(vm.CanSendSeparately), static s => s.CanSendSeparately);

        var content = Column();
        content.SetSizeRequest(ContentWidth, -1);
        content.SetMarginStart(18);
        content.SetMarginEnd(18);
        content.SetMarginTop(6);
        content.SetMarginBottom(18);
        foreach (var part in (Gtk.Widget[])[_titleArea, _scroll, separately, _warnings, Unlock(), Answers()]) content.Append(part);

        // The window is as wide as its content wants to be, so the clamp keeps an info bar with a long text from widening it.
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(ContentWidth + 36);
        clamp.SetTighteningThreshold(ContentWidth + 36);
        clamp.SetChild(content);

        var header = Adw.HeaderBar.New();
        header.SetTitleWidget(Adw.WindowTitle.New(Translator.McpApproval_WindowName, string.Empty));
        var view = Adw.ToolbarView.New();
        view.AddTopBar(header);
        view.SetContent(clamp);
        return view;
    }

    private Gtk.Box Mail()
    {
        var vm = _viewModel;
        var people = Table();
        var line = 0;
        void Add(string label, Func<McpApprovalViewModel, string> read, bool isSubject = false)
        {
            var name = Name(label);
            var value = Value(label);
            if (isSubject) value.AddCssClass("heading");
            people.Attach(name, 0, line, 1, 1);
            people.Attach(value, 1, line++, 1, 1);
            _bind.Bind(vm, nameof(vm.Mail), read, text =>
            {
                value.SetText(text);
                name.SetVisible(text.Length > 0);
                value.SetVisible(text.Length > 0);
            });
        }

        Add(Translator.McpApproval_From, static s => s.Mail?.From ?? string.Empty);
        Add(Translator.McpApproval_To, static s => s.ToText);
        Add(Translator.McpApproval_Cc, static s => s.CcText);
        Add(Translator.McpApproval_Bcc, static s => s.BccText);
        Add(Translator.McpApproval_Subject, static s => s.Mail?.Subject ?? string.Empty, isSubject: true);

        EngineViewClasses.Mark(_mailView.FocusWidget, readOnly: true);
        _mailHost.AddCssClass("card");
        _mailHost.SetOverflow(Gtk.Overflow.Hidden);
        _mailHost.SetSizeRequest(-1, MailHeight);
        _mailHost.SetChild(_mailView.Widget);

        var mail = Column();
        mail.Append(people);
        mail.Append(_mailHost);
        return _bind.Visible(mail, vm, nameof(vm.HasMail), static s => s.HasMail);
    }

    private Gtk.Box Unlock()
    {
        var vm = _viewModel;
        var text = Label();
        _bind.Bind(vm, nameof(vm.UnlockText), static s => s.UnlockText, text.SetText);

        _pin.SetShowPeekIcon(true);
        _pin.PlaceholderText = Translator.AppLock_PinFieldName;
        WinoA11y.Label(_pin, Translator.AppLock_PinFieldName);
        _bind.Bind(vm, nameof(vm.Pin), static s => s.Pin, value =>
        {
            if (_pin.GetText() != value) _pin.SetText(value);
        });
        _bind.Own(GtkSignals.OnChanged(_pin, PinChanged));
        _bind.Own(GtkSignals.Connect<Gtk.PasswordEntry>(h => _pin.OnActivate += h, h => _pin.OnActivate -= h, (_, _) =>
        {
            if (vm.Pin.Length >= AppLockPinRules.MinimumLength && vm.AcceptCommand.CanExecute(null)) vm.AcceptCommand.Execute(null);
        }));
        _bind.Visible(_pin, vm, nameof(vm.IsPinVisible), static s => s.IsPinVisible);

        var error = Label("error");
        error.AccessibleRole = Gtk.AccessibleRole.Alert;
        _bind.Bind(vm, nameof(vm.ErrorText), static s => s.ErrorText, error.SetText);
        _bind.Visible(error, vm, nameof(vm.HasError), static s => s.HasError);

        var unlock = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        foreach (var part in (Gtk.Widget[])[text, _pin, error]) unlock.Append(part);
        return _bind.Visible(unlock, vm, nameof(vm.IsUnlocking), static s => s.IsUnlocking);
    }

    private Gtk.Box Answers()
    {
        var vm = _viewModel;
        var decline = _bind.Button(vm.DeclineText, vm.DeclineCommand);
        _bind.Bind(vm, nameof(vm.DeclineText), static s => s.DeclineText, decline.SetLabel);
        var accept = _bind.Button(vm.AcceptText, vm.AcceptCommand, suggested: true);
        _bind.Bind(vm, nameof(vm.AcceptText), static s => s.AcceptText, accept.SetLabel);
        _bind.Visible(accept, vm, nameof(vm.IsAcceptVisible), static s => s.IsAcceptVisible);

        var choice = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        choice.SetHomogeneous(true);
        choice.Append(decline);
        choice.Append(accept);

        var edit = _bind.Button(Translator.McpApproval_EditInWino, vm.EditInWinoCommand);
        edit.AddCssClass("flat");
        _bind.Visible(edit, vm, nameof(vm.HasMail), static s => s.HasMail);

        var answers = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        answers.Append(choice);
        answers.Append(edit);
        return answers;
    }

    private void ShowFacts()
    {
        Clear(_facts);
        var line = 0;
        foreach (var fact in _viewModel.Facts)
        {
            _facts.Attach(Name(fact.Label), 0, line, 1, 1);
            var value = Value(fact.Label);
            value.SetText(fact.Value);
            _facts.Attach(value, 1, line++, 1, 1);
        }
        _facts.SetVisible(line > 0);
    }

    private void ShowAttachments()
    {
        Clear(_attachments);
        foreach (var text in _viewModel.Attachments)
        {
            var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
            var icon = new WinoIcon(WinoIconGlyph.Attachment, 16).Root;
            icon.SetValign(Gtk.Align.Start);
            row.Append(icon);
            var name = Label();
            name.SetHexpand(true);
            name.SetText(text);
            row.Append(name);
            _attachments.Append(row);
        }
        WinoA11y.Label(_attachments, Translator.McpApproval_Attachments);
        _attachments.SetVisible(_viewModel.HasAttachments);
    }

    private void ShowWarnings()
    {
        Clear(_warnings);
        foreach (var bar in _warningBars) bar.Dispose();
        _warningBars.Clear();
        foreach (var warning in _viewModel.Warnings)
        {
            var bar = new WinoInfoBar(WinoInfoBarSeverity.Warning, warning.Title, warning.Detail) { IsClosable = false };
            if (warning.CanAttach)
            {
                bar.ActionTitle = Translator.McpApproval_AttachFile;
                bar.ActionInvoked += _ => _viewModel.AttachFileCommand.Execute(null);
            }
            _warningBars.Add(bar);
            _warnings.Append(bar.Root);
        }
        _warnings.SetVisible(_viewModel.HasWarnings);
    }

    private void OnRequestChanged(object? sender, EventArgs args)
    {
        if (_disposed) return;
        ShowFacts();
        ShowAttachments();
        ShowWarnings();
        // An empty scroll area still takes its minimum height.
        _scroll.SetVisible(_viewModel.HasDetail || _viewModel.HasMail || _viewModel.HasAttachments || _viewModel.Facts.Count > 0);
        _scroll.GetVadjustment()?.SetValue(0);
        _titleArea.GrabFocus();
        RenderMail();
    }

    // A mail loaded before the first layout keeps the engine's default width and does not wrap.
    private void RenderMail()
    {
        if (_isRenderWaiting) return;
        if (!_viewModel.HasMail || _mailHost.GetWidth() > 0)
        {
            _ = RenderMailAsync();
            return;
        }
        _isRenderWaiting = true;
        _mailHost.AddTickCallback((_, _) =>
        {
            if (!_disposed && _viewModel.HasMail && _mailHost.GetWidth() <= 0) return true;
            _isRenderWaiting = false;
            if (!_disposed) _ = RenderMailAsync();
            return false;
        });
    }

    private async Task RenderMailAsync()
    {
        try
        {
            if (_viewModel.Mail is not { } mail)
            {
                await _session.EnterIdleAsync();
                return;
            }
            ApplyPresentation();
            await _session.InitializeAsync();
            await _session.SetAccessibilityContextAsync(new ReaderAccessibilityContext(mail.Subject, mail.From, string.Empty, mail.Subject, null, string.Empty));
            // Web pictures stay blocked: loading one would already send data out, before the user agreed to anything.
            await _session.RenderAsync(new HtmlMailReaderRequest(mail.Html, RemoteContentPolicy.Blocked));
        }
        catch (ObjectDisposedException) when (_disposed) { }
        catch (Exception exception) { Serilog.Log.Error(exception, "The mail in the approval window could not be shown."); }
    }

    private void ApplyPresentation()
    {
        if (_disposed) return;
        _presentation.IsDark = Adw.StyleManager.GetDefault().GetDark();
        _presentation.IsHighContrast = _systemSettings.IsHighContrast;
        _presentation.SetTypography(_preferences.ReaderFont, _preferences.ReaderFontSize);
        _presentation.TextScale = LinuxEngineSystemSettings.TextScale;
        _presentation.ApplyTo(_mailView);
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(McpApprovalViewModel.IsUnlocking) or nameof(McpApprovalViewModel.CanAccept) or nameof(McpApprovalViewModel.ErrorText))) return;
        // Not before the answer counts, so text typed for another app does not land in the PIN field of a new window.
        MainLoop.Post(() =>
        {
            if (!_disposed && _viewModel.IsPinVisible && _viewModel.CanAccept) _pin.GrabFocus();
        });
    }

    private void PinChanged()
    {
        if (_correctingPin) return;
        var text = _pin.GetText();
        var digits = new string([.. text.Where(char.IsAsciiDigit).Take(AppLockPinRules.MaximumLength)]);
        if (digits != text)
        {
            _correctingPin = true;
            try { _pin.SetText(digits); }
            finally { _correctingPin = false; }
        }
        _viewModel.Pin = digits;
    }

    private int ScreenHeight()
    {
        if (_window.GetDisplay().GetMonitors() is not { } monitors) return FallbackScreenHeight;
        var height = int.MaxValue;
        for (uint index = 0; index < monitors.GetNItems(); index++)
        {
            if (monitors.GetObject(index) is not Gdk.Monitor monitor) continue;
            monitor.GetGeometry(out var geometry);
            height = Math.Min(height, geometry.Height);
        }
        return height == int.MaxValue ? FallbackScreenHeight : height;
    }

    private static void Clear(Gtk.Box box)
    {
        while (box.GetFirstChild() is { } child) box.Remove(child);
    }

    private static void Clear(Gtk.Grid grid)
    {
        while (grid.GetFirstChild() is { } child) grid.Remove(child);
    }

    private static Gtk.Box Column() => Gtk.Box.New(Gtk.Orientation.Vertical, 12);

    private static Gtk.Grid Table()
    {
        var table = Gtk.Grid.New();
        table.SetColumnSpacing(12);
        table.SetRowSpacing(6);
        return table;
    }

    private static Gtk.Label Name(string text)
    {
        var label = Gtk.Label.New(text);
        label.AddCssClass("dim-label");
        label.SetXalign(0);
        label.SetValign(Gtk.Align.Start);
        return label;
    }

    private static Gtk.Label Value(string label)
    {
        var value = Label();
        value.SetHexpand(true);
        WinoA11y.Description(value, label);
        return value;
    }

    // The width request of the content sets the window's width; without the limit a long line would widen it.
    private static Gtk.Label Label(string? cssClass = null)
    {
        var label = Gtk.Label.New(string.Empty);
        if (cssClass is not null) label.AddCssClass(cssClass);
        label.SetXalign(0);
        label.SetWrap(true);
        label.SetWrapMode(Pango.WrapMode.WordChar);
        label.SetMaxWidthChars(1);
        label.SetHexpand(true);
        label.SetHalign(Gtk.Align.Fill);
        return label;
    }
}
