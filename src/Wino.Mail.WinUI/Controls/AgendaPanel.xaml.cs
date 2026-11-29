using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using WinRT;

namespace Wino.Mail.WinUI.Controls;

public sealed partial class AgendaPanel : UserControl, IShellSidePane
{
    public AgendaPanel()
    {
        InitializeComponent();
    }

    public AgendaPaneViewModel ViewModel { get; } =
        WinoApplication.Current.Services.GetRequiredService<AgendaPaneViewModel>();

    public event EventHandler? CloseRequested;

    public event EventHandler? AvailabilityChanged;

    public Task OnPaneOpenedAsync() => ViewModel.OpenAsync();

    public void OnPaneClosed() => ViewModel.Close();

    public void FocusFirst() => NewEventButton.Focus(FocusState.Programmatic);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.CloseRequested += ViewModelCloseRequested;
        ViewModel.AvailabilityChanged += ViewModelAvailabilityChanged;
        ViewModel.PropertyChanged += ViewModelPropertyChanged;
        ViewModel.FollowAvailability();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.CloseRequested -= ViewModelCloseRequested;
        ViewModel.AvailabilityChanged -= ViewModelAvailabilityChanged;
        ViewModel.PropertyChanged -= ViewModelPropertyChanged;
        ViewModel.Dispose();
    }

    private void ViewModelCloseRequested(object? sender, EventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void ViewModelAvailabilityChanged(object? sender, EventArgs e)
        => DispatcherQueue.TryEnqueue(() => AvailabilityChanged?.Invoke(this, EventArgs.Empty));

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        var announced = e.PropertyName switch
        {
            nameof(AgendaPaneViewModel.IsLoading) when ViewModel.IsLoading => LoadingText,
            nameof(AgendaPaneViewModel.IsEmpty) when ViewModel.IsEmpty => EmptyText,
            nameof(AgendaPaneViewModel.HasLoadError) when ViewModel.HasLoadError => ErrorText,
            _ => null
        };

        if (announced is not null)
            DispatcherQueue.TryEnqueue(() => FrameworkElementAutomationPeer.FromElement(announced)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }

    private void CloseClicked(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    [DynamicWindowsRuntimeCast(typeof(Grid))]
    [DynamicWindowsRuntimeCast(typeof(Canvas))]
    [DynamicWindowsRuntimeCast(typeof(Line))]
    private void ShowAsBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not Grid bar)
            return;

        foreach (var child in bar.Children)
        {
            if (child is not Canvas canvas)
                continue;

            foreach (var canvasChild in canvas.Children)
            {
                if (canvasChild is Line line)
                    line.Y2 = e.NewSize.Height;
            }
        }
    }

    private void EventClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AgendaPaneItem item })
            ViewModel.OpenEventCommand.Execute(item);
    }

    private void JoinClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: AgendaPaneItem item })
            ViewModel.JoinEventCommand.Execute(item);
    }
}
