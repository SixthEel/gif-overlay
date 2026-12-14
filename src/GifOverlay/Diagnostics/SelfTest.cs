using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using GifOverlay.Views;

namespace GifOverlay.Diagnostics;

/// <summary>
/// <c>--selftest [gif]</c> reports what the current platform actually granted: the native window
/// handle, the transparency level that came back, and whether click-through resolved.
/// <para>
/// These three are the only parts of this app that genuinely differ per platform, and none of them
/// can be assumed - a window can silently fall back to an opaque background when the compositor
/// refuses transparency.
/// </para>
/// </summary>
internal static class SelfTest
{
    public static void Run(IClassicDesktopStyleApplicationLifetime desktop, string gifPath)
    {
        GifOverlayWindow overlay;

        try
        {
            overlay = new GifOverlayWindow(gifPath, scalePercent: 100, clickThroughEnabled: true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"selftest: FAILED to load '{gifPath}'");
            Console.WriteLine($"selftest: {ex.Message}");
            desktop.Shutdown(1);
            return;
        }

        overlay.Show();

        // The native window is created asynchronously, so let the platform settle before looking
        // at anything that depends on the handle.
        DispatcherTimer? timer = null;
        timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(1200),
            DispatcherPriority.Background,
            (_, _) =>
            {
                timer!.Stop();

                var handle = overlay.TryGetPlatformHandle();

                Console.WriteLine($"gif                  : {Path.GetFileName(gifPath)} " +
                                  $"({overlay.OriginalSize.Width}x{overlay.OriginalSize.Height})");
                Console.WriteLine($"window size          : {overlay.Width}x{overlay.Height}");
                Console.WriteLine($"decorations          : {overlay.WindowDecorations}");
                Console.WriteLine($"topmost              : {overlay.Topmost}");
                Console.WriteLine($"shown in taskbar     : {overlay.ShowInTaskbar}");
                Console.WriteLine($"native handle        : {handle?.HandleDescriptor ?? "(not available)"}");
                Console.WriteLine($"transparency asked   : {Join(overlay.TransparencyLevelHint)}");
                Console.WriteLine($"transparency granted : {overlay.ActualTransparencyLevel}");
                Console.WriteLine($"click-through works  : {overlay.SupportsClickThrough}");

                var nativeState = overlay.DescribeClickThroughState();
                if (nativeState is not null)
                {
                    Console.WriteLine($"click-through state  : {nativeState}");
                }

                if (!overlay.SupportsClickThrough)
                {
                    Console.WriteLine($"click-through note   : {Platform.ClickThroughSupport.DescribePlatformLimitation()}");
                }

                overlay.Close();
                desktop.Shutdown();
            });

        timer.Start();
    }

    private static string Join(System.Collections.Generic.IReadOnlyList<WindowTransparencyLevel>? levels) =>
        levels is null || levels.Count == 0 ? "(none)" : string.Join(", ", levels);
}
