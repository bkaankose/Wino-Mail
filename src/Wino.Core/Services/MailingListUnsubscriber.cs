#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using MimeKit;
using MimeKit.Utils;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Interfaces;
using Wino.Core.Requests.Mail;
using Wino.Services.Interfaces;

namespace Wino.Core.Services;

public sealed class MailingListUnsubscriber(
    IMailingListService mailingLists,
    IUnsubscriptionService oneClick,
    IAccountService accountService,
    IFolderService folderService,
    IMailProviderRegistry providers,
    IWinoRequestDelegator requestDelegator,
    IAppLockService appLock) : IMailingListUnsubscriber
{
    public MailingListUnsubscribeRoute GetRoute(MailingListSubscription list, MailProviderType providerType)
    {
        ArgumentNullException.ThrowIfNull(list);

        if (!string.IsNullOrEmpty(list.OneClickUrl))
            return MailingListUnsubscribeRoute.OneClick;

        if (CanSendMail(list, providerType))
            return MailingListUnsubscribeRoute.Email;

        return string.IsNullOrEmpty(list.WebUrl) ? MailingListUnsubscribeRoute.ComposeEmail : MailingListUnsubscribeRoute.Website;
    }

    public async Task<MailingListUnsubscribeOutcome> UnsubscribeAsync(Guid mailingListId)
    {
        if (appLock.AreActionsRefused)
            throw new AppLockedException();

        if (await mailingLists.GetAsync(mailingListId).ConfigureAwait(false) is not { } list)
            return MailingListUnsubscribeOutcome.NotAccepted;

        if (string.IsNullOrEmpty(list.OneClickUrl))
            return await SendMailAsync(list).ConfigureAwait(false);

        if (!await oneClick.OneClickUnsubscribeAsync(new UnsubscribeInfo { IsOneClick = true, OneClickUrl = list.OneClickUrl }).ConfigureAwait(false))
            return MailingListUnsubscribeOutcome.NotAccepted;

        await mailingLists.SaveUnsubscribedAsync(list.Id, MailingListStatus.Unsubscribed).ConfigureAwait(false);
        return MailingListUnsubscribeOutcome.Unsubscribed;
    }

    public async Task<MailingListUnsubscribeOutcome> UnsubscribeByEmailAsync(Guid mailingListId)
        => await mailingLists.GetAsync(mailingListId).ConfigureAwait(false) is { } list
            ? await SendMailAsync(list).ConfigureAwait(false)
            : MailingListUnsubscribeOutcome.NotAccepted;

    private async Task<MailingListUnsubscribeOutcome> SendMailAsync(MailingListSubscription list)
    {
        if (await accountService.GetAccountAsync(list.MailAccountId).ConfigureAwait(false) is not { } account)
            return MailingListUnsubscribeOutcome.NotAccepted;

        if (!CanSendMail(list, account.ProviderType))
            return MailingListUnsubscribeOutcome.NeedsUser;

        if (await folderService.GetSpecialFolderByAccountIdAsync(account.Id, SpecialFolderType.Inbox).ConfigureAwait(false) is not { } inbox)
            return MailingListUnsubscribeOutcome.NotAccepted;

        // The list knows the address it writes to, which can be an alias of the account.
        var from = new MailboxAddress(account.SenderName ?? string.Empty, list.RecipientAddress ?? account.Address);
        var message = new MimeMessage
        {
            Subject = string.IsNullOrWhiteSpace(list.MailSubject) ? "unsubscribe" : list.MailSubject,
            Date = DateTimeOffset.Now,
            MessageId = MimeUtils.GenerateMessageId(from.Domain),
            Body = new TextPart("plain") { Text = string.IsNullOrWhiteSpace(list.MailBody) ? "unsubscribe" : list.MailBody }
        };
        message.From.Add(from);
        message.To.AddRange(InternetAddressList.Parse(list.MailRecipients ?? string.Empty));

        // The request pipeline works on a mail; the list's own mail may be gone, so this one only names the folder to refresh.
        var mail = new MailCopy
        {
            UniqueId = Guid.NewGuid(),
            Id = string.Empty,
            FolderId = inbox.Id,
            AssignedFolder = inbox,
            AssignedAccount = account
        };

        IRequestBase[] requests = [new SendUnsubscribeMailRequest(mail, account.Id, list.Id, message)];
        await requestDelegator.ExecuteAsync(account.Id, requests).ConfigureAwait(false);

        return MailingListUnsubscribeOutcome.EmailQueued;
    }

    private bool CanSendMail(MailingListSubscription list, MailProviderType providerType)
        => providers.GetTraits(providerType).SendsUnsubscribeMail
           && InternetAddressList.TryParse(list.MailRecipients ?? string.Empty, out var recipients)
           && recipients.Mailboxes.Any();
}
