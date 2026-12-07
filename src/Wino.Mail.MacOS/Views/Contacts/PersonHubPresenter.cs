using AppKit;
using CoreGraphics;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Contacts;

/// <summary>
/// Shows the person hub in a popover, from the reader's sender and recipients, the Contacts detail pane, event
/// attendees, compose recipient tokens and the mail list's context menu. A Mac shows one transient popover at a
/// time, so one hub (view model and controller, resolved once and reused) serves every surface: opening it
/// for another person while it shows moves the popover and loads that person.
/// </summary>
public sealed class PersonHubPresenter
{
    private readonly IServiceProvider _services;
    private readonly MacSenderPictureProvider _pictures;
    private readonly IWinoLogger _logger;
    private PersonHubViewModel? _viewModel;
    private PersonHubViewController? _controller;
    private NSPopover? _popover;
    private WeakReference<NSView>? _anchor;

    public PersonHubPresenter(IServiceProvider services, MacSenderPictureProvider pictures, IWinoLogger logger)
    {
        _services = services;
        _pictures = pictures;
        _logger = logger;
    }

    public bool IsShown => _popover?.Shown == true;

    /// <summary>
    /// Opens the hub next to <paramref name="anchor"/> (its bounds, or <paramref name="rect"/> in its coordinates)
    /// and loads the person. Needs an address or a saved contact.
    /// </summary>
    public void Show(NSView anchor, string? address, string? displayName, AccountContact? contact = null, Guid? accountId = null,
        CGRect? rect = null, NSRectEdge edge = NSRectEdge.MaxYEdge)
    {
        if (anchor.Window is null) return;
        if (string.IsNullOrWhiteSpace(address) && string.IsNullOrWhiteSpace(contact?.PrimaryEmailAddress)) return;

        var (viewModel, controller, popover) = Ensure();
        controller.PrepareForPerson();
        // Showing an open popover again only moves it; the view model supersedes the previous person.
        popover.Show(rect ?? anchor.Bounds, anchor, edge);
        _anchor = new WeakReference<NSView>(anchor);
        Run(viewModel.LoadAsync(address, displayName, contact, accountId));
    }

    public void Close()
    {
        if (_popover is { Shown: true } popover) popover.Close();
    }

    /// <summary>Closes the hub when it was opened from inside <paramref name="root"/>, for a page that changes or goes away.</summary>
    public void CloseIfAnchoredIn(NSView? root)
    {
        if (root is null || _popover is not { Shown: true }) return;
        if (_anchor is null || !_anchor.TryGetTarget(out var anchor) || anchor.Handle == IntPtr.Zero) Close();
        else if (root.Handle != IntPtr.Zero && anchor.IsDescendantOf(root)) Close();
    }

    private (PersonHubViewModel, PersonHubViewController, NSPopover) Ensure()
    {
        if (_viewModel is not null && _controller is not null && _popover is not null) return (_viewModel, _controller, _popover);

        var viewModel = _viewModel = _services.GetRequiredService<PersonHubViewModel>();
        var controller = _controller = new PersonHubViewController(viewModel, _pictures, _logger);
        viewModel.CloseRequested += (_, _) => Close();
        _pictures.PictureChanged += (_, address) => controller.PictureChanged(address);
        WinoStyle.AccentChanged += (_, _) => controller.RefreshAccent();

        var popover = _popover = new NSPopover
        {
            Behavior = NSPopoverBehavior.Transient,
            Animates = true,
            ContentViewController = controller,
            ContentSize = new CGSize(PersonHubViewController.HubWidth, PersonHubViewController.HubHeight),
            Delegate = new HubPopoverDelegate(this)
        };
        return (viewModel, controller, popover);
    }

    private void Closed()
    {
        // A popover moved to another person stays shown; only a real dismissal stops listening.
        if (_popover is { Shown: true }) return;
        _anchor = null;
        _viewModel?.Detach();
    }

    private async void Run(Task task)
    {
        try { await task; }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(PersonHubPresenter)); }
    }

    private sealed class HubPopoverDelegate(PersonHubPresenter owner) : NSPopoverDelegate
    {
        public override void DidClose(Foundation.NSNotification notification) => owner.Closed();
    }
}
