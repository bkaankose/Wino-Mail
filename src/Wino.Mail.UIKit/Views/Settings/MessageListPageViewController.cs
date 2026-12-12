using System.Collections.Specialized;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.UIKit.MailList;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Collections;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Message list: a live preview row, then the Windows MessageListPage sections (Message rows, Quick actions, Grouping and
/// conversations, Inbox). The phone list has one row density and no pointer, so density and hover actions are
/// unavailable (SettingAvailability: MailListDensity, HoverActions). The preview is the real mail row cell fed from the ViewModel's demo mail.
/// </summary>
public sealed class MessageListPageViewController(MessageListPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<MessageListPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoMailRowCell _previewRow = new() { TranslatesAutoresizingMaskIntoConstraints = false, UserInteractionEnabled = false };
    private NSLayoutConstraint? _previewHeight;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        AddSection(null, null, BuildPreview());

        if (vm.IsMailListDensityAvailable)
        {
            var density = Bind.Segmented(vm, vm.MailSpacingOptions, nameof(vm.SelectedMailSpacingIndex), s => s.SelectedMailSpacingIndex, (s, v) => s.SelectedMailSpacingIndex = v);
            density.ApportionsSegmentWidthsByContent = false;
            AddSection(Translator.Mobile_MessageList_Density, null, WinoLayout.Insets(WinoLayout.HStack(0, density), 10, 16, 10, 16));
            Bind.Bind(p, nameof(p.MailItemDisplayMode), s => s.MailItemDisplayMode, _ => RefreshPreview());
        }

        // A Wino Team or Wino Business organization can stop sender-picture lookups at Gravatar and the favicon service.
        if (vm.AreSenderPictureLookupsManaged)
            Banner(WinoSettingsBannerTone.Info, vm.SenderPictureLookupsManagedText).AccessibilityIdentifier = "OrganizationManagedBanner";

        AddSection(Translator.Mobile_MessageList_Rows, null,
            Bind.SwitchRow(p, Translator.Mobile_MessageList_SenderPictures, nameof(p.IsShowSenderPicturesEnabled), s => s.IsShowSenderPicturesEnabled, (s, v) => s.IsShowSenderPicturesEnabled = v),
            Bind.SwitchRow(p, Translator.Mobile_MessageList_PreviewText, nameof(p.IsShowPreviewEnabled), s => s.IsShowPreviewEnabled, (s, v) => s.IsShowPreviewEnabled = v),
            Bind.ChoiceRow(vm, Translator.Mobile_MessageList_Clock, vm.TimeFormatPreferenceOptions, nameof(vm.SelectedTimeFormatPreferenceIndex),
                s => s.SelectedTimeFormatPreferenceIndex, (s, v) => s.SelectedTimeFormatPreferenceIndex = v),
            Bind.ChoiceRow(vm, Translator.Mobile_MessageList_AccountName, vm.AccountNicknamePositionOptions, nameof(vm.SelectedAccountNicknamePositionIndex),
                s => s.SelectedAccountNicknamePositionIndex, (s, v) => s.SelectedAccountNicknamePositionIndex = v));

        var swipe = SubPageRow(Translator.Mobile_MessageList_SwipeActions, null, BuildSwipeActions);
        Bind.Bind(p, nameof(p.IsSwipeActionsEnabled), s => s.IsSwipeActionsEnabled,
            on => swipe.Value = on ? Translator.Mobile_Settings_Value_On : Translator.Mobile_Settings_Value_Off);
        AddSection(Translator.Mobile_MessageList_Actions, null,
            swipe,
            Bind.SwitchRow(p, Translator.Mobile_MessageList_ActionBar, nameof(p.IsMailListActionBarEnabled), s => s.IsMailListActionBarEnabled, (s, v) => s.IsMailListActionBarEnabled = v));

        var dateHeaders = Bind.SwitchRow(p, Translator.Mobile_MessageList_DateHeaders, nameof(p.IsMailListGroupHeadersEnabled), s => s.IsMailListGroupHeadersEnabled, (s, v) => s.IsMailListGroupHeadersEnabled = v);
        var groupBy = Bind.ChoiceRow(vm, Translator.Mobile_MessageList_GroupBy, vm.DateGroupingTypeOptions, nameof(vm.SelectedDateGroupingTypeIndex),
            s => s.SelectedDateGroupingTypeIndex, (s, v) => s.SelectedDateGroupingTypeIndex = v);
        Bind.Visible(groupBy, p, nameof(p.IsMailListGroupHeadersEnabled), s => s.IsMailListGroupHeadersEnabled);
        var conversations = Bind.SwitchRow(p, Translator.Mobile_MessageList_Conversations, nameof(p.IsThreadingEnabled), s => s.IsThreadingEnabled, (s, v) => s.IsThreadingEnabled = v);
        var threadOrder = Bind.ChoiceRow(vm, Translator.Mobile_MessageList_ThreadOrder, vm.ThreadItemSortingOptions, nameof(vm.SelectedThreadItemSortingIndex),
            s => s.SelectedThreadItemSortingIndex, (s, v) => s.SelectedThreadItemSortingIndex = v);
        Bind.Visible(threadOrder, p, nameof(p.IsThreadingEnabled), s => s.IsThreadingEnabled);
        AddSection(Translator.Mobile_MessageList_Grouping, null, dateHeaders, groupBy, conversations, threadOrder);

        AddSection(Translator.Mobile_MessageList_Inbox, null,
            Bind.SwitchRow(p, Translator.Mobile_MessageList_OtherInbox, nameof(p.IsOtherInboxUnreadNoticeEnabled), s => s.IsOtherInboxUnreadNoticeEnabled, (s, v) => s.IsOtherInboxUnreadNoticeEnabled = v),
            Bind.SwitchRow(p, Translator.Mobile_MessageList_MarkReadTrashed, nameof(p.IsMarkAsReadOnMoveToTrashEnabled), s => s.IsMarkAsReadOnMoveToTrashEnabled, (s, v) => s.IsMarkAsReadOnMoveToTrashEnabled = v));

        AddSection(null, null, CommandRow(Translator.Mobile_MessageList_ClearPictures, vm.ClearAvatarsCacheCommand));
    }

    /// <summary>The swipe actions page: the main switch, the scope of the swipes, and the two swipes.</summary>
    private void BuildSwipeActions()
    {
        var vm = ViewModel;
        var p = vm.PreferencesService;

        AddSection(null, null, Bind.SwitchRow(p, Translator.Mobile_MessageList_SwipeActions, nameof(p.IsSwipeActionsEnabled),
            s => s.IsSwipeActionsEnabled, (s, v) => s.IsSwipeActionsEnabled = v, emphasized: true));

        var details = AddSection(null, Translator.Mobile_MessageList_WorkFooter,
            Bind.ChoiceRow(vm, Translator.Mobile_MessageList_SetFor, vm.ActionScopeOptions, nameof(vm.SelectedSwipeScopeIndex),
                s => s.SelectedSwipeScopeIndex, (s, v) => s.SelectedSwipeScopeIndex = v),
            Bind.ChoiceRow(vm, Translator.Mobile_MessageList_SwipeRight, vm.AvailableSwipeActionsTranslations, nameof(vm.RightSwipeActionIndex),
                s => s.RightSwipeActionIndex, (s, v) => s.RightSwipeActionIndex = v),
            Bind.ChoiceRow(vm, Translator.Mobile_MessageList_SwipeLeft, vm.AvailableSwipeActionsTranslations, nameof(vm.LeftSwipeActionIndex),
                s => s.LeftSwipeActionIndex, (s, v) => s.LeftSwipeActionIndex = v));
        Bind.Visible(details, p, nameof(p.IsSwipeActionsEnabled), s => s.IsSwipeActionsEnabled);

        var sameAsAll = CommandRow(Translator.Mobile_MessageList_SameAsAll, vm.UseDefaultSwipeActionsCommand);
        Bind.Visible(sameAsAll, vm, nameof(vm.CanUseDefaultSwipeActions), s => s.CanUseDefaultSwipeActions);
        var scope = AddSection(null, null, sameAsAll);
        Bind.Visible(scope, vm, nameof(vm.IsAccountScopeAvailable), s => s.IsAccountScopeAvailable);
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
        => ViewModel.InitializeNavigationAsync(mode, parameter);

    private UIView BuildPreview()
    {
        var previewHeight = _previewRow.HeightAnchor.ConstraintEqualTo(0);
        previewHeight.Active = true;
        _previewHeight = previewHeight;
        _previewRow.AccessibilityLabel = Translator.SettingsMailListPreview_Title;

        // The section header names the preview, so the card holds only the row, spanning it like a list row.
        var card = new WinoSurfaceView { Fill = WinoSettingsStyle.GroupFill, Stroke = WinoSettingsStyle.GroupStroke, StrokeWidth = 1, CornerRadius = WinoSettingsStyle.CardRadius, ClipsToBounds = true };
        WinoLayout.Fill(_previewRow, card, 4, 0, 4, 0);

        NotifyCollectionChangedEventHandler changed = (_, _) => InvokeOnMainThread(RefreshPreview);
        ViewModel.PreviewMailCollection.Items.CollectionChanged += changed;
        Bindings.Own(new ActionDisposable(() => ViewModel.PreviewMailCollection.Items.CollectionChanged -= changed));
        RefreshPreview();
        return card;
    }

    private void RefreshPreview()
    {
        var item = ViewModel.PreviewMailCollection.GetFirst();
        _previewRow.Hidden = item is null;
        if (item is null) return;

        var model = Map(MailListRow.Single(item), ViewModel.PreferencesService);
        if (model is null) { _previewRow.Hidden = true; return; }

        _previewRow.Apply(model);
        if (_previewHeight is { } height) height.Constant = (nfloat)WinoMailRowModel.HeightFor(model.Density, model.Tiles, 0);
    }

    /// <summary>The shared row description with UIKit colours (the Mac MailRowMapper; the preview shows no account colour).</summary>
    private static WinoMailRowModel? Map(MailListRow row, IPreferencesService preferences)
    {
        if (MailRowPresentation.Describe(row, preferences.MailTimeFormatPreference) is not { } content) return null;

        var tiles = new List<WinoMailRowTile>();
        if (MailRowPresentation.HasTiles(row))
        {
            var leaves = MailRowPresentation.Leaves(row);
            foreach (var category in leaves.SelectMany(static leaf => leaf.Categories).Where(static category => category is not null).DistinctBy(static category => category.Id))
                tiles.Add(new WinoMailRowTile(category.Name ?? string.Empty, null, WinoStyle.FromHexString(category.BackgroundColorHex), WinoStyle.FromHexString(category.TextColorHex), false));
            foreach (var tile in leaves.Where(static leaf => leaf.HasRowIntelligenceTiles).SelectMany(static leaf => leaf.RowIntelligenceTiles).DistinctBy(static tile => tile.Text + tile.Glyph))
                tiles.Add(new WinoMailRowTile(tile.Text ?? string.Empty, tile.Glyph, null, null, true, tile.IsWarning, tile.AccessibleText));
        }

        return new WinoMailRowModel
        {
            Kind = content.Kind,
            Sender = content.Sender,
            SenderAddress = content.SenderAddress,
            Subject = content.Subject,
            Preview = content.Preview,
            DateText = content.DateText,
            AccessibleDateText = content.AccessibleDateText,
            IsUnread = content.IsUnread,
            IsFlagged = content.IsFlagged,
            IsPinned = content.IsPinned,
            IsDraft = content.IsDraft,
            IsBusy = content.IsBusy,
            HasAttachments = content.HasAttachments,
            Tiles = tiles,
            Density = MailRowPresentation.Density(preferences.MailItemDisplayMode),
            ThreadCount = content.ThreadCount,
            IsThreadExpanded = content.IsThreadExpanded,
            AccountNickname = content.AccountNickname,
            NicknamePosition = preferences.AccountNicknamePosition,
            ShowPicture = preferences.IsShowSenderPicturesEnabled,
            ShowPreview = preferences.IsShowPreviewEnabled,
            DraftLabel = Translator.Draft,
            AccessibilityText = content.AccessibilityText
        };
    }
}
