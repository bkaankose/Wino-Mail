using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Extras;
using Wino.Mail.ViewModels;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// The read-receipt card of the reader (Windows ReadReceiptCard, Mac .ReadReceipt partial), drawn from the shared
/// <see cref="ReadReceiptCardViewModel"/>: a header row with the icon, "Read receipt" over the summary or the sending
/// state and the disclosure chevron; Send, Don't send and Don't ask again sit in the header on iPad and fill their own
/// row under it on iPhone. The body holds the explanation and the caution line.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private WinoSurfaceView _receiptCard = null!;
    private WinoIconView _receiptIcon = null!;
    private UILabel _receiptSummary = null!;
    private UIActivityIndicatorView _receiptSpinner = null!;
    private UIView _receiptToggleZone = null!;
    private UIButton _receiptSend = null!;
    private UIButton _receiptDecline = null!;
    private UIButton _receiptNeverAsk = null!;
    private UIButton _receiptChevron = null!;
    private UIView _receiptBodySeparator = null!;
    private UIView _receiptBody = null!;
    private UILabel _receiptDetail = null!;
    private UILabel _receiptCaution = null!;
    private UIView _receiptCautionRow = null!;
    private bool _receiptQueued;
    private bool _receiptWasSending;
    private bool _receiptDisposed;

    private ReadReceiptCardViewModel ReadReceipt => ViewModel.ReadReceipt;

    private UIView BuildReadReceiptCard()
    {
        var card = _receiptCard = new WinoSurfaceView
        {
            CornerRadius = WinoStyle.GroupRadius,
            Fill = WinoBriefingCardView.CardFill,
            Stroke = WinoStyle.ZoneStroke,
            StrokeWidth = 0.5,
            Hidden = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        card.AccessibilityLabel = Translator.ReadReceipt_Card_Title;

        _receiptIcon = new WinoIconView(WinoIconGlyph.MailCheckmark, 18, WinoStyle.Accent);
        _receiptIcon.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);
        _receiptIcon.SetContentCompressionResistancePriority(1000, UILayoutConstraintAxis.Horizontal);
        var title = WinoStyle.Label(Translator.ReadReceipt_Card_Title, WinoStyle.Scaled(15, UIFontWeight.Semibold));
        title.LineBreakMode = UILineBreakMode.TailTruncation;

        _receiptSpinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true, TranslatesAutoresizingMaskIntoConstraints = false };
        _receiptSpinner.Transform = CoreGraphics.CGAffineTransform.MakeScale(0.7f, 0.7f);
        _receiptSummary = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText);
        _receiptSummary.LineBreakMode = UILineBreakMode.TailTruncation;
        _receiptSummary.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        _receiptSummary.SetContentCompressionResistancePriority(200, UILayoutConstraintAxis.Horizontal);
        var summaryRow = WinoLayout.HStack(4, _receiptSpinner, _receiptSummary);
        summaryRow.Alignment = UIStackViewAlignment.Center;

        var text = WinoLayout.VStack(2, title, summaryRow);
        text.Alignment = UIStackViewAlignment.Fill;
        text.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        text.SetContentCompressionResistancePriority(200, UILayoutConstraintAxis.Horizontal);

        var toggleZone = WinoLayout.HStack(10, _receiptIcon, text);
        toggleZone.Alignment = UIStackViewAlignment.Center;
        toggleZone.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        toggleZone.SetContentCompressionResistancePriority(200, UILayoutConstraintAxis.Horizontal);
        toggleZone.AddGestureRecognizer(new UITapGestureRecognizer(ToggleReadReceipt));
        toggleZone.IsAccessibilityElement = true;
        toggleZone.AccessibilityTraits = UIAccessibilityTrait.Button;
        _receiptToggleZone = toggleZone;

        // All three answers are gray: a receipt tells the sender something about the user, so the card pushes none of them.
        _receiptSend = ReadReceiptButton(Translator.Buttons_Send, () => ReadReceipt.SendCommand);
        _receiptDecline = ReadReceiptButton(Translator.ReadReceipt_Card_DontSend, () => ReadReceipt.DeclineCommand);
        _receiptNeverAsk = ReadReceiptButton(Translator.ReadReceipt_Card_DontAskAgain, () => ReadReceipt.NeverAskCommand);

        var chevron = UIButtonConfiguration.PlainButtonConfiguration;
        chevron.Image = WinoIcons.Image(WinoIconGlyph.ChevronDown, 12, WinoStyle.SecondaryText);
        chevron.ContentInsets = new NSDirectionalEdgeInsets(8, 8, 8, 8);
        _receiptChevron = new UIButton(UIButtonType.System) { Configuration = chevron, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(_receiptChevron, 36, 36);
        _receiptChevron.PrimaryActionTriggered += (_, _) => ToggleReadReceipt();

        var answers = WinoLayout.HStack(8, _receiptSend, _receiptDecline, _receiptNeverAsk);
        UIStackView headerRow;
        UIView actionsRow;
        if (IsPhone)
        {
            answers.Distribution = UIStackViewDistribution.FillEqually;
            actionsRow = WinoLayout.Insets(answers, 0, 12, 10, 12);
            headerRow = WinoLayout.HStack(6, toggleZone, _receiptChevron);
        }
        else
        {
            actionsRow = new UIView { Hidden = true };
            headerRow = WinoLayout.HStack(6, toggleZone, answers, _receiptChevron);
        }
        headerRow.Alignment = UIStackViewAlignment.Center;
        var headerHost = WinoLayout.Insets(headerRow, 8, 12, 8, 6);
        headerHost.HeightAnchor.ConstraintGreaterThanOrEqualTo(52).Active = true;

        _receiptBodySeparator = new UIView { BackgroundColor = WinoStyle.ZoneStroke, Hidden = true, TranslatesAutoresizingMaskIntoConstraints = false };
        _receiptBodySeparator.HeightAnchor.ConstraintEqualTo(0.5f).Active = true;

        _receiptDetail = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.PrimaryText, 0);
        _receiptCaution = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.PrimaryText, 0);
        _receiptCaution.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        var cautionIcon = new WinoIconView(WinoIconGlyph.Warning, 14, WinoStyle.Caution);
        cautionIcon.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);
        var cautionRow = WinoLayout.HStack(8, cautionIcon, _receiptCaution);
        cautionRow.Alignment = UIStackViewAlignment.FirstBaseline;
        _receiptCautionRow = cautionRow;

        var body = WinoLayout.VStack(8, _receiptDetail, cautionRow);
        body.Alignment = UIStackViewAlignment.Fill;
        _receiptBody = new UIView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        WinoLayout.Fill(body, _receiptBody, 12);

        var root = WinoLayout.VStack(0, headerHost, actionsRow, _receiptBodySeparator, _receiptBody);
        root.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Fill(root, card);

        ReadReceipt.PropertyChanged += ReadReceiptPropertyChanged;
        ReadReceipt.Answered += ReadReceiptAnswered;
        ApplyReadReceipt();
        return card;
    }

    private UIButton ReadReceiptButton(string title, Func<IAsyncRelayCommand> command)
    {
        var configuration = UIButtonConfiguration.GrayButtonConfiguration;
        configuration.Title = title;
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Medium;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(7, 10, 7, 10);
        configuration.TitleLineBreakMode = UILineBreakMode.TailTruncation;
        configuration.TitleTextAttributesTransformer = attributes =>
        {
            attributes[UIStringAttributeKey.Font] = WinoStyle.Scaled(14, UIFontWeight.Medium);
            return attributes;
        };
        var button = new UIButton(UIButtonType.System) { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Label(button, title);
        button.SetContentCompressionResistancePriority(760, UILayoutConstraintAxis.Horizontal);
        button.SetContentHuggingPriority(750, UILayoutConstraintAxis.Horizontal);
        button.PrimaryActionTriggered += (_, _) =>
        {
            if (_receiptDisposed) return;
            var relay = command();
            if (relay.CanExecute(null)) Observe(relay.ExecuteAsync(null));
        };
        return button;
    }

    private void ToggleReadReceipt()
    {
        if (_receiptDisposed || !ReadReceipt.IsVisible) return;
        ReadReceipt.IsExpanded = !ReadReceipt.IsExpanded;
    }

    private void ReadReceiptPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        // The properties change one by one while a request loads; one update per main-queue turn.
        if (_receiptQueued) return;
        _receiptQueued = true;
        _ = Dispatcher.ExecuteOnUIThread(() =>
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
            _receiptSpinner.StopAnimating();
            _receiptWasSending = false;
            return;
        }

        _receiptIcon.Icon = vm.HeaderGlyph;
        _receiptIcon.Tint = vm.HasCaution ? WinoStyle.Caution : WinoStyle.Accent;
        var summary = vm.SummaryText ?? string.Empty;
        _receiptSummary.Text = summary;
        _receiptSummary.Hidden = summary.Length == 0;
        if (vm.IsSending) _receiptSpinner.StartAnimating();
        else _receiptSpinner.StopAnimating();
        if (vm.IsSending && !_receiptWasSending && summary.Length > 0)
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(summary));
        _receiptWasSending = vm.IsSending;

        _receiptSend.Enabled = vm.SendCommand.CanExecute(null);
        _receiptDecline.Enabled = vm.DeclineCommand.CanExecute(null);
        _receiptNeverAsk.Enabled = vm.NeverAskCommand.CanExecute(null);

        var expanded = vm.IsExpanded;
        if (_receiptChevron.Configuration is { } chevron)
        {
            chevron.Image = WinoIcons.Image(expanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown, 12, WinoStyle.SecondaryText);
            _receiptChevron.Configuration = chevron;
        }
        var expansion = expanded ? Translator.WinoIntelligence_Expanded : Translator.WinoIntelligence_Collapsed;
        WinoAccessibility.Label(_receiptChevron, $"{Translator.ReadReceipt_Card_Title}, {expansion}");
        _receiptToggleZone.AccessibilityLabel = summary.Length == 0 ? Translator.ReadReceipt_Card_Title : $"{Translator.ReadReceipt_Card_Title}, {summary}";
        _receiptToggleZone.AccessibilityValue = expansion;
        _receiptBodySeparator.Hidden = !expanded;
        _receiptBody.Hidden = !expanded;

        _receiptDetail.Text = vm.DetailText ?? string.Empty;
        _receiptDetail.Hidden = string.IsNullOrEmpty(vm.DetailText);
        _receiptCaution.Text = vm.CautionText ?? string.Empty;
        _receiptCautionRow.Hidden = !vm.HasCaution;
    }

    // The card hides once answered; VoiceOver would otherwise lose its place on a vanished button.
    private void ReadReceiptAnswered(object? sender, EventArgs args)
        => _ = Dispatcher.ExecuteOnUIThread(() =>
        {
            if (_receiptDisposed || _disposedReader || !UIAccessibility.IsVoiceOverRunning) return;
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, _mailView);
        });

    /// <summary>The reader is leaving or being disposed. Safe to call more than once.</summary>
    private void ReadReceiptDispose()
    {
        if (_receiptDisposed) return;
        _receiptDisposed = true;
        ReadReceipt.PropertyChanged -= ReadReceiptPropertyChanged;
        ReadReceipt.Answered -= ReadReceiptAnswered;
        _receiptSpinner?.StopAnimating();
    }
}
