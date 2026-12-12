using System.ComponentModel;
using Android.OS;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Google.Android.Material.MaterialSwitch;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Notifications: status bars, instant push, snooze, quiet hours, mail, calendar and task sections, per-account overrides and
/// reset (Windows NotificationSettingsPage, iOS NotificationSettingsPageViewController, same order). Android owns the
/// notification permission and each channel's sound, so the iOS sound pickers (Apple-only keys) are left out and Windows'
/// sound values are never written; Android cannot see whether another app is presenting, so "Snooze while presenting" is
/// left out as on iOS. The snooze state is refreshed every 30 s while the page's view exists (Windows timer).
/// </summary>
public sealed class NotificationSettingsPageFragment : SettingsPageFragment<NotificationSettingsPageViewModel>
{
    private static readonly TimeSpan SnoozeRefreshInterval = TimeSpan.FromSeconds(30);

    private WinoSettingsGroup? _accounts;
    private LinearLayout? _days;
    private BindingScope? _accountScope;
    private BindingScope? _dayScope;

    protected override void BuildPage()
    {
        var vm = VM;
        var p = vm.PreferencesService;

        // Page status, above everything: held notifications, then Do Not Disturb (which never says when it ends).
        var snoozed = InfoBar(WinoInfoBarSeverity.Informational, null, null);
        Bind.Bind(vm, nameof(vm.SnoozeSummaryText), s => s.SnoozeSummaryText, text => snoozed.Message = text);
        Bind.Visible(snoozed, vm, nameof(vm.IsSnoozed), s => s.IsSnoozed);
        Add(snoozed);

        var quietTime = InfoBar(WinoInfoBarSeverity.Informational, null, Translator.NotificationSettings_DoNotDisturbOn);
        Bind.Visible(quietTime, vm, nameof(vm.IsSystemQuietTimeActive), s => s.IsSystemQuietTimeActive);
        Add(quietTime);

        Intro(WinoSettingsArt.Push, Translator.NotificationSettings_PushRelay_Title, Translator.Mobile_Notifications_LiveText,
            vm.IsPushRelaySignInRequired ? Array.Empty<string>() : new[] { Translator.Mobile_Notifications_Connected });

        if (vm.IsPushRelaySectionVisible)
            AddInstantPush();

        AddGroup(Translator.Mobile_Notifications_Pause, SnoozeCard(vm), QuietHoursExpander(vm, p));

        AddGroup(Translator.Mobile_Notifications_NotifyAbout, MailExpander(vm, p), CalendarExpander(vm, p), TasksExpander(vm, p));

        _accounts = Add(new WinoSettingsGroup(Ctx, Translator.Mobile_Notifications_Accounts, Translator.Mobile_Notifications_AccountsFooter));
        Bindings.Own(new ActionDisposable(() => _accountScope?.Dispose()));
        Bind.Collection(vm.Accounts, RebuildAccounts);

        AddGroup(null, NavigationCard(Translator.Android_NotificationSettings_System_Title, null, WinoIconGlyph.None, OpenSystemNotificationSettings));

        AddGroup(null, ActionCard(Translator.Mobile_Notifications_Reset, ResetAsync));

        StartSnoozeRefresh();
    }

    /// <summary>
    /// Snooze as one menu (design ChoiceRow): Off, then the presets. Choosing starts or ends the snooze at once. The menu's
    /// anchor is not drawn; it carries the choice for the row.
    /// </summary>
    private WinoSettingsCard SnoozeCard(NotificationSettingsPageViewModel vm)
    {
        var presets = vm.SnoozePresets;
        var items = new List<string> { Translator.Android_Settings_Off };
        items.AddRange(presets.Select(preset => preset.DisplayText));
        int Selected()
        {
            if (!vm.IsSnoozed || vm.SelectedSnoozePreset is not { } selected) return 0;
            for (int index = 0; index < presets.Count; index++)
                if (presets[index].Value == selected.Value) return index + 1;
            return 0;
        }
        void Choose(int index)
        {
            if (index <= 0) vm.EndSnoozeCommand.Execute(null);
            else if (index <= presets.Count) vm.StartSnoozeCommand.Execute(presets[index - 1].Value);
        }
        var anchor = new MaterialButton(Ctx);
        WinoSettingsControls.Register(anchor, WinoSettingsControlKind.Choice, () => items[Selected()], new WinoSettingsChoice(() => items, Selected, Choose));
        Bind.Bind(vm, nameof(vm.IsSnoozed), s => s.IsSnoozed, _ => anchor.Text = items[Selected()]);
        return Card(Translator.Mobile_Notifications_Snooze, null, WinoIconGlyph.AlertOff, anchor);
    }

