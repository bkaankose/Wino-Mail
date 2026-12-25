using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Common;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Launch;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

public partial class ContactsPageViewModel
{
    private static readonly UTF8Encoding VCardEncoding = new(encoderShouldEmitUTF8Identifier: false);

    public Task ExportVCardAsync(IEnumerable<AccountContactViewModel> contacts)
        => WithVCardAsync(contacts, async card =>
        {
            var path = await _dialogService.PickFilePathAsync(card.FileName);
            if (string.IsNullOrWhiteSpace(path))
                return;

            await File.WriteAllTextAsync(path, card.Content, VCardEncoding);
            _dialogService.InfoBarMessage(Translator.ContactAction_VCard, string.Format(Translator.ContactInfoBar_VCardSaved, path), InfoBarMessageType.Success);
        });

    public Task CopyVCardAsync(IEnumerable<AccountContactViewModel> contacts)
        => WithVCardAsync(contacts, async card => (await _clipboardService.CopyTextAsync(card.Content)).ThrowIfNotSucceeded());

    /// <summary>Starts a new message with the card attached. The mail shell picks the pending request up when its mode opens.</summary>
    public Task SendVCardAsync(IEnumerable<AccountContactViewModel> contacts)
        => WithVCardAsync(contacts, async card =>
        {
            var file = new SharedFile(card.FileName, VCardEncoding.GetBytes(card.Content));
            _activationStateService.PendingShareRequest = new MailShareRequest([file]);

            if (!await _shellHost.EnsureShellAsync(WinoApplicationMode.Mail))
                _activationStateService.ClearPendingShareRequest();
        });

    /// <summary>The card as a file for a platform share sheet, or null when it could not be made (the error is shown).</summary>
    public async Task<SharedFile> CreateVCardFileAsync(IEnumerable<AccountContactViewModel> contacts)
    {
        SharedFile file = null;
        await WithVCardAsync(contacts, card =>
        {
            file = new SharedFile(card.FileName, VCardEncoding.GetBytes(card.Content));
            return Task.CompletedTask;
        });
        return file;
    }

    private async Task WithVCardAsync(IEnumerable<AccountContactViewModel> contacts, Func<ContactVCardFile, Task> action)
    {
        try
        {
            if (await _vCardExporter.ExportAsync(contacts.Select(contact => contact.Id).ToList()) is { } card)
                await action(card);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "A vCard action failed.");
            _dialogService.InfoBarMessage(Translator.ContactAction_VCard, ex.Message, InfoBarMessageType.Error);
        }
    }
}
