using System;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The person hub: who someone is, the latest messages with them, the files they sent and the shared meetings.
/// Each host owns one panel and reuses it, and its view model, for the next person; the host calls
/// <see cref="PersonHubViewModel.LoadAsync"/> when it opens the panel and <see cref="PersonHubViewModel.Detach"/> when it closes it.
/// </summary>
public sealed partial class PersonHubPanel : UserControl
{
    /// <summary>Shows the picture, name, contact lines and actions. Off where the host already shows the contact.</summary>
    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool ShowIdentity { get; set; }

    public PersonHubPanel()
    {
        InitializeComponent();

        // The panel owns the view model, so both live and die together.
        ViewModel.CloseRequested += ViewModelCloseRequested;
    }

    // Created outside the container: the root provider keeps every disposable transient it resolves until the
    // process ends, so every panel's view model and its services would otherwise live as long as the app.
    public PersonHubViewModel ViewModel { get; } =
        ActivatorUtilities.CreateInstance<PersonHubViewModel>(WinoApplication.Current.Services);

    /// <summary>Raised before a command navigates away, so the host closes its flyout.</summary>
    public event EventHandler? CloseRequested;

    public static string JoinDetails(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first))
            return second ?? string.Empty;

        return string.IsNullOrWhiteSpace(second) ? first : $"{first} · {second}";
    }

    public static string FormatSourceMail(string? subject)
        => string.IsNullOrWhiteSpace(subject) ? string.Empty : string.Format(Translator.PersonHub_FileFromMail, subject);

    public static string CopyText(string? value) => string.Format(Translator.PersonHub_CopyValue, value);

    public static Visibility IdentityVisibility(bool showIdentity, bool hasContent)
        => showIdentity && hasContent ? Visibility.Visible : Visibility.Collapsed;

    public static bool IsPlaceholderActive(bool isLoading, bool hasFirst, bool hasSecond)
        => isLoading && !hasFirst && !hasSecond;

    public static Visibility PlaceholderVisibility(bool isLoading, bool hasFirst, bool hasSecond)
        => IsPlaceholderActive(isLoading, hasFirst, hasSecond) ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility ContentVisibility(bool isLoading, bool hasFirst, bool hasSecond)
        => IsPlaceholderActive(isLoading, hasFirst, hasSecond) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility EmptyVisibility(bool isLoading, bool hasItems)
        => !isLoading && !hasItems ? Visibility.Visible : Visibility.Collapsed;

    private void ViewModelCloseRequested(object? sender, EventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void MessageClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PersonHubMessageRowViewModel row)
            ViewModel.OpenMailCommand.Execute(row);
    }

    private void FileClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PersonHubFileRowViewModel { IsBusy: false } row)
            ViewModel.OpenFileCommand.Execute(row);
    }

    private void MeetingClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PersonHubMeetingRowViewModel row)
            ViewModel.OpenMeetingCommand.Execute(row);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void CopyValueClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string value })
            ViewModel.CopyAddressCommand.Execute(value);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void OpenFileClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PersonHubFileRowViewModel row })
            ViewModel.OpenFileCommand.Execute(row);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void SaveFileClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PersonHubFileRowViewModel row })
            ViewModel.SaveFileCommand.Execute(row);
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void OpenFileMailClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: PersonHubFileRowViewModel row })
            ViewModel.OpenFileMailCommand.Execute(row);
    }
}
