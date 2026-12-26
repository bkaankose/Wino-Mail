using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.WinUI.Helpers;

namespace Wino.Mail.WinUI.Views.Mail;

public sealed partial class MailRenderingPage : IAccessibilityPaneHost
{
    private static readonly TimeSpan MessageTextLoadTimeout = TimeSpan.FromSeconds(10);

    private readonly AccessibilityBehavior _accessibility = App.Current.Services.GetRequiredService<AccessibilityBehavior>();
    private List<(UIElement Element, KeyboardNavigationMode TabMode, XYFocusKeyboardNavigationMode ArrowMode)>? _originalTabStops;

    /// <summary>In a pop-out window the pane keys alternate between the header and the message text.</summary>
    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    (AccessibilityPane[])[
        new(AccessibilityPaneKind.Header, RendererGridFrame, FocusReaderHeader),
        new(AccessibilityPaneKind.Body, MailRendererHost, FocusMessageText)
    ];

    private bool FocusReaderHeader()
        => AccessibilityPanes.FocusFirst(RendererCommandBar) || AccessibilityPanes.FocusFirst(ReaderHeaderActions);

    internal bool FocusMessageText() => _mailView.Focus(FocusState.Keyboard);

    /// <summary>
    /// Focuses the text of <paramref name="mailUniqueId"/> once its render finished, with the caret at the top when
    /// <paramref name="caretAtTop"/> is set. Gives up when another message is opened meanwhile.
    /// </summary>
    internal async Task<bool> FocusMessageTextWhenLoadedAsync(Guid mailUniqueId, bool caretAtTop)
    {
        var deadline = DateTime.UtcNow + MessageTextLoadTimeout;
        while (DateTime.UtcNow < deadline &&
               (_currentMailItem?.MailCopy.UniqueId != mailUniqueId ||
                ViewModel.IsLoadingMailContent ||
                System.Threading.Volatile.Read(ref _activeRenderCount) != 0 ||
                _mailView.IsLoading))
        {
            if (IsPreparedForClose)
                return false;

            await Task.Delay(50);
        }

        if (_currentMailItem?.MailCopy.UniqueId != mailUniqueId || IsPreparedForClose)
            return false;

        await _mailView.WhenIdleAsync();

        if (caretAtTop)
            _mailView.Reader?.SelectText(0, 0);

        // The view is reused for the next message, so focus already in it would raise no focus event and a screen
        // reader would stay silent; leaving the text for a moment makes it read the new message from the top.
        if (IsMessageTextFocused())
            FocusReaderHeader();

        return _mailView.Focus(FocusState.Keyboard);
    }

    /// <summary>Whether keyboard focus is in the message text, so the next message can keep it there.</summary>
    internal bool IsMessageTextFocused()
        => KeyboardFocusRecovery.IsWithin(KeyboardFocusRecovery.GetFocusedElement(XamlRoot), MailRendererHost);

    private void AttachAccessibility()
    {
        _preferencesService.PreferenceChanged -= AccessibilityPreferenceChanged;
        _preferencesService.PreferenceChanged += AccessibilityPreferenceChanged;
        ApplyReaderTabStops();
    }

    private void DetachAccessibility() => _preferencesService.PreferenceChanged -= AccessibilityPreferenceChanged;

    private void AccessibilityPreferenceChanged(object? sender, string propertyName)
    {
        if (AccessibilityBehavior.IsAccessibilityPreference(propertyName))
            DispatcherQueue.TryEnqueue(ApplyReaderTabStops);
    }

    /// <summary>
    /// "Fewer Tab stops in the reading pane": the header buttons, the command bar, the recipients and the attachments
    /// each take one Tab stop and are walked with the arrow keys. Turning it off restores what they had.
    /// </summary>
    [WinRT.DynamicWindowsRuntimeCast(typeof(UIElement))]
    private void ApplyReaderTabStops()
    {
        if (IsPreparedForClose)
            return;

        if (_accessibility.FewerReaderTabStops)
        {
            // The command bar's content holds the sender, so "Once" goes on the template part with the action buttons,
            // which exists only after the bar is loaded; the sender and the More button keep their own stops.
            var commandBarRoot = FindNamedDescendant(RendererCommandBar, "PrimaryItemsControl");
            if (commandBarRoot is null && !RendererCommandBar.IsLoaded)
            {
                RendererCommandBar.Loaded -= RendererCommandBarLoadedForTabStops;
                RendererCommandBar.Loaded += RendererCommandBarLoadedForTabStops;
            }

            UIElement?[] groups = [ReaderHeaderActions, commandBarRoot, ReaderRecipientsPanel, ReaderAttachmentsPanel];

            _originalTabStops ??= [];
            foreach (var group in groups)
            {
                if (group is null || _originalTabStops.Exists(entry => ReferenceEquals(entry.Element, group)))
                    continue;

                _originalTabStops.Add((group, group.TabFocusNavigation, group.XYFocusKeyboardNavigation));
                group.TabFocusNavigation = KeyboardNavigationMode.Once;
                group.XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled;
            }

            return;
        }

        if (_originalTabStops is null)
            return;

        foreach (var (element, tabMode, arrowMode) in _originalTabStops)
        {
            element.TabFocusNavigation = tabMode;
            element.XYFocusKeyboardNavigation = arrowMode;
        }

        _originalTabStops = null;
    }

    [WinRT.DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static UIElement? FindNamedDescendant(DependencyObject parent, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is FrameworkElement element && element.Name == name)
                return element;

            if (FindNamedDescendant(child, name) is { } nested)
                return nested;
        }

        return null;
    }

    private void RendererCommandBarLoadedForTabStops(object sender, RoutedEventArgs e)
    {
        RendererCommandBar.Loaded -= RendererCommandBarLoadedForTabStops;
        ApplyReaderTabStops();
    }
}
