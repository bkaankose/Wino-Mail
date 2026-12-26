using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>A state pill of the Storage page: a tinted background and a dot in the tone's color beside the text.</summary>
public sealed partial class StorageStatusPill : UserControl
{
    [GeneratedDependencyProperty]
    public partial StorageStatusTone Tone { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string Text { get; set; }

    public StorageStatusPill()
    {
        InitializeComponent();
    }

    public Visibility GetToneVisibility(StorageStatusTone tone, int visibleTone)
        => (int)tone == visibleTone ? Visibility.Visible : Visibility.Collapsed;

    partial void OnTextChanged(string newValue) => AutomationProperties.SetName(this, newValue ?? string.Empty);
}
