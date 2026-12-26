using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Serilog;
using Windows.ApplicationModel.Activation;
using Wino.Core.Domain.Enums;
using WinRT;

namespace Wino.Mail.WinUI.Activation;

/// <summary>
/// Reads <see cref="AppActivationArguments"/> defensively. The arguments are a COM proxy, and
/// reading <c>Kind</c> or <c>Data</c> fails with COMException 0x800706BA (RPC server unavailable)
/// once the activating server is gone. Callers then fall back to a standard launch.
/// </summary>
internal static class ActivationArgumentsReader
{
    public static AppActivationArguments? TryGetCurrent()
    {
        try
        {
            return AppInstance.GetCurrent().GetActivatedEventArgs();
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "Activation arguments are unavailable. Continuing as a standard launch.");
            return null;
        }
    }

    public static bool TryGetKind(AppActivationArguments? activationArgs, out ExtendedActivationKind kind)
    {
        kind = ExtendedActivationKind.Launch;
        if (activationArgs == null)
            return false;

        try
        {
            kind = activationArgs.Kind;
            return true;
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "Activation kind could not be read. Continuing as a standard launch.");
            return false;
        }
    }

    public static bool TryReadLaunch(AppActivationArguments? activationArgs, out string? arguments, out string? tileId)
    {
        arguments = null;
        tileId = null;

        if (activationArgs == null)
            return false;

        try
        {
            if (activationArgs.Kind != ExtendedActivationKind.Launch ||
                activationArgs.Data is not ILaunchActivatedEventArgs launchArgs)
            {
                return false;
            }

            arguments = launchArgs.Arguments;
            tileId = launchArgs.TileId;
            return true;
        }
        catch (COMException ex)
        {
            Log.Warning(ex, "Launch activation data could not be read. Continuing as a standard launch.");
            return false;
        }
    }
}
