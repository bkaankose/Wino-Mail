using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.AppLock;

/// <summary>
/// The main window's content while a Wino Business organization keeps Wino Mail closed until the app lock is set
/// (Windows AppLockRequiredPage): a PIN and its confirmation, Turn on, and signing out of the Wino Account, which lifts
/// the organization's policies. Setting the lock or signing out only changes services; the app lock coordinator watches
/// them and replaces this screen with the shell. No mail, account or folder widget exists while it shows.
/// </summary>
internal sealed class AppLockRequiredScreen : IDisposable
{
    private readonly IAppLockService _appLock;
    private readonly Func<Task> _signOut;
    private readonly Adw.ToolbarView _root = Adw.ToolbarView.New();
    private readonly Gtk.PasswordEntry _pin = Gtk.PasswordEntry.New();
    private readonly Gtk.PasswordEntry _confirm = Gtk.PasswordEntry.New();
    private readonly Gtk.Label _error = Gtk.Label.New(string.Empty);
    private readonly Gtk.Button _turnOn = Gtk.Button.NewWithLabel(Translator.AppLock_TurnOn);
    private readonly Gtk.Button _signOutButton = Gtk.Button.NewWithLabel(Translator.Business_AppLockSetup_SignOut);
    private readonly List<IDisposable> _subscriptions = [];
    private bool _busy;
    private bool _correcting;
    private bool _disposed;

    public AppLockRequiredScreen(IAppLockService appLock, string organizationName, string? supportContact, Func<Task> signOut)
    {
        WinoLiveObjects.Track(this);
        _appLock = appLock;
        _signOut = signOut;

        var page = Adw.StatusPage.New();
        page.SetTitle(GLib.Functions.MarkupEscapeText(Translator.Business_AppLockSetup_Title, -1));
        page.SetDescription(GLib.Functions.MarkupEscapeText(string.Format(Translator.Business_AppLockSetup_Message, organizationName), -1));

        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        column.SetSizeRequest(300, -1);
        column.SetHalign(Gtk.Align.Center);
        var header = Gtk.Label.New(Translator.AppLock_PinEntryHeader);
        header.AddCssClass("heading");
        header.SetXalign(0);
        column.Append(header);
        Pin(_pin, Translator.AppLock_PinPlaceholder);
        Pin(_confirm, Translator.AppLock_PinConfirmPlaceholder);
        column.Append(_pin);
        column.Append(_confirm);
        var description = Caption(Translator.AppLock_PinDescription);
        description.SetXalign(0);
        description.SetJustify(Gtk.Justification.Left);
        column.Append(description);
        _turnOn.AddCssClass("suggested-action");
        _turnOn.AddCssClass("pill");
        _turnOn.SetHalign(Gtk.Align.Center);
        WinoA11y.Rename(_turnOn, Translator.AppLock_TurnOn);
        column.Append(_turnOn);
        _error.AddCssClass("error");
        _error.SetWrap(true);
        _error.SetJustify(Gtk.Justification.Center);
        _error.SetMaxWidthChars(40);
        _error.SetVisible(false);
        column.Append(_error);
        if (!string.IsNullOrWhiteSpace(supportContact)) column.Append(Caption(string.Format(Translator.Business_AppLockSetup_Support, supportContact)));

        _signOutButton.AddCssClass("flat");
        _signOutButton.SetHalign(Gtk.Align.Center);
        _signOutButton.SetMarginTop(12);
        WinoA11y.Rename(_signOutButton, Translator.Business_AppLockSetup_SignOut);
        column.Append(_signOutButton);
        column.Append(Caption(string.Format(Translator.Business_AppLockSetup_SignOutHint, organizationName)));
        page.SetChild(column);

        var glyph = WinoIcons.Label(WinoIconGlyph.LockClosed, 48);
        glyph.AddCssClass("dim-label");
        glyph.SetHalign(Gtk.Align.Center);
        glyph.SetMarginBottom(4);
        var stack = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        stack.SetValign(Gtk.Align.Center);
        stack.SetVexpand(true);
        stack.Append(glyph);
        stack.Append(page);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        scroll.SetChild(stack);
        _root.AddTopBar(Adw.HeaderBar.New());
        _root.SetContent(scroll);

        _subscriptions.Add(GtkSignals.OnClicked(_turnOn, TurnOn));
        _subscriptions.Add(GtkSignals.OnClicked(_signOutButton, () => _ = SignOutAsync()));
        _subscriptions.Add(GtkSignals.Connect<Gtk.PasswordEntry>(h => _pin.OnActivate += h, h => _pin.OnActivate -= h, (_, _) => _confirm.GrabFocus()));
        _subscriptions.Add(GtkSignals.Connect<Gtk.PasswordEntry>(h => _confirm.OnActivate += h, h => _confirm.OnActivate -= h, (_, _) => TurnOn()));
        _subscriptions.Add(GtkSignals.OnChanged(_pin, () => PinChanged(_pin)));
        _subscriptions.Add(GtkSignals.OnChanged(_confirm, () => PinChanged(_confirm)));
        Refresh();
    }

