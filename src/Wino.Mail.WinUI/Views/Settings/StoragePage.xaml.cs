using System;
using Microsoft.UI.Xaml;
using Wino.Mail.ViewModels;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class StoragePage : StoragePageAbstract
{
    public StoragePage()
    {
        InitializeComponent();
    }

    /// <summary>Visible when the state is one of the names in <paramref name="states"/>, separated by '|'.</summary>
    public static Visibility HealthVisibility(StorageHealthState state, string states)
        => Array.IndexOf(states.Split('|'), state.ToString()) >= 0 ? Visibility.Visible : Visibility.Collapsed;

    public static bool IsHealthWorking(StorageHealthState state)
        => state is StorageHealthState.Rebuilding or StorageHealthState.Working;
}
