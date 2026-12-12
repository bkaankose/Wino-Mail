using System.ComponentModel;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Notifications;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>The detail pages of Notifications: quiet hours, new mail, calendar and task reminders, and one account.</summary>
public sealed partial class NotificationSettingsPageViewController
{
    private void BuildQuietHours()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;
        Intro(Translator.NotificationSettings_QuietHours_Title, Translator.Mobile_QuietHours_Text, WinoSettingsIllustration.Moon);

        AddSection(null, null, Bind.SwitchRow(p, Translator.NotificationSettings_QuietHours_Title, nameof(p.AreQuietHoursEnabled),
            s => s.AreQuietHoursEnabled, (s, v) => { s.AreQuietHoursEnabled = v; vm.UpdateQuietHoursSummary(); }, emphasized: true));

        var days = WinoLayout.HStack(4);
        days.Distribution = UIStackViewDistribution.FillEqually;
        foreach (var day in vm.QuietHoursDayToggles.ToList()) days.AddArrangedSubview(DayToggle(day));
        var repeat = new WinoSettingsRow(Translator.Mobile_QuietHours_Repeat) { Detail = days };

        var schedule = AddSection(null, null,
            Bind.TimeRow(p, Translator.Mobile_QuietHours_From, nameof(p.QuietHoursStart), s => s.QuietHoursStart,
                (s, v) => { s.QuietHoursStart = v; vm.UpdateQuietHoursSummary(); }),
            Bind.TimeRow(p, Translator.Mobile_QuietHours_To, nameof(p.QuietHoursEnd), s => s.QuietHoursEnd,
                (s, v) => { s.QuietHoursEnd = v; vm.UpdateQuietHoursSummary(); }),
            repeat);
        Bind.Visible(schedule, p, nameof(p.AreQuietHoursEnabled), s => s.AreQuietHoursEnabled);
    }

    private void BuildNewMail()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        AddSection(null, null, Bind.SwitchRow(p, Translator.NotificationSettings_Mail_Title, nameof(p.AreNewMailNotificationsEnabled),
            s => s.AreNewMailNotificationsEnabled, (s, v) => { s.AreNewMailNotificationsEnabled = v; vm.UpdateSectionSummaries(); }, emphasized: true));

        var details = AddSection(null, Translator.Mobile_NewMail_Footer,
            OptionChoice<NotificationSettingsPageViewModel, MailNotificationScopeOption>(vm, Translator.NotificationSettings_Mail_Scope_Title,
                s => s.ScopeOptions, nameof(vm.SelectedMailScope), s => s.SelectedMailScope, (s, v) => s.SelectedMailScope = v),
            Bind.SwitchRow(vm, Translator.NotificationSettings_Mail_IncludeSharedMailboxes, nameof(vm.IncludeSharedMailboxNotifications),
                s => s.IncludeSharedMailboxNotifications, (s, v) => s.IncludeSharedMailboxNotifications = v),
            OptionChoice<NotificationSettingsPageViewModel, MailNotificationContentOption>(vm, Translator.ToDoPage_ShowScope,
                s => s.AllowedContentOptions, nameof(vm.SelectedMailContent), s => s.SelectedMailContent, (s, v) => s.SelectedMailContent = v,
                itemsProperty: nameof(vm.AllowedContentOptions)));
        Bind.Visible(details, p, nameof(p.AreNewMailNotificationsEnabled), s => s.AreNewMailNotificationsEnabled);

        var quickActions = AddSection(Translator.SettingsMessageList_SectionQuickActions, null,
            OptionChoice<NotificationSettingsPageViewModel, MailNotificationActionOption>(vm, Translator.Mobile_NewMail_First,
                s => s.MailActionOptions, nameof(vm.SelectedFirstAction), s => s.SelectedFirstAction, (s, v) => s.SelectedFirstAction = v),
            OptionChoice<NotificationSettingsPageViewModel, MailNotificationActionOption>(vm, Translator.Mobile_NewMail_Second,
                s => s.MailActionOptions, nameof(vm.SelectedSecondAction), s => s.SelectedSecondAction, (s, v) => s.SelectedSecondAction = v));
        Bind.Visible(quickActions, p, nameof(p.AreNewMailNotificationsEnabled), s => s.AreNewMailNotificationsEnabled);

        var sound = AddSection(null, null, SoundRow(Translator.Mobile_NewMail_Sound, NotificationSoundKind.Mail));
        Bind.Visible(sound, p, nameof(p.AreNewMailNotificationsEnabled), s => s.AreNewMailNotificationsEnabled);
    }

    private void BuildCalendarReminders()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        AddSection(null, null, Bind.SwitchRow(p, Translator.NotificationSettings_Calendar_Title, nameof(p.AreCalendarRemindersEnabled),
            s => s.AreCalendarRemindersEnabled, (s, v) => { s.AreCalendarRemindersEnabled = v; vm.UpdateSectionSummaries(); }, emphasized: true));

        var details = AddSection(null, Translator.Mobile_Calendar_Footer,
            Bind.ChoiceRow(vm, Translator.CalendarSettings_DefaultReminder_Header, vm.ReminderOptions, nameof(vm.SelectedReminderIndex),
                s => s.SelectedReminderIndex, (s, v) => s.SelectedReminderIndex = v),
            Bind.ChoiceRow(vm, Translator.Mobile_Reminders_SnoozeFor, vm.CalendarSnoozeOptions, nameof(vm.SelectedCalendarSnoozeIndex),
                s => s.SelectedCalendarSnoozeIndex, (s, v) => s.SelectedCalendarSnoozeIndex = v));
        Bind.Visible(details, p, nameof(p.AreCalendarRemindersEnabled), s => s.AreCalendarRemindersEnabled);

        var sound = AddSection(null, null, SoundRow(Translator.Mobile_NewMail_Sound, NotificationSoundKind.Calendar));
        Bind.Visible(sound, p, nameof(p.AreCalendarRemindersEnabled), s => s.AreCalendarRemindersEnabled);
    }

    private void BuildTaskReminders()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        AddSection(null, null, Bind.SwitchRow(p, Translator.NotificationSettings_Tasks_Title, nameof(p.AreTaskRemindersEnabled),
            s => s.AreTaskRemindersEnabled, (s, v) => { s.AreTaskRemindersEnabled = v; vm.UpdateSectionSummaries(); }, emphasized: true));

        var details = AddSection(null, null,
            OptionChoice<NotificationSettingsPageViewModel, TaskReminderTimingOption>(vm, Translator.NotificationSettings_Tasks_Timing_Title,
                s => s.TaskReminderTimingOptions, nameof(vm.SelectedTaskReminderTiming), s => s.SelectedTaskReminderTiming, (s, v) => s.SelectedTaskReminderTiming = v),
            Bind.ChoiceRow(vm, Translator.Mobile_Reminders_SnoozeFor, vm.TaskSnoozeOptions, nameof(vm.SelectedTaskSnoozeIndex),
                s => s.SelectedTaskSnoozeIndex, (s, v) => s.SelectedTaskSnoozeIndex = v));
        Bind.Visible(details, p, nameof(p.AreTaskRemindersEnabled), s => s.AreTaskRemindersEnabled);

        var sound = AddSection(null, null, SoundRow(Translator.Mobile_NewMail_Sound, NotificationSoundKind.Task));
        Bind.Visible(sound, p, nameof(p.AreTaskRemindersEnabled), s => s.AreTaskRemindersEnabled);
    }

    /// <summary>One account's notification settings: the main switch, Use defaults or Custom, and the overrides when custom.</summary>
    private void BuildAccount(AccountNotificationSettingsViewModel account)
    {
        var vm = ViewModel;

        AddSection(null, null, Bind.SwitchRow(account, Translator.NotificationSettings_Title, nameof(account.AreNotificationsEnabled),
            a => a.AreNotificationsEnabled, (a, v) => a.AreNotificationsEnabled = v, emphasized: true));

        var choice = new WinoSettingsRow(string.Empty)
        {
            Detail = Bind.Segmented(account, new[] { Translator.NotificationSettings_Account_UseDefaults, Translator.Mobile_NotifyAccount_Custom },
                nameof(account.HasCustomNotificationSettings), a => a.HasCustomNotificationSettings ? 1 : 0, (a, v) => a.HasCustomNotificationSettings = v == 1),
        };
        var sourceGroup = AddSection(null, Translator.Mobile_NotifyAccount_Footer, choice);
        Bind.Visible(sourceGroup, account, nameof(account.AreNotificationsEnabled), a => a.AreNotificationsEnabled);

        var mail = AddSection(Translator.AccountCapability_Mail, null,
            Bind.SwitchRow(account, Translator.NotificationSettings_Account_NewMail_Title, nameof(account.IsNewMailNotificationEnabled),
                a => a.IsNewMailNotificationEnabled, (a, v) => a.IsNewMailNotificationEnabled = v),
            OptionChoice<AccountNotificationSettingsViewModel, MailNotificationScopeOption>(account, Translator.NotificationSettings_Mail_Scope_Title,
                a => a.ScopeOptions, nameof(account.SelectedScope), a => a.SelectedScope, (a, v) => a.SelectedScope = v),
            Bind.SwitchRow(account, Translator.NotificationSettings_Mail_IncludeSharedMailboxes, nameof(account.IncludeSharedMailboxes),
                a => a.IncludeSharedMailboxes, (a, v) => a.IncludeSharedMailboxes = v),
            OptionChoice<AccountNotificationSettingsViewModel, MailNotificationContentOption>(account, Translator.ToDoPage_ShowScope,
                a => a.AllowedContentOptions, nameof(account.SelectedContent), a => a.SelectedContent, (a, v) => a.SelectedContent = v,
                itemsProperty: nameof(account.AllowedContentOptions)),
            new WinoSettingsRow(Translator.NotificationSound_Title) { Trailing = AccountSoundPicker(account) });
        Bind.Visible(mail, account, nameof(account.AreOverrideFieldsEnabled), a => a.AreOverrideFieldsEnabled);

        var calendar = AddSection(Translator.Mobile_CalendarPrefs_Calendar, null,
            Bind.SwitchRow(account, Translator.NotificationSettings_Account_Calendar_Title, nameof(account.AreCalendarRemindersEnabled),
                a => a.AreCalendarRemindersEnabled, (a, v) => a.AreCalendarRemindersEnabled = v));
        Bind.Visible(calendar, account, nameof(account.AreOverrideFieldsEnabled), a => a.AreOverrideFieldsEnabled);

        var quiet = AddSection(null, null,
            OptionChoice<AccountNotificationSettingsViewModel, AccountQuietHoursStanceOption>(account, Translator.NotificationSettings_Account_QuietHours_Title,
                a => a.QuietHoursOptions, nameof(account.SelectedQuietHoursStance), a => a.SelectedQuietHoursStance, (a, v) => a.SelectedQuietHoursStance = v));
        Bind.Visible(quiet, account, nameof(account.AreNotificationsEnabled), a => a.AreNotificationsEnabled);
    }

    /// <summary>A pop-up row over notification options (the shared option texts, never rewritten for mobile).</summary>
    private WinoSettingsRow OptionChoice<TSource, TOption>(TSource source, string title, Func<TSource, IReadOnlyList<TOption>?> options,
        string property, Func<TSource, TOption?> read, Action<TSource, TOption> write, string? itemsProperty = null)
        where TSource : INotifyPropertyChanged where TOption : NotificationOptionBase
        => Bind.ChoiceRow(source, title, options, option => option.DisplayText, property, read, write, itemsProperty: itemsProperty);

    /// <summary>One of the seven quiet-hours day toggles: a round button in the accent when selected.</summary>
    private UIButton DayToggle(QuietHoursDayViewModel day)
    {
        var configuration = UIButtonConfiguration.GrayButtonConfiguration;
        configuration.Title = day.DisplayText;
        configuration.TitleLineBreakMode = UILineBreakMode.Clip;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(6, 2, 6, 2);
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Medium;
        var toggle = new UIButton { Configuration = configuration, ChangesSelectionAsPrimaryAction = true, TranslatesAutoresizingMaskIntoConstraints = false };
        toggle.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        WinoAccessibility.Label(toggle, day.DisplayText);
        toggle.ConfigurationUpdateHandler = button =>
        {
            if (button.Configuration is not { } updated) return;
            updated.BaseBackgroundColor = button.Selected ? WinoStyle.Accent : null;
            updated.BaseForegroundColor = button.Selected ? UIColor.White : WinoStyle.PrimaryText;
            button.Configuration = updated;
        };
        Bind.Bind(day, nameof(day.IsSelected), d => d.IsSelected, value => toggle.Selected = value);
        Bind.OnActivated(toggle, () => day.IsSelected = toggle.Selected);
        return toggle;
    }
}
