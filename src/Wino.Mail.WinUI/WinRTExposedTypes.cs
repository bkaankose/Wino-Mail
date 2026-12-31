using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Security.Cryptography.X509Certificates;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain.Collections;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Menus;
using Wino.Core.Domain.Models.Reader;
using Wino.Core.Domain.Models.Settings;
using Wino.Mail.Controls.Core;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.ActionCards;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Mail.ViewModels.Collections;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Mail.ViewModels.Companion;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.FlaggedMail;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Mail.ViewModels.Links;
using Wino.Mail.ViewModels.Search;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.Calendar.Services;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using WinRT;

// Wino.Mail.ViewModels is a portable net11.0 library without CsWinRT, so the CCW vtables for its
// types handed to WinUI are generated here. A shared type that reaches an items source or a
// WinUI property without being listed gets no vtable and fails only in the Native AOT build.
// Wino.Mail.Controls.Core types are listed in Wino.Mail.Controls.WinUI, which both apps load.

[assembly: GeneratedWinRTExposedExternalType(typeof(AccountCalendarViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailClientImportItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<MailClientImportItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailFileImportFolderItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<MailFileImportFolderItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailFileImportAccountItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<MailFileImportAccountItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(EmailTemplateSignatureOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<EmailTemplateSignatureOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(GroupedAccountCalendarViewModel))]

[assembly: GeneratedWinRTExposedExternalType(typeof(MailNotificationScopeOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailNotificationContentOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(NotificationSoundOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CustomNotificationSoundRuleViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<CustomNotificationSoundRuleViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountQuietHoursStanceOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(TaskReminderTimingOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ReminderOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<ReminderOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CalendarReminderEditorRow))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<CalendarReminderEditorRow>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CalendarDefaultReminderOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<CalendarDefaultReminderOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<CalendarDefaultReminderOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailNotificationActionOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SnoozePresetOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(QuietHoursDayViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AppLockMethodOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SpellCheckLanguageChoice))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<SpellCheckLanguageChoice>))]

[assembly: GeneratedWinRTExposedExternalType(typeof(AliasManagementItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AliasManagementItemList))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AliasCertificateList))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SharedMailboxItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<SharedMailboxItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ContactGroup))]
[assembly: GeneratedWinRTExposedExternalType(typeof(TaskGroup))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ThreadMailItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailListCollection<MailItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountProviderDetailViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountAppItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<AccountAppItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountAppSourceOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<AccountAppSourceOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Core.Domain.Models.Accounts.InitialSynchronizationRangeOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Core.Domain.Models.Accounts.InitialSynchronizationRangeOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountCollectionItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<AccountCollectionItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountCalendarSettingsItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<AccountCalendarSettingsItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(HolidayCountryItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<HolidayCountryItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountCalendarShowAsOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<AccountCalendarShowAsOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ExchangeTransportOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<ExchangeTransportOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MergedAccountProviderDetailViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<IAccountProviderDetailViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailStartupItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<MailStartupItemViewModel>))]

// Mail pane menu items. They moved here from Wino.Core.Domain, which never generated marshalling data.

[assembly: GeneratedWinRTExposedExternalType(typeof(MenuItemCollection))]
[assembly: GeneratedWinRTExposedExternalType(typeof(NewMailMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SeperatorItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MergedAccountMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<IMenuItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountGroupMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(FixAccountIssuesMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(FolderMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MergedAccountFolderMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailCategoryMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MergedMailCategoryMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SnoozedMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MergedSnoozedMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderMenuItem))]

// Types the Release build of Wino.Mail.ViewModels generated for itself while it still carried
// CsWinRT. They are listed to keep the marshalling data the app shipped with.

[assembly: GeneratedWinRTExposedExternalType(typeof(CalendarAppShellViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CalendarComposeWeekdayOption))]

// The scheduling assistant of the event page.

[assembly: GeneratedWinRTExposedExternalType(typeof(SchedulingAssistantViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SchedulingSuggestionViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<SchedulingSuggestionViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SchedulingDayViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<SchedulingDayViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SchedulingHour))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<SchedulingHour>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SchedulingRowViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<SchedulingRowViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SchedulingBlock))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<SchedulingBlock>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SchedulingSharedCalendarViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<SchedulingSharedCalendarViewModel>))]

