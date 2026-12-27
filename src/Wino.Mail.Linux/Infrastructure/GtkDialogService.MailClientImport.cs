using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.MailFileImport;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.Linux.Infrastructure;

// Import from other mail clients (Thunderbird, Evolution, GNOME Online Accounts) and from Outlook data files.
internal sealed partial class GtkDialogService
{
    public Task<List<MailClientImportCandidate>?> ShowMailClientImportDialogAsync()
    {
        var model = new MailClientImportDialogModel(services.GetRequiredService<IMailClientAccountImportService>());
        return PresentAsync(owner => MailClientImportDialog.PresentAsync(owner, model, dispatcher), null);
    }

    public Task<MailFileImportRequest?> ShowMailFileImportDialogAsync(string filePath)
    {
        var model = new MailFileImportDialogModel(services.GetRequiredService<IMailFileImportService>(), filePath);
        return PresentAsync(owner => MailFileImportDialog.PresentAsync(owner, model), null);
    }
}
