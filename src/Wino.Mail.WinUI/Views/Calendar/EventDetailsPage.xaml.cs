using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Editor;
using Wino.Mail.Controls.Core.ContextFlyout;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Views.Abstract;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.Rendering;
using Wino.Mail.WinUI.Rendering;
using Wino.Tuval.WinUI;

using WinRT;

namespace Wino.Mail.WinUI.Views.Calendar;

public sealed partial class EventDetailsPage : EventDetailsPageAbstract,
    IRecipient<ApplicationThemeChanged>,
    IRecipient<CalendarDescriptionRenderingRequested>
{
    private readonly IPreferencesService _preferencesService = App.Current.Services.GetService<IPreferencesService>()!;
    private readonly MailView _descriptionView;
    private readonly EngineReaderPresentation _descriptionPresentation;
    private readonly EngineHtmlReaderSession _descriptionSession;

    public EventDetailsPage()
    {
        InitializeComponent();

        // The view is created here instead of in XAML: its public surface is engine types the XAML type table cannot describe.
        _descriptionView = new MailView();
        AutomationProperties.SetAutomationId(_descriptionView, "CalendarEventDescriptionRenderer");
        EventDescriptionHost.Children.Add(_descriptionView);

        _descriptionPresentation = new EngineReaderPresentation();
        _descriptionSession = new EngineHtmlReaderSession(
            _descriptionView,
            App.Current.Services.GetRequiredService<MailEngineHost>(),
            _descriptionPresentation);
        _descriptionSession.NavigationRequested += EventDetailsRenderer_NavigationRequested;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        _ = InitializeAndRenderAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        PersonHubFlyout.Hide();
        PersonHubFlyout.Panel.ViewModel.Detach();

        _descriptionSession.NavigationRequested -= EventDetailsRenderer_NavigationRequested;
        _ = _descriptionSession.DisposeAsync();
    }

    private void CustomizeRemindersClicked(object sender, RoutedEventArgs e)
    {
        // The editor is a dialog; the flyout closes first so it does not stay open behind it.
        EventDetailsReminderFlyout.Hide();
        ViewModel.EditRemindersCommand.Execute(null);
    }

    protected override void ReleasePageResources()
        => ReleaseTemplateSelector("RsvpStatusIconSelector");

    private async Task InitializeAndRenderAsync()
    {
        try
        {
            await _descriptionSession.InitializeAsync();
            await RenderDescriptionAsync();
        }
        catch (ObjectDisposedException ex)
        {
            Log.Debug(ex, "Calendar description renderer was already disposed.");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Calendar description rendering failed.");
        }
    }

    private async Task RenderDescriptionAsync()
    {
        if (DispatcherQueue != null && !DispatcherQueue.HasThreadAccess)
        {
            await DispatcherQueue.EnqueueAsync(RenderDescriptionAsync);
            return;
        }

        if (ViewModel?.CurrentEvent?.CalendarItem == null)
            return;

        ApplyDescriptionPresentation();

        var description = ViewModel.CurrentEvent.CalendarItem.Description ?? string.Empty;

        // The view has no height of its own, so an event without a description would show an empty block.
        EventDescriptionHost.Visibility = string.IsNullOrWhiteSpace(description) ? Visibility.Collapsed : Visibility.Visible;

        await _descriptionSession.RenderAsync(new HtmlMailReaderRequest(CalendarDescriptionHtml.ToHtml(description), RemoteContentPolicy.ImagesAndFontsAllowed));
    }

    private async void EventDetailsRenderer_NavigationRequested(object? sender, RendererNavigationRequestedEventArgs args)
    {
        try
        {
            (await ViewModel.OpenLinkAsync(args.Uri)).ThrowIfNotSucceeded();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to open a link from the calendar description renderer.");
        }
    }

    public ElementTheme GetDescriptionElementTheme(bool isDark) => isDark ? ElementTheme.Dark : ElementTheme.Light;

    private async Task UpdateEditorThemeAsync()
    {
        if (DispatcherQueue != null && !DispatcherQueue.HasThreadAccess)
        {
            await DispatcherQueue.EnqueueAsync(UpdateEditorThemeAsync);
            return;
        }

        ApplyDescriptionPresentation();
    }

    [DynamicWindowsRuntimeCast(typeof(SolidColorBrush))]
    private void ApplyDescriptionPresentation()
    {
        if (ViewModel is null)
            return;

        _descriptionPresentation.IsDark = ViewModel.IsDarkWebviewRenderer;

        _descriptionPresentation.SetTypography(_preferencesService.ReaderFont, _preferencesService.ReaderFontSize);
        _descriptionPresentation.ApplyTo(_descriptionView);
    }

    private void EventDescriptionHost_ActualThemeChanged(FrameworkElement sender, object args) => ApplyDescriptionPresentation();

    private void EventDescriptionHost_Loaded(object sender, RoutedEventArgs e)
    {
        _descriptionPresentation.HighContrastChanged -= DescriptionPresentation_HighContrastChanged;
        _descriptionPresentation.HighContrastChanged += DescriptionPresentation_HighContrastChanged;
        _descriptionPresentation.StartWatching(EventDescriptionHost.XamlRoot);
        ApplyDescriptionPresentation();
    }

    private void EventDescriptionHost_Unloaded(object sender, RoutedEventArgs e)
    {
        _descriptionPresentation.StopWatching();
        _descriptionPresentation.HighContrastChanged -= DescriptionPresentation_HighContrastChanged;
    }

    private void DescriptionPresentation_HighContrastChanged(object? sender, EventArgs e) => ApplyDescriptionPresentation();

    void IRecipient<ApplicationThemeChanged>.Receive(ApplicationThemeChanged message)
    {
        ViewModel.IsDarkWebviewRenderer = message.IsUnderlyingThemeDark;
        _ = ObserveRendererOperationAsync(UpdateEditorThemeAsync(), "Calendar description theme update failed.");
    }

    void IRecipient<CalendarDescriptionRenderingRequested>.Receive(CalendarDescriptionRenderingRequested message)
    {
        _ = ObserveRendererOperationAsync(RenderDescriptionAsync(), "Calendar description rendering failed.");
    }

    /// <summary>
    /// Observes fire-and-forget renderer work. A theme change or render request can arrive after
    /// OnNavigatedFrom disposed the renderer; that is expected teardown, not a failure.
    /// </summary>
    private static async Task ObserveRendererOperationAsync(Task operation, string failureMessage)
    {
        try
        {
            await operation;
        }
        catch (ObjectDisposedException ex)
        {
            Log.Debug(ex, "Calendar description renderer was already disposed.");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Calendar description renderer operation failed: {Operation}", failureMessage);
        }
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        WeakReferenceMessenger.Default.Register<ApplicationThemeChanged>(this);
        WeakReferenceMessenger.Default.Register<CalendarDescriptionRenderingRequested>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        WeakReferenceMessenger.Default.Unregister<ApplicationThemeChanged>(this);
        WeakReferenceMessenger.Default.Unregister<CalendarDescriptionRenderingRequested>(this);
    }

    private void AttachmentClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is CalendarAttachmentViewModel attachmentViewModel)
        {
            ViewModel?.OpenAttachmentCommand.Execute(attachmentViewModel);
        }
    }

    [DynamicWindowsRuntimeCast(typeof(ListViewBase))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void AttendeeClicked(object sender, ItemClickEventArgs e)
    {
        if (sender is not ListViewBase list || e.ClickedItem is not CalendarEventAttendee attendee)
            return;

        if (list.ContainerFromItem(attendee) is not FrameworkElement anchor)
            return;

        PersonHubFlyout.ShowFor(anchor, attendee.Email, attendee.Name, attendee.ResolvedContact, ViewModel?.CurrentEvent?.AssignedCalendar?.AccountId);
    }

    private void CalendarAttachmentContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: CalendarAttachmentViewModel attachment } target || ViewModel is null)
            return;

        WinoContextFlyoutHelper.Show(target, args, (ContextFlyoutMenuEntry[])
        [
            new ContextFlyoutCommandEntry
            {
                Text = Translator.Buttons_Open,
                Icon = new ContextFlyoutIcon(WinoIconGlyphs.GetGlyph(WinoIconGlyph.Open)),
                Command = ViewModel.OpenAttachmentCommand,
                CommandParameter = attachment,
                AutomationId = "EventAttachmentOpen"
            },
            new ContextFlyoutCommandEntry
            {
                Text = Translator.Buttons_Save,
                Icon = new ContextFlyoutIcon(WinoIconGlyphs.GetGlyph(WinoIconGlyph.Save)),
                Command = ViewModel.SaveAttachmentCommand,
                CommandParameter = attachment,
                Shortcut = new ContextFlyoutShortcut("Ctrl+S", "S", Control: true),
                AutomationId = "EventAttachmentSave"
            }
        ], FlyoutPlacementMode.Right);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void LinkedItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Wino.Mail.ViewModels.Links.LinkedItemViewModel item)
            ViewModel.OpenLinkedItemCommand.Execute(item);
    }
}
