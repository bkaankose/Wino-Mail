using AppKit;
using Foundation;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The app's windows. Use this instead of <c>NSApplication.DangerousWindows</c>.</summary>
/// <remarks>
/// Native AOT cannot create <c>NSArray&lt;NSWindow&gt;</c> (the binding resolves to an empty factory), so every read of
/// <c>DangerousWindows</c> throws in Release builds. The untyped array has no such problem.
/// </remarks>
internal static class AppWindows
{
    private static readonly NSString WindowsKey = new("windows");

    /// <summary>A snapshot of the windows, on the main thread. It keeps them alive only as long as the caller holds it.</summary>
    public static NSWindow[] All()
        => NSApplication.SharedApplication.ValueForKey(WindowsKey) is NSArray windows ? NSArray.FromArray<NSWindow>(windows) : [];
}
