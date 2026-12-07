using CoreGraphics;
using UIKit;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// Opens the person hub (Mac PersonHubView in an NSPopover, Windows PersonHubPanel in a flyout): a popover anchored to
/// the tapped name on iPad, a sheet with medium and large detents on iPhone (the popover's adaptive sheet). Every
/// opening gets its own <see cref="PersonHubViewModel"/> in a scope of its own, released with the hub; gathering goes
/// on in the shared service after the hub closes. Only one hub is on screen: a new one replaces the open one.
/// </summary>
public sealed class PersonHubPresenter(IServiceProvider services, IDispatcher dispatcher, IWinoLogger logger, UIKitSenderPictureProvider pictures)
{
    private const double PopoverWidth = 400;
    private const double PopoverHeight = 620;

    private WeakReference<PersonHubViewController>? _current;
    private WeakReference<UIViewController>? _owner;

    /// <summary>
    /// Shows <paramref name="address"/> (or the saved <paramref name="contact"/>) from <paramref name="owner"/>. The anchor
    /// places the iPad popover; without one the popover is centred over the owner.
    /// </summary>
    public void Show(UIViewController owner, UIView? anchor, string? address, string? name, AccountContact? contact = null, Guid? accountId = null,
        CGRect? sourceRect = null)
    {
        if (string.IsNullOrWhiteSpace(address) && contact is null) return;

        if (_current is not null && _current.TryGetTarget(out var open) && open.PresentingViewController is not null)
        {
            _current = null;
            open.DismissViewController(false, () => Present(owner, anchor, address, name, contact, accountId, sourceRect));
            return;
        }

        Present(owner, anchor, address, name, contact, accountId, sourceRect);
    }

    private void Present(UIViewController owner, UIView? anchor, string? address, string? name, AccountContact? contact, Guid? accountId, CGRect? sourceRect)
    {
        var presenter = Topmost(owner);
        if (presenter?.View?.Window is null) return;

        var viewModel = PageScopes.Resolve<PersonHubViewModel>(services);
        var hub = new PersonHubViewController(viewModel, dispatcher, logger, pictures, () => PageScopes.Release(viewModel))
        {
            ModalPresentationStyle = UIModalPresentationStyle.Popover,
            PreferredContentSize = new CGSize(PopoverWidth, PopoverHeight)
        };

        if (hub.PopoverPresentationController is { } popover)
        {
            if (anchor?.Window is not null)
            {
                popover.SourceView = anchor;
                popover.SourceRect = sourceRect ?? anchor.Bounds;
                popover.PermittedArrowDirections = UIPopoverArrowDirection.Up | UIPopoverArrowDirection.Down | UIPopoverArrowDirection.Left | UIPopoverArrowDirection.Right;
            }
            else
            {
                var bounds = presenter.View!.Bounds;
                popover.SourceView = presenter.View;
                popover.SourceRect = new CGRect(bounds.GetMidX(), bounds.GetMidY(), 1, 1);
                popover.PermittedArrowDirections = 0;
            }

            var sheet = popover.AdaptiveSheetPresentationController;
            sheet.Detents = [UISheetPresentationControllerDetent.CreateMediumDetent(), UISheetPresentationControllerDetent.CreateLargeDetent()];
            sheet.PrefersGrabberVisible = true;
            sheet.PrefersScrollingExpandsWhenScrolledToEdge = true;
            sheet.PreferredCornerRadius = (nfloat)WinoStyle.ZoneRadius * 2;
        }

        _current = new WeakReference<PersonHubViewController>(hub);
        _owner = new WeakReference<UIViewController>(owner);
        presenter.PresentViewController(hub, true, null);
        hub.Load(address, name, contact, accountId);
    }

    /// <summary>Closes the hub if <paramref name="owner"/> opened it and it is still on screen.</summary>
    public void Close(UIViewController owner)
    {
        if (_owner is null || !_owner.TryGetTarget(out var opener) || !ReferenceEquals(opener, owner)) return;
        if (_current is null || !_current.TryGetTarget(out var hub)) return;
        _current = null;
        _owner = null;
        if (hub.PresentingViewController is not null && !hub.IsBeingDismissed) hub.DismissViewController(true, null);
    }

    /// <summary>The controller that presents nothing above it, starting at <paramref name="owner"/>.</summary>
    private static UIViewController? Topmost(UIViewController owner)
    {
        var current = owner;
        while (current.PresentedViewController is { IsBeingDismissed: false } presented) current = presented;
        return current;
    }
}
