using Android.Views;
using Wino.Presentation.Android;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Message list in the Windows MessageListPage sections. The phone list has one row density and no pointer, so density
/// and hover actions are unavailable (SettingAvailability: MailListDensity, HoverActions). A settings page is a list of
/// titles. The live preview row (design MessageList) sits at the top and follows the sender picture and preview switches.
/// </summary>
public sealed class MessageListPageFragment : SettingsPageFragment<MessageListPageViewModel>
{
    protected override void BuildPage()
    {
        var vm = VM;
        var p = vm.PreferencesService;

        var preview = new WinoSettingsMailPreview(Ctx);
        Bind.Bind(p, nameof(p.IsShowSenderPicturesEnabled), s => s.IsShowSenderPicturesEnabled, on => preview.ShowPicture(on));
        Bind.Bind(p, nameof(p.IsShowPreviewEnabled), s => s.IsShowPreviewEnabled, on => preview.ShowPreview(on));
        Add(preview, fullWidth: true);

        if (vm.IsMailListDensityAvailable)
            AddGroup(Translator.Mobile_MessageList_Density,
                StackedCard(string.Empty, null, WinoIconGlyph.None,
                    Bind.Segmented(vm, vm.MailSpacingOptions, nameof(vm.SelectedMailSpacingIndex), s => s.SelectedMailSpacingIndex, (s, v) => s.SelectedMailSpacingIndex = v)));

        AddGroup(Translator.Mobile_MessageList_Rows,
            Card(Translator.Mobile_MessageList_SenderPictures, null, WinoIconGlyph.Person,
                Bind.Switch(p, nameof(p.IsShowSenderPicturesEnabled), s => s.IsShowSenderPicturesEnabled, (s, v) => s.IsShowSenderPicturesEnabled = v, Translator.Mobile_MessageList_SenderPictures)),
            Card(Translator.Mobile_MessageList_PreviewText, null, WinoIconGlyph.TextDescription,
                Bind.Switch(p, nameof(p.IsShowPreviewEnabled), s => s.IsShowPreviewEnabled, (s, v) => s.IsShowPreviewEnabled = v, Translator.Mobile_MessageList_PreviewText)),
            StackedCard(Translator.Mobile_MessageList_Clock, null, WinoIconGlyph.Clock,
                Bind.PopUp(vm, vm.TimeFormatPreferenceOptions, nameof(vm.SelectedTimeFormatPreferenceIndex), s => s.SelectedTimeFormatPreferenceIndex, (s, v) => s.SelectedTimeFormatPreferenceIndex = v)),
            StackedCard(Translator.Mobile_MessageList_AccountName, null, WinoIconGlyph.PersonTag,
                Bind.PopUp(vm, vm.AccountNicknamePositionOptions, nameof(vm.SelectedAccountNicknamePositionIndex), s => s.SelectedAccountNicknamePositionIndex, (s, v) => s.SelectedAccountNicknamePositionIndex = v)));

        // Swipe actions are a page: a switch whose page holds the scope and the two swipes (design swipe, main switch).
        static bool SwipeOn(IPreferencesService s) => s.IsSwipeActionsEnabled;
        var swipe = Expander(Translator.Mobile_MessageList_SwipeActions, null, WinoIconGlyph.ArrowSwap,
            Bind.Switch(p, nameof(p.IsSwipeActionsEnabled), s => s.IsSwipeActionsEnabled, (s, v) => s.IsSwipeActionsEnabled = v, Translator.Mobile_MessageList_SwipeActions),
            CustomisedAccountsNote(vm),
            Bind.Enabled(SwipeScopeCard(vm), p, nameof(p.IsSwipeActionsEnabled), SwipeOn),
            Bind.Enabled(StackedCard(Translator.Mobile_MessageList_SwipeLeft, null, WinoIconGlyph.None,
                Bind.PopUp(vm, vm.AvailableSwipeActionsTranslations, nameof(vm.LeftSwipeActionIndex), s => s.LeftSwipeActionIndex, (s, v) => s.LeftSwipeActionIndex = v)),
                p, nameof(p.IsSwipeActionsEnabled), SwipeOn),
            Bind.Enabled(StackedCard(Translator.Mobile_MessageList_SwipeRight, null, WinoIconGlyph.None,
                Bind.PopUp(vm, vm.AvailableSwipeActionsTranslations, nameof(vm.RightSwipeActionIndex), s => s.RightSwipeActionIndex, (s, v) => s.RightSwipeActionIndex = v)),
                p, nameof(p.IsSwipeActionsEnabled), SwipeOn));
        swipe.OpensPage = true;

        AddGroup(Translator.Mobile_MessageList_Actions,
            swipe,
            Card(Translator.Mobile_MessageList_ActionBar, null, WinoIconGlyph.Window,
                Bind.Switch(p, nameof(p.IsMailListActionBarEnabled), s => s.IsMailListActionBarEnabled, (s, v) => s.IsMailListActionBarEnabled = v, Translator.Mobile_MessageList_ActionBar)));

        AddGroup(Translator.Mobile_MessageList_Grouping,
            Expander(Translator.Mobile_MessageList_DateHeaders, null, WinoIconGlyph.GroupList,
                Bind.Switch(p, nameof(p.IsMailListGroupHeadersEnabled), s => s.IsMailListGroupHeadersEnabled, (s, v) => s.IsMailListGroupHeadersEnabled = v, Translator.Mobile_MessageList_DateHeaders),
                StackedCard(Translator.Mobile_MessageList_GroupBy, null, WinoIconGlyph.CalendarWeek,
                    Bind.PopUp(vm, vm.DateGroupingTypeOptions, nameof(vm.SelectedDateGroupingTypeIndex), s => s.SelectedDateGroupingTypeIndex, (s, v) => s.SelectedDateGroupingTypeIndex = v))),
            Expander(Translator.Mobile_MessageList_Conversations, null, WinoIconGlyph.TextBulletListTree,
                Bind.Switch(p, nameof(p.IsThreadingEnabled), s => s.IsThreadingEnabled, (s, v) => s.IsThreadingEnabled = v, Translator.Mobile_MessageList_Conversations),
                StackedCard(Translator.Mobile_MessageList_ThreadOrder, null, WinoIconGlyph.None,
                    Bind.PopUp(vm, vm.ThreadItemSortingOptions, nameof(vm.SelectedThreadItemSortingIndex), s => s.SelectedThreadItemSortingIndex, (s, v) => s.SelectedThreadItemSortingIndex = v))));

        AddGroup(Translator.Mobile_MessageList_Inbox,
            Card(Translator.Mobile_MessageList_OtherInbox, null, WinoIconGlyph.Mail,
                Bind.Switch(p, nameof(p.IsOtherInboxUnreadNoticeEnabled), s => s.IsOtherInboxUnreadNoticeEnabled, (s, v) => s.IsOtherInboxUnreadNoticeEnabled = v, Translator.Mobile_MessageList_OtherInbox)),
            Card(Translator.Mobile_MessageList_MarkReadTrashed, null, WinoIconGlyph.Delete,
                Bind.Switch(p, nameof(p.IsMarkAsReadOnMoveToTrashEnabled), s => s.IsMarkAsReadOnMoveToTrashEnabled, (s, v) => s.IsMarkAsReadOnMoveToTrashEnabled = v, Translator.Mobile_MessageList_MarkReadTrashed)));

        AddGroup(null, ActionCard(Translator.Mobile_MessageList_ClearPictures, vm.ClearAvatarsCacheCommand));
    }

