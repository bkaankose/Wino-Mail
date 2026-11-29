using System.ComponentModel;
using Android.Content;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Google.Android.Material.ProgressIndicator;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Mail;

/// <summary>
/// The read-receipt card above the message (Windows ReadReceiptCard) over <see cref="MailRenderingPageViewModel.ReadReceipt"/>.
/// A failed send comes back to the asking state and reports itself through the shared info bar (a snackbar).
/// </summary>
public sealed partial class MailReaderFragment
{
    private View? _readReceiptCard;
    private View? _readReceiptHeader;
    private WinoIconView? _readReceiptIcon;
    private WinoIconView? _readReceiptChevron;
    private TextView? _readReceiptSummary;
    private CircularProgressIndicator? _readReceiptBusy;
    private View? _readReceiptBody;
    private TextView? _readReceiptDetail;
    private View? _readReceiptCaution;
    private TextView? _readReceiptCautionText;
    private View? _readReceiptFocusTarget;

    private void BuildReadReceipt(View view, Context context, MailRenderingPageViewModel viewModel, IDispatcher dispatcher)
    {
        _readReceiptCard = view.FindViewById(Resource.Id.reader_read_receipt_card);
        if (_readReceiptCard is null) return;
        _readReceiptHeader = view.FindViewById(Resource.Id.read_receipt_header);
        _readReceiptIcon = view.FindViewById<WinoIconView>(Resource.Id.read_receipt_icon);
        _readReceiptChevron = view.FindViewById<WinoIconView>(Resource.Id.read_receipt_chevron);
        _readReceiptSummary = view.FindViewById<TextView>(Resource.Id.read_receipt_summary);
        _readReceiptBusy = view.FindViewById<CircularProgressIndicator>(Resource.Id.read_receipt_busy);
        _readReceiptBody = view.FindViewById(Resource.Id.read_receipt_body);
        _readReceiptDetail = view.FindViewById<TextView>(Resource.Id.read_receipt_detail);
        _readReceiptCaution = view.FindViewById(Resource.Id.read_receipt_caution);
        _readReceiptCautionText = view.FindViewById<TextView>(Resource.Id.read_receipt_caution_text);
        _readReceiptFocusTarget = view.FindViewById(Resource.Id.reader_body_card);

        var receipt = viewModel.ReadReceipt;

        if (view.FindViewById<TextView>(Resource.Id.read_receipt_title) is { } title)
            title.Text = Translator.ReadReceipt_Card_Title;
        if (_readReceiptIcon is { } icon)
        {
            icon.GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_m);
            icon.SetTextColor(WinoColors.AccentText(context));
        }
        if (_readReceiptChevron is { } chevron)
        {
            chevron.Icon = WinoIconGlyph.ChevronDown;
            chevron.GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_2xs);
            chevron.Rotation = receipt.IsExpanded ? 180f : 0f;
        }
        if (view.FindViewById<WinoIconView>(Resource.Id.read_receipt_caution_icon) is { } cautionIcon)
        {
            cautionIcon.Icon = WinoIconGlyph.Warning;
            cautionIcon.GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_xs);
            cautionIcon.SetTextColor(WinoColors.Caution(context));
        }

        ConfigureReadReceiptButton(view, Resource.Id.read_receipt_send, Translator.Buttons_Send, receipt.SendCommand, dispatcher);
        ConfigureReadReceiptButton(view, Resource.Id.read_receipt_decline, Translator.ReadReceipt_Card_DontSend, receipt.DeclineCommand, dispatcher);
        ConfigureReadReceiptButton(view, Resource.Id.read_receipt_never_ask, Translator.ReadReceipt_Card_DontAskAgain, receipt.NeverAskCommand, dispatcher);

        if (_readReceiptHeader is { } header)
        {
            EventHandler toggled = (_, _) => receipt.IsExpanded = !receipt.IsExpanded;
            header.Click += toggled;
            Bindings.Own(new ActionDisposable(() => header.Click -= toggled));
        }

        bool wasExpanded = receipt.IsExpanded;
        PropertyChangedEventHandler changed = (_, args) => _ = dispatcher.ExecuteOnUIThread(() =>
        {
            if (args.PropertyName == nameof(ReadReceiptCardViewModel.IsExpanded) && receipt.IsExpanded != wasExpanded)
            {
                wasExpanded = receipt.IsExpanded;
                _readReceiptChevron?.Animate()?.Rotation(wasExpanded ? 180f : 0f).SetDuration(167).Start();
            }
            SyncReadReceipt();
        });
        receipt.PropertyChanged += changed;

        // The card disappears once answered, so TalkBack focus would otherwise jump to an arbitrary view.
        EventHandler answered = (_, _) => _ = dispatcher.ExecuteOnUIThread(() =>
            _readReceiptFocusTarget?.PerformAccessibilityAction(global::Android.Views.Accessibility.Action.AccessibilityFocus, null));
        receipt.Answered += answered;

        Bindings.Own(new ActionDisposable(() =>
        {
            receipt.PropertyChanged -= changed;
            receipt.Answered -= answered;
            _readReceiptCard = null;
            _readReceiptFocusTarget = null;
        }));

        SyncReadReceipt();
    }

    private void ConfigureReadReceiptButton(View view, int id, string text, System.Windows.Input.ICommand command, IDispatcher dispatcher)
    {
        if (view.FindViewById<MaterialButton>(id) is not { } button) return;
        button.Text = text;
        BindCommand(button, command, dispatcher);
    }

    private void SyncReadReceipt()
    {
        if (_readReceiptCard is not { } card || ViewModel?.ReadReceipt is not { } receipt) return;

        if (!receipt.IsVisible)
        {
            card.Visibility = ViewStates.Gone;
            return;
        }
        card.Visibility = ViewStates.Visible;

        if (_readReceiptIcon is not null) _readReceiptIcon.Icon = receipt.HeaderGlyph;
        if (_readReceiptSummary is not null)
        {
            _readReceiptSummary.Text = receipt.SummaryText;
            _readReceiptSummary.Visibility = string.IsNullOrEmpty(receipt.SummaryText) ? ViewStates.Gone : ViewStates.Visible;
        }
        if (_readReceiptBusy is not null) _readReceiptBusy.Visibility = receipt.IsSending ? ViewStates.Visible : ViewStates.Gone;
        if (_readReceiptHeader is not null)
            _readReceiptHeader.ContentDescription = string.Join(", ", new[]
            {
                Translator.ReadReceipt_Card_Title,
                receipt.SummaryText,
                receipt.IsExpanded ? Translator.WinoIntelligence_Expanded : Translator.WinoIntelligence_Collapsed
            }.Where(static part => !string.IsNullOrEmpty(part)));

        if (_readReceiptBody is not null) _readReceiptBody.Visibility = receipt.IsExpanded ? ViewStates.Visible : ViewStates.Gone;
        if (_readReceiptDetail is not null) _readReceiptDetail.Text = receipt.DetailText;
        if (_readReceiptCaution is not null) _readReceiptCaution.Visibility = receipt.HasCaution ? ViewStates.Visible : ViewStates.Gone;
        if (_readReceiptCautionText is not null) _readReceiptCautionText.Text = receipt.CautionText;
    }
}
