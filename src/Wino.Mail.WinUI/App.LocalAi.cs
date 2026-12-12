using System;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Windows.System;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.WinUI;

/// <summary>Unloads Wino's local models when Windows reports high memory use for the app.</summary>
public partial class App
{
    private bool _isLocalAiMemoryWatchStarted;

    private void StartLocalAiMemoryWatch()
    {
        if (_isLocalAiMemoryWatchStarted)
            return;

        _isLocalAiMemoryWatchStarted = true;

        try
        {
            MemoryManager.AppMemoryUsageIncreased += AppMemoryUsageIncreased;
        }
        catch (Exception ex)
        {
            // The memory manager is not available to every process model; the models still unload when idle.
            Log.Information(ex, "Memory usage notifications are not available; local models unload on idle only");
        }
    }

    private void AppMemoryUsageIncreased(object? sender, object e)
    {
        try
        {
            if (MemoryManager.AppMemoryUsageLevel is not (AppMemoryUsageLevel.High or AppMemoryUsageLevel.OverLimit))
                return;

            if (Services.GetService<ILocalAiRuntimeState>() is { } runtime)
                _ = runtime.TrimAsync().AsTask();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Local models could not be unloaded under memory pressure");
        }
    }
}
