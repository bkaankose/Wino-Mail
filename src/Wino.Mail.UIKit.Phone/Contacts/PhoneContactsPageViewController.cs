using CommunityToolkit.Mvvm.Messaging;
using CoreFoundation;
using UIKit;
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

    // Set when a contact is shown from elsewhere (the person hub): the selection that follows opens its card, as a tap does.
    private bool _openShownContact;

    protected override bool UsesSearchController => true;

    // The contact filters are the shell drawer's rows; the bar keeps New contact and search.
    protected override bool ShowsFilterMenu => false;

    // New contact is the shell's floating button.
    protected override bool ShowsAddButton => false;

    void IPhoneFloatingActionPage.FloatingActionInvoked() => AddContact();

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
