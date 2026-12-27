#nullable enable
using System;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Serilog;
using Windows.System;
using Wino.Editor;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Mcp;
using Wino.Mail.WinUI.Helpers;
using Wino.Tuval.WinUI;

namespace Wino.Mail.WinUI.Views.Mcp;

/// <summary>The content of the small approval window: one request of an AI app, with the mail as it goes out.</summary>
public sealed partial class McpApprovalView : UserControl
{
    private readonly EngineReaderPresentation _presentation = new();
    private readonly EngineHtmlReaderSession _session;
    private bool _isRenderWaitingForSize;

    internal McpApprovalView(McpApprovalViewModel viewModel, MailEngineHost engineHost)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // Created here instead of in XAML: the public surface of the view is engine types the XAML type table cannot describe.
        var mailView = new MailView();
        AutomationProperties.SetAutomationId(mailView, "McpApprovalMail");
        MailHost.Child = mailView;
        _session = new EngineHtmlReaderSession(mailView, engineHost, _presentation);

        MailHost.SizeChanged += OnMailHostSizeChanged;
        ViewModel.RequestChanged += OnRequestChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public McpApprovalViewModel ViewModel { get; }

    internal bool IsDark
    {
        set
        {
            _presentation.IsDark = value;
            if (ViewModel.HasMail)
                RenderMail();
        }
    }

    internal double MaximumContentHeight
    {
        set => ContentScroller.MaxHeight = value;
    }

    internal void Announce()
        => FrameworkElementAutomationPeer.CreatePeerForElement(TitleText)?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, ViewModel.Title, "McpApproval");

    internal void Close()
    {
        ViewModel.RequestChanged -= OnRequestChanged;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _ = _session.DisposeAsync();
    }

    private void OnRequestChanged(object? sender, EventArgs e)
    {
        ContentScroller.ChangeView(null, 0, null, true);
        RenderMail();
    }

    private void OnMailHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_isRenderWaitingForSize || e.NewSize.Width <= 0)
            return;

        _isRenderWaitingForSize = false;
        RenderMail();
    }

    private async void RenderMail()
    {
        // A mail loaded before the first layout keeps the engine's default width and does not wrap.
        if (ViewModel.HasMail && MailHost.ActualWidth <= 0)
        {
            _isRenderWaitingForSize = true;
            return;
        }

        try
        {
            // Web pictures stay blocked: loading one would already send data out, before the user agreed to anything.
            if (ViewModel.Mail is { } mail)
                await _session.RenderAsync(new HtmlMailReaderRequest(mail.Html, RemoteContentPolicy.Blocked));
            else
                await _session.ClearAsync();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The mail in the approval window could not be shown.");
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(McpApprovalViewModel.IsUnlocking) && ViewModel.IsPinVisible && ViewModel.HasMail)
            DispatcherQueue.TryEnqueue(() => PinBox.Focus(FocusState.Programmatic));
    }

    private void PinBox_PasswordChanged(object sender, RoutedEventArgs e) => AppLockPinInput.KeepDigitsOnly(PinBox);

    private void PinBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !ViewModel.AcceptCommand.CanExecute(null))
            return;

        e.Handled = true;
        ViewModel.AcceptCommand.Execute(null);
    }
}
