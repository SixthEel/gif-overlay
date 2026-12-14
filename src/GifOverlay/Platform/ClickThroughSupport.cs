using System;

namespace GifOverlay.Platform;

/// <summary>
/// Explains what click-through can and cannot do on the current platform, so the UI can tell the
/// user why the checkbox stopped having an effect instead of failing silently.
/// </summary>
public static class ClickThroughSupport
{
    /// <summary>A short, user-facing description of the current platform's limitation.</summary>
    public static string DescribePlatformLimitation()
    {
        if (OperatingSystem.IsWindows())
        {
            return "On Windows this needs the WS_EX_TRANSPARENT window style, which could not be applied to this window.";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "On macOS this needs NSWindow.ignoresMouseEvents, which could not be applied to this window.";
        }

        if (OperatingSystem.IsLinux())
        {
            return "On Linux pass-through only works on X11 (via the XShape input region). " +
                   "Native Wayland sessions have no protocol that lets an application declare itself " +
                   "input-transparent, so overlays will keep receiving the mouse. " +
                   "Starting the app in an X11 session (or under XWayland with a compositor that honours " +
                   "the input shape) enables it.";
        }

        return "Click-through is not implemented for this platform.";
    }
}
