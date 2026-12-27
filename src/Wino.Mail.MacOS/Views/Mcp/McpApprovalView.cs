using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Foundation;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Mcp;
using Wino.Editor;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Mcp;
using Wino.Presentation.AppKit;
using Wino.Tuval.AppKit;

namespace Wino.Mail.MacOS.Views.Mcp;

/// <summary>
/// The content of the approval window (Windows McpApprovalView): one request of an AI app, with the mail as it goes
/// out. The request scrolls above the choices, so the buttons stay in view on a small screen.
/// </summary>
internal sealed class McpApprovalView : NSView
{
    internal const double ContentWidth = 440;
    private const double Inset = 20;
    // The close button sits on the first row of the window, the title below it.
    private const double TopInset = 34;
    private const double InnerWidth = ContentWidth - (2 * Inset);
    private const double LabelWidth = 84;
    private const double MailHeight = 240;
    private const double MinimumScrollHeight = 160;
    private const int MaximumPinLength = 12;

    private readonly McpApprovalViewModel _viewModel;
    private readonly EngineReaderPresentation _presentation = new();
    private readonly EngineHtmlReaderSession _session;
    private readonly NSTextField _title = Text(WinoStyle.Heading, InnerWidth);
    private readonly NSTextField _detail = Text(WinoStyle.Body, InnerWidth);
    private readonly NSStackView _facts = WinoLayout.VStack(6);
    private readonly NSStackView _headers = WinoLayout.VStack(6);
    private readonly WinoSurfaceView _mail;
    private readonly NSStackView _attachments = WinoLayout.VStack(6);
    private readonly NSStackView _request;
    private readonly NSScrollView _scroll;
    private readonly NSLayoutConstraint _scrollHeight;
    private readonly NSButton _separate;
    private readonly NSStackView _warnings = WinoLayout.VStack(8);
    private readonly NSButton _attach;
    private readonly NSTextField _unlockText = Text(WinoStyle.Body, InnerWidth);
    private readonly NSSecureTextField _pin;
    private readonly NSTextField _error = Text(WinoStyle.Body, InnerWidth, WinoStyle.Critical);
    private readonly NSButton _accept;
    private readonly NSButton _decline;
    private readonly NSButton _edit;
    private readonly NSStackView _choices;
    private Task? _ready;
    private bool _isClosed;

