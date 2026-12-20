using System.ComponentModel;
using AppKit;
using CommunityToolkit.Mvvm.Input;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Read-receipt card of the reader (Windows MailRenderingPage ReadReceiptCard), drawn from the shared
/// <see cref="ReadReceiptCardViewModel"/>: a header row with the icon, "Read receipt", the summary or the sending
/// state, then Send, Don't send and Don't ask again and the disclosure chevron; the body holds the explanation and
/// the caution line. Below the wide reader the answers move to their own row under the header.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private WinoSurfaceView _receiptCard = null!;
    private WinoIconView _receiptIcon = null!;
    private NSTextField _receiptSummary = null!;
    private NSProgressIndicator _receiptSpinner = null!;
    private NSStackView _receiptActions = null!;
    private NSStackView _receiptHeaderRow = null!;
    private NSView _receiptActionsBelow = null!;
    private NSButton _receiptSend = null!;
    private NSButton _receiptDecline = null!;
    private NSButton _receiptNeverAsk = null!;
    private NSButton _receiptChevron = null!;
    private WinoSurfaceView _receiptBodySeparator = null!;
    private NSView _receiptBody = null!;
    private NSTextField _receiptDetail = null!;
    private NSTextField _receiptCaution = null!;
    private NSView _receiptCautionRow = null!;
    private bool _receiptCompact;
    private bool _receiptQueued;
    private bool _receiptWasSending;
    private bool _receiptDisposed;

    private ReadReceiptCardViewModel ReadReceipt => ViewModel.ReadReceipt;

    private NSView BuildReadReceiptCard()
    {
        var card = _receiptCard = new WinoSurfaceView
        {
            CornerRadius = WinoStyle.GroupRadius,
            Fill = WinoBriefingCardView.CardFill,
            Stroke = WinoBriefingCardView.CardStroke,
            Hidden = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        card.AccessibilityElement = true;
        card.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        card.AccessibilityLabel = Translator.ReadReceipt_Card_Title;

        _receiptIcon = new WinoIconView(WinoIconGlyph.MailCheckmark, 16, WinoStyle.Accent);
        var title = WinoStyle.Label(Translator.ReadReceipt_Card_Title, WinoStyle.BodyStrong);
        title.SetContentCompressionResistancePriority(750, NSLayoutConstraintOrientation.Horizontal);
        _receiptSummary = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        _receiptSummary.LineBreakMode = NSLineBreakMode.TruncatingTail;
        _receiptSummary.SetContentCompressionResistancePriority(200, NSLayoutConstraintOrientation.Horizontal);
        _receiptSummary.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _receiptSpinner = new NSProgressIndicator
        {
            Style = NSProgressIndicatorStyle.Spinning,
            ControlSize = NSControlSize.Small,
            Indeterminate = true,
            IsDisplayedWhenStopped = false,
            Hidden = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Size(_receiptSpinner, 12, 12);

        var toggleZone = WinoLayout.HStack(8, _receiptIcon, title, _receiptSpinner, _receiptSummary, WinoLayout.Spacer());
        toggleZone.Distribution = NSStackViewDistribution.Fill;
        toggleZone.DetachesHiddenViews = true;
        toggleZone.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);
        toggleZone.AddGestureRecognizer(new NSClickGestureRecognizer(() => ToggleReadReceipt()));

        // No default (Return) button: a receipt tells the sender something about the user, so the card pushes neither answer.
        _receiptSend = ReadReceiptButton(Translator.Buttons_Send, () => ReadReceipt.SendCommand);
        _receiptDecline = ReadReceiptButton(Translator.ReadReceipt_Card_DontSend, () => ReadReceipt.DeclineCommand);
        _receiptNeverAsk = ReadReceiptButton(Translator.ReadReceipt_Card_DontAskAgain, () => ReadReceipt.NeverAskCommand);
        _receiptActions = WinoLayout.HStack(6, _receiptSend, _receiptDecline, _receiptNeverAsk);
        _receiptActions.SetHuggingPriority(750, NSLayoutConstraintOrientation.Horizontal);

        _receiptChevron = new NSButton
        {
            Title = string.Empty,
            Bordered = false,
            Image = WinoIcons.Image(WinoIconGlyph.ChevronDown, 12),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ContentTintColor = WinoStyle.SecondaryText,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Size(_receiptChevron, 24, 24);
        _receiptChevron.Activated += (_, _) => ToggleReadReceipt();

        _receiptHeaderRow = WinoLayout.HStack(6, toggleZone, _receiptActions, _receiptChevron);
        _receiptHeaderRow.Distribution = NSStackViewDistribution.Fill;
        _receiptHeaderRow.SetCustomSpacing(10, toggleZone);
        var headerHost = new InvitationHeaderRow();
        WinoLayout.Fill(_receiptHeaderRow, headerHost, 5, 12, 5, 6);
        headerHost.HeightAnchor.ConstraintGreaterThanOrEqualTo(40).Active = true;

        _receiptActionsBelow = new NSView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };

        _receiptBodySeparator = new WinoSurfaceView { Fill = WinoStyle.ZoneStroke, Hidden = true };
        _receiptBodySeparator.HeightAnchor.ConstraintEqualTo(1).Active = true;

        _receiptDetail = WrappingLabel(WinoStyle.Body, WinoStyle.PrimaryText, selectable: true);
        _receiptCaution = WrappingLabel(WinoStyle.Body, WinoStyle.PrimaryText, selectable: true);
        var cautionRow = WinoLayout.HStack(6, new WinoIconView(WinoIconGlyph.Warning, 12, WinoStyle.Caution), _receiptCaution);
        cautionRow.Alignment = NSLayoutAttribute.FirstBaseline;
        _receiptCautionRow = cautionRow;
        var body = WinoLayout.VStack(4, _receiptDetail, cautionRow);
        body.DetachesHiddenViews = true;
        FillInvitationWidth(body);
        _receiptBody = new NSView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        WinoLayout.Fill(body, _receiptBody, 10, 12, 12, 12);

        var root = WinoLayout.VStack(0, headerHost, _receiptActionsBelow, _receiptBodySeparator, _receiptBody);
        root.DetachesHiddenViews = true;
        FillInvitationWidth(root);
        WinoLayout.Fill(root, card);

        ReadReceipt.PropertyChanged += ReadReceiptPropertyChanged;
        ReadReceipt.Answered += ReadReceiptAnswered;
        ApplyReadReceipt();
        return card;
    }

    private NSButton ReadReceiptButton(string title, Func<IAsyncRelayCommand> command)
    {
        var button = new NSButton
        {
            Title = title,
            BezelStyle = NSBezelStyle.Rounded,
            ControlSize = NSControlSize.Small,
            Font = WinoStyle.Caption,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(button, title);
        button.SetContentCompressionResistancePriority(760, NSLayoutConstraintOrientation.Horizontal);
        button.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        button.Activated += (_, _) =>
        {
            if (_receiptDisposed) return;
            var relay = command();
            if (relay.CanExecute(null)) Observe(relay.ExecuteAsync(null));
        };
        return button;
    }

    /// <summary>Below the wide reader the three answers no longer fit beside the title; they get their own row.</summary>
    private void SetReadReceiptCompact(bool compact)
    {
        if (_receiptActions is null || _receiptDisposed || _receiptCompact == compact) return;
        _receiptCompact = compact;
        // Only the wide layout arranges the actions in the header row; NSStackView throws when removing a view it does not arrange.
        if (_receiptActions.Superview == _receiptHeaderRow) _receiptHeaderRow.RemoveArrangedSubview(_receiptActions);
        _receiptActions.RemoveFromSuperview();
        if (compact)
        {
            _receiptActionsBelow.AddSubview(_receiptActions);
            NSLayoutConstraint.ActivateConstraints(
            [
                _receiptActions.LeadingAnchor.ConstraintEqualTo(_receiptActionsBelow.LeadingAnchor, 12),
                _receiptActions.TrailingAnchor.ConstraintLessThanOrEqualTo(_receiptActionsBelow.TrailingAnchor, -12),
                _receiptActions.TopAnchor.ConstraintEqualTo(_receiptActionsBelow.TopAnchor),
                _receiptActions.BottomAnchor.ConstraintEqualTo(_receiptActionsBelow.BottomAnchor, -8)
            ]);
            _receiptActionsBelow.Hidden = false;
        }
        else
        {
            _receiptActionsBelow.Hidden = true;
            _receiptHeaderRow.InsertArrangedSubview(_receiptActions, 1);
        }
    }

    private void ToggleReadReceipt()
    {
        if (_receiptDisposed || !ReadReceipt.IsVisible) return;
        ReadReceipt.IsExpanded = !ReadReceipt.IsExpanded;
    }

    private void ReadReceiptPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_receiptQueued) return;
        _receiptQueued = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _receiptQueued = false;
            ApplyReadReceipt();
        });
    }

    private void ApplyReadReceipt()
    {
        if (_receiptDisposed) return;
        var vm = ReadReceipt;

        _receiptCard.Hidden = !vm.IsVisible;
        if (!vm.IsVisible)
        {
            _receiptSpinner.StopAnimation(null);
            _receiptSpinner.Hidden = true;
            _receiptWasSending = false;
            return;
        }

        _receiptIcon.Icon = vm.HeaderGlyph;
        _receiptIcon.Tint = vm.HasCaution ? WinoStyle.Caution : WinoStyle.Accent;
        _receiptSummary.StringValue = vm.SummaryText ?? string.Empty;
        _receiptSummary.ToolTip = vm.SummaryText;
        _receiptSpinner.Hidden = !vm.IsSending;
        if (vm.IsSending) _receiptSpinner.StartAnimation(null);
        else _receiptSpinner.StopAnimation(null);
        if (vm.IsSending && !_receiptWasSending) AnnounceFind(vm.SummaryText ?? string.Empty);
        _receiptWasSending = vm.IsSending;

        _receiptSend.Enabled = vm.SendCommand.CanExecute(null);
        _receiptDecline.Enabled = vm.DeclineCommand.CanExecute(null);
        _receiptNeverAsk.Enabled = vm.NeverAskCommand.CanExecute(null);

        var expanded = vm.IsExpanded;
        _receiptChevron.Image = WinoIcons.Image(expanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown, 12);
        var expansion = expanded ? Translator.WinoIntelligence_Expanded : Translator.WinoIntelligence_Collapsed;
        WinoAccessibility.Label(_receiptChevron, $"{Translator.ReadReceipt_Card_Title}, {expansion}");
        _receiptChevron.ToolTip = expansion;
        _receiptBodySeparator.Hidden = !expanded;
        _receiptBody.Hidden = !expanded;

        _receiptDetail.StringValue = vm.DetailText ?? string.Empty;
        _receiptCaution.StringValue = vm.CautionText ?? string.Empty;
        _receiptCautionRow.Hidden = !vm.HasCaution;
    }

    // The card hides once answered; focus inside it would otherwise fall back to the window.
    private void ReadReceiptAnswered(object? sender, EventArgs args)
        => NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            if (_receiptDisposed || _disposedReader || View.Window is not { } window) return;
            if (window.FirstResponder is NSView responder && responder.IsDescendantOf(_receiptCard))
                window.MakeFirstResponder(_mailView);
        });

    /// <summary>The reader is leaving or being disposed. Safe to call more than once.</summary>
    private void ReadReceiptDispose()
    {
        if (_receiptDisposed) return;
        _receiptDisposed = true;
        ReadReceipt.PropertyChanged -= ReadReceiptPropertyChanged;
        ReadReceipt.Answered -= ReadReceiptAnswered;
        _receiptSpinner?.StopAnimation(null);
    }
}
