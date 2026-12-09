using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.Windows.Services;

/// <summary>
/// Asks Windows whether a screen reader runs: the system screen reader flag, which NVDA, JAWS and others set, or
/// Narrator, which does not always set it. Only for the one-time Accessibility mode offer; the answer is never stored,
/// logged or sent.
/// </summary>
internal sealed partial class WindowsScreenReaderDetector : IScreenReaderDetector
{
    private const uint SpiGetScreenReader = 0x0046;
    private const string NarratorStateKey = @"Software\Microsoft\Narrator\NoRoam";

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint parameter, out int value, uint winIni);

    public bool IsScreenReaderActive()
        => IsSystemScreenReaderFlagSet() || IsNarratorRunning();

    private static bool IsSystemScreenReaderFlagSet()
    {
        try
        {
            return SystemParametersInfo(SpiGetScreenReader, 0, out var isRunning, 0) && isRunning != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Narrator sets RunningState to 1 while it runs, but the value stays 1 when Narrator is ended without turning it
    // off (checked on Windows 11 26H2), so only a 0 is trusted and a 1 is confirmed by the process.
    private static bool IsNarratorRunning()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(NarratorStateKey);
            if (key?.GetValue("RunningState") is 0)
                return false;
        }
        catch (Exception)
        {
        }

        try
        {
            var processes = Process.GetProcessesByName("Narrator");
            var isRunning = processes.Length > 0;
            foreach (var process in processes)
                process.Dispose();

            return isRunning;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
