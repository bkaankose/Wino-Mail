using CommunityToolkit.Mvvm.Messaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

public partial class CreateEmailTemplatePageViewModel(IMessenger messenger, 
    IEmailTemplateService emailTemplateService,
    IMailDialogService dialogService,
    INavigationService navigationService,
    IAccountService accountService,
    ISignatureService signatureService) : MailBaseViewModel(messenger)
{
    private readonly IEmailTemplateService _emailTemplateService = emailTemplateService;
    private readonly IMailDialogService _dialogService = dialogService;
    private readonly IAccountService _accountService = accountService;
    private readonly ISignatureService _signatureService = signatureService;

    private EmailTemplate _editingTemplate;

    /// <summary>Set by the head: the editor of the template body.</summary>
    public IComposeTemplateEditor? TemplateEditor { get; set; }

    public INavigationService NavigationService { get; } = navigationService;

    [ObservableProperty]
    public partial string TemplateName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TemplateDescription { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TemplateSubject { get; set; } = string.Empty;

    /// <summary>Comma separated recipients.</summary>
    [ObservableProperty]
    public partial string TemplateTo { get; set; } = string.Empty;

    /// <summary>The account default, no signature, then every saved signature with the name of its account.</summary>
    public ObservableCollection<EmailTemplateSignatureOption> SignatureOptions { get; } = [];

    [ObservableProperty]
    public partial EmailTemplateSignatureOption SelectedSignatureOption { get; set; }

    [ObservableProperty]
    public partial bool IsExistingTemplate { get; set; }

    public async Task<string> LoadAsync(object parameter)
    {
        EmailTemplate template = null;

        var templateId = parameter switch
        {
            Guid guid when guid != Guid.Empty => guid,
            string value when Guid.TryParse(value, out var parsedGuid) => parsedGuid,
            EmailTemplate emailTemplate when emailTemplate.Id != Guid.Empty => emailTemplate.Id,
            _ => Guid.Empty
        };

        if (templateId != Guid.Empty)
        {
            template = await _emailTemplateService.GetEmailTemplateAsync(templateId).ConfigureAwait(false);
        }

        _editingTemplate = template;
        var signatures = await GetSignatureOptionsAsync().ConfigureAwait(false);

        await ExecuteUIThread(() =>
        {
            IsExistingTemplate = template != null;
            TemplateName = template?.Name ?? string.Empty;
            TemplateDescription = template?.Description ?? string.Empty;
            TemplateSubject = template?.Subject ?? string.Empty;
            TemplateTo = template?.To ?? string.Empty;

            SignatureOptions.Clear();
            foreach (var option in signatures)
                SignatureOptions.Add(option);
            OnPropertyChanged(nameof(SignatureOptions));

            SelectedSignatureOption = SignatureOptions.FirstOrDefault(option => option.Kind == template?.SignatureKind
                && (option.Kind != EmailTemplateSignatureKind.Specific || option.SignatureId == template.SignatureId)) ?? SignatureOptions[0];
        });

        return template?.HtmlContent ?? string.Empty;
    }

    private async Task<List<EmailTemplateSignatureOption>> GetSignatureOptionsAsync()
    {
        var options = new List<EmailTemplateSignatureOption>
        {
            new(Translator.SettingsEmailTemplates_SignatureAccountDefault, EmailTemplateSignatureKind.AccountDefault, null),
            new(Translator.Composer_NoSignature, EmailTemplateSignatureKind.None, null)
        };

        foreach (var account in await _accountService.GetAccountsAsync().ConfigureAwait(false))
        {
            var signatures = await _signatureService.GetSignaturesAsync(account.Id).ConfigureAwait(false);
            options.AddRange(signatures
                .OrderBy(signature => signature.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(signature => new EmailTemplateSignatureOption($"{signature.Name} ({account.Name})", EmailTemplateSignatureKind.Specific, signature.Id)));
        }

        return options;
    }

    public bool LastSaveSucceeded { get; private set; }
    public bool LastDeleteSucceeded { get; private set; }

    public async Task SaveAsync(string htmlContent)
    {
        LastSaveSucceeded = false;
        var trimmedName = TemplateName?.Trim() ?? string.Empty;

        if (await GetValidationErrorAsync(trimmedName) is { } error)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, error, InfoBarMessageType.Warning);
            return;
        }

        var template = _editingTemplate ?? new EmailTemplate
        {
            Id = Guid.NewGuid()
        };

        template.Name = trimmedName;
        template.Description = TemplateDescription?.Trim() ?? string.Empty;
        template.Subject = TemplateSubject?.Trim() ?? string.Empty;
        template.HtmlContent = htmlContent ?? string.Empty;
        template.To = TemplateTo?.Trim() ?? string.Empty;
        template.SignatureKind = SelectedSignatureOption?.Kind ?? EmailTemplateSignatureKind.AccountDefault;
        template.SignatureId = SelectedSignatureOption?.SignatureId;

        if (_editingTemplate == null)
        {
            await _emailTemplateService.CreateEmailTemplateAsync(template).ConfigureAwait(false);
        }
        else
        {
            await _emailTemplateService.UpdateEmailTemplateAsync(template).ConfigureAwait(false);
        }

        _editingTemplate = template;
        LastSaveSucceeded = true;
        await ExecuteUIThread(() => NavigationService.GoBack()).ConfigureAwait(false);
    }

    private async Task<string?> GetValidationErrorAsync(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Translator.SettingsEmailTemplates_NameRequired;

        var recipient = ComposeRecipientRules.ParseList(TemplateTo).Where(entry => !entry.IsValid).Select(entry => entry.Text).FirstOrDefault();
        if (recipient != null) return string.Format(Translator.SettingsEmailTemplates_ToInvalid, recipient);

        var placeholder = TemplatePlaceholders.FindInSubject(TemplateSubject).FirstOrDefault(text => !TemplatePlaceholders.IsValid(text, true));
        if (placeholder == null && TemplateEditor is { } editor)
        {
            var placeholders = await editor.GetPlaceholdersAsync();
            placeholder = placeholders.Where(found => !found.IsReplaceable || !TemplatePlaceholders.IsValid(found.Text, false)).Select(found => found.Text).FirstOrDefault();
        }

        return placeholder == null ? null : string.Format(Translator.SettingsEmailTemplates_PlaceholderInvalid, TemplatePlaceholders.Shorten(placeholder));
    }

    public async Task DeleteAsync()
    {
        LastDeleteSucceeded = false;
        if (_editingTemplate == null)
            return;

        var shouldDelete = await ExecuteUIThreadAsync(() =>
            _dialogService.ShowConfirmationDialogAsync(
                string.Format(Translator.DialogMessage_DeleteEmailTemplateConfirmationMessage, _editingTemplate.Name),
                Translator.DialogMessage_DeleteEmailTemplateConfirmationTitle,
                Translator.Buttons_Delete)).ConfigureAwait(false);

        if (!shouldDelete)
            return;

        await _emailTemplateService.DeleteEmailTemplateAsync(_editingTemplate).ConfigureAwait(false);
        LastDeleteSucceeded = true;
        await ExecuteUIThread(() => NavigationService.GoBack()).ConfigureAwait(false);
    }
}
