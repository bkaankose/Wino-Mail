#nullable enable
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Tells the user that the organization's footer is added when this message is sent. The footer itself never enters
/// the editor; it is appended at send time.
/// </summary>
public partial class ComposePageViewModel : IRecipient<OrganizationStateChangedMessage>
{
    private System.Guid _footerNoticeDismissedDraft;

    [ObservableProperty]
    public partial bool HasOrganizationFooterNotice { get; set; }

    [ObservableProperty]
    public partial string OrganizationFooterNoticeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OrganizationFooterText { get; set; } = string.Empty;

    public void Receive(OrganizationStateChangedMessage message) => _ = ExecuteUIThread(UpdateOrganizationFooterNotice);

    private void UpdateOrganizationFooterNotice()
    {
        var state = _organizationPolicy?.Current;
        var footer = state?.Footer;
        var draftId = CurrentMailDraftItem?.MailCopy?.UniqueId ?? System.Guid.Empty;
        if (state is null || footer is null || ComposingAccount is null || (draftId != System.Guid.Empty && draftId == _footerNoticeDismissedDraft))
        {
            HasOrganizationFooterNotice = false;
            return;
        }

        OrganizationFooterNoticeText = string.Format(
            footer.Scope == OrganizationFooterScopes.External ? Translator.Business_Footer_ComposerExternal : Translator.Business_Footer_ComposerAll,
            state.OrganizationName);
        OrganizationFooterText = footer.Text?.Trim() ?? string.Empty;
        HasOrganizationFooterNotice = true;
    }

    [RelayCommand]
    private void DismissOrganizationFooterNotice()
    {
        _footerNoticeDismissedDraft = CurrentMailDraftItem?.MailCopy?.UniqueId ?? System.Guid.Empty;
        HasOrganizationFooterNotice = false;
    }
}