    /// <summary>Quiet hours: a switch whose page holds the two times and the days (design quiet-hours, main switch).</summary>
    private WinoSettingsExpander QuietHoursExpander(NotificationSettingsPageViewModel vm, IPreferencesService p)
    {
        static bool QuietOn(IPreferencesService s) => s.AreQuietHoursEnabled;
        _days = new LinearLayout(Ctx) { Orientation = Orientation.Horizontal };
        Bindings.Own(new ActionDisposable(() => _dayScope?.Dispose()));
        Bind.Collection(vm.QuietHoursDayToggles, RebuildDays);
        var quiet = Expander(Translator.NotificationSettings_QuietHours_Title, null, WinoIconGlyph.Clock,
            Bind.Switch(p, nameof(p.AreQuietHoursEnabled), QuietOn, (s, v) => { s.AreQuietHoursEnabled = v; vm.UpdateQuietHoursSummary(); }, Translator.NotificationSettings_QuietHours_Title),
            Bind.Enabled(Card(Translator.Mobile_QuietHours_From, null, WinoIconGlyph.None,
                Bind.TimePicker(p, nameof(p.QuietHoursStart), s => s.QuietHoursStart, (s, v) => { s.QuietHoursStart = v; vm.UpdateQuietHoursSummary(); }, Translator.Mobile_QuietHours_From)), p, nameof(p.AreQuietHoursEnabled), QuietOn),
            Bind.Enabled(Card(Translator.Mobile_QuietHours_To, null, WinoIconGlyph.None,
                Bind.TimePicker(p, nameof(p.QuietHoursEnd), s => s.QuietHoursEnd, (s, v) => { s.QuietHoursEnd = v; vm.UpdateQuietHoursSummary(); }, Translator.Mobile_QuietHours_To)), p, nameof(p.AreQuietHoursEnabled), QuietOn),
            Bind.Enabled(StackedCard(Translator.Mobile_QuietHours_Repeat, null, WinoIconGlyph.None, _days), p, nameof(p.AreQuietHoursEnabled), QuietOn));
        quiet.OpensPage = true;
        quiet.Intro = new WinoSettingsIntro(WinoSettingsArt.Moon, Translator.NotificationSettings_QuietHours_Title, Translator.Mobile_QuietHours_Text);
        void Summarize() => quiet.HeaderCard.Description = p.AreQuietHoursEnabled ? vm.QuietHoursSummary : Translator.Android_Settings_Off;
        Bind.Bind(vm, nameof(vm.QuietHoursSummary), s => s.QuietHoursSummary, _ => Summarize());
        Bind.Bind(p, nameof(p.AreQuietHoursEnabled), s => s.AreQuietHoursEnabled, _ => Summarize());
        Summarize();
        return quiet;
    }

