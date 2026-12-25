using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Account details (design/pages.js "account"): the name and color, the four apps (Mail, Calendar, Contacts, To Do) each
/// on its own page with a main switch, the alerts, the server settings for IMAP and Exchange, and delete. The title
/// follows the account name. Wide controls (the folder table, the Exchange sign-in) keep their content on the app page.
/// </summary>
/// <remarks>
/// The folder page reads the account's mail settings from <see cref="AccountMailSettingsPageViewModel"/>, the shared mail
/// settings that the desktop Mail page uses, so "Folders to synchronize" and the folder switches it resets come from one place.
/// </remarks>
public sealed class AccountDetailsPageViewController(AccountDetailsPageViewModel viewModel, AccountMailSettingsPageViewModel mailSettings,
    IPictureStorageService pictures, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AccountDetailsPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const double FolderCheckColumnWidth = 96;
    private readonly UIStackView _folderRows = WinoLayout.VStack(0);
    private BindingScope? _folderScope;
    private BindingScope? _calendarScope;
    private AccountCalendarSettingsItemViewModel? _openCalendar;
    private bool _mailSettingsStarted;

    public string? PageTitle => ViewModel.Account?.Name;
    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Bind.Bind(vm, nameof(vm.Account), s => s.Account, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));

        var name = Bind.TextRow(vm, Translator.AccountEditDialog_Message, nameof(vm.AccountName), s => s.AccountName, (s, v) => s.AccountName = v);
        if (name.Trailing is UITextField field) SaveWhenEditingEnds(field);
        var swatches = new WinoColorSwatchPicker();
        WinoAccessibility.Label(swatches, Translator.Mobile_Account_Color);
        Bind.Bind(vm, nameof(vm.AvailableColors), s => s.AvailableColors, colors => swatches.Colors = colors?.Select(color => color.Hex).ToList() ?? []);
        Bind.Bind(vm, nameof(vm.SelectedColor), s => s.SelectedColor, color => swatches.SelectedHex = color?.Hex);
        EventHandler<string> picked = (_, hex) =>
        {
            var match = vm.AvailableColors?.FirstOrDefault(color => string.Equals(color.Hex, hex, StringComparison.OrdinalIgnoreCase));
            if (match is not null) vm.SelectedColor = match;
        };
        swatches.SelectionChanged += picked;
        Bindings.Own(new ActionDisposable(() => swatches.SelectionChanged -= picked));
        AddSection(null, null, SubPageRow(Translator.AccountDetailsPage_ProfilePictureTitle, null, BuildPicturePage));
        AddSection(null, null, name, new WinoSettingsRow(string.Empty) { Detail = swatches }, CommandRow(Translator.Buttons_Reset, vm.ResetColorCommand));

        AddSection(Translator.AccountHub_AppsHeader, Translator.Mobile_Account_AppsFooter,
            AppRow(Translator.AccountCapability_Mail, s => s.IsMailCapabilitySelected, nameof(vm.IsMailCapabilitySelected), BuildMailApp),
            AppRow(Translator.AccountCapability_Calendar, s => s.IsCalendarCapabilitySelected, nameof(vm.IsCalendarCapabilitySelected), BuildCalendarApp),
            AppRow(Translator.Mobile_Account_Contacts, s => s.IsContactsCapabilitySelected, nameof(vm.IsContactsCapabilitySelected), BuildContactsApp),
            AppRow(Translator.AccountCapability_ToDo, s => s.IsTasksCapabilitySelected, nameof(vm.IsTasksCapabilitySelected), BuildTasksApp));

        AddSection(Translator.Mobile_Account_AlertsHeader, null,
            NavigationRow(Translator.NotificationSettings_Title, () => Navigate(WinoPage.NotificationSettingsPage)),
            NavigationRow(Translator.SettingsUnreadBadges_Card_Title, () => vm.ConfigureUnreadBadgesCommand.Execute(null)),
            Bind.SwitchRow(vm, Translator.SettingsHideNotificationContent_Title, nameof(vm.IsNotificationContentHidden), s => s.IsNotificationContentHidden, (s, v) => s.IsNotificationContentHidden = v));

        var server = AddSection(null, Translator.Mobile_Account_ServerFooter,
            NavigationRow(Translator.Mobile_Account_ServerSettings, () => vm.EditImapCalDavSettingsCommand.Execute(null)),
            Bind.SwitchRow(vm, Translator.Mobile_Account_ProtocolLogging, nameof(vm.IsProtocolLogEnabled), s => s.IsProtocolLogEnabled, (s, v) => s.IsProtocolLogEnabled = v),
            CommandRow(Translator.ProtocolLog_ExportTitle, vm.ExportProtocolLogsCommand));
        Bind.Bind(vm, nameof(vm.IsProtocolLogEnabled), s => s.IsProtocolLogEnabled, _ => SaveIfChanged());
        Bind.Visible(server, vm, nameof(vm.IsImapServer), s => s.IsImapServer);
        var exchangeServer = AddSection(null, null, SubPageRow(Translator.Mobile_Account_ServerSettings, null, () => Add(BuildExchangeSettings())));
        Bind.Visible(exchangeServer, vm, nameof(vm.IsImapServer), s => !s.IsImapServer);

        AddSection(null, null, CommandRow(Translator.Mobile_Account_Delete, vm.DeleteAccountCommand, destructive: true));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeAsync(mode, parameter);

    /// <summary>The profile picture: the current picture, its description, and the change, remove and refresh actions.</summary>
    private void BuildPicturePage()
    {
        var vm = ViewModel;
        var picture = new WinoAccountIconView(40);
        Bind.Bind(vm, nameof(vm.Account), s => s.Account, account =>
            picture.Account = account is null ? null : MailAccountIconInfoFactory.Create(account, pictures));
        var current = new WinoSettingsRow(Translator.AccountDetailsPage_ProfilePictureTitle, picture);
        var group = AddSection(null, null, current,
            CommandRow(Translator.AccountDetailsPage_ProfilePictureChange, vm.ChangeProfilePictureCommand),
            CommandRow(Translator.AccountDetailsPage_ProfilePictureRemove, vm.RemoveProfilePictureCommand, destructive: true),
            CommandRow(Translator.AccountDetailsPage_ProfilePictureRefresh, vm.RefreshProfilePictureCommand));
        Bind.Bind(vm, nameof(vm.ProfilePictureDescription), s => s.ProfilePictureDescription, text => group.Footer = text);
    }

    /// <summary>An app row: its value is On or Off, and the row opens the app's page.</summary>
    private WinoSettingsRow AppRow(string title, Func<AccountDetailsPageViewModel, bool> read, string property, Action build)
    {
        var vm = ViewModel;
        var row = SubPageRow(title, null, build);
        row.Value = read(vm) ? Translator.Mobile_Settings_Value_On : Translator.Mobile_Settings_Value_Off;
        Bind.Bind(vm, property, read, on => row.Value = on ? Translator.Mobile_Settings_Value_On : Translator.Mobile_Settings_Value_Off);
        return row;
    }

    /// <summary>The capability switch of an app page: only accounts whose capabilities can change show it.</summary>
    private WinoSettingsGroup CapabilitySwitchSection(WinoSettingsRow row)
    {
        var section = AddSection(null, null, row);
        Bind.Visible(section, ViewModel, nameof(ViewModel.IsCapabilityEditable), s => s.IsCapabilityEditable);
        return section;
    }

    /// <summary>The main switch of an app: turning it on or off applies the connected features at once.</summary>
    private WinoSettingsRow AppSwitch(string title, string property, Func<AccountDetailsPageViewModel, bool> read, Action<AccountDetailsPageViewModel, bool> write)
        => Bind.SwitchRow(ViewModel, title, property, read, (s, v) =>
        {
            write(s, v);
            if (s.ApplyCapabilitiesCommand.CanExecute(null)) s.ApplyCapabilitiesCommand.Execute(null);
        }, emphasized: true);

    private void BuildMailApp()
    {
        var vm = ViewModel;
        CapabilitySwitchSection(AppSwitch(Translator.AccountCapability_Mail, nameof(vm.IsMailCapabilitySelected), s => s.IsMailCapabilitySelected,
            (s, v) => s.IsMailCapabilitySelected = v));

        var sharedMailboxes = NavigationRow(Translator.SharedMailboxes_Title, () => vm.ManageSharedMailboxesCommand.Execute(null));
        Bind.Visible(sharedMailboxes, vm, nameof(vm.IsSharedMailboxesEntryVisible), s => s.IsSharedMailboxesEntryVisible);
        var details = AddSection(null, null,
            Bind.TextRow(vm, Translator.Mobile_AccountMail_SenderName, nameof(vm.SenderName), s => s.SenderName, (s, v) => s.SenderName = v,
                Translator.AccountSettingsDialog_AccountNamePlaceholder),
            NavigationRow(Translator.SettingsSignature_Title, () => vm.EditSignatureCommand.Execute(null)),
            NavigationRow(Translator.SettingsManageAliases_Title, () => vm.EditAliasesCommand.Execute(null)),
            sharedMailboxes,
            NavigationRow(Translator.AutomaticReplies_Title, () => vm.ManageAutomaticRepliesCommand.Execute(null)),
            Bind.SwitchRow(vm, Translator.Mobile_AccountMail_SaveSent, nameof(vm.IsAppendMessageSettinEnabled), s => s.IsAppendMessageSettinEnabled, (s, v) => s.IsAppendMessageSettinEnabled = v));
        Bind.Visible(details, vm, nameof(vm.IsMailCapabilitySelected), s => s.IsMailCapabilitySelected);

        var organize = AddSection(Translator.Mobile_AccountMail_Organize, null,
            SubPageRow(Translator.Mobile_AccountMail_Folders, null, BuildFolders),
            NavigationRow(Translator.SettingsMailCategories_Title, () => vm.EditCategoriesCommand.Execute(null)),
            NavigationRow(Translator.Mobile_AccountMail_Filters, () => vm.ManageMailFiltersCommand.Execute(null)),
            NavigationRow(Translator.SemanticIndex_Title, () => vm.ManageWinoIntelligenceCommand.Execute(null)));
        Bind.Visible(organize, vm, nameof(vm.IsMailCapabilitySelected), s => s.IsMailCapabilitySelected);

        var focused = Bind.SwitchRow(vm, Translator.SettingsFocusedInbox_Title, nameof(vm.IsFocusedInboxEnabled), s => s.IsFocusedInboxEnabled, (s, v) => s.IsFocusedInboxEnabled = v);
        Bind.Visible(focused, vm, nameof(vm.IsFocusedInboxSupportedForAccount), s => s.IsFocusedInboxSupportedForAccount);
        AddSection(Translator.Mobile_MessageList_Inbox, null, focused);
    }

    /// <summary>
    /// The folder list: which folders synchronize, the folder list and special folder actions, and the folder tree with its
    /// Synchronize switches.
    /// </summary>
    private void BuildFolders()
    {
        var vm = ViewModel;
        var mail = StartMailSettings();
        var syncMode = AddSection(null, Translator.SettingsFolderSyncMode_Description,
            Bind.ChoiceRow(mail, Translator.SettingsFolderSyncMode_Title, mail.FolderSynchronizationModeLabels, nameof(mail.SelectedFolderSynchronizationModeIndex),
                s => s.SelectedFolderSynchronizationModeIndex, (s, v) => s.SelectedFolderSynchronizationModeIndex = v));
        Bind.Visible(syncMode, mail, nameof(mail.IsFolderSynchronizationModeVisible), s => s.IsFolderSynchronizationModeVisible);

        AddSection(null, null,
            NavigationRow(Translator.Mobile_AccountMail_FolderList, () => vm.CustomizeFolderListCommand.Execute(null)),
            NavigationRow(Translator.Mobile_AccountMail_SystemFolders, () => vm.SetupSpecialFoldersCommand.Execute(null)));

        _folderRows.Alignment = UIStackViewAlignment.Fill;
        var folderTable = WinoLayout.VStack(0, FolderColumnHeader(), _folderRows);
        folderTable.Alignment = UIStackViewAlignment.Fill;
        Bind.Collection(mail.CurrentFolders, RebuildFolderRows);
        Add(folderTable);
    }

    /// <summary>Loads the account's mail settings the first time the folder page opens; they stay loaded until this page closes.</summary>
    private AccountMailSettingsPageViewModel StartMailSettings()
    {
        if (_mailSettingsStarted || ViewModel.Account is not { } account) return mailSettings;
        _mailSettingsStarted = true;
        mailSettings.Dispatcher = Dispatcher;
        Bindings.Own(new ActionDisposable(() => mailSettings.OnNavigatedFrom(NavigationMode.Back, null)));
        _ = LoadMailSettingsAsync(account.Id);
        return mailSettings;
    }

    private async Task LoadMailSettingsAsync(Guid accountId)
    {
        try { await mailSettings.InitializeAsync(NavigationMode.New, accountId); }
        catch (Exception exception) { ReportError(exception); }
    }

    private void BuildCalendarApp()
    {
        var vm = ViewModel;
        CapabilitySwitchSection(AppSwitch(Translator.AccountCapability_Calendar, nameof(vm.IsCalendarCapabilitySelected), s => s.IsCalendarCapabilitySelected,
            (s, v) => s.IsCalendarCapabilitySelected = v));

        var primary = Bind.ChoiceRow<AccountDetailsPageViewModel, AccountCalendar>(vm, Translator.Mobile_AccountCalendar_Primary,
            s => s.AccountCalendars.ToList(), calendar => calendar.Name,
            nameof(vm.SelectedPrimaryCalendar), s => s.SelectedPrimaryCalendar, (s, v) => s.SelectedPrimaryCalendar = v,
            itemsProperty: nameof(vm.AccountCalendars));
        var calendars = AddSection(null, null, primary);
        Bind.Visible(calendars, vm, nameof(vm.IsCalendarCapabilitySelected), s => s.IsCalendarCapabilitySelected);

        var list = AddSection(null, null);
        Bind.Collection(vm.AccountCalendarSettingsItems, () => RebuildCalendars(list));
        Bind.Visible(list, vm, nameof(vm.IsCalendarCapabilitySelected), s => s.IsCalendarCapabilitySelected);

        if (!vm.CanAddCalendars) return;
        var add = AddSection(null, null, NavigationRow(Translator.AdditionalCalendars_Title, () => vm.AddCalendarCommand.Execute(null)));
        Bind.Visible(add, vm, nameof(vm.IsCalendarCapabilitySelected), s => s.IsCalendarCapabilitySelected);
    }

    /// <summary>One row per calendar of the account, each opening its page (sync, show as, color).</summary>
    private void RebuildCalendars(WinoSettingsGroup list)
    {
        _calendarScope?.Dispose();
        _calendarScope = Bindings.Own(new BindingScope());
        list.Clear();
        foreach (var item in ViewModel.AccountCalendarSettingsItems.ToList())
        {
            var row = SubPageRow(item.Name, null, () => BuildCalendarPage(item));
            // A calendar added by hand is never synchronized with the account's server.
            if (!item.IsAdded)
                _calendarScope?.Own(new PropertyBinding<AccountCalendarSettingsItemViewModel, bool>(item, nameof(item.IsSynchronizationEnabled),
                    i => i.IsSynchronizationEnabled, on => row.Value = on ? Translator.Mobile_AccountCalendar_Syncing : Translator.Mobile_Settings_Value_Off, Dispatcher, ReportError));
            list.Add(row);
        }
        list.Hidden = list.RowCount == 0;

        // The open page of a calendar that was just removed goes back to the list.
        if (_openCalendar is { } open && ViewModel.AccountCalendarSettingsItems.All(item => item.Calendar.Id != open.Calendar.Id))
        {
            _openCalendar = null;
            if (NavigationController is { } navigation && navigation.TopViewController is SettingsSubPageViewController && navigation.ViewControllers?.Length > 1)
                navigation.PopViewController(!UIAccessibility.IsReduceMotionEnabled);
        }
    }

    /// <summary>One calendar: the sync switch when the provider allows it, its show-as default and its color.</summary>
    private void BuildCalendarPage(AccountCalendarSettingsItemViewModel item)
    {
        var rows = Bind;
        var sync = item.IsSynchronizationConfigurable
            ? rows.SwitchRow(item, Translator.Mobile_CalendarAccount_Sync, nameof(item.IsSynchronizationEnabled), i => i.IsSynchronizationEnabled, (i, v) => i.IsSynchronizationEnabled = v, emphasized: true)
            : null;
        var showAs = item.HasNewEventDefaults
            ? rows.ChoiceRow<AccountCalendarSettingsItemViewModel, AccountCalendarShowAsOption>(item, Translator.Mobile_AccountCalendar_ShowAs,
                i => i.ShowAsOptions.ToList(), option => option.DisplayText, nameof(item.SelectedShowAsOption), i => i.SelectedShowAsOption, (i, v) => i.SelectedShowAsOption = v,
                itemsProperty: nameof(item.ShowAsOptions))
            : null;
        if (sync is not null || showAs is not null) AddSection(null, null, sync, showAs);

        var swatches = new WinoColorSwatchPicker { Colors = item.AvailableColors.Select(color => color.Hex).ToList() };
        WinoAccessibility.Label(swatches, Translator.Mobile_Account_Color);
        rows.Bind(item, nameof(item.SelectedColor), s => s.SelectedColor, color => swatches.SelectedHex = color?.Hex ?? item.BackgroundColorHex);
        EventHandler<string> picked = (_, hex) =>
        {
            var match = item.AvailableColors.FirstOrDefault(color => string.Equals(color.Hex, hex, StringComparison.OrdinalIgnoreCase));
            if (match is not null) item.SetBackgroundColor(match);
        };
        swatches.SelectionChanged += picked;
        Bindings.Own(new ActionDisposable(() => swatches.SelectionChanged -= picked));
        AddSection(Translator.Mobile_Account_Color, null, new WinoSettingsRow(string.Empty) { Detail = swatches });

        _openCalendar = item.IsAdded ? item : null;
        if (item.IsAdded && ViewModel.CanAddCalendars)
            AddSection(null, null, rows.ActionRow(Translator.AdditionalCalendars_RemoveTitle, ViewModel.RemoveCalendarCommand, () => item, destructive: true));
    }

    private void BuildContactsApp()
    {
        var vm = ViewModel;
        CapabilitySwitchSection(AppSwitch(Translator.Mobile_Account_Contacts, nameof(vm.IsContactsCapabilitySelected), s => s.IsContactsCapabilitySelected,
            (s, v) => s.IsContactsCapabilitySelected = v));

        var source = InfoRow(Translator.Mobile_Account_Source, null);
        Bind.Bind(vm, nameof(vm.ContactIntegrationSourceText), s => s.ContactIntegrationSourceText, text => source.Value = text);
        var detail = AddSection(null, null,
            source,
            NavigationRow(Translator.SettingsMailCategories_Title, () => vm.EditCategoriesCommand.Execute(null)));
        Bind.Visible(detail, vm, nameof(vm.IsContactsCapabilitySelected), s => s.IsContactsCapabilitySelected);

        var reconnect = AddSection(null, null, CommandRow(Translator.AccountDetailsPage_ReconnectContacts, vm.ReauthorizeContactsCommand));
        Bind.Visible(reconnect, vm, nameof(vm.IsContactReauthorizationRequired), s => s.IsContactReauthorizationRequired);
    }

    private void BuildTasksApp()
    {
        var vm = ViewModel;
        CapabilitySwitchSection(AppSwitch(Translator.AccountCapability_ToDo, nameof(vm.IsTasksCapabilitySelected), s => s.IsTasksCapabilitySelected,
            (s, v) => s.IsTasksCapabilitySelected = v));

        var source = InfoRow(Translator.Mobile_Account_Source, null);
        Bind.Bind(vm, nameof(vm.TaskIntegrationSourceText), s => s.TaskIntegrationSourceText, text => source.Value = text);
        var details = AddSection(null, null, source);
        Bind.Visible(details, vm, nameof(vm.IsTasksCapabilitySelected), s => s.IsTasksCapabilitySelected);

        var reconnect = AddSection(null, null, CommandRow(Translator.AccountDetailsPage_ReconnectTasks, vm.ReauthorizeTasksCommand));
        Bind.Visible(reconnect, vm, nameof(vm.IsTaskReauthorizationRequired), s => s.IsTaskReauthorizationRequired);
    }

    /// <summary>
    /// Exchange accounts: the connection method fixed at setup, shown read-only, and the sign-in, a new password or the
    /// organization sign-in. iOS cannot open the organization sign-in page, so a modern-auth account explains that
    /// instead of signing in again.
    /// </summary>
    private WinoSettingsExpander BuildExchangeSettings()
    {
        var vm = ViewModel;
        var transportCard = Card(Translator.ExchangeSetup_TransportHeader, vm.ExchangeTransportName);
        Bind.Bind(vm, nameof(vm.ExchangeTransportName), s => s.ExchangeTransportName, name => transportCard.Description = name);

        var userName = Bind.TextField(vm, nameof(vm.ExchangeUserName), s => s.ExchangeUserName, (s, v) => s.ExchangeUserName = v, vm.Address, 0);
        userName.AutocapitalizationType = UITextAutocapitalizationType.None;
        userName.AutocorrectionType = UITextAutocorrectionType.No;
        userName.TextContentType = UITextContentType.Username;
        Bind.Bind(vm, nameof(vm.Address), s => s.Address, address => userName.Placeholder = address ?? string.Empty);
        WinoAccessibility.Label(userName, Translator.ExchangeSetup_UserNameHeader);
        var userHelp = Caption(Translator.ExchangeSetup_UserNameDescription);
        userHelp.Lines = 0;
        var password = Bind.TextField(vm, nameof(vm.ExchangePassword), s => s.ExchangePassword, (s, v) => s.ExchangePassword = v,
            Translator.ProviderSelection_PasswordHeader_Account, 0);
        password.SecureTextEntry = true;
        password.TextContentType = UITextContentType.Password;
        WinoAccessibility.Label(password, Translator.ProviderSelection_PasswordHeader_Account);
        var update = Bind.Button(Translator.AccountDetailsPage_ExchangePasswordUpdate, vm.UpdateExchangePasswordCommand, primary: true);
        update.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        var passwordFields = WinoLayout.VStack(WinoStyle.Space2, userName, userHelp, password, Row(update, WinoLayout.Spacer()));
        passwordFields.Alignment = UIStackViewAlignment.Fill;
        var passwordCard = StackedCard(Translator.ProviderSelection_PasswordHeader_Account, Translator.AccountDetailsPage_ExchangePasswordDescription, WinoIconGlyph.Key, passwordFields);
        Bind.Visible(passwordCard, vm, nameof(vm.IsExchangePasswordAuth), s => s.IsExchangePasswordAuth);

        var signIn = Card(Translator.AccountDetailsPage_ExchangeSignInTitle, Translator.AccountDetailsPage_ExchangeSignInDescription, WinoIconGlyph.LockClosed,
            Bind.Button(Translator.ImapSetup_OAuthSignInAgain, vm.SignInExchangeAgainCommand));
        Bind.Visible(signIn, vm, nameof(vm.IsExchangeModernAuth), s => s.IsExchangeModernAuth && s.IsExchangeSignInAgainSupported);
        var signInUnavailable = InfoBar(WinoInfoBarSeverity.Informational, Translator.AccountDetailsPage_ExchangeSignInTitle, vm.ExchangeSignInDescription);
        Bind.Visible(signInUnavailable, vm, nameof(vm.IsExchangeModernAuth), s => s.IsExchangeModernAuth && !s.IsExchangeSignInAgainSupported);

        var spinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true, TranslatesAutoresizingMaskIntoConstraints = false };
        var busyCard = Card(Translator.ExchangeSetup_Checking, null, WinoIconGlyph.None, spinner);
        Bind.Bind(vm, nameof(vm.IsExchangeBusy), s => s.IsExchangeBusy, busy =>
        {
            busyCard.Hidden = !busy;
            if (busy) spinner.StartAnimating(); else spinner.StopAnimating();
        });

        var expander = Expander(Translator.AccountDetailsPage_ExchangeTitle, null, WinoIconGlyph.GlobeDesktop, null,
            transportCard, passwordCard, signIn, signInUnavailable, busyCard);
        Bind.Bind(vm, nameof(vm.ExchangeServerDescription), s => s.ExchangeServerDescription, text => expander.HeaderCard.Description = text);
        Bind.Visible(expander, vm, nameof(vm.IsExchangeAccount), s => s.IsExchangeAccount);
        Bind.Visible(expander, vm, nameof(vm.Account), s => s.IsExchangeAccount);
        return expander;
    }

    // iOS settings apply edits without a Save button: the name fields save when editing ends, like the color does.
    private void SaveWhenEditingEnds(UITextField field)
    {
        EventHandler ended = (_, _) => SaveIfChanged();
        field.AddTarget(ended, UIControlEvent.EditingDidEnd);
        Bindings.Own(new ActionDisposable(() => field.RemoveTarget(ended, UIControlEvent.EditingDidEnd)));
    }

    private void SaveIfChanged()
    {
        var vm = ViewModel;
        if (vm.Account is not { } account) return;
        if (string.IsNullOrWhiteSpace(vm.AccountName))
        {
            vm.AccountName = account.Name;
            return;
        }
        if (vm.AccountName == account.Name && vm.SenderName == account.SenderName && vm.IsProtocolLogEnabled == account.IsProtocolLogEnabled) return;
        if (!vm.SaveChangesCommand.CanExecute(null)) return;
        vm.SaveChangesCommand.Execute(null);
        PageTitleChanged?.Invoke(this, EventArgs.Empty);
    }

    private static UIView FolderColumnHeader()
    {
        var label = WinoStyle.Label(Translator.SettingsFolderSynchronize_Title, WinoStyle.Caption, WinoStyle.SecondaryText);
        label.TextAlignment = UITextAlignment.Center;
        label.AdjustsFontSizeToFitWidth = true;
        label.WidthAnchor.ConstraintEqualTo((nfloat)FolderCheckColumnWidth).Active = true;
        var row = WinoLayout.HStack(WinoStyle.Space2, WinoLayout.Spacer(), label);
        var host = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(row, host, 10, WinoSettingsStyle.CardPadding, 2, WinoSettingsStyle.CardPadding);
        return host;
    }

    /// <summary>The Windows folder tree: every folder with its Synchronize switch (the Jump List column is Windows-only).</summary>
    private void RebuildFolderRows()
    {
        _folderScope?.Dispose();
        _folderScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_folderScope);
        foreach (var view in _folderRows.ArrangedSubviews) { _folderRows.RemoveArrangedSubview(view); view.RemoveFromSuperview(); }
        foreach (var folder in mailSettings.CurrentFolders.ToList()) AddFolderRows(rows, folder, 0);
    }

    private void AddFolderRows(SettingsBinder rows, IMailItemFolder folder, int depth)
    {
        _folderRows.AddArrangedSubview(FolderRow(rows, folder, depth));
        foreach (var child in folder.ChildFolders ?? []) AddFolderRows(rows, child, depth + 1);
    }

    private UIView FolderRow(SettingsBinder rows, IMailItemFolder folder, int depth)
    {
        var icon = new WinoIconView(SpecialFolderGlyphs.GetGlyphOrFolder(folder), 16);
        WinoLayout.Size(icon, 16, 16);
        var name = WinoStyle.Label(folder.ResolvedDisplayName, WinoStyle.Body, WinoStyle.PrimaryText);
        name.LineBreakMode = UILineBreakMode.TailTruncation;
        WinoLayout.Priorities(name, UILayoutConstraintAxis.Horizontal, 1, 250);

        // Folders that cannot hold mail (IsSelectable false) have no checks on Windows either.
        var sync = FolderCheck(rows, folder, Translator.SettingsFolderSynchronize_Title, folder.IsSynchronizationEnabled,
            isOn => mailSettings.FolderSyncToggledAsync(folder, isOn));

        var row = WinoLayout.HStack(WinoStyle.Space2, icon, name, sync);
        var host = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(row, host, 0, WinoSettingsStyle.CardPadding + Math.Min(depth, 6) * 16, 0, WinoSettingsStyle.CardPadding);
        host.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        return host;
    }

    /// <summary>A centred native switch in a fixed-width column (18 Oct 2026: the glyph check buttons drew as squares on iOS).</summary>
    private UIView FolderCheck(SettingsBinder rows, IMailItemFolder folder, string column, bool isOn, Func<bool, Task> toggled)
    {
        var toggle = new UISwitch { On = isOn, OnTintColor = WinoStyle.Accent, TranslatesAutoresizingMaskIntoConstraints = false };
        rows.OnActivated(toggle, async () =>
        {
            try { await toggled(toggle.On); }
            catch (Exception ex) { ReportError(ex); }
        }, UIControlEvent.ValueChanged);
        toggle.Hidden = !folder.IsSelectable;
        WinoAccessibility.Label(toggle, $"{folder.ResolvedDisplayName}, {column}");
        var host = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        host.AddSubview(toggle);
        NSLayoutConstraint.ActivateConstraints(
        [
            host.WidthAnchor.ConstraintEqualTo((nfloat)FolderCheckColumnWidth),
            toggle.CenterXAnchor.ConstraintEqualTo(host.CenterXAnchor),
            toggle.CenterYAnchor.ConstraintEqualTo(host.CenterYAnchor),
            host.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget)
        ]);
        return host;
    }
}
