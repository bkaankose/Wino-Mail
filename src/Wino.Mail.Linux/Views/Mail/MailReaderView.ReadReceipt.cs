using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>The read-receipt card above the body, between the remote-content bars and the invitation card, bound to <c>ViewModel.ReadReceipt</c> only.</summary>
internal sealed partial class MailReaderView
{
    private ReadReceiptCard? _readReceipt;

    partial void BuildReadReceipt()
    {
        var card = _readReceipt = new ReadReceiptCard(ViewModel.ReadReceipt, Dispatcher, ReportError);
        _readReceiptSlot.SetChild(card.Root);
        Bindings.Own(card);
        Bind.For(ViewModel.ReadReceipt).Bind(nameof(ReadReceiptCardViewModel.IsVisible), static vm => vm.IsVisible, _readReceiptSlot.SetVisible);
    }

    partial void InitializeReadReceipt()
    {
        if (_readReceipt is not { } card) return;
        WhenWidthChanged((_, state) => card.Stacked = state != ReaderWidthState.Wide);

        // The card hides once answered, so the focus would otherwise fall back to the window.
        var readReceipt = ViewModel.ReadReceipt;
        EventHandler answered = (_, _) => RunOnUI(() => FocusPrimary());
        readReceipt.Answered += answered;
        Bindings.Own(new ActionDisposable(() => readReceipt.Answered -= answered));
#if DEBUG
        WhenDescribing(card.Describe);
#endif
    }

#if DEBUG
    internal ReadReceiptCard? DebugReadReceipt => _readReceipt;
#endif
}
