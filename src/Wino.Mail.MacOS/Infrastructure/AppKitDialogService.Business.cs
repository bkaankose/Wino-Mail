using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.MacOS.Views.Account;
using Wino.Mail.MacOS.Views.Dialogs;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Wino Team and Wino Business dialogs.</summary>
public sealed partial class AppKitDialogService
{
    /// <summary>The work email and code sign-in, then joining (Windows BusinessSignInDialog). Returns the signed-in account.</summary>
    public async Task<WinoAccount?> ShowBusinessSignInDialogAsync(bool openAtJoinStep = false)
    {
        var viewModel = services!.GetRequiredService<BusinessSignInViewModel>();
        viewModel.Dispatcher = dispatcher;
        await PresentAsync(window => new BusinessSignInSheet(viewModel, dispatcher, openAtJoinStep).PresentAsync(window));
        return viewModel.SignedInAccount;
    }

    /// <summary>What to send with a report of suspicious mail (Windows ReportToOrganizationDialog).</summary>
    public Task<ReportToOrganizationChoice?> ShowReportToOrganizationDialogAsync(ReportToOrganizationDialogModel model)
        => PresentAsync(window => ReportToOrganizationSheet.PresentAsync(window, model));

    /// <summary>The link confirmation with the organization's warning line above the address (a look-alike or mismatched link).</summary>
    public async Task<bool> ShowOpenLinkConfirmationAsync(string? linkText, System.Uri originalUri, System.Uri cleanedUri, int removedParameterCount, string? browserName, string? warning)
    {
        if (string.IsNullOrWhiteSpace(warning))
            return await ShowOpenLinkConfirmationAsync(linkText, originalUri, cleanedUri, removedParameterCount, browserName);
        var message = Wino.Core.Domain.Models.Reader.OpenLinkConfirmationText.GetMessage(linkText, cleanedUri, removedParameterCount, browserName);
        return await AlertAsync(Translator.OpenLinkDialog_Title, warning.Trim() + "\n\n" + message,
            [Translator.OpenLinkDialog_OpenLink, Translator.Buttons_Cancel], style: AppKit.NSAlertStyle.Critical) == 0;
    }
}
