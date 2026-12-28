using Wino.Mail.WinUI.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Mail.WinUI.Services.Companion;
using Wino.Mail.WinUI.Services.Mcp;
using Wino.Mail.WinUI.Services.Voice;
using Wino.Mail.ViewModels.Companion;
using Wino.Mail.ViewModels.Voice;
using Wino.Platform.Windows.Interfaces;

namespace Wino.Mail.WinUI.Services;

internal sealed class MainTrayController
{
    private readonly NativeTrayIcon _icon;
    private readonly ICompanionService _companion;
    private readonly Func<Task> _openMail;
    private readonly Func<WinoApplicationMode, Task> _openMode;
    private readonly Func<Task> _exit;
    private readonly IAppModeReadinessService _appModeReadinessService;
    private readonly VoiceAssistantActivation _voiceActivation;
    private readonly McpApprovalService? _approvals;
    private VoiceBubbleService? _voice;
    private CancellationTokenSource? _pendingToggle;
    private volatile bool _isCalendarModeVisible = true;
    private volatile bool _isPeopleModeVisible = true;
    private volatile bool _isTasksModeVisible = true;
    private bool _isCompanionEnabled;
    private bool _isHotKeyEnabled;
    private HotKeyGesture _hotKey = HotKeyGesture.Default;

    public MainTrayController(DispatcherQueue dispatcher, IServiceProvider services,
        INativeAppService nativeAppService,
        DateTimeOffset sessionStartedAtUtc,
        CompanionNavigationCallbacks navigation,
        Func<Task> openMail, Func<WinoApplicationMode, Task> openMode, Func<Task> exit)
    {
        _openMail = openMail;
        _openMode = openMode;
        _exit = exit;
        _appModeReadinessService = services.GetRequiredService<IAppModeReadinessService>();
        _appModeReadinessService.ReadinessInvalidated += AppModeReadinessInvalidated;
        _ = RefreshModeMenuVisibilityAsync();
        _icon = new NativeTrayIcon(
            dispatcher,
            Path.Combine(AppContext.BaseDirectory, "Assets", "Wino_Icon.ico"),
            "Wino Mail",
            BuildMenu,
            ToggleFlyoutAsync,
            OpenMailAsync,
            PrepareForTrayInteraction,
            Path.Combine(AppContext.BaseDirectory, "Assets", "Wino_Icon_Unread.ico"));
        _companion = new CompanionService(
            services,
            dispatcher,
            nativeAppService,
            sessionStartedAtUtc,
            () => _icon.TryGetIconRect(out var rect) ? (true, rect) : (false, default),
            navigation);
        _companion.SessionDisabled += CompanionSessionDisabled;
        _icon.TaskbarRecreated += TrayIconTaskbarRecreated;
        _icon.Show();

        _voiceActivation = new VoiceAssistantActivation(
            services,
            action =>
            {
                if (dispatcher.HasThreadAccess)
                    action();
                else
                    dispatcher.TryEnqueue(() => action());
            },
            () => CreateVoice(services, dispatcher, nativeAppService),
            DisposeVoice);
        _voiceActivation.Start();

        try
        {
            _approvals = new McpApprovalService(services, dispatcher, nativeAppService, () => _icon.TryGetIconRect(out var rect) ? rect : null);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to create the approval window of the MCP server. AI apps can only read.");
        }
    }

    private void CreateVoice(IServiceProvider services, DispatcherQueue dispatcher, INativeAppService nativeAppService)
    {
        if (_voice is not null)
            return;

        try
        {
            _voice = new VoiceBubbleService(
                services,
                dispatcher,
                nativeAppService,
                () => _icon.TryGetIconRect(out var rect) ? rect : null);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to create the voice bubble. Continuing without it.");
        }
    }

    private void DisposeVoice()
    {
        var voice = _voice;
        _voice = null;
        voice?.Dispose();
    }

    public Task SetCompanionEnabledAsync(bool enabled)
    {
        _isCompanionEnabled = enabled;
        _icon.TrySetHotKey(enabled && _isHotKeyEnabled ? _hotKey : null);
        return _companion.SetEnabledAsync(enabled);
    }

