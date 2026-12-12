using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.UIKit.Views.Account;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Mail.ViewModels;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>Wino Team and Wino Business sheets (the Mac AppKitDialogService.Business): "Sign in with a work email" and "Report to IT".</summary>
public sealed partial class UIKitDialogService
{
    /// <summary>The work email sheet; returns the Wino Account it signed in, also when it then stayed open on the join step.</summary>
    public async Task<WinoAccount?> ShowBusinessSignInDialogAsync(bool openAtJoinStep = false)
    {
        var viewModel = services.GetRequiredService<BusinessSignInViewModel>();
        viewModel.Dispatcher = dispatcher;
        BusinessSignInSheet? sheet = null;
        await PresentAsync<WinoAccount?>(presenter =>
        {
            sheet = new BusinessSignInSheet(viewModel, openAtJoinStep);
            return sheet.PresentAsync(presenter);
        }, null);
        return sheet?.SignedInAccount;
    }

    /// <summary>What a report sends, the reason and the follow-ups; null when cancelled or swiped away.</summary>
    public Task<ReportToOrganizationChoice?> ShowReportToOrganizationDialogAsync(ReportToOrganizationDialogModel model)
        => PresentAsync(presenter => new ReportToOrganizationSheet(model).PresentAsync(presenter), null);
}
