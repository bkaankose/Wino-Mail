using System.Runtime.InteropServices;
using System.Threading;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>What the mail and the calendar print presenters share: the one print dialog of the process and the checks before it.</summary>
internal static partial class WindowsPrintSession
{
    // Windows shows one print dialog per process at a time.
    public static readonly SemaphoreSlim Gate = new(1, 1);

    public static bool IsPrinterInstalled(string printerName)
    {
        if (!OpenPrinter(printerName, out var printer, nint.Zero))
            return false;

        ClosePrinter(printer);
        return true;
    }

    public static bool IsUsableWindow(nint windowHandle) => windowHandle != nint.Zero && IsWindow(windowHandle);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint windowHandle);

    [LibraryImport("winspool.drv", EntryPoint = "OpenPrinterW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenPrinter(string printerName, out nint printer, nint defaults);

    [LibraryImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClosePrinter(nint printer);
}
