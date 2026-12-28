using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media.Animation;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Navigation;

namespace Wino.Mail.WinUI.Models;

/// <summary>
/// What one shell window shows. Every mode can have its own window, so the mode, titles and reader flags
/// that used to live in the process-wide state service belong to the window.
/// </summary>
public sealed partial class ShellWindowState : ObservableObject
{
    /// <summary>The window's claim on a mode. At most one live shell window claims each mode.</summary>
    [ObservableProperty]
    public partial WinoApplicationMode Mode { get; set; } = WinoApplicationMode.Mail;

    /// <summary>The last mode other than Settings, which a window that shows Settings goes back to.</summary>
    public WinoApplicationMode HomeMode { get; private set; } = WinoApplicationMode.Mail;

    partial void OnModeChanged(WinoApplicationMode value)
    {
        if (value != WinoApplicationMode.Settings)
            HomeMode = value;
    }

    [ObservableProperty]
    public partial string AppModeTitle { get; set; } = Wino.NotificationHost.Contracts.ReleaseIdentity.Current.MailDisplayName;

    [ObservableProperty]
    public partial string CoreWindowTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsReadingMail { get; set; }

    [ObservableProperty]
    public partial bool IsReaderNarrowed { get; set; }

    private bool _isEventDetailsVisible;

    public bool IsEventDetailsVisible
    {
        get => _isEventDetailsVisible;
        set
        {
            if (SetProperty(ref _isEventDetailsVisible, value))
            {
                IsReaderNarrowed = value;
                IsReadingMail = value;
            }
        }
    }

    public NavigationTransitionInfo? PendingInnerShellTransition { get; set; }

    public NavigationResult? PendingNavigationResult { get; set; }
}
