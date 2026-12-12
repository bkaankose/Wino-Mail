using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Mail.MacOS.Views.Dialogs;

namespace Wino.Mail.MacOS.Views.AppLock;

/// <summary>
/// "Confirm it's you" (Windows AppLockVerificationDialog, Linux AppLockVerificationDialog): the PIN before a sensitive
/// step such as changing or turning off the lock. The sheet stays open on a wrong PIN and shows the throttle wait.
/// </summary>
internal static class AppLockVerificationSheet
{
    /// <summary>True when the PIN was right. Main thread.</summary>
    public static Task<bool> PresentAsync(NSWindow owner, IAppLockService appLock)
    {
        var form = new FormSheet(Translator.AppLock_VerifyTitle, Translator.AppLock_VerifyDescription, Translator.AppLock_VerifyConfirm, 380);
        var pin = form.AddTextField(Translator.AppLock_PinFieldName, string.Empty, secure: true);
        var correcting = false;
        pin.Changed += (_, _) =>
        {
            if (correcting) return;
            var text = pin.StringValue ?? string.Empty;
            var digits = new string([.. text.Where(char.IsAsciiDigit).Take(AppLockPinRules.MaximumLength)]);
            if (digits == text) return;
            correcting = true;
            try { pin.StringValue = digits; }
            finally { correcting = false; }
            form.Refresh();
        };
        form.CanConfirm = () => (pin.StringValue ?? string.Empty).Length >= AppLockPinRules.MinimumLength;
        form.ValidateAsync = async () =>
        {
            var value = pin.StringValue ?? string.Empty;
            // PBKDF2 runs off the main thread; the sheet continues on it.
            var verification = await Task.Run(() => appLock.VerifyPin(value));
            pin.StringValue = string.Empty;
            form.Refresh();
            return verification.Status switch
            {
                AppLockPinVerificationStatus.Success => null,
                AppLockPinVerificationStatus.Throttled => string.Format(Translator.AppLock_PinThrottled, Math.Max(1, (int)Math.Ceiling(verification.RetryAfter.TotalSeconds))),
                _ => Translator.AppLock_PinWrong
            };
        };
        return form.PresentAsync(owner);
    }
}
