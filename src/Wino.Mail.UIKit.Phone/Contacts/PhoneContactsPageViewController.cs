using CommunityToolkit.Mvvm.Messaging;
using CoreFoundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.UIKit.Phone.Mail;
using Wino.Mail.UIKit.Phone.Shell;
using Wino.Mail.UIKit.Views.Mail;
using Wino.Mail.UIKit.Views.Contacts;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.UIKit.Phone.Contacts;

/// <summary>
/// The iPhone Contacts tab (iOS design decisions): the letter-indexed list with a search glyph in the bar and the filters
/// in the shell drawer; a tap pushes the contact card. New and edit open the editor as a full-screen sheet (PhonePageRegistry).
/// </summary>
public sealed class PhoneContactsPageViewController(ContactsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger,
    UIKitNavigationService navigation, IPictureStorageService pictures, IExternalLauncher launcher, PersonHubPresenter personHub)
    : ContactsPageViewController(viewModel, dispatcher, logger, navigation, pictures, launcher, personHub), IPhoneFloatingActionPage
{
    private WeakReference<ContactCardViewController>? _card;
    private UIBarButtonItem[]? _savedLeftItems;
    private UIBarButtonItem[]? _savedRightItems;
    private UIButton[]? _selectionButtons;

    // Set when a contact is shown from elsewhere (the person hub): the selection that follows opens its card, as a tap does.
    private bool _openShownContact;

    protected override bool UsesSearchController => true;

    // The contact filters are the shell drawer's rows; the bar keeps New contact and search.
    protected override bool ShowsFilterMenu => false;

    // New contact is the shell's floating button.
    protected override bool ShowsAddButton => false;

    void IPhoneFloatingActionPage.FloatingActionInvoked() => AddContact();

    protected override bool SupportsSelection => true;

    internal bool IsInSelectionMode => IsSelecting;

    /// <summary>
    /// Selecting several contacts, as the mail list does: Cancel leads the bar, the title counts the selection, and the
    /// selection toolbar (Send mail, Share and Send the vCard, Delete) takes the tab bar's place.
    /// </summary>
    protected override void SelectionModeChanged(bool selecting)
    {
        if (selecting)
        {
            _savedLeftItems = NavigationItem.LeftBarButtonItems;
            _savedRightItems = NavigationItem.RightBarButtonItems;
            NavigationItem.SetLeftBarButtonItems([PhoneBarItems.Button(WinoIconGlyph.Dismiss, Translator.Buttons_Cancel, () => SetSelecting(false))], true);
            NavigationItem.SetRightBarButtonItems([], true);
            UIButton? share = null;
            share = PhoneBarItems.RowButton(WinoIconGlyph.ArrowUpload, Translator.Buttons_Share, () => Observe(ShareVCardAsync(SelectedTargets, share)));
            _selectionButtons =
            [
                PhoneBarItems.RowButton(WinoIconGlyph.Mail, Translator.ContactAction_SendMail, () => ExitSelectionAfter(() => PageViewModel.ComposeToContacts(SelectedTargets))),
                share,
                PhoneBarItems.RowButton(WinoIconGlyph.Send, $"{Translator.ContactAction_VCard}, {Translator.Buttons_Send}", () => { var targets = SelectedTargets; SetSelecting(false); Observe(PageViewModel.SendVCardAsync(targets)); }),
                PhoneBarItems.RowButton(WinoIconGlyph.Delete, Translator.ContactAction_Delete, () => { var targets = SelectedTargets; Observe(DeleteAndExitAsync(targets)); })
            ];
            ToolbarItems = PhoneBarItems.Row(_selectionButtons);
        }
        else
        {
            NavigationItem.SetLeftBarButtonItems(_savedLeftItems ?? [], true);
            NavigationItem.SetRightBarButtonItems(_savedRightItems ?? [], true);
            NavigationItem.Title = null;
            ToolbarItems = [];
            _selectionButtons = null;
        }
        if (TabBarController is { } tabs)
        {
            if (OperatingSystem.IsIOSVersionAtLeast(18)) tabs.SetTabBarHidden(selecting, true);
            else tabs.TabBar.Hidden = selecting;
        }
        NavigationController?.SetToolbarHidden(!selecting, true);
        PhoneShellViewController.Of(this)?.UpdateFloatingButton();
    }

    protected override void SelectionCountChanged()
    {
        if (!IsSelecting) return;
        var targets = SelectedTargets;
        NavigationItem.Title = string.Format(Translator.Mobile_MailList_SelectedCount, targets.Count);
        if (_selectionButtons is not [var mail, var share, var send, var delete]) return;
        mail.Enabled = targets.Any(contact => contact.CanSendMail);
        share.Enabled = send.Enabled = targets.Count > 0;
        delete.Enabled = targets.Any(contact => contact.CanDelete);
    }

    private void ExitSelectionAfter(Action action)
    {
        action();
        SetSelecting(false);
    }

    private async Task DeleteAndExitAsync(IReadOnlyList<AccountContactViewModel> targets)
    {
        await PageViewModel.DeleteContactsAsync(targets);
        if (IsSelecting) SetSelecting(false);
    }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
        // Search sits behind the bar's search glyph on every tab.
        if (NavigationItem.SearchController is { } search) PhoneBarItems.BarSearch(NavigationItem, search);
    }

    protected override Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        _openShownContact = parameter is ContactShowNavigationParameter;
        WeakReferenceMessenger.Default.Register<PhoneContactsPageViewController, ContactShowRequested>(this, static (page, _) => page._openShownContact = true);
        Bindings.Own(new ActionDisposable(() => WeakReferenceMessenger.Default.Unregister<ContactShowRequested>(this)));
        return base.InitializeAsync(mode, parameter);
    }

    protected override void SelectedContactChanged(AccountContactViewModel? contact)
    {
        if (contact is null || !_openShownContact) return;
        _openShownContact = false;
        OpenWhenSettled(contact, attempts: 20);
    }

    // Switching to People pops its stack to this list; a push during that pop leaves two cards. The pop's transition
    // coordinator does not always report completion, so the push waits until no transition runs.
    private void OpenWhenSettled(AccountContactViewModel contact, int attempts)
    {
        if (!IsActive) return;
        if (attempts > 0 && NavigationController?.GetTransitionCoordinator() is not null)
        {
            DispatchQueue.MainQueue.DispatchAfter(new DispatchTime(DispatchTime.Now, TimeSpan.FromMilliseconds(100)), () => OpenWhenSettled(contact, attempts - 1));
            return;
        }
        ContactActivated(contact);
    }

    protected override void ContactActivated(AccountContactViewModel contact)
    {
        if (NavigationController is not { } stack) return;
        if (_card is not null && _card.TryGetTarget(out var open) && Array.IndexOf(stack.LogicalViewControllers(), open) >= 0) return;
        var card = CreateCard(showsEmptyState: false);
        card.NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
        card.SelectionCleared += (_, _) =>
        {
            if (ReferenceEquals(stack.LogicalTop(), card)) stack.PopViewController(true);
        };
        _card = new WeakReference<ContactCardViewController>(card);
        PhoneShellViewController.PrepareForTransition(card, stack);
        stack.PushViewController(card, true);
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        if (IsMovingToParentViewController || NavigationController is ModeStackController { IsPaired: true }) return;
        // Back from the card: it stops following the selection, and the row is no longer "open".
        if (_card is not null && _card.TryGetTarget(out var card))
        {
            card.Release();
            _card = null;
        }
        DeselectVisibleRow();
    }
}
