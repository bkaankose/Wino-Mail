using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Messaging.UI;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MoreLinq;
using MoreLinq.Extensions;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Mail.ViewModels;

public partial class SignatureManagementPageViewModel(IMessenger messenger, IMailDialogService dialogService,
                                        ISignatureService signatureService,
                                        IAccountService accountService,
                                        IOrganizationPolicyProvider? organizationPolicy = null) : MailBaseViewModel(messenger),
    IRecipient<OrganizationStateChangedMessage>
{
    private bool IsCompanySignature(AccountSignature signature)
        => Account is not null && CompanySignatureId.IsCompanySignature(signature.Id, Account.Id);

    // The company signature comes from the organization and is replaced at the next refresh, so it is not edited here.
    private bool RefuseCompanySignatureChange(AccountSignature signature)
    {
        if (!IsCompanySignature(signature)) return false;

        _dialogService.InfoBarMessage(Translator.Business_CompanySignatureName,
            string.Format(Translator.Business_CompanySignatureReadOnly, organizationPolicy?.Current.OrganizationName ?? string.Empty),
            Core.Domain.Enums.InfoBarMessageType.Warning);
        return true;
    }

    public ObservableCollection<AccountSignature> Signatures { get; set; } = [];
    private bool isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeSignatureDefaults))]
    public partial bool IsSignatureEnabled { get; set; }

    /// <summary>A Wino Business organization makes its company signature the default for every account; the pickers are locked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeSignatureDefaults), nameof(CanToggleSignature))]
    public partial bool IsSignatureManaged { get; set; }

    [ObservableProperty]
    public partial string SignatureManagedText { get; set; } = string.Empty;

    public bool CanChangeSignatureDefaults => IsSignatureEnabled && !IsSignatureManaged;

    public bool CanToggleSignature => !IsSignatureManaged;

    public Guid EmptyGuid { get; } = Guid.Empty;

    [ObservableProperty]
    public partial AccountSignature SelectedSignatureForNewMessages { get; set; }

    [ObservableProperty]
    public partial AccountSignature SelectedSignatureForFollowingMessages { get; set; }

    private MailAccount Account { get; set; }
    public bool HasLoadedAccount => isLoaded && Account != null;

    private readonly IMailDialogService _dialogService = dialogService;
    private readonly ISignatureService _signatureService = signatureService;
    private readonly IAccountService _accountService = accountService;

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeAsync(mode, parameters);

    public async Task InitializeAsync(NavigationMode mode, object? parameters)
    {
        await DrainPreferenceWritesAsync();
        base.OnNavigatedTo(mode, parameters);
        isLoaded = false;
        PreferenceError = string.Empty;
        Account = null;

        if (parameters is Guid accountId)
            Account = await _accountService.GetAccountAsync(accountId);

        await LoadAccountAsync();
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<OrganizationStateChangedMessage>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        Messenger.Unregister<OrganizationStateChangedMessage>(this);
    }

    // The organization may have changed the company signature row or the selected defaults.
    public async void Receive(OrganizationStateChangedMessage message)
    {
        try
        {
            if (Account is null)
                return;

            await DrainPreferenceWritesAsync();
            isLoaded = false;
            Account = await _accountService.GetAccountAsync(Account.Id);
            await LoadAccountAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[Organization] The signature page could not reload after an organization change.");
        }
    }

    private async Task LoadAccountAsync()
    {
        if (Account == null) return;

        var dbSignatures = await _signatureService.GetSignaturesAsync(Account.Id);
        var noneSignature = new AccountSignature { Id = EmptyGuid, Name = Translator.SettingsSignature_NoneSignatureName };
        var signatureForNewMessages = dbSignatures.FirstOrDefault(x => x.Id == Account.Preferences.SignatureIdForNewMessages) ?? noneSignature;
        var signatureForFollowingMessages = dbSignatures.FirstOrDefault(x => x.Id == Account.Preferences.SignatureIdForFollowingMessages) ?? noneSignature;

        var organization = organizationPolicy?.Current;
        var isManaged = organization?.SignatureIsDefault == true;

        await ExecuteUIThread(() =>
        {
            IsSignatureManaged = isManaged;
            SignatureManagedText = isManaged ? string.Format(Translator.Business_SignatureDefaultInfo, organization!.OrganizationName) : string.Empty;
            IsSignatureEnabled = Account.Preferences.IsSignatureEnabled;

            Signatures.Clear();
            Signatures.Add(noneSignature);
            dbSignatures.ForEach(Signatures.Add);

            SelectedSignatureForNewMessages = signatureForNewMessages;
            SelectedSignatureForFollowingMessages = signatureForFollowingMessages;
        });

        isLoaded = true;
    }

    private AccountSettingsWriteLifetime _preferenceWrites;
    public bool HasPendingPreferenceWrites => _preferenceWrites?.HasPending == true;
    public Task DrainPreferenceWritesAsync() => _preferenceWrites?.DrainAsync() ?? Task.CompletedTask;
    [ObservableProperty] public partial string PreferenceError { get; set; } = string.Empty;
    private AccountSettingsWriteLifetime PreferenceWrites => _preferenceWrites ??= new(_ =>
        ExecuteUIThread(() => PreferenceError = Translator.MacOSMail_OperationFailed));

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!isLoaded || Account?.Preferences == null) return;

        var account = Account;
        switch (e.PropertyName)
        {
            case nameof(IsSignatureEnabled):
                var enabled = IsSignatureEnabled;
                PreferenceWrites.Enqueue(async () =>
                {
                    account.Preferences.IsSignatureEnabled = enabled;
                    await _accountService.UpdateAccountAsync(account);
                });
                break;
            case nameof(SelectedSignatureForNewMessages):
                var newSignature = GetPersistedSignatureId(SelectedSignatureForNewMessages);
                PreferenceWrites.Enqueue(async () =>
                {
                    account.Preferences.SignatureIdForNewMessages = newSignature;
                    await _accountService.UpdateAccountAsync(account);
                });
                break;
            case nameof(SelectedSignatureForFollowingMessages):
                var followingSignature = GetPersistedSignatureId(SelectedSignatureForFollowingMessages);
                PreferenceWrites.Enqueue(async () =>
                {
                    account.Preferences.SignatureIdForFollowingMessages = followingSignature;
                    await _accountService.UpdateAccountAsync(account);
                });
                break;
        }
    }
    [RelayCommand]
    private async Task OpenSignatureEditorCreateAsync()
    {
        var dialogResult = await _dialogService.ShowSignatureEditorDialog();

        if (dialogResult == null) return;

        dialogResult.MailAccountId = Account.Id;
        await _signatureService.CreateSignatureAsync(dialogResult);
        await ExecuteUIThread(() => Signatures.Add(dialogResult));
    }

    [RelayCommand]
    private async Task OpenSignatureEditorEditAsync(AccountSignature signatureModel)
    {
        if (RefuseCompanySignatureChange(signatureModel)) return;

        var dialogResult = await _dialogService.ShowSignatureEditorDialog(signatureModel);

        if (dialogResult == null) return;

        var indexOfCurrentSignature = Signatures.IndexOf(signatureModel);
        if (indexOfCurrentSignature < 0) return;

        var wasSelectedForNewMessages = SelectedSignatureForNewMessages?.Id == signatureModel.Id;
        var wasSelectedForFollowingMessages = SelectedSignatureForFollowingMessages?.Id == signatureModel.Id;

        dialogResult.MailAccountId = signatureModel.MailAccountId;
        await _signatureService.UpdateSignatureAsync(dialogResult);

        await ExecuteUIThread(() =>
        {
            Signatures[indexOfCurrentSignature] = dialogResult;

            if (wasSelectedForNewMessages)
                SelectedSignatureForNewMessages = dialogResult;

            if (wasSelectedForFollowingMessages)
                SelectedSignatureForFollowingMessages = dialogResult;
        });

    }

    [RelayCommand]
    private async Task DeleteSignatureAsync(AccountSignature signatureModel)
    {
        if (RefuseCompanySignatureChange(signatureModel)) return;

        var shouldRemove = await _dialogService.ShowConfirmationDialogAsync(string.Format(Translator.SignatureDeleteDialog_Message, signatureModel.Name), Translator.SignatureDeleteDialog_Title, Translator.Buttons_Delete);

        if (!shouldRemove) return;

        await _signatureService.DeleteSignatureAsync(signatureModel);

        var shouldResetNewMessagesSignature = SelectedSignatureForNewMessages?.Id == signatureModel.Id;
        var shouldResetFollowingMessagesSignature = SelectedSignatureForFollowingMessages?.Id == signatureModel.Id;

        await ExecuteUIThread(() =>
        {
            Signatures.Remove(signatureModel);

            var noneSignature = GetNoneSignature();

            if (shouldResetNewMessagesSignature)
                SelectedSignatureForNewMessages = noneSignature;

            if (shouldResetFollowingMessagesSignature)
                SelectedSignatureForFollowingMessages = noneSignature;
        });

    }

    public async Task ReleaseAccountAsync()
    {
        await DrainPreferenceWritesAsync();
        isLoaded = false;
        Account = null;
        SelectedSignatureForNewMessages = null;
        SelectedSignatureForFollowingMessages = null;
        Signatures.Clear();
    }
    private Guid? GetPersistedSignatureId(AccountSignature signature)
        => signature?.Id is Guid signatureId && signatureId != EmptyGuid
            ? signatureId
            : null;

    private AccountSignature GetNoneSignature()
        => Signatures.FirstOrDefault(x => x.Id == EmptyGuid)
           ?? new AccountSignature { Id = EmptyGuid, Name = Translator.SettingsSignature_NoneSignatureName };
}
