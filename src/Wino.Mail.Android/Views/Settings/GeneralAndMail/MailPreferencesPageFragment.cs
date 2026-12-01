using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Mail preferences: startup mailbox, sync interval, search mode, undo, mark as read and mail behaviour (Windows
/// MailPreferencesPage, iOS MailPreferencesPageViewController). Dropdowns and steppers sit under the card text on a phone.
/// </summary>
public sealed class MailPreferencesPageFragment : SettingsPageFragment<MailPreferencesPageViewModel>
{
    protected override void BuildPage()
    {
        var vm = VM;
        var p = vm.PreferencesService;

        var startup = Bind.PopUp<MailPreferencesPageViewModel, IAccountProviderDetailViewModel>(vm,
            s => s.StartupAccounts.ToList(), item => item.StartupEntityTitle,
            nameof(vm.StartupAccount), s => s.StartupAccount, (s, v) => s.StartupAccount = v,
            itemsCollection: vm.StartupAccounts);

        var startupGroup = AddGroup(Translator.Mobile_MailPreferences_StartupSearch,
            StackedCard(Translator.Mobile_MailPreferences_OpenAtStartup, null, WinoIconGlyph.Home, startup),
            StackedCard(Translator.Mobile_MailPreferences_DefaultSearch, null, WinoIconGlyph.Find,
                Bind.PopUp<MailPreferencesPageViewModel, string>(vm, s => s.SearchModes, item => item,
                    nameof(vm.SelectedDefaultSearchMode), s => s.SelectedDefaultSearchMode, (s, v) => s.SelectedDefaultSearchMode = v)));
        startupGroup.Footer = Translator.Mobile_MailPreferences_StartupFooter;

        // Undo: each switch opens its wait, shown only while the switch is on.
        var undoSend = Bind.Switch(p, nameof(p.IsUndoSendingDraftsEnabled), s => s.IsUndoSendingDraftsEnabled, (s, v) => s.IsUndoSendingDraftsEnabled = v, Translator.Mobile_MailPreferences_UndoSend);
        var undoSendWait = StackedCard(Translator.Mobile_MailPreferences_Wait, null, WinoIconGlyph.None,
            Bind.Stepper(vm, nameof(vm.UndoSendingDraftsIntervalInSeconds), s => s.UndoSendingDraftsIntervalInSeconds, (s, v) => s.UndoSendingDraftsIntervalInSeconds = v, 1, 10,
                suffix: Translator.Mobile_MailPreferences_Seconds, accessibilityLabel: Translator.Mobile_MailPreferences_Wait));
        var undoDelete = Bind.Switch(p, nameof(p.IsUndoDeletingMailsEnabled), s => s.IsUndoDeletingMailsEnabled, (s, v) => s.IsUndoDeletingMailsEnabled = v, Translator.Mobile_MailPreferences_UndoDelete);
        var undoDeleteWait = StackedCard(Translator.Mobile_MailPreferences_Wait, null, WinoIconGlyph.None,
            Bind.Stepper(vm, nameof(vm.UndoDeletingMailsIntervalInSeconds), s => s.UndoDeletingMailsIntervalInSeconds, (s, v) => s.UndoDeletingMailsIntervalInSeconds = v, 1, 10,
                suffix: Translator.Mobile_MailPreferences_Seconds, accessibilityLabel: Translator.Mobile_MailPreferences_Wait));

        var undoGroup = AddGroup(Translator.Mobile_MailPreferences_Undo,
            Expander(Translator.Mobile_MailPreferences_UndoSend, null, WinoIconGlyph.Send, undoSend, undoSendWait),
            Expander(Translator.Mobile_MailPreferences_UndoDelete, null, WinoIconGlyph.Delete, undoDelete, undoDeleteWait));
        undoGroup.Footer = Translator.Mobile_MailPreferences_UndoFooter;

        // Reading: the mark-as-read option; its delay shows only for "After a delay".
        var markOptions = new[] { Translator.Mobile_MailPreferences_WhenOpened, Translator.Mobile_MailPreferences_Never, Translator.Mobile_MailPreferences_AfterDelay };
        var delay = Bind.Stepper(vm, nameof(vm.MarkAsDelay), s => s.MarkAsDelay, (s, v) => s.MarkAsDelay = v, 0, 120,
            suffix: Translator.Mobile_MailPreferences_Seconds, accessibilityLabel: Translator.Mobile_MailPreferences_Delay);
        var delayCard = StackedCard(Translator.Mobile_MailPreferences_Delay, null, WinoIconGlyph.None, delay);
        Bind.Visible(delayCard, vm, nameof(vm.SelectedMarkAsOptionIndex), s => s.SelectedMarkAsOptionIndex == 2);
        AddGroup(Translator.Mobile_MailPreferences_Reading,
            StackedCard(Translator.Mobile_MailPreferences_MarkAsRead, null, WinoIconGlyph.MarkRead,
                Bind.PopUp(vm, markOptions, nameof(vm.SelectedMarkAsOptionIndex), s => s.SelectedMarkAsOptionIndex, (s, v) => s.SelectedMarkAsOptionIndex = v)),
            delayCard,
            Card(Translator.Mobile_MailPreferences_SelectNext, null, WinoIconGlyph.List,
                Bind.Switch(p, nameof(p.AutoSelectNextItem), s => s.AutoSelectNextItem, (s, v) => s.AutoSelectNextItem = v, Translator.Mobile_MailPreferences_SelectNext)));

        var deleting = AddGroup(Translator.Mobile_MailPreferences_Deleting,
            Card(Translator.Mobile_MailPreferences_ConfirmPermanentDelete, null, WinoIconGlyph.ShieldError,
                Bind.Switch(p, nameof(p.IsHardDeleteProtectionEnabled), s => s.IsHardDeleteProtectionEnabled, (s, v) => s.IsHardDeleteProtectionEnabled = v, Translator.Mobile_MailPreferences_ConfirmPermanentDelete)),
            Card(Translator.Mobile_MailPreferences_ShowEmptyJunk, null, WinoIconGlyph.Delete,
                Bind.Switch(p, nameof(p.IsShowEmptyJunkFolderEnabled), s => s.IsShowEmptyJunkFolderEnabled, (s, v) => s.IsShowEmptyJunkFolderEnabled = v, Translator.Mobile_MailPreferences_ShowEmptyJunk)));
        deleting.Footer = Translator.Mobile_MailPreferences_EmptyJunkFooter;
    }
}
