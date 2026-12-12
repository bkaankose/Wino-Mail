using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.Linux.Views.Account;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>Wino Team and Wino Business dialogs (Windows DialogService).</summary>
internal sealed partial class GtkDialogService
{
    public async Task<WinoAccount?> ShowBusinessSignInDialogAsync(bool openAtJoinStep = false)
    {
        if (!await EnsureProtectionKeyAsync()) return null;
        return await PresentAsync(owner =>
            new BusinessSignInDialog(services.GetRequiredService<BusinessSignInViewModel>(), dispatcher, openAtJoinStep).PresentAsync(owner), null);
    }

    /// <summary>Same contract as Windows: a dismissed dialog, or one without a window, reports nothing.</summary>
    public Task<ReportToOrganizationChoice?> ShowReportToOrganizationDialogAsync(ReportToOrganizationDialogModel model)
        => PresentAsync(owner => ReportToOrganizationDialog.PresentAsync(owner, model), null);
}
