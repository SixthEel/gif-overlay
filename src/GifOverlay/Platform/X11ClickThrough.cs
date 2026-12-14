using System;
using System.Runtime.InteropServices;

namespace GifOverlay.Platform;

/// <summary>
/// X11 click-through using the XShape extension's <c>ShapeInput</c> region.
/// <para>
/// Setting the window's input shape to an <em>empty</em> region means the X server reports no
/// pointer hits inside it, so clicks fall through to whatever is behind. Resetting the input
/// shape to <c>None</c> restores the default behaviour (the whole window accepts input).
/// </para>
/// <para>
/// A second connection to the display is opened here, because X11 window shape operations do not
/// need to come from the owning client's connection. Only the window id crosses over.
/// </para>
/// <para>
/// This cannot work on native Wayland, which has no protocol for a client to declare itself
/// input-transparent. Under XWayland it depends on the compositor honouring the input shape.
/// </para>
/// </summary>
internal sealed class X11ClickThrough : INativeClickThrough, IDisposable
{
    // ShapeInput/ShapeClip were added in SHAPE 1.1; ShapeBounding has existed since 1.0.
    private const int ShapeInput = 2;
    private const int ShapeSet = 0;

    private readonly nint _window;
    private nint _display;
    private bool _displayOpened;

    public X11ClickThrough(nint window) => _window = window;

    public bool TrySet(bool enabled)
    {
        if (!EnsureDisplay())
        {
            return false;
        }

        try
        {
            if (enabled)
            {
                var region = XCreateRegion();
                if (region == nint.Zero)
                {
                    return false;
                }

                try
                {
                    XShapeCombineRegion(_display, _window, ShapeInput, 0, 0, region, ShapeSet);
                }
                finally
                {
                    XDestroyRegion(region);
                }
            }
            else
            {
                // None (0) means "no input shape" => back to the window's bounding box.
                XShapeCombineMask(_display, _window, ShapeInput, 0, 0, nint.Zero, ShapeSet);
            }

            XFlush(_display);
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

    /// <summary>
    /// Reports whether this X server can honour an input region at all, by checking that the
    /// SHAPE extension is present and at version 1.1 or newer. On an older server the combine
    /// call is accepted and silently does nothing, which would otherwise look like success.
    /// </summary>
    public string? DescribeState()
    {
        if (!EnsureDisplay())
        {
            return null;
        }

        try
        {
            if (XShapeQueryExtension(_display, out _, out _) == 0)
            {
                return "this X server has no SHAPE extension, so nothing was applied";
            }

            XShapeQueryVersion(_display, out var major, out var minor);

            // ShapeInput was added in SHAPE 1.1. Older servers only shape the bounding region,
            // in which case the request is accepted and silently does nothing.
            var supportsInputRegions = major > 1 || (major == 1 && minor >= 1);

            return supportsInputRegions
                ? $"SHAPE {major}.{minor} supports input regions, so the request was meaningful"
                : $"SHAPE {major}.{minor} has no input regions, so pass-through cannot work here";
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    private bool EnsureDisplay()
    {
        if (_displayOpened)
        {
            return _display != nint.Zero;
        }

        _displayOpened = true;

        try
        {
            _display = XOpenDisplay(null);
        }
        catch (DllNotFoundException)
        {
            _display = nint.Zero;
        }
        catch (EntryPointNotFoundException)
        {
            _display = nint.Zero;
        }

        return _display != nint.Zero;
    }

    public void Dispose()
    {
        if (_display != nint.Zero)
        {
            try
            {
                XCloseDisplay(_display);
            }
            catch (DllNotFoundException)
            {
                // Nothing to release if the library vanished.
            }
            catch (EntryPointNotFoundException)
            {
                // Same: the connection is gone along with the library.
            }

            _display = nint.Zero;
        }
    }

    [DllImport("libX11.so.6", EntryPoint = "XOpenDisplay")]
    private static extern nint XOpenDisplay(string? displayName);

    [DllImport("libX11.so.6", EntryPoint = "XCloseDisplay")]
    private static extern int XCloseDisplay(nint display);

    [DllImport("libX11.so.6", EntryPoint = "XFlush")]
    private static extern int XFlush(nint display);

    [DllImport("libX11.so.6", EntryPoint = "XCreateRegion")]
    private static extern nint XCreateRegion();

    [DllImport("libX11.so.6", EntryPoint = "XDestroyRegion")]
    private static extern int XDestroyRegion(nint region);

    [DllImport("libXext.so.6", EntryPoint = "XShapeCombineRegion")]
    private static extern int XShapeCombineRegion(
        nint display, nint window, int destKind, int xOffset, int yOffset, nint region, int op);

    [DllImport("libXext.so.6", EntryPoint = "XShapeCombineMask")]
    private static extern int XShapeCombineMask(
        nint display, nint window, int destKind, int xOffset, int yOffset, nint pixmap, int op);

    [DllImport("libXext.so.6", EntryPoint = "XShapeQueryExtension")]
    private static extern int XShapeQueryExtension(nint display, out int eventBase, out int errorBase);

    [DllImport("libXext.so.6", EntryPoint = "XShapeQueryVersion")]
    private static extern int XShapeQueryVersion(nint display, out int majorVersion, out int minorVersion);
}
