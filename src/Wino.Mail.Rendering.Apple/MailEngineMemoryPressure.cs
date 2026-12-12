using CoreFoundation;
using Wino.Core.Domain.Interfaces;
using Wino.Tuval;

namespace Wino.Mail.Rendering.Apple;

/// <summary>
/// Gives the engine's decoded images and caches back when the system runs short of memory (on iOS a warning comes
/// before the app is ended), and unloads Wino's idle local models. Start it once per process.
/// </summary>
public sealed class MailEngineMemoryPressure : IDisposable
{
    private readonly DispatchSource.MemoryPressure _source;

    public MailEngineMemoryPressure(MailEngineHost engineHost, ILocalAiRuntimeState? localAi = null)
    {
        _source = new DispatchSource.MemoryPressure(MemoryPressureFlags.Warn | MemoryPressureFlags.Critical, DispatchQueue.MainQueue);
        _source.SetEventHandler(() =>
        {
            engineHost.Trim(_source.PressureFlags.HasFlag(MemoryPressureFlags.Critical) ? MemoryTrimLevel.Critical : MemoryTrimLevel.Low);
            if (localAi is not null)
                _ = TrimLocalAiAsync(localAi);
        });
        _source.Resume();
    }

    private static async Task TrimLocalAiAsync(ILocalAiRuntimeState localAi)
    {
        try
        {
            await localAi.TrimAsync();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Local models could not be unloaded under memory pressure");
        }
    }

    public void Dispose() => _source.Cancel();
}
