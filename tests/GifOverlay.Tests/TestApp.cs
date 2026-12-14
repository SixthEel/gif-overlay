using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;

namespace GifOverlay.Tests;

/// <summary>
/// Entry point for <c>HeadlessUnitTestSession</c>. Deliberately not the real <see cref="GifOverlay.App"/>,
/// so tests get the Fluent theme without the real app's startup behaviour.
/// </summary>
public sealed class TestApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    /// <summary>
    /// Uses the headless windowing platform but real Skia rasterisation, so
    /// <c>CaptureRenderedFrame</c> returns actual pixels instead of a blank stub.
    /// </summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