    internal McpApprovalView(McpApprovalViewModel viewModel, MailEngineHost engineHost)
    {
        _viewModel = viewModel;
        TranslatesAutoresizingMaskIntoConstraints = false;

        _title.AccessibilityRole = "AXHeading";

        var mailView = new MailView { TranslatesAutoresizingMaskIntoConstraints = false };
        _session = new EngineHtmlReaderSession(mailView, engineHost, _presentation);
        _presentation.Viewport = _presentation.Viewport with { FitToWidth = true };
        _mail = new WinoSurfaceView { Stroke = WinoStyle.Separator, CornerRadius = 6 };
        WinoLayout.Fill(mailView, _mail, 1);
        WinoLayout.Size(_mail, InnerWidth, MailHeight);
        WinoAccessibility.Label(_attachments, Translator.McpApproval_Attachments);

        _request = WinoLayout.VStack(12, _detail, _facts, _headers, _mail, _attachments);
        var document = new FlippedView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(_request, document);
        _scroll = new NSScrollView
        {
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            BorderType = NSBorderType.NoBorder,
            TranslatesAutoresizingMaskIntoConstraints = false,
            DocumentView = document
        };
        document.WidthAnchor.ConstraintEqualTo((nfloat)InnerWidth).Active = true;
        document.TopAnchor.ConstraintEqualTo(_scroll.ContentView.TopAnchor).Active = true;
        document.LeadingAnchor.ConstraintEqualTo(_scroll.ContentView.LeadingAnchor).Active = true;
        _scroll.WidthAnchor.ConstraintEqualTo((nfloat)InnerWidth).Active = true;
        _scrollHeight = _scroll.HeightAnchor.ConstraintEqualTo(0);
        _scrollHeight.Active = true;

        _separate = Button(Translator.McpApproval_SendSeparately, () => _viewModel.SendsSeparately = _separate!.State == NSCellStateValue.On, new WinoCheckboxCell());
        _separate.SetButtonType(NSButtonType.Switch);
        _separate.Title = Translator.McpApproval_SendSeparately;

        _attach = Button(Translator.McpApproval_AttachFile, () => Run(_viewModel.AttachFileCommand));

        _pin = new NSSecureTextField { TranslatesAutoresizingMaskIntoConstraints = false, PlaceholderString = Translator.AppLock_PinFieldName };
        _pin.Cell.SetSendsActionOnEndEditing(false);
        _pin.Changed += (_, _) => ReadPin();
        _pin.Activated += (_, _) => Run(_viewModel.AcceptCommand);
        WinoLayout.Size(_pin, 160);
        WinoAccessibility.Label(_pin, Translator.AppLock_PinFieldName);

        // No button takes Return: a key press meant for another window must never answer for the user.
        _accept = Button(string.Empty, () => Run(_viewModel.AcceptCommand));
        _accept.BezelColor = WinoStyle.Accent;
        _decline = Button(string.Empty, () => _viewModel.DeclineCommand.Execute(null));
        _edit = Button(Translator.McpApproval_EditInWino, () => _viewModel.EditInWinoCommand.Execute(null));
        var answers = WinoLayout.HStack(8, _decline, _accept);
        answers.Distribution = NSStackViewDistribution.FillEqually;
        answers.WidthAnchor.ConstraintEqualTo((nfloat)InnerWidth).Active = true;
        _edit.WidthAnchor.ConstraintEqualTo((nfloat)InnerWidth).Active = true;
        foreach (var button in new[] { _accept, _decline, _edit })
        {
            button.ControlSize = NSControlSize.Large;
            button.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        }

        _choices = WinoLayout.VStack(8, answers, _edit);
        var root = WinoLayout.VStack(12, _title, _scroll, _separate, _warnings, _attach, _unlockText, _pin, _error, _choices);
        WinoLayout.Fill(root, this, TopInset, Inset, Inset, Inset);

        _viewModel.RequestChanged += OnRequestChanged;
        _viewModel.PropertyChanged += OnPropertyChanged;
        _viewModel.AcceptCommand.CanExecuteChanged += OnCanAcceptChanged;
        ShowRequest();
        ShowState();
    }

    /// <summary>The view needs another height; the window follows it.</summary>
    internal event EventHandler? HeightChanged;

    internal NSView InitialFocus => _decline;

    /// <summary>The height for a screen that has <paramref name="maximumHeight"/> to give.</summary>
    internal double Fit(double maximumHeight)
    {
        _request.LayoutSubtreeIfNeeded();
        var request = Math.Ceiling(_request.FittingSize.Height);
        _scrollHeight.Constant = 0;
        var others = FittingSize.Height;
        _scrollHeight.Constant = (nfloat)Math.Min(request, Math.Max(MinimumScrollHeight, maximumHeight - others));
        return Math.Ceiling(FittingSize.Height);
    }

    internal void Close()
    {
        if (_isClosed) return;
        _isClosed = true;
        _viewModel.RequestChanged -= OnRequestChanged;
        _viewModel.PropertyChanged -= OnPropertyChanged;
        _viewModel.AcceptCommand.CanExecuteChanged -= OnCanAcceptChanged;
        _ = _session.DisposeAsync();
    }

    public override void ViewDidChangeEffectiveAppearance()
    {
        base.ViewDidChangeEffectiveAppearance();
        if (!_isClosed && _viewModel.HasMail) RenderMail();
    }

