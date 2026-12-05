using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Windows.System;
using Windows.UI.Core;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// AltGr arrives as Control+Alt (#1261). Control shortcuts must leave it alone so it types its character, such as ą,
/// ż or [ on layouts that have one.
/// </summary>
internal static partial class AltGrKeys
{
    private const byte KeyDown = 0x80;
    private const byte Toggled = 0x01;
    private const uint DoNotChangeKeyboardState = 0x4;

    public static bool IsDown()
        => IsKeyDown(VirtualKey.Control) && IsKeyDown(VirtualKey.Menu);

    /// <summary>A Control accelerator without Alt that fired for an AltGr key.</summary>
    public static bool IsAltGrChord(VirtualKeyModifiers acceleratorModifiers)
        => acceleratorModifiers.HasFlag(VirtualKeyModifiers.Control)
           && !acceleratorModifiers.HasFlag(VirtualKeyModifiers.Menu)
           && IsKeyDown(VirtualKey.Menu);

    /// <summary>The text AltGr with <paramref name="key"/> types on the active keyboard layout; empty when it types none.</summary>
    public static unsafe string GetText(VirtualKey key, uint scanCode)
    {
        var state = new byte[256];
        state[(int)VirtualKey.Control] = KeyDown;
        state[(int)VirtualKey.LeftControl] = KeyDown;
        state[(int)VirtualKey.Menu] = KeyDown;
        state[(int)VirtualKey.RightMenu] = KeyDown;
        if (IsKeyDown(VirtualKey.Shift))
        {
            state[(int)VirtualKey.Shift] = KeyDown;
            state[(int)VirtualKey.LeftShift] = KeyDown;
        }

        if (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.CapitalLock).HasFlag(CoreVirtualKeyStates.Locked))
            state[(int)VirtualKey.CapitalLock] = Toggled;

        const int bufferLength = 8;
        var buffer = stackalloc char[bufferLength];
        int length;
        fixed (byte* keyState = state)
            length = ToUnicodeEx((uint)key, scanCode, keyState, buffer, bufferLength, DoNotChangeKeyboardState, GetKeyboardLayout(0));

        // A negative length is a dead key, which composes with the next key; it is not typed here.
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    private static bool IsKeyDown(VirtualKey key)
        => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    [LibraryImport("user32.dll")]
    private static partial nint GetKeyboardLayout(uint threadId);

    [LibraryImport("user32.dll", EntryPoint = "ToUnicodeEx")]
    private static unsafe partial int ToUnicodeEx(uint virtualKey, uint scanCode, byte* keyState,
        char* buffer, int bufferLength, uint flags, nint keyboardLayout);
}
