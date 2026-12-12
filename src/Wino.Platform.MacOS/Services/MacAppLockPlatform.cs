using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.MacOS.Services;

/// <summary>
/// The app lock on the Mac: a Wino Mail PIN only (no Touch ID, owner decision 7 Dec 2026). This project has no views,
/// so the app sets <see cref="Prompt"/> to its PIN sheet once the services exist; the prompt runs on the main thread.
/// </summary>
public sealed class MacAppLockPlatform(IDispatcher dispatcher) : IAppLockPlatform
{
    public bool IsAvailable => true;

    public Func<Task<bool>>? Prompt { get; set; }

    public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);

    public Task<bool> VerifyBiometricAsync() => Task.FromResult(false);

    public async Task<bool> PromptVerificationAsync()
    {
        if (Prompt is not { } prompt)
        {
            Serilog.Log.Warning("The app lock verification was refused because no window can show the PIN prompt.");
            return false;
        }

        Task<bool>? shown = null;
        await dispatcher.ExecuteOnUIThread(() => shown = prompt());
        try { return shown is not null && await shown; }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "The app lock verification prompt failed.");
            return false;
        }
    }
}
