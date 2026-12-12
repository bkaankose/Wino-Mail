using Wino.Mail.Controls.UIKit.Settings;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Mail preferences (design/pages.js "mail-prefs"): startup mailbox, undo, reading and deleting. A wait
/// or a delay appears under its switch or menu while that is on; the sync interval stays hidden on mobile.
/// </summary>
public sealed class MailPreferencesPageViewController(MailPreferencesPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<MailPreferencesPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        AddSection(null, null,
            Bind.ChoiceRow<MailPreferencesPageViewModel, IAccountProviderDetailViewModel>(vm, Translator.Mobile_MailPreferences_OpenAtStartup,
                s => s.StartupAccounts.ToList(), item => item.StartupEntityTitle,
                nameof(vm.StartupAccount), s => s.StartupAccount, (s, v) => s.StartupAccount = v, itemsProperty: nameof(vm.StartupAccounts)));

        var undoSend = Bind.SwitchRow(p, Translator.Mobile_MailPreferences_UndoSend, nameof(p.IsUndoSendingDraftsEnabled),
            s => s.IsUndoSendingDraftsEnabled, (s, v) => s.IsUndoSendingDraftsEnabled = v);
        var undoSendWait = Bind.StepperRow(vm, Translator.Mobile_MailPreferences_Wait, nameof(vm.UndoSendingDraftsIntervalInSeconds),
            s => s.UndoSendingDraftsIntervalInSeconds, (s, v) => s.UndoSendingDraftsIntervalInSeconds = v, 1, 10, suffix: Translator.Mobile_MailPreferences_Seconds);
        Bind.Visible(undoSendWait, p, nameof(p.IsUndoSendingDraftsEnabled), s => s.IsUndoSendingDraftsEnabled);
        var undoDelete = Bind.SwitchRow(p, Translator.Mobile_MailPreferences_UndoDelete, nameof(p.IsUndoDeletingMailsEnabled),
            s => s.IsUndoDeletingMailsEnabled, (s, v) => s.IsUndoDeletingMailsEnabled = v);
        var undoDeleteWait = Bind.StepperRow(vm, Translator.Mobile_MailPreferences_Wait, nameof(vm.UndoDeletingMailsIntervalInSeconds),
            s => s.UndoDeletingMailsIntervalInSeconds, (s, v) => s.UndoDeletingMailsIntervalInSeconds = v, 1, 10, suffix: Translator.Mobile_MailPreferences_Seconds);
        Bind.Visible(undoDeleteWait, p, nameof(p.IsUndoDeletingMailsEnabled), s => s.IsUndoDeletingMailsEnabled);
        // A Wino Team or Wino Business organization keeps undo send on at 10 seconds; both controls are locked.
        if (vm.IsUndoSendManaged)
        {
            Banner(WinoSettingsBannerTone.Info, vm.UndoSendDescription).AccessibilityIdentifier = "OrganizationManagedBanner";
            SettingsBinder.SetEnabled(undoSend, false);
            SettingsBinder.SetEnabled(undoSendWait, false);
        }
        AddSection(Translator.Mobile_MailPreferences_Undo, Translator.Mobile_MailPreferences_UndoFooter, undoSend, undoSendWait, undoDelete, undoDeleteWait);

        var markOptions = new[] { Translator.Mobile_MailPreferences_WhenOpened, Translator.Mobile_MailPreferences_Never, Translator.Mobile_MailPreferences_AfterDelay };
        var markAsRead = Bind.ChoiceRow(vm, Translator.Mobile_MailPreferences_MarkAsRead, markOptions, nameof(vm.SelectedMarkAsOptionIndex),
            s => s.SelectedMarkAsOptionIndex, (s, v) => s.SelectedMarkAsOptionIndex = v);
        var markDelay = Bind.StepperRow(vm, Translator.Mobile_MailPreferences_Delay, nameof(vm.MarkAsDelay), s => s.MarkAsDelay, (s, v) => s.MarkAsDelay = v, 0, 120,
            suffix: Translator.Mobile_MailPreferences_Seconds);
        Bind.Visible(markDelay, vm, nameof(vm.SelectedMarkAsOptionIndex), s => s.SelectedMarkAsOptionIndex == 2);
        var selectNext = Bind.SwitchRow(p, Translator.Mobile_MailPreferences_SelectNext, nameof(p.AutoSelectNextItem),
            s => s.AutoSelectNextItem, (s, v) => s.AutoSelectNextItem = v);
        AddSection(Translator.Mobile_MailPreferences_Reading, null, markAsRead, markDelay, selectNext);

        AddSection(Translator.Mobile_MailPreferences_Deleting, Translator.Mobile_MailPreferences_EmptyJunkFooter,
            Bind.SwitchRow(p, Translator.Mobile_MailPreferences_ConfirmPermanentDelete, nameof(p.IsHardDeleteProtectionEnabled),
                s => s.IsHardDeleteProtectionEnabled, (s, v) => s.IsHardDeleteProtectionEnabled = v),
            Bind.SwitchRow(p, Translator.Mobile_MailPreferences_ShowEmptyJunk, nameof(p.IsShowEmptyJunkFolderEnabled),
                s => s.IsShowEmptyJunkFolderEnabled, (s, v) => s.IsShowEmptyJunkFolderEnabled = v));
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);
}

/// <summary>Phone-width helpers for the settings pages' stacked cards.</summary>
internal static class SettingsCardLayout
{
    /// <summary>
    /// Keeps a fixed-width control (a stepper, a button row) at the leading edge of a card's bottom content, which
    /// otherwise stretches it to the card's trailing edge.
    /// </summary>
    public static UIView Leading(UIView view)
    {
        var row = WinoLayout.HStack(0, view, WinoLayout.Spacer());
        row.Alignment = UIStackViewAlignment.Center;
        return row;
    }
}
