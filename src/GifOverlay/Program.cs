using System;
using System.IO;
using System.Linq;
using Avalonia;

namespace GifOverlay;

internal static class Program
{
    /// <summary>Set when the process was started with <c>--selftest</c>.</summary>
    public static bool SelfTestRequested { get; private set; }

    /// <summary>The GIF to use for <c>--selftest</c>.</summary>
    public static string SelfTestGifPath { get; private set; } = string.Empty;

    // Avalonia's Win32 backend needs an STA thread on Windows.
    [STAThread]
    public static void Main(string[] args)
    {
        SelfTestRequested = args.Contains("--selftest");

        if (SelfTestRequested)
        {
            // An explicit path wins; otherwise look for the bundled test fixture, then the
            // repository fixture used during development.
            SelfTestGifPath =
                args.FirstOrDefault(arg => !arg.StartsWith("--") && File.Exists(arg))
                ?? Path.Combine(AppContext.BaseDirectory, "fixtures", "anim_40x24_3f.gif");
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
