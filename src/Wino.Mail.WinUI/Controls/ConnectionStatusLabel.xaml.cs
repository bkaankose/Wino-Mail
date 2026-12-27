using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The result of a server connection test: not tested, testing, connected, or failed.
/// </summary>
public sealed partial class ConnectionStatusLabel : UserControl
{
    [GeneratedDependencyProperty]
    public partial ConnectionTestState State { get; set; }

    public ConnectionStatusLabel()
    {
        InitializeComponent();
        AutomationProperties.SetName(this, GetText(State));
    }

    public bool IsTesting(ConnectionTestState state) => state == ConnectionTestState.Testing;

    public StatusTone GetTone(ConnectionTestState state) => state switch
    {
        ConnectionTestState.Succeeded => StatusTone.Success,
        ConnectionTestState.Failed => StatusTone.Critical,
        _ => StatusTone.Neutral
    };

    public string GetText(ConnectionTestState state) => state switch
    {
        ConnectionTestState.Testing => Translator.ImapSetup_StatusTesting,
        ConnectionTestState.Succeeded => Translator.ImapSetup_StatusConnected,
        ConnectionTestState.Failed => Translator.ImapSetup_StatusFailed,
        _ => Translator.ImapSetup_StatusNotTested
    };

    partial void OnStateChanged(ConnectionTestState newValue) => AutomationProperties.SetName(this, GetText(newValue));
}