    public Gtk.Widget Root => _root;

    internal string ErrorText => _error.GetVisible() ? _error.GetText() : string.Empty;

    public void FocusEntry() => _pin.GrabFocus();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _pin.SetText(string.Empty);
        _confirm.SetText(string.Empty);
    }

#if DEBUG
    internal void DebugTurnOn(string pin, string confirmation)
    {
        _pin.SetText(pin);
        _confirm.SetText(confirmation);
        TurnOn();
    }

    internal Task DebugSignOutAsync() => SignOutAsync();
#endif

    private static void Pin(Gtk.PasswordEntry entry, string name)
    {
        entry.SetShowPeekIcon(true);
        entry.PlaceholderText = name;
        WinoA11y.Label(entry, name);
    }

    private static Gtk.Label Caption(string text)
    {
        var label = Gtk.Label.New(text);
        label.AddCssClass("dim-label");
        label.AddCssClass("caption");
        label.SetWrap(true);
        label.SetJustify(Gtk.Justification.Center);
        label.SetMaxWidthChars(44);
        return label;
    }

    /// <summary>Windows AppLockPinInput.KeepDigitsOnly: the PIN is digits only.</summary>
    private void PinChanged(Gtk.PasswordEntry entry)
    {
        if (_correcting || _disposed) return;
        var text = entry.GetText();
        if (!text.All(char.IsAsciiDigit))
        {
            _correcting = true;
            try { entry.SetText(new string([.. text.Where(char.IsAsciiDigit)])); }
            finally { _correcting = false; }
        }
        _error.SetVisible(false);
        Refresh();
    }

    private void Refresh() => _turnOn.SetSensitive(!_busy && AppLockPinRules.IsValid(_pin.GetText()) && _confirm.GetText().Length > 0);

    private void TurnOn()
    {
        if (_busy || _disposed) return;
        var pin = _pin.GetText();
        if (!AppLockPinRules.IsValid(pin))
        {
            ShowError(Translator.AppLock_PinInvalid);
            return;
        }
        if (pin != _confirm.GetText())
        {
            ShowError(Translator.AppLock_PinMismatch);
            return;
        }
        // The coordinator releases the window when the lock is on; nothing else happens here.
        if (!_appLock.EnableWithPin(pin)) ShowError(Translator.AppLock_StorageFailed);
        if (_disposed) return;
        _pin.SetText(string.Empty);
        _confirm.SetText(string.Empty);
    }

    private async Task SignOutAsync()
    {
        if (_busy || _disposed) return;
        _busy = true;
        _signOutButton.SetSensitive(false);
        Refresh();
        try { await _signOut(); }
        catch (Exception exception) { ShowError(exception.Message); }
        finally
        {
            _busy = false;
            if (!_disposed)
            {
                _signOutButton.SetSensitive(true);
                Refresh();
            }
        }
    }

    private void ShowError(string message)
    {
        _error.SetText(message);
        _error.SetVisible(true);
    }
}
