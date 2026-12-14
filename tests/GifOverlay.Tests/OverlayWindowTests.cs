using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Labs.Gif;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GifOverlay.Core;
using GifOverlay.Views;

namespace GifOverlay.Tests;

/// <summary>
/// Drives the real Avalonia windows on the headless platform, so the window flags, GIF decoding,
/// scale arithmetic, dragging and Ctrl+Q are all exercised through the code the app actually runs.
/// </summary>
public class OverlayWindowTests
{
    /// <summary>40x24, 3 frames, 200 ms per frame - see tools/make_fixture_gif.py.</summary>
    private const int FixtureWidth = 40;
    private const int FixtureHeight = 24;

    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "fixtures", "anim_40x24_3f.gif");

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.StartNew(typeof(TestApp));

    private static Task<T> RunOnUi<T>(Func<T> action) =>
        Session.Dispatch(action, CancellationToken.None);

    // --- Decoding ------------------------------------------------------------

    [Fact]
    public void Fixture_is_present_and_is_a_real_gif()
    {
        Assert.True(File.Exists(FixturePath), $"missing fixture: {FixturePath}");
        Assert.Equal(
            new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 },
            File.ReadAllBytes(FixturePath).Take(6).ToArray());
    }

    [Fact]
    public async Task Overlay_decodes_the_gifs_natural_size()
    {
        var size = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, 100, clickThroughEnabled: true);
            var result = overlay.OriginalSize;
            overlay.Dispose();
            return result;
        });

        Assert.Equal(new PixelSize(FixtureWidth, FixtureHeight), size);
    }

    [Fact]
    public async Task Gif_frames_advance_over_time()
    {
        var result = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, 100, clickThroughEnabled: true);
            try
            {
                overlay.Show();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                using var first = overlay.CaptureRenderedFrame();
                if (first is null)
                {
                    return "no-frame-captured";
                }

                var before = ReadPixels(first);

                // Avalonia's headless render timer reports a real stopwatch reading, so forcing
                // ticks back-to-back advances almost no time. Real time has to pass for the GIF
                // to reach its next frame (the fixture changes frame every 200 ms).
                Thread.Sleep(500);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                using var second = overlay.CaptureRenderedFrame();
                if (second is null)
                {
                    return "no-frame-captured";
                }

                var after = ReadPixels(second);

                // The GIF must actually be painted, not just be a blank overlay either way.
                if (!HasVisiblePixels(before))
                {
                    return "nothing-drawn";
                }

                return before.SequenceEqual(after) ? "frame-unchanged" : "frame-changed";
            }
            finally
            {
                overlay.Dispose();
            }
        });

        Assert.Equal("frame-changed", result);
    }

    // --- Window flags --------------------------------------------------------

    [Fact]
    public async Task Overlay_is_borderless_topmost_transparent_and_out_of_the_taskbar()
    {
        var result = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, 100, clickThroughEnabled: true);
            try
            {
                return new
                {
                    overlay.WindowDecorations,
                    overlay.Topmost,
                    overlay.ShowInTaskbar,
                    overlay.CanResize,
                    overlay.ShowActivated,
                    IsTransparentBackground = ReferenceEquals(overlay.Background, Brushes.Transparent),
                    RequestsTransparency = overlay.TransparencyLevelHint?.Contains(WindowTransparencyLevel.Transparent) ?? false,
                    ShowsGifImage = overlay.Content is GifImage,
                    HasCursor = overlay.Cursor is not null,
                };
            }
            finally
            {
                overlay.Dispose();
            }
        });

        Assert.Equal(WindowDecorations.None, result.WindowDecorations);
        Assert.True(result.Topmost, "overlay must stay above other windows");
        Assert.False(result.ShowInTaskbar, "overlay must not appear in the taskbar");
        Assert.False(result.CanResize);
        Assert.False(result.ShowActivated, "overlay must not steal focus from the manager");
        Assert.True(result.IsTransparentBackground);
        Assert.True(result.RequestsTransparency);
        Assert.True(result.ShowsGifImage);
        Assert.True(result.HasCursor);
    }

    // --- Scale ---------------------------------------------------------------

    [Theory]
    [InlineData(10, 4, 2.4)]
    [InlineData(50, 20, 12)]
    [InlineData(100, 40, 24)]
    [InlineData(200, 80, 48)]
    [InlineData(300, 120, 72)]
    public async Task Window_is_sized_from_the_gif_dimensions_and_scale(
        double scalePercent, double expectedWidth, double expectedHeight)
    {
        var size = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, scalePercent, clickThroughEnabled: true);
            var result = new Size(overlay.Width, overlay.Height);
            overlay.Dispose();
            return result;
        });

        // Scale factors of a whole-number GIF size can legitimately land on a fraction.
        Assert.Equal(expectedWidth, size.Width, 6);
        Assert.Equal(expectedHeight, size.Height, 6);
    }

    [Fact]
    public async Task Changing_scale_resizes_a_visible_overlay()
    {
        var size = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, 100, clickThroughEnabled: true);
            try
            {
                overlay.Show();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                overlay.ScalePercent = 250;
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                return new Size(overlay.Width, overlay.Height);
            }
            finally
            {
                overlay.Dispose();
            }
        });

        Assert.Equal(100, size.Width);
        Assert.Equal(60, size.Height);
    }

    [Fact]
    public async Task Scale_is_clamped_on_the_overlay_too()
    {
        var scale = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, 100, clickThroughEnabled: true);
            overlay.ScalePercent = 5000;
            var high = overlay.ScalePercent;
            overlay.ScalePercent = -20;
            var low = overlay.ScalePercent;
            overlay.Dispose();
            return (high, low);
        });

        Assert.Equal(300, scale.high);
        Assert.Equal(10, scale.low);
    }

    // --- Dragging ------------------------------------------------------------

    [Fact]
    public async Task Dragging_with_the_left_button_moves_the_overlay()
    {
        var moved = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, 100, clickThroughEnabled: false);
            try
            {
                overlay.Show();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                overlay.Position = new PixelPoint(200, 300);

                var start = overlay.Position;

                overlay.MouseDown(new Point(5, 5), MouseButton.Left, RawInputModifiers.None);
                overlay.MouseMove(new Point(45, 35), RawInputModifiers.None);
                overlay.MouseUp(new Point(45, 35), MouseButton.Left, RawInputModifiers.None);

                var end = overlay.Position;
                return (
                    DeltaX: end.X - start.X,
                    DeltaY: end.Y - start.Y,
                    IsCaptured: overlay.Cursor is not null);
            }
            finally
            {
                overlay.Dispose();
            }
        });

        Assert.Equal(40, moved.DeltaX);
        Assert.Equal(30, moved.DeltaY);
        Assert.True(moved.IsCaptured);
    }

    [Fact]
    public async Task Click_through_overlays_ignore_the_mouse()
    {
        var delta = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, 100, clickThroughEnabled: true);
            try
            {
                overlay.Show();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                overlay.Position = new PixelPoint(120, 120);

                var start = overlay.Position;
                overlay.MouseDown(new Point(5, 5), MouseButton.Left, RawInputModifiers.None);
                overlay.MouseMove(new Point(65, 65), RawInputModifiers.None);
                overlay.MouseUp(new Point(65, 65), MouseButton.Left, RawInputModifiers.None);

                var end = overlay.Position;
                return (DeltaX: end.X - start.X, DeltaY: end.Y - start.Y);
            }
            finally
            {
                overlay.Dispose();
            }
        });

        Assert.Equal(0, delta.DeltaX);
        Assert.Equal(0, delta.DeltaY);
    }

    // --- Click-through reporting --------------------------------------------

    [Fact]
    public async Task Click_through_availability_is_reported_instead_of_silently_failing()
    {
        var supported = await RunOnUi(() =>
        {
            var overlay = new GifOverlayWindow(FixturePath, 100, clickThroughEnabled: true);
            try
            {
                overlay.Show();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                // Toggling must never throw, whatever the platform can do.
                overlay.ClickThroughEnabled = false;
                overlay.ClickThroughEnabled = true;

                return overlay.SupportsClickThrough;
            }
            finally
            {
                overlay.Dispose();
            }
        });

        // The headless platform exposes no native window to make input-transparent.
        Assert.False(supported);
    }

    // --- Ctrl+Q --------------------------------------------------------------

    [Fact]
    public async Task Ctrl_Q_on_an_overlay_closes_every_overlay()
    {
        var remaining = await RunOnUi(() =>
        {
            var manager = new GifManager(new GifOverlayFactory());
            try
            {
                manager.ShowGif(FixturePath);
                var second = (GifOverlayWindow)manager.ShowGif(FixturePath);

                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                second.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.Control);

                return manager.ActiveOverlays.Count;
            }
            finally
            {
                manager.CloseAll();
            }
        });

        Assert.Equal(0, remaining);
    }

    [Fact]
    public async Task Ctrl_Q_on_the_manager_window_closes_every_overlay()
    {
        var result = await RunOnUi(() =>
        {
            var manager = new GifManager(new GifOverlayFactory());

            // The window has to talk to the manager that owns the overlays.
            var main = new MainWindow(manager);
            try
            {
                manager.ShowGif(FixturePath);
                main.Show();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();

                // A plain Q must not close anything.
                main.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.None);
                var afterPlainQ = manager.ActiveOverlays.Count;

                main.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.Control);

                return (AfterPlainQ: afterPlainQ, AfterCtrlQ: manager.ActiveOverlays.Count);
            }
            finally
            {
                manager.CloseAll();
                main.Close();
            }
        });

        Assert.Equal(1, result.AfterPlainQ);
        Assert.Equal(0, result.AfterCtrlQ);
    }

    // --- Load failures -------------------------------------------------------

    [Fact]
    public async Task Missing_file_fails_with_a_user_facing_error()
    {
        var message = await RunOnUi(() =>
        {
            var missing = Path.Combine(Path.GetTempPath(), "gif-overlay-does-not-exist.gif");
            var ex = Record.Exception(() => new GifOverlayWindow(missing, 100, true));
            Assert.IsType<GifLoadException>(ex);
            return ex!.Message;
        });

        Assert.Contains("gif-overlay-does-not-exist.gif", message);
    }

    [Fact]
    public async Task Non_gif_file_fails_with_a_user_facing_error()
    {
        var message = await RunOnUi(() =>
        {
            var bogus = Path.Combine(Path.GetTempPath(), "gif-overlay-not-a-gif.gif");
            File.WriteAllText(bogus, "this is definitely not a GIF");

            try
            {
                var ex = Record.Exception(() => new GifOverlayWindow(bogus, 100, true));
                Assert.IsType<GifLoadException>(ex);
                return ex!.Message;
            }
            finally
            {
                File.Delete(bogus);
            }
        });

        Assert.Contains("not-a-gif.gif", message);
    }

    // --- Manager window ------------------------------------------------------

    [Fact]
    public async Task Manager_window_matches_the_specified_controls()
    {
        var state = await RunOnUi(() =>
        {
            var main = new MainWindow();
            try
            {
                // Controls can only be read from the UI thread, so copy everything out here.
                var slider = main.FindControl<Slider>("ScaleSlider");
                var clickThrough = main.FindControl<CheckBox>("ClickThroughCheckBox");

                return new ManagerWindowState(
                    MinWidth: main.MinWidth,
                    MinHeight: main.MinHeight,
                    SliderMinimum: slider?.Minimum ?? double.NaN,
                    SliderMaximum: slider?.Maximum ?? double.NaN,
                    SliderValue: slider?.Value ?? double.NaN,
                    ClickThroughChecked: clickThrough?.IsChecked == true,
                    ScaleLabelText: main.FindControl<TextBlock>("ScaleLabel")?.Text,
                    InfoText: main.FindControl<TextBlock>("InfoLabel")?.Text,
                    HasList: main.FindControl<ListBox>("LoadedGifsListBox") is not null,
                    HasLoadButton: main.FindControl<Button>("LoadGifButton") is not null,
                    HasShowButton: main.FindControl<Button>("ShowSelectedButton") is not null,
                    HasCloseSelectedButton: main.FindControl<Button>("CloseSelectedButton") is not null,
                    HasCloseAllButton: main.FindControl<Button>("CloseAllButton") is not null);
            }
            finally
            {
                main.Close();
            }
        });

        Assert.Equal(500, state.MinWidth);
        Assert.Equal(400, state.MinHeight);

        Assert.Equal(10, state.SliderMinimum);
        Assert.Equal(300, state.SliderMaximum);
        Assert.Equal(100, state.SliderValue);

        Assert.True(state.ClickThroughChecked);
        Assert.Equal("100%", state.ScaleLabelText);

        Assert.True(state.HasList);
        Assert.False(string.IsNullOrWhiteSpace(state.InfoText));
        Assert.Contains("Ctrl+Q", state.InfoText!);

        Assert.True(state.HasLoadButton);
        Assert.True(state.HasShowButton);
        Assert.True(state.HasCloseSelectedButton);
        Assert.True(state.HasCloseAllButton);
    }

    // --- Helpers -------------------------------------------------------------

    /// <summary>A snapshot of the manager window's controls, safe to read off the UI thread.</summary>
    private sealed record ManagerWindowState(
        double MinWidth,
        double MinHeight,
        double SliderMinimum,
        double SliderMaximum,
        double SliderValue,
        bool ClickThroughChecked,
        string? ScaleLabelText,
        string? InfoText,
        bool HasList,
        bool HasLoadButton,
        bool HasShowButton,
        bool HasCloseSelectedButton,
        bool HasCloseAllButton);

    /// <summary>True when at least one pixel was actually painted (BGRA, so alpha is every 4th byte).</summary>
    private static bool HasVisiblePixels(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
        {
            if (bgra[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static byte[] ReadPixels(WriteableBitmap bitmap)
    {
        var width = bitmap.PixelSize.Width;
        var height = bitmap.PixelSize.Height;
        var stride = width * 4;
        var buffer = new byte[stride * height];
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);

        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), buffer.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        return buffer;
    }
}
