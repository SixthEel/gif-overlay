using System;
using Avalonia.Platform;

namespace GifOverlay.Platform;

/// <summary>
/// A single platform's mechanism for making a top-level window ignore mouse input.
/// </summary>
internal interface INativeClickThrough
{
    /// <summary>Enables or disables mouse pass-through. Returns false if it could not be applied.</summary>
    bool TrySet(bool enabled);

    /// <summary>
    /// Optional diagnostic describing the native state, when the backend can read it back.
    /// Returns <c>null</c> on platforms that cannot be queried.
    /// </summary>
    string? DescribeState() => null;

    /// <summary>
    /// Picks the backend matching the platform handle that Avalonia handed us, or <c>null</c>
    /// when this platform has no known implementation.
    /// </summary>
    static INativeClickThrough? ForHandle(IPlatformHandle handle)
    {
        var descriptor = handle.HandleDescriptor;

        if (OperatingSystem.IsWindows() && descriptor == "HWND")
        {
            return new Win32ClickThrough(handle.Handle);
        }

        // Avalonia 12's X11 backend reports the window as "XID"; older builds used "X11Window".
        // Anything else on Linux is not an X11 window, so an XShape change would be meaningless.
        if (OperatingSystem.IsLinux() && descriptor is not null && IsX11WindowDescriptor(descriptor))
        {
            return new X11ClickThrough(handle.Handle);
        }

        if (OperatingSystem.IsMacOS() && descriptor == "NSWindow")
        {
            return new MacClickThrough(handle.Handle);
        }

        return null;
    }

    private static bool IsX11WindowDescriptor(string descriptor) =>
        descriptor.Equals("XID", StringComparison.OrdinalIgnoreCase)
        || descriptor.Equals("X11Window", StringComparison.OrdinalIgnoreCase)
        || descriptor.Contains("X11", StringComparison.OrdinalIgnoreCase);
}
