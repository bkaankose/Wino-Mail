using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Account;

public sealed partial class ImapCalDavSettingsPage : ImapCalDavSettingsPageAbstract
{
    private bool _isStepFocusQueued;

    public ImapCalDavSettingsPage()
    {
        InitializeComponent();

        ViewModel.IsSecureSignInSupportedByHost = true;
        ViewModel.IsFeaturesStepSupportedByHost = true;

        ConnectionTestSummaryText.RegisterPropertyChangedCallback(TextBlock.TextProperty, ConnectionTestSummaryChanged);
    }

    public double GetContentMaxWidth(bool isSignInStepVisible) => isSignInStepVisible ? 440 : 1000;

    private void SettingsPageLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= ViewModelPropertyChanged;
        ViewModel.PropertyChanged += ViewModelPropertyChanged;
    }

    private void SettingsPageUnloaded(object sender, RoutedEventArgs e)
        => ViewModel.PropertyChanged -= ViewModelPropertyChanged;

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(ViewModel.CurrentSetupStep) or nameof(ViewModel.SignInStage)) || _isStepFocusQueued)
            return;

        _isStepFocusQueued = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, FocusCurrentStep);
    }

    // The wizard's steps share this page, so no navigation moves focus: the Continue or Back button that changed the
    // step keeps it and a screen reader hears nothing. Focus moves into the step on screen, which reads its first field.
    private void FocusCurrentStep()
    {
        _isStepFocusQueued = false;

        if (!IsLoaded || !ViewModel.IsCreateMode)
            return;

        var stepPanel = FeaturesStepPanel.Visibility == Visibility.Visible ? FeaturesStepPanel
            : SignInStepPanel.Visibility == Visibility.Visible ? SignInStepPanel
            : ServersStepPanel.Visibility == Visibility.Visible ? ServersStepPanel
            : null;

        if (stepPanel is null)
            return;

        var focused = KeyboardFocusRecovery.GetFocusedElement(XamlRoot);
        if (KeyboardFocusRecovery.IsWithin(focused, stepPanel))
            return;

        if (FocusManager.FindFirstFocusableElement(stepPanel) is { } target)
            KeyboardFocusRecovery.TryFocus(target);
    }

    private void ConnectionTestSummaryChanged(DependencyObject sender, DependencyProperty property)
    {
        if (string.IsNullOrEmpty(ConnectionTestSummaryText.Text))
            return;

        DispatcherQueue.TryEnqueue(() => FrameworkElementAutomationPeer.CreatePeerForElement(ConnectionTestSummaryText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }
}
