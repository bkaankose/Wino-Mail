#nullable enable
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using MimeKit;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

public partial class MailRenderingPageViewModel : IRecipient<ReadReceiptAnswerChanged>
{
    public ReadReceiptCardViewModel ReadReceipt { get; }

    private void ResetReadReceipt() => ReadReceipt.Reset();

    /// <summary>Runs once the message is drawn: the card appears, or in "Always send" mode the receipt goes out.</summary>
    private async Task LoadReadReceiptAsync(MailItemViewModel mailItem, MimeMessage message, CancellationToken cancellationToken)
    {
        if (mailItem.MailCopy is not { } mailCopy || cancellationToken.IsCancellationRequested)
            return;

        var ownAddresses = await GetOwnAddressesAsync(mailCopy.AssignedAccount).ConfigureAwait(false);

        await ReadReceipt.LoadAsync(mailCopy, message, ownAddresses, cancellationToken).ConfigureAwait(false);
    }

    async void IRecipient<ReadReceiptAnswerChanged>.Receive(ReadReceiptAnswerChanged message)
        => await ExecuteUIThread(() => ReadReceipt.OnAnswerChanged(message));
}