[assembly: GeneratedWinRTExposedExternalType(typeof(RsvpStatusOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountCalendarGroupMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CalendarAccountMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CalendarAttachmentViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountCalendarStateService))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ShellSectionHeaderMenuItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AppearanceSettingsModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CalendarBaseViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SettingsDialogViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SettingsMenuProvider))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountNotificationSettingsViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AppModeOptionViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Common.Data.AccessibilityShortcutRowViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Mail.ViewModels.Common.Data.AccessibilityShortcutRowViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(WinoAccountBenefitItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(DateGroupHeader))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SenderGroupHeader))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CompanionDashboardViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountSetupAppRow))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountSetupConnectionCheck))]
[assembly: GeneratedWinRTExposedExternalType(typeof(BreadcrumbNavigationItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ComposerRewriteSession))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ContactCategoryMembershipViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ContactFilterGroup))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ContactListMembershipViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(FolderCustomizationItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailingListRowViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<MailingListRowViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderListItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<VirtualFolderListItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderAccountOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<VirtualFolderAccountOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderPresetOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderPresetOption[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderSourceKindOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderSourceKindOption[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderPickedFolderItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<VirtualFolderPickedFolderItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VirtualFolderMatchingFolderItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<VirtualFolderMatchingFolderItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<FolderCustomizationItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(IntelligenceFolderCoverageItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(IntelligenceFolderNode))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailAttachmentViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(RemoteContentModeOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(RemoteContentRuleViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SemanticIndexRangeBucketViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(TaskStepViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SmartSearchPersonItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<SmartSearchPersonItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(VoiceBrainFactItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(WelcomeWizardContext))]
[assembly: GeneratedWinRTExposedExternalType(typeof(WinoIntelligenceHeaderPresenter))]
[assembly: GeneratedWinRTExposedExternalType(typeof(IntelligenceSetupFolderItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<IntelligenceSetupFolderItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(IntelligenceSetupWizard))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailAppShellViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailBaseViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(UnreadBadgeFolderViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailSearchFilterEditor))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableRangeCollection<string>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<string>))]

[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableObject[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AppLockMethodOption[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<AccountCalendarViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountCalendarViewModel[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<GroupedAccountCalendarViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(GroupedAccountCalendarViewModel[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<CalendarComposeAttendeeViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<CalendarEventAttendee>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<ContactList>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ReadOnlyCollection<ContactList>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ContactList[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailCategory[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<IMenuItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(IMenuItem[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<IMenuOperation>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ReadOnlyCollection<IMenuOperation>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailOperationMenuItem[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<ContactCreateDestination>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<X509Certificate2>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(X509Certificate2[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<CompanionEventItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AgendaPaneItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<AgendaPaneItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AgendaPaneDay))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<AgendaPaneDay>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CalendarEventTitleSuggestion))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<CalendarEventTitleSuggestion>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<AccountContactViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(AccountContactViewModel[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<ContactFilterViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ReadOnlyCollection<ContactFilterViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ContactFilterViewModel[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<IntelligenceFolderNode>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<MailItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<TaskItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(TaskItemViewModel[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<TaskListPreferenceOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<MailSearchFilterChip>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(KnownImapProviderRegion[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(SettingsSearchEntry[]))]
[assembly: GeneratedWinRTExposedExternalType(typeof(BriefingLabelChip[]))]

// The open items briefing panel (hidden briefing switch).

[assembly: GeneratedWinRTExposedExternalType(typeof(BriefingOpenItemsPanelViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(BriefingOpenItemSectionViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<BriefingOpenItemSectionViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(BriefingOpenItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<BriefingOpenItemViewModel>))]

// The command palette window and its settings page.

[assembly: GeneratedWinRTExposedExternalType(typeof(CommandPaletteViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CommandPaletteRowViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<CommandPaletteRowViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CommandPaletteOption))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<CommandPaletteOption>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(CommandPaletteSettingsPageViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.DeviceAi.OnDeviceAiSettingsViewModel))]

// Items linked to the open message, task or event.
[assembly: GeneratedWinRTExposedExternalType(typeof(LinkedItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<LinkedItemViewModel>))]

[assembly: GeneratedWinRTExposedExternalType(typeof(ActionCardModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<ActionCardModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ActionCardAction))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<ActionCardAction>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ActionCardField))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<ActionCardField>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ActionCardLine))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<ActionCardLine>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ActionCardStep))]
[assembly: GeneratedWinRTExposedExternalType(typeof(List<ActionCardStep>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(MailDetectedDate))]

// The Flagged mail view of To Do.
[assembly: GeneratedWinRTExposedExternalType(typeof(FlaggedMailItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<FlaggedMailItemViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(FlaggedMailTaskMenuItem))]

// The person hub.
[assembly: GeneratedWinRTExposedExternalType(typeof(PersonHubViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(PersonHubContactLineViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<PersonHubContactLineViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(PersonHubMessageRowViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<PersonHubMessageRowViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(PersonHubFileRowViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<PersonHubFileRowViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(PersonHubMeetingRowViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<PersonHubMeetingRowViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Suggestions.SuggestionPillViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Mail.ViewModels.Suggestions.SuggestionPillViewModel>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Suggestions.MailSuggestionViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Suggestions.MailSuggestionAction))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Mail.ViewModels.Suggestions.MailSuggestionViewModel>))]

// The certificates and keys of the signature and encryption page.
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Data.SecurityItemViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Mail.ViewModels.Data.SecurityItemViewModel>))]

// The purchase window.
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Common.WinoPurchaseViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Common.WinoPurchaseProductViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Core.Domain.Entities.Shared.MailAccount[]))]

// The MCP server page and its approval window.
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Mcp.McpApprovalViewModel))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Mcp.McpAccountItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Mail.ViewModels.Mcp.McpAccountItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Mcp.McpConnectedAppItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Mail.ViewModels.Mcp.McpConnectedAppItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Mail.ViewModels.Mcp.McpRecentChangeItem))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Mail.ViewModels.Mcp.McpRecentChangeItem>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Core.Domain.Models.Mcp.McpApprovalFact))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Core.Domain.Models.Mcp.McpApprovalFact>))]
[assembly: GeneratedWinRTExposedExternalType(typeof(Wino.Core.Domain.Models.Mcp.McpApprovalWarning))]
[assembly: GeneratedWinRTExposedExternalType(typeof(ObservableCollection<Wino.Core.Domain.Models.Mcp.McpApprovalWarning>))]
