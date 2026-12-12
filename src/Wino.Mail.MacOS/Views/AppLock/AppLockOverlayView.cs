using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.AppLock;

/// <summary>
/// What the main window shows while Wino Mail is locked (Windows AppLockScreenPage) or while an organization keeps it
/// closed until an app lock is set (Windows AppLockRequiredPage). It covers the whole content view, which hides the
/// shell beneath it; the coordinator also hides the shell's views so none of them can take focus or keys.
/// The unlock form: a PIN field and Unlock. A wrong PIN clears the field; after too many the field waits for the
/// throttle with a countdown. The setup form: a new PIN, its repeat, Turn on app lock and Sign out of Wino Account.
/// </summary>
internal sealed class AppLockOverlayView : NSVisualEffectView
{
    private readonly IAppLockService _appLock;
    private readonly IDispatcher _dispatcher;
    private readonly bool _isSetup;
    private readonly NSSecureTextField _pin = new();
    private readonly NSSecureTextField _confirm = new();
    private readonly NSTextField _error;
    private readonly NSButton _primary;
    private readonly NSButton? _signOut;
    private readonly Func<Task>? _signOutAsync;
    private DateTimeOffset _retryNotBefore;
    private NSTimer? _countdown;
    private bool _busy;
    private bool _correcting;
    private bool _disposed;