    /// <summary>New mail: a switch whose page holds what the notification shows and its two quick actions.</summary>
    private WinoSettingsExpander MailExpander(NotificationSettingsPageViewModel vm, IPreferencesService p)
    {
        WinoSettingsExpander? mail = null;
        void Summarize()
        {
            if (mail is null) return;
            mail.HeaderCard.Description = p.AreNewMailNotificationsEnabled ? vm.SelectedMailScope?.DisplayText : Translator.Android_Settings_Off;
        }
        // The organization can limit notifications to the sender (Windows NotificationSettingsContentManagedInfoBar).
        var contentManaged = TextInfoBar(nameof(vm.NotificationContentManagedText), s => s.IsNotificationContentManaged ? s.NotificationContentManagedText : null);
        contentManaged.Severity = WinoInfoBarSeverity.Informational;
        Bind.Bind(vm, nameof(vm.IsNotificationContentManaged), s => s.IsNotificationContentManaged,
            on => contentManaged.Visibility = on && !string.IsNullOrEmpty(vm.NotificationContentManagedText) ? ViewStates.Visible : ViewStates.Gone);
        Add(contentManaged);
        mail = Expander(Translator.NotificationSettings_Mail_Title, null, WinoIconGlyph.Mail,
            Bind.Switch(p, nameof(p.AreNewMailNotificationsEnabled), s => s.AreNewMailNotificationsEnabled, (s, v) => { s.AreNewMailNotificationsEnabled = v; Summarize(); }, Translator.NotificationSettings_Mail_Title),
            StackedCard(Translator.NotificationSettings_Mail_Scope_Title, null, WinoIconGlyph.None,
                OptionPopUp(Bind, vm, s => s.ScopeOptions, nameof(vm.SelectedMailScope), s => s.SelectedMailScope, (s, v) => s.SelectedMailScope = v)),
            Card(Translator.NotificationSettings_Mail_IncludeSharedMailboxes, null, WinoIconGlyph.None,
                Bind.Switch(vm, nameof(vm.IncludeSharedMailboxNotifications), s => s.IncludeSharedMailboxNotifications, (s, v) => s.IncludeSharedMailboxNotifications = v, Translator.NotificationSettings_Mail_IncludeSharedMailboxes)),
            Bind.Enabled(StackedCard(Translator.NotificationSettings_Mail_Content_Title, null, WinoIconGlyph.None,
                OptionPopUp(Bind, vm, s => s.ContentOptions, nameof(vm.SelectedMailContent), s => s.SelectedMailContent, (s, v) => s.SelectedMailContent = v)),
                vm, nameof(vm.IsNotificationContentManaged), s => s.CanChangeNotificationContent),
            StackedCard(Translator.Mobile_NewMail_First, null, WinoIconGlyph.None,
                OptionPopUp(Bind, vm, s => s.MailActionOptions, nameof(vm.SelectedFirstAction), s => s.SelectedFirstAction, (s, v) => s.SelectedFirstAction = v)),
            StackedCard(Translator.Mobile_NewMail_Second, null, WinoIconGlyph.None,
                OptionPopUp(Bind, vm, s => s.MailActionOptions, nameof(vm.SelectedSecondAction), s => s.SelectedSecondAction, (s, v) => s.SelectedSecondAction = v)));
        mail.OpensPage = true;
        mail.Footer = Translator.Mobile_NewMail_Footer;
        Bind.Bind(vm, nameof(vm.SelectedMailScope), s => s.SelectedMailScope, _ => Summarize());
        Summarize();
        return mail;
    }

    /// <summary>Calendar reminders: a switch whose page holds the default reminder and snooze.</summary>
    private WinoSettingsExpander CalendarExpander(NotificationSettingsPageViewModel vm, IPreferencesService p)
    {
        WinoSettingsExpander? calendar = null;
        void Summarize()
        {
            if (calendar is not null) calendar.HeaderCard.Description = p.AreCalendarRemindersEnabled ? Translator.Android_Settings_On : Translator.Android_Settings_Off;
        }
        calendar = Expander(Translator.NotificationSettings_Calendar_Title, null, WinoIconGlyph.Calendar,
            Bind.Switch(p, nameof(p.AreCalendarRemindersEnabled), s => s.AreCalendarRemindersEnabled, (s, v) => { s.AreCalendarRemindersEnabled = v; Summarize(); }, Translator.NotificationSettings_Calendar_Title),
            StackedCard(Translator.CalendarSettings_DefaultReminder_Header, null, WinoIconGlyph.None,
                Bind.PopUp(vm, vm.ReminderOptions, nameof(vm.SelectedReminderIndex), s => s.SelectedReminderIndex, (s, v) => s.SelectedReminderIndex = v)),
            StackedCard(Translator.Mobile_Reminders_SnoozeFor, null, WinoIconGlyph.None,
                Bind.PopUp(vm, vm.CalendarSnoozeOptions, nameof(vm.SelectedCalendarSnoozeIndex), s => s.SelectedCalendarSnoozeIndex, (s, v) => s.SelectedCalendarSnoozeIndex = v)));
        calendar.OpensPage = true;
        calendar.Footer = Translator.Mobile_Calendar_Footer;
        Summarize();
        return calendar;
    }

