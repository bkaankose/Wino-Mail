
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Account;

public sealed partial class ImapCalDavSettingsPage : ImapCalDavSettingsPageAbstract
{
    public ImapCalDavSettingsPage()
    {
        InitializeComponent();

        ViewModel.IsSecureSignInSupportedByHost = true;
        ViewModel.IsFeaturesStepSupportedByHost = true;

        ConnectionTestSummaryText.RegisterPropertyChangedCallback(TextBlock.TextProperty, ConnectionTestSummaryChanged);
    }

    public double GetContentMaxWidth(bool isSignInStepVisible) => isSignInStepVisible ? 440 : 1000;

    private void ConnectionTestSummaryChanged(DependencyObject sender, DependencyProperty property)
    {
        if (string.IsNullOrEmpty(ConnectionTestSummaryText.Text))
            return;

        DispatcherQueue.TryEnqueue(() => FrameworkElementAutomationPeer.CreatePeerForElement(ConnectionTestSummaryText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }
}