    public bool TryConfigureHotKey(bool enabled, HotKeyGesture gesture)
    {
        var normalized = gesture.Normalize();
        if (!normalized.IsValid)
            return false;

        if (_isCompanionEnabled && !_icon.TrySetHotKey(enabled ? normalized : null))
            return false;

        _isHotKeyEnabled = enabled;
        _hotKey = normalized;
        return true;
    }

    public bool TryConfigureVoiceHotKey(bool enabled, HotKeyGesture gesture, Wino.Mail.Controls.Core.VoiceBubble.VoiceBubbleInputMode mode = Wino.Mail.Controls.Core.VoiceBubble.VoiceBubbleInputMode.Voice)
        => _voice?.TryConfigureHotKey(mode, enabled, gesture) ?? VoiceBubbleHost.IsRegistrable(gesture.Normalize(), out _);

    public Task SetReadinessAsync(CompanionReadinessState state) => _companion.SetReadinessAsync(state);

    public void SetUnreadIndicator(bool isVisible) => _icon.SetUnreadIndicator(isVisible);

    public async Task ShutdownAsync()
    {
        _companion.SessionDisabled -= CompanionSessionDisabled;
        _icon.TaskbarRecreated -= TrayIconTaskbarRecreated;
        _appModeReadinessService.ReadinessInvalidated -= AppModeReadinessInvalidated;
        _voiceActivation.Dispose();
        _approvals?.Dispose();
        await _companion.ShutdownAsync();
        _icon.Dispose();
    }

    private async Task ToggleFlyoutAsync()
    {
        if (!_isCompanionEnabled || !_companion.IsAvailableForSession)
        {
            await OpenMailAsync();
            return;
        }

        var cancellation = new CancellationTokenSource();
        _pendingToggle = cancellation;

        try
        {
            await _companion.ToggleAsync(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_pendingToggle, cancellation))
                _pendingToggle = null;

            cancellation.Dispose();
        }
    }

    private void PrepareForTrayInteraction() => _companion.PrepareForTrayInteraction();

    private Task HideFlyoutAsync()
    {
        // The single click of a slow double-click may still be loading the flyout. Stop it from
        // appearing once the double-click or the context menu has taken over.
        _pendingToggle?.Cancel();
        _companion.Hide();
        return Task.CompletedTask;
    }

    private void TrayIconTaskbarRecreated(object? sender, EventArgs args) => _companion.RepositionIfOpen();

    private void CompanionSessionDisabled(object? sender, string message)
        => _icon.ShowNotification(Translator.Companion_DisabledTitle, message);

    private async Task OpenMailAsync()
    {
        _ = HideFlyoutAsync();
        await _openMail();
    }

    private void AppModeReadinessInvalidated(object? sender, EventArgs e) => _ = RefreshModeMenuVisibilityAsync();

    private async Task RefreshModeMenuVisibilityAsync()
    {
        var visibility = await _appModeReadinessService.GetVisibilityAsync();
        _isCalendarModeVisible = visibility.IsVisible(WinoApplicationMode.Calendar);
        _isPeopleModeVisible = visibility.IsVisible(WinoApplicationMode.Contacts);
        _isTasksModeVisible = visibility.IsVisible(WinoApplicationMode.Tasks);
    }

    private IReadOnlyList<NativeTrayIcon.NativeTrayMenuItem> BuildMenu()
    {
        _ = HideFlyoutAsync();

        var items = new List<NativeTrayIcon.NativeTrayMenuItem>
        {
            new(Translator.SystemTrayMenu_ShowWino, OpenMailAsync, IsDefault: true)
        };

        if (_isCalendarModeVisible)
            items.Add(new(Translator.SystemTrayMenu_ShowWinoCalendar, () => _openMode(WinoApplicationMode.Calendar)));

        if (_isPeopleModeVisible)
            items.Add(new(Translator.SystemTrayMenu_ShowWinoPeople, () => _openMode(WinoApplicationMode.Contacts)));

        if (_isTasksModeVisible)
            items.Add(new(Translator.SystemTrayMenu_ShowWinoToDo, () => _openMode(WinoApplicationMode.Tasks)));

        items.Add(NativeTrayIcon.NativeTrayMenuItem.Separator());
        items.Add(new(Translator.SystemTrayMenu_ExitWino, _exit));
        return items;
    }
}