    /// <summary>To-do reminders: a switch whose page holds the reminder timing and snooze.</summary>
    private WinoSettingsExpander TasksExpander(NotificationSettingsPageViewModel vm, IPreferencesService p)
    {
        WinoSettingsExpander? tasks = null;
        void Summarize()
        {
            if (tasks is not null) tasks.HeaderCard.Description = p.AreTaskRemindersEnabled ? Translator.Android_Settings_On : Translator.Android_Settings_Off;
        }
        tasks = Expander(Translator.NotificationSettings_Tasks_Title, null, WinoIconGlyph.TaskList,
            Bind.Switch(p, nameof(p.AreTaskRemindersEnabled), s => s.AreTaskRemindersEnabled, (s, v) => { s.AreTaskRemindersEnabled = v; Summarize(); }, Translator.NotificationSettings_Tasks_Title),
            StackedCard(Translator.NotificationSettings_Tasks_Timing_Title, null, WinoIconGlyph.None,
                OptionPopUp(Bind, vm, s => s.TaskReminderTimingOptions, nameof(vm.SelectedTaskReminderTiming), s => s.SelectedTaskReminderTiming, (s, v) => s.SelectedTaskReminderTiming = v)),
            StackedCard(Translator.Mobile_Reminders_SnoozeFor, null, WinoIconGlyph.None,
                Bind.PopUp(vm, vm.TaskSnoozeOptions, nameof(vm.SelectedTaskSnoozeIndex), s => s.SelectedTaskSnoozeIndex, (s, v) => s.SelectedTaskSnoozeIndex = v)));
        tasks.OpensPage = true;
        Summarize();
        return tasks;
    }

    /// <summary>
    /// Instant push (Windows NotificationSettingsPage). Android is always on, so the page has no switch: the group under the
    /// test action says how many mailboxes are watched, and the bars under it show only what needs attention.
    /// </summary>
    private void AddInstantPush()
    {
        var vm = VM;
        // The organization turned instant push off (Windows NotificationSettingsInstantPushManagedInfoBar).
        var managed = TextInfoBar(nameof(vm.PushRelayManagedText), s => s.IsPushRelayManaged ? s.PushRelayManagedText : null);
        managed.Severity = WinoInfoBarSeverity.Informational;
        Bind.Bind(vm, nameof(vm.IsPushRelayManaged), s => s.IsPushRelayManaged,
            on => managed.Visibility = on && !string.IsNullOrEmpty(vm.PushRelayManagedText) ? ViewStates.Visible : ViewStates.Gone);
        Add(managed);
        var test = ActionCard(Translator.NotificationSettings_PushRelay_SendTest, vm.SendPushTestCommand);
        Bind.Visible(test, vm, nameof(vm.IsPushTestVisible), s => s.IsPushTestVisible);
        var group = AddGroup(null, test);
        void UpdateFooter() => group.Footer = string.IsNullOrEmpty(vm.PushRelayTestResultText) ? vm.InstantPushDescription : vm.PushRelayTestResultText;
        Bind.Bind(vm, nameof(vm.InstantPushDescription), s => s.InstantPushDescription, _ => UpdateFooter());
        Bind.Bind(vm, nameof(vm.PushRelayTestResultText), s => s.PushRelayTestResultText, _ => UpdateFooter());
        UpdateFooter();

        var signIn = InfoBar(WinoInfoBarSeverity.Informational, null, Translator.NotificationSettings_PushRelay_SignInRequired);
        Bind.Visible(signIn, vm, nameof(vm.IsPushRelaySignInRequired), s => s.IsPushRelaySignInRequired);
        signIn.ActionTitle = Translator.Buttons_SignIn;
        EventHandler openWinoAccount = (_, _) => Navigate(WinoPage.WinoAccountManagementPage);
        signIn.ActionInvoked += openWinoAccount;
        Bindings.Own(new ActionDisposable(() => signIn.ActionInvoked -= openWinoAccount));
        Add(signIn);

        Add(TextInfoBar(nameof(vm.PushRelayProblemText), s => s.PushRelayProblemText));
        Add(TextInfoBar(nameof(vm.PushRelayMailboxWarningText), s => s.PushRelayMailboxWarningText));
    }

    /// <summary>A warning bar that shows a view model text and hides while it is empty.</summary>
    private WinoInfoBar TextInfoBar(string property, Func<NotificationSettingsPageViewModel, string?> read)
    {
        var bar = InfoBar(WinoInfoBarSeverity.Warning, null, null);
        Bind.Bind(VM, property, read, text =>
        {
            bar.Message = text;
            bar.Visibility = string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible;
        });
        return bar;
    }