    private void OnRequestChanged(object? sender, EventArgs e)
    {
        _scroll.ContentView.ScrollToPoint(CGPoint.Empty);
        _scroll.ReflectScrolledClipView(_scroll.ContentView);
        RenderMail();
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)) ShowRequest();
        ShowState();
        HeightChanged?.Invoke(this, EventArgs.Empty);
        if (e.PropertyName == nameof(McpApprovalViewModel.IsUnlocking) && _viewModel.IsPinVisible && _viewModel.HasMail)
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => _pin.Window?.MakeFirstResponder(_pin));
    }

    private void OnCanAcceptChanged(object? sender, EventArgs e) => _accept.Enabled = _viewModel.AcceptCommand.CanExecute(null);

    private void ShowRequest()
    {
        Replace(_facts, _viewModel.Facts.Select(fact => Row(fact.Label, fact.Value)));
        Replace(_headers, MailHeaders());
        Replace(_attachments, _viewModel.Attachments.Select(name => IconRow(WinoIconGlyph.Attachment, WinoStyle.SecondaryText, name)));
        Replace(_warnings, _viewModel.Warnings.Select(Warning));
    }

    private void ShowState()
    {
        _title.StringValue = _viewModel.Title;
        _detail.StringValue = _viewModel.Detail;
        _detail.Hidden = !_viewModel.HasDetail;
        _facts.Hidden = _viewModel.Facts.Count == 0;
        _headers.Hidden = _mail.Hidden = _edit.Hidden = !_viewModel.HasMail;
        _attachments.Hidden = !_viewModel.HasAttachments;
        _scroll.Hidden = _detail.Hidden && _facts.Hidden && _headers.Hidden;
        _separate.Hidden = !_viewModel.CanSendSeparately;
        _separate.State = _viewModel.SendsSeparately ? NSCellStateValue.On : NSCellStateValue.Off;
        _warnings.Hidden = !_viewModel.HasWarnings;
        _attach.Hidden = !_viewModel.CanAttach;
        _unlockText.Hidden = !_viewModel.IsUnlocking;
        _unlockText.StringValue = _viewModel.UnlockText;
        _pin.Hidden = !_viewModel.IsPinVisible;
        if (_pin.StringValue != _viewModel.Pin) _pin.StringValue = _viewModel.Pin;
        _error.Hidden = !_viewModel.IsUnlocking || !_viewModel.HasError;
        _error.StringValue = _viewModel.ErrorText;
        _accept.Hidden = !_viewModel.IsAcceptVisible;
        _accept.Title = _viewModel.AcceptText;
        _accept.Enabled = _viewModel.AcceptCommand.CanExecute(null);
        _decline.Title = _viewModel.DeclineText;
    }

    private IEnumerable<NSView> MailHeaders()
    {
        if (_viewModel.Mail is not { } mail) yield break;
        yield return Row(Translator.McpApproval_From, mail.From);
        if (_viewModel.ToText.Length > 0) yield return Row(Translator.McpApproval_To, _viewModel.ToText);
        if (_viewModel.CcText.Length > 0) yield return Row(Translator.McpApproval_Cc, _viewModel.CcText);
        if (_viewModel.BccText.Length > 0) yield return Row(Translator.McpApproval_Bcc, _viewModel.BccText);
        yield return Row(Translator.McpApproval_Subject, mail.Subject, WinoStyle.BodyStrong);
    }

    private async void RenderMail()
    {
        try
        {
            await (_ready ??= _session.InitializeAsync());
            if (_isClosed) return;
            if (_viewModel.Mail is not { } mail)
            {
                await _session.ClearAsync();
                return;
            }

            // A mail loaded before the first layout keeps the engine's default width and does not wrap.
            LayoutSubtreeIfNeeded();
            await _session.SetAccessibilityContextAsync(new ReaderAccessibilityContext(mail.Subject, mail.From, null, mail.Subject, null, null));
            await _session.SetThemeAsync(WinoIcons.IsDark(EffectiveAppearance));
            // Web pictures stay blocked: loading one would already send data out, before the user agreed to anything.
            await _session.RenderAsync(new HtmlMailReaderRequest(mail.Html, RemoteContentPolicy.Blocked));
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception exception)
        {
            Log.Error(exception, "The mail in the approval window could not be shown.");
        }
    }

    private void ReadPin()
    {
        var digits = new string(_pin.StringValue.Where(char.IsAsciiDigit).Take(MaximumPinLength).ToArray());
        if (_pin.StringValue != digits) _pin.StringValue = digits;
        _viewModel.Pin = digits;
    }

    private static void Run(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

    private static NSView Row(string label, string value, NSFont? font = null)
    {
        var name = Text(WinoStyle.Body, LabelWidth, WinoStyle.SecondaryText);
        name.StringValue = label;
        WinoLayout.Size(name, LabelWidth);
        var text = Text(font ?? WinoStyle.Body, InnerWidth - LabelWidth - 12);
        text.StringValue = value;
        text.Selectable = true;
        WinoAccessibility.Label(text, label);
        var row = WinoLayout.HStack(12, name, text);
        row.Alignment = NSLayoutAttribute.Top;
        return row;
    }

    private static NSView IconRow(WinoIconGlyph glyph, NSColor color, params string[] lines)
    {
        var texts = lines.Where(line => line.Length > 0).Select((line, index) =>
        {
            var text = Text(index == 0 && lines.Length > 1 ? WinoStyle.BodyStrong : WinoStyle.Body, InnerWidth - 24);
            text.StringValue = line;
            return (NSView)text;
        }).ToArray();
        var row = WinoLayout.HStack(8, new WinoIconView(glyph, 16, color), WinoLayout.VStack(2, texts));
        row.Alignment = NSLayoutAttribute.Top;
        return row;
    }

    private static NSView Warning(McpApprovalWarning warning) => IconRow(WinoIconGlyph.Warning, WinoStyle.Caution, warning.Title, warning.Detail);

    private static NSTextField Text(NSFont font, double width, NSColor? color = null)
    {
        var label = WinoStyle.Label(string.Empty, font, color, 0);
        label.PreferredMaxLayoutWidth = (nfloat)width;
        label.WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)width).Active = true;
        return label;
    }

    private static ApprovalButton Button(string title, Action activated, NSButtonCell? cell = null)
    {
        var button = new ApprovalButton { TranslatesAutoresizingMaskIntoConstraints = false };
        if (cell is not null) button.Cell = cell;
        else button.BezelStyle = NSBezelStyle.Rounded;
        button.Title = title;
        button.Activated += (_, _) => activated();
        return button;
    }

    private static void Replace(NSStackView stack, IEnumerable<NSView> rows)
    {
        foreach (var old in stack.ArrangedSubviews)
        {
            stack.RemoveArrangedSubview(old);
            old.RemoveFromSuperview();
        }
        foreach (var row in rows) stack.AddArrangedSubview(row);
    }