    /// <summary>
    /// "All accounts" or one account whose swipe actions the pickers below edit, with "Same as All accounts" while that
    /// account carries its own. Hidden with a single account and no override.
    /// </summary>
    private View SwipeScopeCard(MessageListPageViewModel vm)
    {
        var popup = Bind.PopUp<MessageListPageViewModel, string>(vm, s => s.ActionScopeOptions, option => option, nameof(vm.SelectedSwipeScopeIndex),
            s => s.SelectedSwipeScopeIndex >= 0 && s.SelectedSwipeScopeIndex < s.ActionScopeOptions.Count ? s.ActionScopeOptions[s.SelectedSwipeScopeIndex] : null,
            (s, option) => { var index = s.ActionScopeOptions.IndexOf(option); if (index >= 0) s.SelectedSwipeScopeIndex = index; },
            itemsProperty: nameof(vm.ActionScopeOptions));
        var useDefaults = Bind.Button(Translator.Mobile_MessageList_SameAsAll, vm.UseDefaultSwipeActionsCommand);
        Bind.Visible(useDefaults, vm, nameof(vm.CanUseDefaultSwipeActions), s => s.CanUseDefaultSwipeActions);
        var card = StackedCard(Translator.Mobile_MessageList_SetFor, vm.SwipeScopeDescription, WinoIconGlyph.None, Row(popup, useDefaults));
        Bind.Bind(vm, nameof(vm.SwipeScopeDescription), s => s.SwipeScopeDescription, description => card.Description = description);
        Bind.Visible(card, vm, nameof(vm.IsAccountScopeAvailable), s => s.IsAccountScopeAvailable);
        return card;
    }

    /// <summary>The accounts that carry their own swipe actions, shown while any does.</summary>
    private View CustomisedAccountsNote(MessageListPageViewModel vm)
    {
        var note = Bind.Label(vm, nameof(vm.CustomisedSwipeAccountsText), s => s.CustomisedSwipeAccountsText, WinoTextStyle.Description, 0);
        var card = Card(string.Empty, null, WinoIconGlyph.None, note);
        Bind.Visible(card, vm, nameof(vm.HasCustomisedSwipeAccounts), s => s.HasCustomisedSwipeAccounts);
        return card;
    }
}