    /// <summary>Snooze expiry is evaluated lazily, so the page refreshes it while its view exists (Windows uses a 30 s timer).</summary>
    private void StartSnoozeRefresh()
    {
        if (Looper.MainLooper is not { } looper) return;
        var handler = new Handler(looper);
        var vm = VM;
        Java.Lang.IRunnable? tick = null;
        tick = new Java.Lang.Runnable(() =>
        {
            try { vm.RefreshSnoozeState(); }
            catch (Exception exception) { ReportError(exception); }
            if (tick is not null) handler.PostDelayed(tick, (long)SnoozeRefreshInterval.TotalMilliseconds);
        });
        handler.PostDelayed(tick, (long)SnoozeRefreshInterval.TotalMilliseconds);
        Bindings.Own(new ActionDisposable(() =>
        {
            handler.RemoveCallbacksAndMessages(null);
            tick = null;
        }));
    }

    /// <summary>Opens Wino's notification settings in the system Settings app (channels, sounds, vibration).</summary>
    private void OpenSystemNotificationSettings()
    {
        // Notification channels (and their settings page) arrived in Android 8; older versions show the app's details.
        var intent = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? new global::Android.Content.Intent(global::Android.Provider.Settings.ActionAppNotificationSettings)
                .PutExtra(global::Android.Provider.Settings.ExtraAppPackage, Ctx.PackageName)
            : new global::Android.Content.Intent(global::Android.Provider.Settings.ActionApplicationDetailsSettings,
                global::Android.Net.Uri.Parse("package:" + Ctx.PackageName));
        Ctx.StartActivity(intent);
    }

