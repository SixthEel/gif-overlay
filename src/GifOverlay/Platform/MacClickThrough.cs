using System;
using System.Runtime.InteropServices;

namespace GifOverlay.Platform;

/// <summary>
/// macOS click-through by setting <c>NSWindow.ignoresMouseEvents</c>, which is the AppKit
/// equivalent of Windows' <c>WS_EX_TRANSPARENT</c>.
/// <para>
/// Avalonia hands us the <c>NSWindow*</c> through its platform handle, so this is a single
/// Objective-C message send rather than an AppKit binding.
/// </para>
/// </summary>
internal sealed class MacClickThrough : INativeClickThrough
{
    private static nint _setIgnoresMouseEvents;

    private readonly nint _nsWindow;

    public MacClickThrough(nint nsWindow) => _nsWindow = nsWindow;

    public bool TrySet(bool enabled)
    {
        if (_nsWindow == nint.Zero)
        {
            return false;
        }

        try
        {
            // Resolved on first use so loading this type can never throw on another platform.
            if (_setIgnoresMouseEvents == nint.Zero)
            {
                _setIgnoresMouseEvents = sel_registerName("setIgnoresMouseEvents:");
            }

            if (_setIgnoresMouseEvents == nint.Zero)
            {
                return false;
            }

            objc_msgSend_bool(_nsWindow, _setIgnoresMouseEvents, enabled);
            return true;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern nint sel_registerName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_bool(
        nint receiver, nint selector, [MarshalAs(UnmanagedType.I1)] bool value);
}
