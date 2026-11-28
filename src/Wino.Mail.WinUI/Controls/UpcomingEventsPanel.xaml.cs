using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.WinUI.Controls;

public sealed partial class UpcomingEventsPanel : UserControl, IShellSidePane
{
    public UpcomingEventsPanel()
    {
        InitializeComponent();
    }

    public UpcomingEventsPaneViewModel ViewModel { get; } =
        WinoApplication.Current.Services.GetRequiredService<UpcomingEventsPaneViewModel>();

    public event EventHandler? CloseRequested;

    public event EventHandler? AvailabilityChanged;

    public Task OnPaneOpenedAsync() => ViewModel.OpenAsync();

    public void OnPaneClosed() => ViewModel.Close();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.CloseRequested += ViewModelCloseRequested;
        ViewModel.AvailabilityChanged += ViewModelAvailabilityChanged;
        ViewModel.FollowAvailability();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.CloseRequested -= ViewModelCloseRequested;
        ViewModel.AvailabilityChanged -= ViewModelAvailabilityChanged;
        ViewModel.Dispose();
    }

    private void ViewModelCloseRequested(object? sender, EventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void ViewModelAvailabilityChanged(object? sender, EventArgs e)
        => DispatcherQueue.TryEnqueue(() => AvailabilityChanged?.Invoke(this, EventArgs.Empty));

    private void CloseClicked(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void EventClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: UpcomingEventItem item })
            ViewModel.OpenEventCommand.Execute(item);
    }

    private void JoinClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: UpcomingEventItem item })
            ViewModel.JoinEventCommand.Execute(item);
    }
}