    private async void ResetAsync()
    {
        try
        {
            if (MainApplication.Services?.GetService<IMailDialogService>() is not { } dialogs) return;
            await VM.ConfirmResetAsync(dialogs);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    /// <summary>The seven quiet-hours day toggles in the culture's week order, as equal-width checkable buttons.</summary>
    private void RebuildDays()
    {
        if (_days is not { } days) return;
        _dayScope?.Dispose();
        _dayScope = new BindingScope();
        var rows = Bind.Child(_dayScope);
        days.RemoveAllViews();

        foreach (var day in VM.QuietHoursDayToggles.ToList())
        {
            var toggle = new MaterialButton(Ctx, null, Resource.Attribute.materialButtonOutlinedStyle)
            {
                Text = day.DisplayText,
                Checkable = true,
                ContentDescription = day.DisplayText
            };
            toggle.SetAllCaps(false);
            toggle.SetMaxLines(1);
            toggle.InsetTop = 0;
            toggle.InsetBottom = 0;
            toggle.SetPadding(0, toggle.PaddingTop, 0, toggle.PaddingBottom);
            toggle.SetMinWidth(0);
            toggle.SetMinimumWidth(0);
            toggle.CornerRadius = WinoTokens.Px(Ctx, Resource.Dimension.wino_radius_small);
            WinoMaterialAccent.TintSegment(toggle);
            rows.Bind(day, nameof(day.IsSelected), d => d.IsSelected, value => { if (toggle.Checked != value) toggle.Checked = value; });
            rows.Views.Click(toggle, () => day.IsSelected = toggle.Checked);
            var layout = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
            if (days.ChildCount > 0) layout.MarginStart = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_2xs);
            days.AddView(toggle, layout);
        }
    }

    private static MaterialButton OptionPopUp<TSource, TOption>(SettingsBinder binder, TSource source, Func<TSource, IReadOnlyList<TOption>?> options, string property,
        Func<TSource, TOption?> read, Action<TSource, TOption> write)
        where TSource : INotifyPropertyChanged where TOption : NotificationOptionBase
        => binder.PopUp(source, options, option => option.DisplayText, property, read, write);

    private void RebuildAccounts()
    {
        if (_accounts is not { } accounts) return;
        _accountScope?.Dispose();
        _accountScope = new BindingScope();
        var rows = Bind.Child(_accountScope);
        accounts.Clear();

        foreach (var account in VM.Accounts.ToList())
        {
            static bool Overrides(AccountNotificationSettingsViewModel a) => a.AreOverrideFieldsEnabled;
            static bool Enabled(AccountNotificationSettingsViewModel a) => a.AreNotificationsEnabled;
            var sources = new[] { Translator.NotificationSettings_Account_UseDefaults, Translator.Mobile_NotifyAccount_Custom };
            var expander = new WinoSettingsExpander(Ctx, account.Account.Name ?? string.Empty, account.AccountAddress, WinoIconGlyph.Person,
                rows.Switch(account, nameof(account.AreNotificationsEnabled), Enabled, (a, v) => a.AreNotificationsEnabled = v, account.Account.Name));
            rows.Bind(account, nameof(account.StatusText), a => a.StatusText, text => expander.HeaderCard.Description = string.IsNullOrEmpty(text) ? account.AccountAddress : text);
            expander.Add(rows.Enabled(StackedCard(Translator.NotificationSettings_Account_Source_Title, Translator.NotificationSettings_Account_Source_Description, WinoIconGlyph.None,
                rows.PopUp(account, sources, nameof(account.HasCustomNotificationSettings), a => a.HasCustomNotificationSettings ? 1 : 0, (a, v) => a.HasCustomNotificationSettings = v == 1)),
                account, nameof(account.AreNotificationsEnabled), Enabled));
            expander.Add(rows.Enabled(Card(Translator.NotificationSettings_Account_NewMail_Title, Translator.NotificationSettings_Account_NewMail_Description, WinoIconGlyph.None,
                rows.Switch(account, nameof(account.IsNewMailNotificationEnabled), a => a.IsNewMailNotificationEnabled, (a, v) => a.IsNewMailNotificationEnabled = v, Translator.NotificationSettings_Account_NewMail_Title)),
                account, nameof(account.AreOverrideFieldsEnabled), Overrides));
            expander.Add(rows.Enabled(StackedCard(Translator.NotificationSettings_Mail_Scope_Title, Translator.NotificationSettings_Mail_Scope_Description, WinoIconGlyph.None,
                OptionPopUp(rows, account, a => a.ScopeOptions, nameof(account.SelectedScope), a => a.SelectedScope, (a, v) => a.SelectedScope = v)),
                account, nameof(account.AreOverrideFieldsEnabled), Overrides));
            expander.Add(rows.Enabled(Card(Translator.NotificationSettings_Mail_IncludeSharedMailboxes, null, WinoIconGlyph.None,
                rows.Switch(account, nameof(account.IncludeSharedMailboxes), a => a.IncludeSharedMailboxes, (a, v) => a.IncludeSharedMailboxes = v, Translator.NotificationSettings_Mail_IncludeSharedMailboxes)),
                account, nameof(account.AreOverrideFieldsEnabled), Overrides));
            expander.Add(rows.Enabled(StackedCard(Translator.NotificationSettings_Mail_Content_Title, Translator.NotificationSettings_Mail_Content_Description, WinoIconGlyph.None,
                OptionPopUp(rows, account, a => a.ContentOptions, nameof(account.SelectedContent), a => a.SelectedContent, (a, v) => a.SelectedContent = v)),
                account, nameof(account.AreOverrideFieldsEnabled), Overrides));
            expander.Add(rows.Enabled(Card(Translator.NotificationSettings_Account_Calendar_Title, Translator.NotificationSettings_Account_Calendar_Description, WinoIconGlyph.None,
                rows.Switch(account, nameof(account.AreCalendarRemindersEnabled), a => a.AreCalendarRemindersEnabled, (a, v) => a.AreCalendarRemindersEnabled = v, Translator.NotificationSettings_Account_Calendar_Title)),
                account, nameof(account.AreOverrideFieldsEnabled), Overrides));
            expander.Add(rows.Enabled(StackedCard(Translator.NotificationSettings_Account_QuietHours_Title, Translator.NotificationSettings_Account_QuietHours_Description, WinoIconGlyph.None,
                OptionPopUp(rows, account, a => a.QuietHoursOptions, nameof(account.SelectedQuietHoursStance), a => a.SelectedQuietHoursStance, (a, v) => a.SelectedQuietHoursStance = v)),
                account, nameof(account.AreNotificationsEnabled), Enabled));

            expander.OpensPage = true;
            expander.Footer = Translator.Mobile_NotifyAccount_Footer;
            accounts.Add(expander);
        }
    }
}
