using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// Gives native list containers the typed summary supplied by their data template.
/// Setting a name only on the template root leaves ListViewItem peers reading the model type.
/// </summary>
public static class Accessibility
{
    // Attached properties require static accessors, which the instance dependency-property
    // generator does not support.
    public static readonly DependencyProperty ContainerNameProperty = DependencyProperty.RegisterAttached(
        "ContainerName", typeof(string), typeof(Accessibility), new PropertyMetadata(null, OnContainerNameChanged));

    public static string GetContainerName(DependencyObject element) => (string)element.GetValue(ContainerNameProperty);

    public static void SetContainerName(DependencyObject element, string value) => element.SetValue(ContainerNameProperty, value);

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static void OnContainerNameChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is FrameworkElement element)
        {
            element.Loaded -= OnTemplateLoaded;
            element.Loaded += OnTemplateLoaded;
            ApplyContainerName(element);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static void OnTemplateLoaded(object sender, RoutedEventArgs args) => ApplyContainerName((FrameworkElement)sender);

    [DynamicWindowsRuntimeCast(typeof(ListViewItem))]
    [DynamicWindowsRuntimeCast(typeof(ListViewHeaderItem))]
    private static void ApplyContainerName(FrameworkElement element)
    {
        for (DependencyObject? parent = element; parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ListViewItem or ListViewHeaderItem)
            {
                AutomationProperties.SetName(parent, GetContainerName(element) ?? string.Empty);
                return;
            }
        }
    }

    /// <summary>
    /// A command bar numbers only its AppBarButton and AppBarToggleButton commands for UI Automation, so a control in
    /// an AppBarElementContainer has no position and the others count past it. With this set, the visible primary
    /// commands, the controls in containers and the overflow button share one count, taken again when commands move
    /// in or out of the overflow or change visibility.
    /// </summary>
    public static readonly DependencyProperty NumbersContainedCommandsProperty = DependencyProperty.RegisterAttached(
        "NumbersContainedCommands", typeof(bool), typeof(Accessibility), new PropertyMetadata(false, OnNumbersContainedCommandsChanged));

    public static bool GetNumbersContainedCommands(DependencyObject element) => (bool)element.GetValue(NumbersContainedCommandsProperty);

    public static void SetNumbersContainedCommands(DependencyObject element, bool value) => element.SetValue(NumbersContainedCommandsProperty, value);

    private static readonly DependencyProperty IsVisibilityWatchedProperty = DependencyProperty.RegisterAttached(
        "IsVisibilityWatched", typeof(bool), typeof(Accessibility), new PropertyMetadata(false));

    [DynamicWindowsRuntimeCast(typeof(CommandBar))]
    private static void OnNumbersContainedCommandsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not CommandBar commandBar)
            return;

        commandBar.Loaded -= NumberedCommandBarLoaded;
        commandBar.SizeChanged -= NumberedCommandBarSizeChanged;
        commandBar.DynamicOverflowItemsChanging -= NumberedCommandBarOverflowChanging;

        if (args.NewValue is not true)
            return;

        commandBar.Loaded += NumberedCommandBarLoaded;
        commandBar.SizeChanged += NumberedCommandBarSizeChanged;
        commandBar.DynamicOverflowItemsChanging += NumberedCommandBarOverflowChanging;
    }

    [DynamicWindowsRuntimeCast(typeof(CommandBar))]
    private static void NumberedCommandBarLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is CommandBar commandBar)
            ScheduleCommandNumbering(commandBar);
    }

    [DynamicWindowsRuntimeCast(typeof(CommandBar))]
    private static void NumberedCommandBarSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is CommandBar commandBar)
            ScheduleCommandNumbering(commandBar);
    }

    // Raised before the commands move, so the numbers are taken once the move is done.
    private static void NumberedCommandBarOverflowChanging(CommandBar sender, DynamicOverflowItemsChangingEventArgs args)
        => ScheduleCommandNumbering(sender);

    private static void ScheduleCommandNumbering(CommandBar commandBar)
        => commandBar.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => NumberCommands(commandBar));

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(AppBarElementContainer))]
    [DynamicWindowsRuntimeCast(typeof(AppBarSeparator))]
    [DynamicWindowsRuntimeCast(typeof(Control))]
    [DynamicWindowsRuntimeCast(typeof(Button))]
    private static void NumberCommands(CommandBar commandBar)
    {
        var members = new List<Control>();

        foreach (var command in commandBar.PrimaryCommands)
        {
            if (command is not FrameworkElement element || element is AppBarSeparator)
                continue;

            WatchVisibility(commandBar, element);

            var target = element is AppBarElementContainer container ? container.Content as Control : element as Control;
            if (target is null)
                continue;

            if (element.Visibility != Visibility.Visible || command.IsInOverflow || !target.IsTabStop)
            {
                // An overflowed command is numbered by the command bar within the overflow menu.
                target.ClearValue(AutomationProperties.PositionInSetProperty);
                target.ClearValue(AutomationProperties.SizeOfSetProperty);
                continue;
            }

            members.Add(target);
        }

        if (commandBar.FindDescendants<Button>().FirstOrDefault(button => button.Name == "MoreButton") is { Visibility: Visibility.Visible } moreButton)
            members.Add(moreButton);

        for (var index = 0; index < members.Count; index++)
        {
            AutomationProperties.SetPositionInSet(members[index], index + 1);
            AutomationProperties.SetSizeOfSet(members[index], members.Count);
        }
    }

    private static void WatchVisibility(CommandBar commandBar, FrameworkElement element)
    {
        if ((bool)element.GetValue(IsVisibilityWatchedProperty))
            return;

        element.SetValue(IsVisibilityWatchedProperty, true);
        element.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => ScheduleCommandNumbering(commandBar));
    }
}
