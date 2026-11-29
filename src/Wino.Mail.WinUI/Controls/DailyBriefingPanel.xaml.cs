using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The local Daily Briefing surface, shown by <see cref="ShellSidePaneHost"/>.
/// </summary>
public sealed partial class DailyBriefingPanel : UserControl, IShellSidePane
{
    public DailyBriefingPanel()
    {
        InitializeComponent();
    }

    public DailyBriefingPanelViewModel ViewModel { get; } =
        WinoApplication.Current.Services.GetRequiredService<DailyBriefingPanelViewModel>();

    public event EventHandler? CloseRequested;

    public Task OnPaneOpenedAsync() => ViewModel.InitializeAsync();

    public void OnPaneClosed() => _ = ViewModel.MarkViewedAsync();

    [WinRT.DynamicWindowsRuntimeCast(typeof(Control))]
    public void FocusFirst()
    {
        if (FocusManager.FindFirstFocusableElement(this) is Control first)
            first.Focus(FocusState.Programmatic);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
        => ViewModel.CloseRequested += ViewModelCloseRequested;

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.CloseRequested -= ViewModelCloseRequested;
        ViewModel.Dispose();
    }

    private void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void ViewModelCloseRequested(object? sender, EventArgs e) => RequestClose();

    private void OpenMailClassificationClicked(object sender, RoutedEventArgs e)
    {
        RequestClose();
        WinoApplication.Current.Services.GetRequiredService<INavigationService>().Navigate(
            WinoPage.SettingsPage,
            new SettingsPageActivationContext(WinoPage.MailClassificationPage));
    }

    private void CloseClicked(object sender, RoutedEventArgs e) => RequestClose();

    private void PrimaryActionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DailyBriefingItem item })
            ViewModel.ExecutePrimaryActionCommand.Execute(item);
    }

    private void IgnoreClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DailyBriefingItem item })
            ViewModel.IgnoreCommand.Execute(item);
    }

    private void ToggleIgnoreInvoked(SwipeItem sender, SwipeItemInvokedEventArgs args)
    {
        if (args.SwipeControl.Tag is DailyBriefingItem item)
            ViewModel.IgnoreCommand.Execute(item);
    }
}
