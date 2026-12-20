using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.Controls.HotKeyInput;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Mail.WinUI.Services.CommandPalette;
using Wino.Mail.WinUI.Views.Mail;
using WinRT;

namespace Wino.Mail.WinUI.Services;

/// <summary>
/// Window-local keyboard accelerator owner. It never registers operating-system hot keys.
/// </summary>
internal sealed partial class KeyboardShortcutController : IDisposable
{
    private readonly UIElement _root;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcherQueue;
    private readonly IKeyboardShortcutService _shortcutService;
    private readonly IWinoLogger _logger;
    private readonly Func<WinoApplicationMode> _modeProvider;
    private readonly Func<BasePage?> _rootPageProvider;
    private readonly Func<BasePage?> _activeSurfaceProvider;
    private readonly Func<KeyboardShortcutTriggerDetails, Task> _modeDispatcher;
    private readonly bool _isPopOut;
    private readonly Func<KeyboardShortcutTriggerDetails, bool>? _accessibilityHandler;
    private readonly AccessibilityBehavior? _accessibility;
    private readonly Dictionary<KeyboardAccelerator, KeyboardShortcutSnapshot> _registrations = [];
    private readonly KeyEventHandler _previewKeyDownHandler;
    private readonly ICommandPaletteService? _commandPalette;
    private readonly IMessenger _messenger;
    private KeyboardAccelerator? _commandPaletteAccelerator;
    private VirtualKey _lastKeyDown;
    private bool _lastKeyDownWasRepeat;
    private int _isExecuting;
    private bool _disposed;

    public KeyboardShortcutController(
        UIElement root,
        IKeyboardShortcutService shortcutService,
        IWinoLogger logger,
        Func<WinoApplicationMode> modeProvider,
        Func<BasePage?> rootPageProvider,
        Func<BasePage?> activeSurfaceProvider,
        Func<KeyboardShortcutTriggerDetails, Task> modeDispatcher,
        bool isPopOut = false,
        Func<KeyboardShortcutTriggerDetails, bool>? accessibilityHandler = null,
        AccessibilityBehavior? accessibility = null)
    {
        _accessibilityHandler = accessibilityHandler;
        _accessibility = accessibility;
        _root = root;
        _dispatcherQueue = root.DispatcherQueue;
        _shortcutService = shortcutService;
        _logger = logger;
        _modeProvider = modeProvider;
        _rootPageProvider = rootPageProvider;
        _activeSurfaceProvider = activeSurfaceProvider;
        _modeDispatcher = modeDispatcher;
        _isPopOut = isPopOut;

        // Auto-repeat is read from the key event itself. A pressed-key set cleared on KeyUp stayed stuck whenever the
        // KeyUp never bubbled to the root (handled below it, or raised in a dialog the shortcut opened), and then
        // swallowed the next press of the same shortcut.
        _previewKeyDownHandler = Root_PreviewKeyDown;
        _root.AddHandler(UIElement.PreviewKeyDownEvent, _previewKeyDownHandler, true);
        _shortcutService.KeyboardShortcutsChanged += ShortcutService_KeyboardShortcutsChanged;

        var services = WinoApplication.Current.Services;
        _messenger = services.GetRequiredService<IMessenger>();
        _commandPalette = services.GetService<ICommandPaletteService>();
        services.GetService<CommandPaletteHost>()?.EnsureStarted();
        _messenger.Register<KeyboardShortcutController, PreferenceChangedMessage>(this, static (controller, message) => controller.OnPreferenceChanged(message));

        Refresh();
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        if (!_dispatcherQueue.HasThreadAccess)
        {
            _dispatcherQueue.TryEnqueue(Refresh);
            return;
        }

        foreach (var accelerator in _registrations.Keys)
        {
            accelerator.Invoked -= Accelerator_Invoked;
            _root.KeyboardAccelerators.Remove(accelerator);
        }

        _registrations.Clear();
        _lastKeyDown = VirtualKey.None;

        RefreshCommandPaletteAccelerator();

        var mode = _modeProvider();
        var snapshot = _shortcutService.EnabledShortcutsSnapshot;

        // The pane and mode keys of Accessibility mode are stored once and work in every mode. The snapshot holds them
        // only while they are in effect; a key the mode already uses keeps its own action.
        var shortcuts = snapshot
            .Where(item => item.Mode == mode)
            .Concat(snapshot.Where(item => item.Mode != mode && AccessibilityShortcuts.IsModeIndependent(item.Action)));
        var registeredGestures = new HashSet<(VirtualKey Key, VirtualKeyModifiers Modifiers)>();

        foreach (var shortcut in shortcuts)
        {
            // Synced macOS gestures have no physical Command key on Windows; never register a weaker gesture.
            if (shortcut.ModifierKeys.HasFlag(ModifierKeys.Command))
                continue;

            // Numeric names are the keys VirtualKey does not name, such as 188 and 190 for the comma and period keys.
            if (!Enum.TryParse(shortcut.Key, true, out VirtualKey key) || key == VirtualKey.None)
                continue;

            // The palette shortcut wins; Settings refuses a conflict, so a match here is a stale synced gesture.
            if (_commandPalette?.IsPaletteGesture(shortcut.Key, shortcut.ModifierKeys) == true)
                continue;

            var modifiers = ToVirtualKeyModifiers(shortcut.ModifierKeys);
            if (!registeredGestures.Add((key, modifiers)))
                continue;

            var accelerator = new KeyboardAccelerator
            {
                Key = key,
                Modifiers = modifiers
            };
            accelerator.Invoked += Accelerator_Invoked;
            _registrations.Add(accelerator, shortcut);
            _root.KeyboardAccelerators.Add(accelerator);
        }
    }