    private AppLockOverlayView(IAppLockService appLock, IDispatcher dispatcher, bool isSetup, string? organizationName, string? supportContact, Func<Task>? signOutAsync)
    {
        _appLock = appLock;
        _dispatcher = dispatcher;
        _isSetup = isSetup;
        _signOutAsync = signOutAsync;
        TranslatesAutoresizingMaskIntoConstraints = false;
        Material = NSVisualEffectMaterial.WindowBackground;
        BlendingMode = NSVisualEffectBlendingMode.BehindWindow;
        State = NSVisualEffectState.FollowsWindowActiveState;

        var glyph = new NSImageView { Image = WinoIcons.Image(WinoIconGlyph.LockClosed, 48, WinoStyle.SecondaryText), TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Size(glyph, 52, 52);
        glyph.AccessibilityElement = false;

        var title = WinoStyle.Label(isSetup ? Translator.Business_AppLockSetup_Title : Translator.AppLock_LockedTitle, NSFont.SystemFontOfSize(22, NSFontWeight.Bold), WinoStyle.PrimaryText, 0);
        title.Alignment = NSTextAlignment.Center;
        var description = WinoStyle.Label(isSetup ? string.Format(Translator.Business_AppLockSetup_Message, organizationName) : Translator.AppLock_LockedDescription,
            WinoStyle.Body, WinoStyle.SecondaryText, 0);
        description.Alignment = NSTextAlignment.Center;

        ConfigurePinField(_pin, isSetup ? Translator.AppLock_PinPlaceholder : Translator.AppLock_PinFieldName);
        ConfigurePinField(_confirm, Translator.AppLock_PinConfirmPlaceholder);

        _error = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.Critical, 0);
        _error.Alignment = NSTextAlignment.Center;
        _error.Hidden = true;

        _primary = new NSButton
        {
            Title = isSetup ? Translator.AppLock_TurnOn : Translator.AppLock_Unlock,
            BezelStyle = NSBezelStyle.Rounded,
            ControlSize = NSControlSize.Large,
            KeyEquivalent = "\r",
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        _primary.Activated += (_, _) => _ = SubmitAsync();

        var column = WinoLayout.VStack(12, glyph, title, description);
        column.Alignment = NSLayoutAttribute.CenterX;
        column.SetCustomSpacing(16, glyph);
        if (isSetup && !string.IsNullOrWhiteSpace(supportContact))
        {
            var support = WinoStyle.Label(string.Format(Translator.Business_AppLockSetup_Support, supportContact), WinoStyle.Body, WinoStyle.SecondaryText, 0);
            support.Alignment = NSTextAlignment.Center;
            column.AddArrangedSubview(support);
        }
        if (isSetup)
        {
            var hint = WinoStyle.Label(Translator.AppLock_PinDescription, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
            hint.Alignment = NSTextAlignment.Center;
            column.AddArrangedSubview(hint);
        }
        column.AddArrangedSubview(_pin);
        if (isSetup) column.AddArrangedSubview(_confirm);
        column.AddArrangedSubview(_error);
        column.AddArrangedSubview(_primary);
        if (isSetup)
        {
            _signOut = new NSButton { Title = Translator.Business_AppLockSetup_SignOut, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
            _signOut.Activated += (_, _) => _ = SignOutAsync();
            var signOutHint = WinoStyle.Label(string.Format(Translator.Business_AppLockSetup_SignOutHint, organizationName), WinoStyle.Caption, WinoStyle.SecondaryText, 0);
            signOutHint.Alignment = NSTextAlignment.Center;
            column.AddArrangedSubview(_signOut);
            column.AddArrangedSubview(signOutHint);
            column.SetCustomSpacing(28, _primary);
            signOutHint.WidthAnchor.ConstraintLessThanOrEqualTo(360).Active = true;
        }
        foreach (var label in new[] { title, description, _error }) label.WidthAnchor.ConstraintLessThanOrEqualTo(360).Active = true;

        AddSubview(column);
        NSLayoutConstraint.ActivateConstraints(
        [
            column.CenterXAnchor.ConstraintEqualTo(CenterXAnchor),
            column.CenterYAnchor.ConstraintEqualTo(CenterYAnchor),
            column.LeadingAnchor.ConstraintGreaterThanOrEqualTo(LeadingAnchor, 24),
            column.TopAnchor.ConstraintGreaterThanOrEqualTo(TopAnchor, 40)
        ]);

        // Tab cycles inside the form only; the shell under it is hidden but its views keep their places in the loop.
        _pin.NextKeyView = isSetup ? _confirm : _primary;
        if (isSetup)
        {
            _confirm.NextKeyView = _primary;
            _primary.NextKeyView = _signOut;
            _signOut!.NextKeyView = _pin;
        }
        else _primary.NextKeyView = _pin;

        WinoAccessibility.Label(this, title.StringValue);
        Refresh();
    }

    public static AppLockOverlayView CreateUnlock(IAppLockService appLock, IDispatcher dispatcher)
        => new(appLock, dispatcher, false, null, null, null);

    public static AppLockOverlayView CreateSetup(IAppLockService appLock, IDispatcher dispatcher, string organizationName, string? supportContact, Func<Task> signOutAsync)
        => new(appLock, dispatcher, true, organizationName, supportContact, signOutAsync);

    public bool IsSetup => _isSetup;

    /// <summary>Raised on the main thread after a correct PIN unlocked the session.</summary>
    public event Action? Unlocked;

    internal string ErrorText => _error.Hidden ? string.Empty : _error.StringValue;

    internal bool IsThrottled => DateTimeOffset.UtcNow < _retryNotBefore;

    public void FocusEntry() => Window?.MakeFirstResponder(_pin);

    // Clicks never reach the hidden shell under the overlay.
    public override void MouseDown(NSEvent theEvent) { }

    public override void RightMouseDown(NSEvent theEvent) { }

    public override void ScrollWheel(NSEvent theEvent) { }

    public override NSView? HitTest(CoreGraphics.CGPoint aPoint) => base.HitTest(aPoint) ?? this;

#if DEBUG
    internal Task DebugSubmitAsync(string pin)
    {
        _pin.StringValue = pin;
        if (_isSetup) _confirm.StringValue = pin;
        Refresh();
        return SubmitAsync();
    }
#endif

    private void ConfigurePinField(NSSecureTextField field, string label)
    {
        field.PlaceholderString = label;
        field.Font = WinoStyle.Body;
        field.ControlSize = NSControlSize.Large;
        field.TranslatesAutoresizingMaskIntoConstraints = false;
        field.WidthAnchor.ConstraintEqualTo(240).Active = true;
        field.Alignment = NSTextAlignment.Center;
        WinoAccessibility.Label(field, label);
        field.Changed += (_, _) => PinChanged(field);
    }

    /// <summary>Windows AppLockPinInput.KeepDigitsOnly: the PIN is digits only, at most 12.</summary>
    private void PinChanged(NSTextField field)
    {
        if (_correcting || _disposed) return;
        var text = field.StringValue ?? string.Empty;
        var digits = new string([.. text.Where(char.IsAsciiDigit).Take(AppLockPinRules.MaximumLength)]);
        if (digits != text)
        {
            _correcting = true;
            try { field.StringValue = digits; }
            finally { _correcting = false; }
        }
        if (_isSetup) _error.Hidden = true;
        Refresh();
    }

    private void Refresh()
    {
        var throttled = IsThrottled;
        var length = (_pin.StringValue ?? string.Empty).Length;
        _primary.Enabled = !_busy && !throttled && length >= AppLockPinRules.MinimumLength
            && (!_isSetup || (_confirm.StringValue ?? string.Empty).Length > 0);
        _pin.Enabled = !_busy && !throttled;
        _confirm.Enabled = !_busy;
        if (_signOut is not null) _signOut.Enabled = !_busy;
    }

    private Task SubmitAsync() => _isSetup ? TurnOnAsync() : VerifyAsync();

    private Task TurnOnAsync()
    {
        if (_disposed || _busy) return Task.CompletedTask;
        var pin = _pin.StringValue ?? string.Empty;
        if (!AppLockPinRules.IsValid(pin)) ShowError(Translator.AppLock_PinInvalid);
        else if (pin != _confirm.StringValue) ShowError(Translator.AppLock_PinMismatch);
        // The coordinator watches the lock service and releases the window once the lock is on.
        else if (!_appLock.EnableWithPin(pin)) ShowError(Translator.AppLock_StorageFailed);
        _pin.StringValue = string.Empty;
        _confirm.StringValue = string.Empty;
        Refresh();
        return Task.CompletedTask;
    }

    private async Task SignOutAsync()
    {
        if (_disposed || _busy || _signOutAsync is null) return;
        _busy = true;
        Refresh();
        try { await _signOutAsync(); }
        catch (Exception exception) { ShowError(exception.Message); }
        finally
        {
            _busy = false;
            if (!_disposed) Refresh();
        }
    }

    private async Task VerifyAsync()
    {
        var pin = _pin.StringValue ?? string.Empty;
        if (_disposed || _busy || IsThrottled || pin.Length < AppLockPinRules.MinimumLength) return;
        _busy = true;
        Refresh();
        AppLockPinVerification verification;
        try
        {
            // PBKDF2 with 200,000 iterations would stall frames, so the check runs off the main thread.
            verification = await Task.Run(() => _appLock.VerifyPin(pin));
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "The app lock PIN could not be checked.");
            verification = new AppLockPinVerification(AppLockPinVerificationStatus.Wrong, TimeSpan.Zero);
        }
        await _dispatcher.ExecuteOnUIThread(() => Apply(verification));
    }

    private void Apply(AppLockPinVerification verification)
    {
        if (_disposed) return;
        _busy = false;
        _pin.StringValue = string.Empty;
        if (verification.IsSuccess)
        {
            _error.Hidden = true;
            _appLock.UnlockSession();
            Unlocked?.Invoke();
            return;
        }
        if (verification.Status == AppLockPinVerificationStatus.Throttled)
        {
            _retryNotBefore = DateTimeOffset.UtcNow + verification.RetryAfter;
            StartCountdown();
        }
        ShowFailure();
        Refresh();
        FocusEntry();
    }

    private void ShowFailure()
    {
        var remaining = _retryNotBefore - DateTimeOffset.UtcNow;
        ShowError(remaining > TimeSpan.Zero
            ? string.Format(Translator.AppLock_PinThrottled, Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds)))
            : Translator.AppLock_PinWrong);
    }

    private void ShowError(string message)
    {
        _error.StringValue = message;
        _error.Hidden = false;
    }

    private void StartCountdown()
    {
        if (_countdown is not null) return;
        _countdown = NSTimer.CreateRepeatingScheduledTimer(1, _ =>
        {
            if (_disposed) return;
            if (!IsThrottled)
            {
                StopCountdown();
                _error.Hidden = true;
                Refresh();
                FocusEntry();
                return;
            }
            ShowFailure();
        });
    }

    private void StopCountdown()
    {
        _countdown?.Invalidate();
        _countdown?.Dispose();
        _countdown = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            StopCountdown();
            _pin.StringValue = string.Empty;
            _confirm.StringValue = string.Empty;
            Unlocked = null;
        }
        base.Dispose(disposing);
    }
}
