using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Wino.Core.Domain.Entities.Shared;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// A flyout that hosts one <see cref="PersonHubPanel"/>. A page declares it once in its resources and
/// shows it for whichever person is clicked; the panel and its view model are reused.
/// </summary>
public sealed partial class PersonHubFlyout : Flyout
{
    private int _requestedShow;
    private int _openedShow;

    public PersonHubFlyout()
    {
        Panel = new PersonHubPanel
        {
            Width = 400,
            MaxHeight = 560
        };

        Content = Panel;
        Placement = FlyoutPlacementMode.Bottom;

        Panel.CloseRequested += PanelCloseRequested;
        Opened += FlyoutOpened;
        Closed += FlyoutClosed;
    }

    public PersonHubPanel Panel { get; }

    /// <summary>Loads the person and opens the flyout at <paramref name="anchor"/>.</summary>
    public void ShowFor(FrameworkElement anchor, string? address, string? displayName, AccountContact? contact = null, Guid? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(anchor);

        if (string.IsNullOrWhiteSpace(address) && contact is null)
            return;

        _requestedShow++;
        _ = Panel.ViewModel.LoadAsync(address, displayName, contact, accountId);

        ShowAt(anchor);
    }

    private void PanelCloseRequested(object? sender, EventArgs e) => Hide();

    private void FlyoutOpened(object? sender, object e) => _openedShow = _requestedShow;

    // Showing it again while open closes the previous presentation after the new load has started;
    // that close must not detach the new person.
    private void FlyoutClosed(object? sender, object e)
    {
        if (_openedShow == _requestedShow)
            Panel.ViewModel.Detach();
    }
}