    private void ShortcutService_KeyboardShortcutsChanged(object sender, EventArgs e) => Refresh();

    private void OnPreferenceChanged(PreferenceChangedMessage message)
    {
        if (message.PropertyName is nameof(IPreferencesService.IsCommandPaletteEnabled)
            or nameof(IPreferencesService.CommandPaletteHotKeyKey)
            or nameof(IPreferencesService.CommandPaletteHotKeyModifiers))
        {
            Refresh();
        }
    }

    private void RefreshCommandPaletteAccelerator()
    {
        if (_commandPaletteAccelerator is not null)
        {
            _commandPaletteAccelerator.Invoked -= CommandPaletteAccelerator_Invoked;
            _root.KeyboardAccelerators.Remove(_commandPaletteAccelerator);
            _commandPaletteAccelerator = null;
        }

        if (_commandPalette is not { IsEnabled: true } palette)
            return;

        var gesture = palette.Gesture.Normalize();
        if (!gesture.IsValid ||
            gesture.Modifiers.HasFlag(ModifierKeys.Command) ||
            !Enum.TryParse(gesture.Key, true, out VirtualKey key) ||
            key == VirtualKey.None)
        {
            return;
        }

        _commandPaletteAccelerator = new KeyboardAccelerator
        {
            Key = key,
            Modifiers = ToVirtualKeyModifiers(gesture.Modifiers)
        };
        _commandPaletteAccelerator.Invoked += CommandPaletteAccelerator_Invoked;
        _root.KeyboardAccelerators.Add(_commandPaletteAccelerator);
    }

