using System.ComponentModel;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Notifications;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Notifications: live push status, a test push, snooze and quiet hours, the mail, calendar and task notifications, and
/// one page per account. Each area is a row with its value that opens a detail page (design/pages.js "notifications").
/// Sounds are the iOS alert sounds stored in the Apple-only keys (the ViewModel's sound provider); Windows' sound values are
/// never written. iOS cannot see whether another app is presenting, so "Snooze while presenting" is left out.
/// </summary>
public sealed partial class NotificationSettingsPageViewController(NotificationSettingsPageViewModel viewModel, IMailDialogService dialogs,
    IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<NotificationSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _accounts = new(Translator.Mobile_Notifications_Accounts, Translator.Mobile_Notifications_AccountsFooter);
    private readonly List<Action> _soundRefreshers = [];
    private readonly List<Action> _accountSoundRefreshers = [];
    private BindingScope? _accountScope;
    private NSTimer? _snoozeTimer;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        if (vm.IsPushRelaySectionVisible)
            AddLiveIntro();

        AddStatusBanners();
        // A Wino Team or Wino Business organization can limit message content in notifications and turn WinoRelay off.
        ManagedBanner(vm, s => new[] { s.NotificationContentManagedText, s.PushRelayManagedText },
            nameof(vm.NotificationContentManagedText), nameof(vm.PushRelayManagedText));

        // Pause: snooze is one menu (Off and the presets); quiet hours open their page.
        var snoozeChoices = new List<SnoozeChoice> { new(Translator.Mobile_Settings_Value_Off, null) };
        snoozeChoices.AddRange(vm.SnoozePresets.Select(preset => new SnoozeChoice(preset.DisplayText, preset)));
        var snooze = Bind.ChoiceRow<NotificationSettingsPageViewModel, SnoozeChoice>(vm, Translator.Mobile_Notifications_Snooze,
            _ => snoozeChoices, choice => choice.Text, nameof(vm.IsSnoozed),
            source => snoozeChoices.FirstOrDefault(choice => choice.Preset is not null && choice.Preset == source.SelectedSnoozePreset && source.IsSnoozed) ?? snoozeChoices[0],
            (source, choice) =>
            {
                if (choice.Preset is null) source.EndSnoozeCommand.Execute(null);
                else source.StartSnoozeCommand.Execute(choice.Preset.Value);
            });

        var quiet = NavigationRow(Translator.NotificationSettings_QuietHours_Title, () => PushPage(Translator.NotificationSettings_QuietHours_Title, BuildQuietHours));
        var quietPreferences = vm.PreferencesService;
        void ShowQuietHoursValue() => quiet.Value = quietPreferences.AreQuietHoursEnabled ? vm.QuietHoursSummary : Translator.Mobile_Settings_Value_Off;
        Bind.Bind(vm, nameof(vm.QuietHoursSummary), s => s.QuietHoursSummary, _ => ShowQuietHoursValue());
        Bind.Bind(quietPreferences, nameof(quietPreferences.AreQuietHoursEnabled), s => s.AreQuietHoursEnabled, _ => ShowQuietHoursValue());
        ShowQuietHoursValue();
        AddSection(Translator.Mobile_Notifications_Pause, null, snooze, quiet);

        // Notify me about: each row shows its state, and the detail page holds the settings.
        var mail = NavigationRow(Translator.NotificationSettings_Mail_Title, () => PushPage(Translator.NotificationSettings_Mail_Title, BuildNewMail));
        var calendar = NavigationRow(Translator.NotificationSettings_Calendar_Title, () => PushPage(Translator.NotificationSettings_Calendar_Title, BuildCalendarReminders));
        var tasks = NavigationRow(Translator.NotificationSettings_Tasks_Title, () => PushPage(Translator.NotificationSettings_Tasks_Title, BuildTaskReminders));
        void RefreshAreas()
        {
            mail.Value = p.AreNewMailNotificationsEnabled ? vm.SelectedMailScope?.DisplayText ?? Translator.Mobile_Settings_Value_On : Translator.Mobile_Settings_Value_Off;
            calendar.Value = p.AreCalendarRemindersEnabled ? Translator.Mobile_Settings_Value_On : Translator.Mobile_Settings_Value_Off;
            tasks.Value = p.AreTaskRemindersEnabled ? Translator.Mobile_Settings_Value_On : Translator.Mobile_Settings_Value_Off;
        }
        Bind.Bind(vm, nameof(vm.MailSummary), s => s.MailSummary, _ => RefreshAreas());
        Bind.Bind(vm, nameof(vm.CalendarSummary), s => s.CalendarSummary, _ => RefreshAreas());
        Bind.Bind(vm, nameof(vm.TaskSummary), s => s.TaskSummary, _ => RefreshAreas());
        RefreshAreas();
        AddSection(Translator.Mobile_Notifications_NotifyAbout, null, mail, calendar, tasks);

        // Per-account overrides.
        Add(_accounts);
        Bind.Collection(vm.Accounts, RebuildAccounts);

        AddSection(null, null, ActionRowFor(Translator.Mobile_Notifications_Reset, ResetAsync));
    }

    /// <summary>The live push introduction: the feature, and a chip that says whether the connection works.</summary>
    private void AddLiveIntro()
    {
        var vm = ViewModel;
        var intro = Intro(Translator.NotificationSettings_PushRelay_Title, Translator.Mobile_Notifications_LiveText, WinoSettingsIllustration.Push);
        void RefreshChips()
            => intro.SetChips(vm.IsPushRelaySignInRequired || !string.IsNullOrEmpty(vm.PushRelayProblemText)
                ? Translator.Mobile_Notifications_NotConnected
                : Translator.Mobile_Notifications_Connected);
        Bind.Bind(vm, nameof(vm.IsPushRelaySignInRequired), s => s.IsPushRelaySignInRequired, _ => RefreshChips());
        Bind.Bind(vm, nameof(vm.PushRelayProblemText), s => s.PushRelayProblemText, _ => RefreshChips());
        RefreshChips();

        var testGroup = AddSection(null, null, CommandRow(Translator.NotificationSettings_PushRelay_SendTest, vm.SendPushTestCommand));
        Bind.Visible(testGroup, vm, nameof(vm.IsPushTestVisible), s => s.IsPushTestVisible);
        Bind.Bind(vm, nameof(vm.PushRelayTestResultText), s => s.PushRelayTestResultText, text => testGroup.Footer = string.IsNullOrEmpty(text) ? null : text);
    }

    /// <summary>The sign-in banner and the state banner (snooze or Do Not Disturb); each shows only while its state applies.</summary>
    private void AddStatusBanners()
    {
        var vm = ViewModel;

        var signIn = Banner(WinoSettingsBannerTone.Warning, Translator.Mobile_Notifications_SignInRequired,
            Translator.Mobile_Settings_Value_SignIn, () => Navigate(WinoPage.WinoAccountManagementPage));
        Bind.Visible(signIn, vm, nameof(vm.IsPushRelaySignInRequired), s => s.IsPushRelaySignInRequired);

        var state = Banner(WinoSettingsBannerTone.Info, null);
        void RefreshState()
        {
            state.Message = vm.IsSnoozed ? vm.SnoozeSummaryText
                : vm.IsSystemQuietTimeActive ? Translator.Mobile_Notifications_DoNotDisturb
                : null;
        }
        Bind.Bind(vm, nameof(vm.IsSnoozed), s => s.IsSnoozed, _ => RefreshState());
        Bind.Bind(vm, nameof(vm.SnoozeSummaryText), s => s.SnoozeSummaryText, _ => RefreshState());
        Bind.Bind(vm, nameof(vm.IsSystemQuietTimeActive), s => s.IsSystemQuietTimeActive, _ => RefreshState());
        RefreshState();
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        ViewModel.OnNavigatedTo(mode, parameter);
        // Snooze expiry is evaluated lazily, so the page refreshes it while it is open (Windows uses a 30 s timer).
        _snoozeTimer = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromSeconds(30), _ => ViewModel.RefreshSnoozeState());
        return Task.CompletedTask;
    }

    protected override Task DeactivateAsync()
    {
        _snoozeTimer?.Invalidate();
        _snoozeTimer = null;
        return base.DeactivateAsync();
    }

    private async void ResetAsync()
    {
        try
        {
            if (await ViewModel.ConfirmResetAsync(dialogs))
            {
                await Dispatcher.ExecuteOnUIThread(() =>
                {
                    foreach (var refresh in _soundRefreshers.Concat(_accountSoundRefreshers)) refresh();
                });
            }
        }
        catch (Exception exception) { ReportError(exception); }
    }

    /// <summary>One row per account: its value (Off, Custom or Default) opens the account's page.</summary>
    private void RebuildAccounts()
    {
        _accountScope?.Dispose();
        _accountScope = Bindings.Own(new BindingScope());
        _accounts.Clear();
        _accountSoundRefreshers.Clear();

        foreach (var account in ViewModel.Accounts.ToList())
        {
            var row = SubPageRow(account.Account.Name ?? string.Empty, null, () => BuildAccount(account));
            void ApplyValue() => row.Value = !account.AreNotificationsEnabled ? Translator.Mobile_Settings_Value_Off
                : account.HasCustomNotificationSettings ? Translator.Mobile_NotifyAccount_Custom
                : Translator.NotificationSettings_Account_UseDefaults;
            _accountScope?.Own(new PropertyBinding<AccountNotificationSettingsViewModel, bool>(account, nameof(account.AreNotificationsEnabled), a => a.AreNotificationsEnabled, _ => ApplyValue(), Dispatcher, ReportError));
            _accountScope?.Own(new PropertyBinding<AccountNotificationSettingsViewModel, bool>(account, nameof(account.HasCustomNotificationSettings), a => a.HasCustomNotificationSettings, _ => ApplyValue(), Dispatcher, ReportError));
            ApplyValue();
            _accounts.Add(row);
        }
    }
}

/// <summary>A snooze choice: Off (no preset) or one of the view model's presets.</summary>
internal sealed record SnoozeChoice(string Text, SnoozePresetOption? Preset);
