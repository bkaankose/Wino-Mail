using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.PersonHub;

/// <summary>
/// The person hub in a popover (Windows InternetAddressTemplate flyout, macOS contact card): the reader's sender and
/// recipients, event attendees, composer chips and the mail list's "Show person". One <see cref="PersonHubViewModel"/>
/// and one <see cref="PersonHubView"/> per host, created at the first <see cref="Show"/> from the host's page scope and
/// reused for the next person; a new popover is made per show. Showing loads the person, closing detaches the
/// ViewModel (gathering goes on in the shared service), and a command that navigates away closes the popover.
/// </summary>
internal sealed class PersonHubPopover : IDisposable
{
    private readonly Func<IServiceProvider?> _services;
    private readonly Action<Exception> _error;
    private PersonHubViewModel? _viewModel;
    private PersonHubView? _view;
    private EventHandler? _closeRequested;
    private Gtk.Popover? _popover;
    private readonly List<IDisposable> _subscriptions = [];
    private bool _disposed;

    /// <param name="services">The host's page scope; the ViewModel is disposed with it. Read at the first show.</param>
    public PersonHubPopover(Func<IServiceProvider?> services, Action<Exception> error)
    {
        _services = services;
        _error = error;
        WinoLiveObjects.Track(this);
    }

    public bool IsShown => _popover?.GetVisible() == true;

    internal PersonHubView? View => _view;

    /// <param name="pointingTo">A point of <paramref name="anchor"/> to point at; the whole anchor when null.</param>
    public void Show(Gtk.Widget anchor, string? name, string? address, AccountContact? contact = null, Guid? accountId = null, (double X, double Y)? pointingTo = null)
    {
        if (_disposed || anchor.GetRoot() is null) return;
        if (string.IsNullOrWhiteSpace(address) && contact is null) return;
        if (!EnsureView() || _view is not { } view || _viewModel is not { } viewModel) return;

        if (_popover is { } previous)
        {
            previous.Popdown();
            Teardown(previous);
        }
        HostOf(view.Root)?.SetChild(null);

        var popover = Gtk.Popover.New();
        popover.AddCssClass("wino-person-hub-popover");
        popover.SetChild(view.Root);
        popover.SetPosition(Gtk.PositionType.Bottom);
        popover.SetAutohide(true);
        popover.SetParent(anchor);
        if (pointingTo is { } point)
        {
            popover.SetPointingTo(new Gdk.Rectangle
            {
                X = (int)Math.Round(point.X),
                Y = (int)Math.Round(point.Y),
                Width = 1,
                Height = 1,
            });
        }
        _popover = popover;
#if DEBUG
        DebugLast = new WeakReference<PersonHubPopover>(this);
#endif
        _subscriptions.Add(GtkSignals.Connect<Gtk.Popover>(h => popover.OnClosed += h, h => popover.OnClosed -= h, (_, _) => Teardown(popover)));

        Observe(viewModel.LoadAsync(address, name, contact, accountId));
        popover.Popup();
    }

    public void Close() => _popover?.Popdown();

    public void Dispose()
    {
        if (_disposed) return;
        Close();
        if (_popover is { } popover) Teardown(popover);
        _disposed = true;
        if (_viewModel is { } viewModel)
        {
            if (_closeRequested is { } handler) viewModel.CloseRequested -= handler;
            viewModel.Detach();
        }
        _view?.Dispose();
        _view = null;
        _viewModel = null;
    }

    internal string Describe() => $"shown={IsShown} {(_view?.Describe() ?? "view=none")}";

#if DEBUG
    /// <summary>The popover that showed last, for <c>debug-person-hub</c>.</summary>
    internal static WeakReference<PersonHubPopover>? DebugLast { get; private set; }

    internal Gtk.Popover? DebugPopover => _popover;
#endif

    private bool EnsureView()
    {
        if (_view is not null) return true;
        if (_services() is not { } services) return false;
        try
        {
            var viewModel = services.GetRequiredService<PersonHubViewModel>();
            var view = new PersonHubView(viewModel, services.GetRequiredService<IDispatcher>(), services.GetRequiredService<LinuxSenderPictureProvider>(),
                _error, PersonHubViewMode.Popover);
            _closeRequested = (_, _) => Close();
            viewModel.CloseRequested += _closeRequested;
            _viewModel = viewModel;
            _view = view;
            return true;
        }
        catch (Exception exception)
        {
            _error(exception);
            return false;
        }
    }

    private void Teardown(Gtk.Popover popover)
    {
        if (!ReferenceEquals(_popover, popover)) return;
        _popover = null;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _viewModel?.Detach();
        // GTK still uses the popover after its closed signal; it leaves its anchor one main-loop turn later.
        MainLoop.Post(() =>
        {
            if (_view is { } view && ReferenceEquals(HostOf(view.Root), popover)) popover.SetChild(null);
            popover.Unparent();
        });
    }

    // A popover parents its child to an internal contents widget, so the view's parent is never the popover itself.
    private static Gtk.Popover? HostOf(Gtk.Widget root)
    {
        for (var parent = root.GetParent(); parent is not null; parent = parent.GetParent())
        {
            if (parent is Gtk.Popover popover) return popover;
        }
        return null;
    }

    private async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { if (!_disposed) _error(exception); }
    }
}
