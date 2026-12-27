using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>A status in the WinUI way: an InfoBadge in the tone's color, or a progress ring, with plain text beside it.</summary>
public sealed partial class StatusLabel : UserControl
{
    [GeneratedDependencyProperty]
    public partial StatusTone Tone { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string Text { get; set; }

    [GeneratedDependencyProperty]
    public partial bool IsBusy { get; set; }

    public StatusLabel()
    {
        InitializeComponent();
    }

    public Visibility GetToneVisibility(StatusTone tone, bool isBusy, int visibleTone)
        => !isBusy && (int)tone == visibleTone ? Visibility.Visible : Visibility.Collapsed;

    partial void OnTextChanged(string newValue) => AutomationProperties.SetName(this, newValue ?? string.Empty);
}