#if DEBUG
    internal void DebugPress(string name)
    {
        var button = name switch { "accept" => _accept, "decline" => _decline, "edit" => _edit, "separate" => _separate, _ => _attach };
        if (!button.IsHiddenOrHasHiddenAncestor) button.PerformClick(button);
    }

    internal void DebugType(string pin)
    {
        _pin.StringValue = pin;
        ReadPin();
    }

    internal string DebugDescribe()
        => $"request={_viewModel.HasRequest} title='{_viewModel.Title}' accept='{_accept.Title}' acceptVisible={!_accept.Hidden} acceptEnabled={_accept.Enabled} acceptKey='{_accept.KeyEquivalent}' "
            + $"decline='{_decline.Title}' mail={_viewModel.HasMail} to='{_viewModel.ToText}' separate={(_separate.Hidden ? "hidden" : _separate.State.ToString())} "
            + $"warnings={_viewModel.Warnings.Count} attachments=[{string.Join("; ", _viewModel.Attachments)}] pinVisible={!_pin.Hidden} error='{_viewModel.ErrorText}'";
#endif

    private sealed class FlippedView : NSView
    {
        public override bool IsFlipped => true;
    }

    /// <summary>The window opens without the focus, so its first click has to reach the button.</summary>
    private sealed class ApprovalButton : NSButton
    {
        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;
    }
}