    [DynamicWindowsRuntimeCast(typeof(WinoHotKeyInput))]
    private void CommandPaletteAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_disposed || Helpers.AltGrKeys.IsAltGrChord(sender.Modifiers))
            return;

        // A shortcut recorder that is listening takes the keys itself.
        var focusedElement = _root.XamlRoot is null ? null : FocusManager.GetFocusedElement(_root.XamlRoot);
        if (focusedElement is WinoHotKeyInput { IsCapturing: true })
            return;

        args.Handled = true;

        var isRepeat = _lastKeyDown == sender.Key && _lastKeyDownWasRepeat;
        _lastKeyDown = VirtualKey.None;
        if (isRepeat)
            return;

        _messenger.Send(new CommandPaletteToggleRequested());
    }

    private void Root_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        _lastKeyDown = e.Key;
        _lastKeyDownWasRepeat = e.KeyStatus.WasKeyDown;
    }

    private async void Accelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_disposed || !_registrations.TryGetValue(sender, out var shortcut) || Helpers.AltGrKeys.IsAltGrChord(sender.Modifiers))
            return;

        var focusedElement = _root.XamlRoot is null ? null : FocusManager.GetFocusedElement(_root.XamlRoot);
        var activeSurface = _activeSurfaceProvider();
        var rootPage = _rootPageProvider();

        if (AccessibilityShortcuts.IsAccessibilityAction(shortcut.Action))
        {
            HandleAccessibilityShortcut(sender, args, shortcut, focusedElement, activeSurface);
            return;
        }

        if (!CanRoute(shortcut, focusedElement, activeSurface, rootPage))
            return;

        args.Handled = true;

        var isRepeat = _lastKeyDown == sender.Key && _lastKeyDownWasRepeat;
        _lastKeyDown = VirtualKey.None;

        if (isRepeat || Interlocked.Exchange(ref _isExecuting, 1) != 0)
            return;

        try
        {
            var removalHost = rootPage as Helpers.IAccessibilityRemovalHost;
            removalHost?.PrepareKeyboardRemoval(shortcut.Mode, shortcut.Action, focusedElement);
            await DispatchAsync(shortcut, focusedElement, activeSurface, rootPage);
            removalHost?.CompleteKeyboardRemoval();
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "KeyboardShortcutController.Dispatch");
        }
        finally
        {
            Volatile.Write(ref _isExecuting, 0);
        }
    }

    /// <summary>
    /// The keys of Accessibility mode move focus, switch the mode or open the adjacent message, which only the window
    /// can do, so they go to its handler before any page; the pane keys also while a message is being written.
    /// </summary>
    private void HandleAccessibilityShortcut(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args,
        KeyboardShortcutSnapshot shortcut,
        object focusedElement,
        BasePage activeSurface)
    {
        if (_accessibilityHandler is null)
            return;

        var context = activeSurface switch
        {
            ComposePage => _isPopOut ? KeyboardShortcutInputContext.PopOutCompose : KeyboardShortcutInputContext.Compose,
            MailRenderingPage when _isPopOut => KeyboardShortcutInputContext.PopOutReader,
            _ => GetRootContext(_modeProvider())
        };

        if (!KeyboardShortcutContextPolicy.CanExecute(shortcut.Action, shortcut.Key, shortcut.ModifierKeys, context, IsTextInput(focusedElement)))
            return;

        var isRepeat = _lastKeyDown == sender.Key && _lastKeyDownWasRepeat;
        if (isRepeat && AccessibilityShortcuts.IsModeSwitchAction(shortcut.Action))
        {
            args.Handled = true;
            return;
        }

        try
        {
            var details = CreateDetails(shortcut, focusedElement, context);
            args.Handled = _accessibilityHandler(details);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, "KeyboardShortcutController.Accessibility");
        }
    }

    private async Task DispatchAsync(
        KeyboardShortcutSnapshot shortcut,
        object focusedElement,
        BasePage activeSurface,
        BasePage rootPage)
    {
        if (activeSurface is ComposePage)
        {
            var composeDetails = CreateDetails(
                shortcut,
                focusedElement,
                _isPopOut ? KeyboardShortcutInputContext.PopOutCompose : KeyboardShortcutInputContext.Compose);
            await activeSurface.AssociatedViewModel.KeyboardShortcutHook(composeDetails);
            return;
        }

        if (activeSurface is MailRenderingPage)
        {
            var readerDetails = CreateDetails(
                shortcut,
                focusedElement,
                _isPopOut ? KeyboardShortcutInputContext.PopOutReader : KeyboardShortcutInputContext.Reader);
            await activeSurface.AssociatedViewModel.KeyboardShortcutHook(readerDetails);

            if (readerDetails.Handled || _isPopOut)
                return;
        }

        var details = CreateDetails(shortcut, focusedElement, GetRootContext(shortcut.Mode));

        if (rootPage?.AssociatedViewModel is not null && !ReferenceEquals(rootPage, activeSurface))
            await rootPage.AssociatedViewModel.KeyboardShortcutHook(details);
        else if (rootPage?.AssociatedViewModel is not null && activeSurface is not MailRenderingPage)
            await rootPage.AssociatedViewModel.KeyboardShortcutHook(details);

        if (!details.Handled && !_isPopOut)
            await _modeDispatcher(details);
    }

    private KeyboardShortcutTriggerDetails CreateDetails(
        KeyboardShortcutSnapshot shortcut,
        object focusedElement,
        KeyboardShortcutInputContext inputContext)
        => new()
        {
            ShortcutId = shortcut.Id,
            Mode = shortcut.Mode,
            Action = shortcut.Action,
            Key = shortcut.Key,
            ModifierKeys = shortcut.ModifierKeys,
            InputContext = inputContext,
            Sender = _root,
            Origin = focusedElement,
            FocusedItemIds = GetFocusedItemIds(focusedElement)
        };

    /// <summary>
    /// With "Only move focus" a focused row can sit outside the selection; the user's action is about that row.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(Wino.Mail.Controls.MailListView.WinoMailListViewItem))]
    private IReadOnlyList<Guid> GetFocusedItemIds(object focusedElement)
    {
        if (_accessibility?.ArrowKeysMoveFocusOnly != true ||
            focusedElement is not Wino.Mail.Controls.MailListView.WinoMailListViewItem { IsSelected: false, Row: { } row })
        {
            return Array.Empty<Guid>();
        }

        return row.LeafItems.Select(item => item.StableId).ToList();
    }

    private static bool CanRoute(
        KeyboardShortcutSnapshot shortcut,
        object focusedElement,
        BasePage activeSurface,
        BasePage rootPage)
    {
        if (!IsEligibleRootSurface(shortcut.Mode, rootPage))
            return false;

        var context = activeSurface switch
        {
            ComposePage => KeyboardShortcutInputContext.Compose,
            MailRenderingPage => KeyboardShortcutInputContext.Reader,
            _ => GetRootContext(shortcut.Mode)
        };

        return KeyboardShortcutContextPolicy.CanExecute(
            shortcut.Action,
            shortcut.Key,
            shortcut.ModifierKeys,
            context,
            IsTextInput(focusedElement));
    }

    private static bool IsEligibleRootSurface(WinoApplicationMode mode, BasePage rootPage)
        => mode switch
        {
            WinoApplicationMode.Contacts => rootPage?.AssociatedViewModel is ContactsPageViewModel,
            WinoApplicationMode.Tasks => rootPage?.AssociatedViewModel is ToDoPageViewModel,
            _ => true
        };

    [DynamicWindowsRuntimeCast(typeof(TextBox))]
    [DynamicWindowsRuntimeCast(typeof(AutoSuggestBox))]
    [DynamicWindowsRuntimeCast(typeof(PasswordBox))]
    [DynamicWindowsRuntimeCast(typeof(RichEditBox))]
    [DynamicWindowsRuntimeCast(typeof(ComboBox))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static bool IsTextInput(object focusedElement)
    {
        if (focusedElement is TextBox or AutoSuggestBox or PasswordBox or RichEditBox or ComboBox)
            return true;

        // The mail engine's view takes typed text only while it edits; as a reader it is not a text input.
        if (focusedElement is Wino.Tuval.WinUI.MailView { IsEditing: true })
            return true;

        return focusedElement is FrameworkElement element &&
               element.GetType().Name.Contains("WebView", StringComparison.OrdinalIgnoreCase);
    }

    private static KeyboardShortcutInputContext GetRootContext(WinoApplicationMode mode)
        => mode switch
        {
            WinoApplicationMode.Calendar => KeyboardShortcutInputContext.Calendar,
            WinoApplicationMode.Contacts => KeyboardShortcutInputContext.Contacts,
            WinoApplicationMode.Tasks => KeyboardShortcutInputContext.Tasks,
            _ => KeyboardShortcutInputContext.List
        };

    private static VirtualKeyModifiers ToVirtualKeyModifiers(ModifierKeys modifierKeys)
    {
        var modifiers = VirtualKeyModifiers.None;
        if (modifierKeys.HasFlag(ModifierKeys.Control)) modifiers |= VirtualKeyModifiers.Control;
        if (modifierKeys.HasFlag(ModifierKeys.Alt)) modifiers |= VirtualKeyModifiers.Menu;
        if (modifierKeys.HasFlag(ModifierKeys.Shift)) modifiers |= VirtualKeyModifiers.Shift;
        if (modifierKeys.HasFlag(ModifierKeys.Windows)) modifiers |= VirtualKeyModifiers.Windows;
        return modifiers;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _messenger.Unregister<PreferenceChangedMessage>(this);
        _shortcutService.KeyboardShortcutsChanged -= ShortcutService_KeyboardShortcutsChanged;
        _root.RemoveHandler(UIElement.PreviewKeyDownEvent, _previewKeyDownHandler);

        foreach (var accelerator in _registrations.Keys)
        {
            accelerator.Invoked -= Accelerator_Invoked;
            _root.KeyboardAccelerators.Remove(accelerator);
        }

        _registrations.Clear();

        if (_commandPaletteAccelerator is not null)
        {
            _commandPaletteAccelerator.Invoked -= CommandPaletteAccelerator_Invoked;
            _root.KeyboardAccelerators.Remove(_commandPaletteAccelerator);
            _commandPaletteAccelerator = null;
        }
    }
}
