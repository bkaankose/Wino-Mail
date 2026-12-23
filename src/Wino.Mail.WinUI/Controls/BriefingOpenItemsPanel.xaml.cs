using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The open items briefing, shown by <see cref="ShellSidePaneHost"/> in place of <see cref="DailyBriefingPanel"/> while the
/// hidden briefing switch is on.
/// </summary>
public sealed partial class BriefingOpenItemsPanel : UserControl, IShellSidePane
{
    public BriefingOpenItemsPanel()
    {
        InitializeComponent();
    }

    public BriefingOpenItemsPanelViewModel ViewModel { get; } =
        WinoApplication.Current.Services.GetRequiredService<BriefingOpenItemsPanelViewModel>();

    public event EventHandler? CloseRequested;

    public Task OnPaneOpenedAsync() => ViewModel.InitializeAsync();

    public void OnPaneClosed() => _ = ViewModel.MarkSeenAsync();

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

    private void CloseClicked(object sender, RoutedEventArgs e) => RequestClose();

    private void UndoBar_PointerEntered(object sender, PointerRoutedEventArgs e) => ViewModel.HoldUndo(true);

    private void UndoBar_PointerExited(object sender, PointerRoutedEventArgs e) => ViewModel.HoldUndo(false);

    private void GroupClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemGroupViewModel group })
            ViewModel.ToggleGroupCommand.Execute(group);
    }

    private void ToggleDoneClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemViewModel item })
            ViewModel.ToggleDoneCommand.Execute(item);
    }

    private void DetailsClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemViewModel item })
            ViewModel.ToggleDetailsCommand.Execute(item);
    }

    private void ActionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemViewModel item })
            ViewModel.ExecuteActionCommand.Execute(item);
    }

    private void OpenMailClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemViewModel item })
            ViewModel.OpenMailCommand.Execute(item);
    }

    private void LineMailClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemMailViewModel mail })
            ViewModel.OpenLineMailCommand.Execute(mail);
    }

    private void CopyValueClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: BriefingOpenItemValueViewModel value })
            ViewModel.CopyValueCommand.Execute(value);
    }
}
