using System;
using System.Runtime.InteropServices;

namespace GifOverlay.Platform;

/// <summary>
/// Windows click-through, the direct replacement for the WinForms original's user32 P/Invoke.
/// <para>
/// <c>WS_EX_TRANSPARENT</c> is what makes mouse input fall through to the window underneath;
/// <c>WS_EX_LAYERED</c> is set alongside it because that is the combination Windows requires for
/// the pass-through to apply to the whole window rather than just its painted region.
/// </para>
/// <para>
/// The window's pristine extended style is captured before the first change and restored
/// verbatim when click-through is turned off, so flags that Avalonia set itself (for example
/// <c>WS_EX_LAYERED</c> on a transparent window) are never cleared by accident.
/// </para>
/// </summary>
internal sealed class Win32ClickThrough : INativeClickThrough
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;
    private const long WsExLayered = 0x00080000L;

    private readonly nint _hwnd;
    private long? _pristineExStyle;

    public Win32ClickThrough(nint hwnd) => _hwnd = hwnd;

    public bool TrySet(bool enabled)
    {
        try
        {
            _pristineExStyle ??= ReadExStyle(_hwnd);

            var target = enabled
                ? _pristineExStyle.Value | WsExTransparent | WsExLayered
                : _pristineExStyle.Value;

            WriteExStyle(_hwnd, target);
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

    // GWL_EXSTYLE lives in the lower 32 bits, but use the pointer-wide entry points on 64-bit
    // processes so we always read and write the full style value.
    private static long ReadExStyle(nint hwnd) =>
        IntPtr.Size == 8
            ? (long)GetWindowLongPtr(hwnd, GwlExStyle)
            : GetWindowLong(hwnd, GwlExStyle);

    private static void WriteExStyle(nint hwnd, long exStyle)
    {
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr(hwnd, GwlExStyle, (nint)exStyle);
        }
        else
        {
            SetWindowLong(hwnd, GwlExStyle, unchecked((int)exStyle));
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);
}
