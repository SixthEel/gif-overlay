using Avalonia;
using Avalonia.Media;
using GifOverlay.Core;

namespace GifOverlay.Tests;

/// <summary>
/// Covers the manager's state rules from the specification. Everything here runs headless:
/// <see cref="GifManager"/> talks to <see cref="IGifOverlay"/>, not to Avalonia.
/// </summary>
public class GifManagerTests
{
    private const string CatGif = "/gifs/cat.gif";
    private const string DogGif = "/gifs/dog.gif";

    // --- Initial state -------------------------------------------------------

    [Fact]
    public void Starts_with_default_scale_and_click_through_on()
    {
        var manager = NewManager(out _);

        Assert.Equal(100, manager.ScalePercent);
        Assert.Equal(1.0, manager.ScaleFactor);
        Assert.True(manager.ClickThroughEnabled);
        Assert.Empty(manager.LoadedGifPaths);
        Assert.Empty(manager.ActiveOverlays);
    }

    // --- Loaded GIF list -----------------------------------------------------

    [Fact]
    public void AddGifFile_stores_the_full_path()
    {
        var manager = NewManager(out _);

        Assert.True(manager.AddGifFile(CatGif));
        Assert.Equal(new[] { CatGif }, manager.LoadedGifPaths);
    }

    [Fact]
    public void AddGifFile_ignores_a_path_that_is_already_loaded()
    {
        var manager = NewManager(out _);
        manager.AddGifFile(CatGif);

        Assert.False(manager.AddGifFile(CatGif));
        Assert.Single(manager.LoadedGifPaths);
    }

    [Fact]
    public void List_entry_shows_the_file_name_only()
    {
        var entry = GifListEntry.FromPath(CatGif);

        Assert.Equal("cat.gif", entry.FileName);
        Assert.Equal(CatGif, entry.FullPath);
        Assert.Equal("cat.gif", entry.ToString());
    }

    // --- Showing overlays ----------------------------------------------------

    [Fact]
    public void ShowGif_shows_one_overlay_and_records_it()
    {
        var manager = NewManager(out var factory);

        manager.ShowGif(CatGif);

        Assert.Equal(1, factory.Created.Single().ShowCount);
        Assert.Single(manager.ActiveOverlays);
        Assert.Equal(CatGif, factory.Created.Single().GifPath);
    }

    [Fact]
    public void ShowGif_gives_the_new_overlay_the_current_scale_and_click_through()
    {
        var manager = NewManager(out _);
        manager.SetScalePercent(250);
        manager.SetClickThroughEnabled(false);

        var overlay = manager.ShowGif(CatGif);

        Assert.Equal(250, overlay.ScalePercent);
        Assert.False(overlay.ClickThroughEnabled);
    }

    [Fact]
    public void ShowGif_can_show_the_same_gif_more_than_once()
    {
        var manager = NewManager(out _);

        manager.ShowGif(CatGif);
        manager.ShowGif(CatGif);

        Assert.Equal(2, manager.ActiveOverlays.Count);
    }

    [Fact]
    public void ShowGif_that_cannot_be_decoded_throws_and_adds_nothing()
    {
        var manager = NewManager(out var factory);
        factory.FailWith = _ => new InvalidDataException("not a gif");

        var ex = Assert.Throws<GifLoadException>(() => manager.ShowGif(CatGif));

        Assert.Equal(CatGif, ex.GifPath);
        Assert.Empty(manager.ActiveOverlays);
    }

    [Fact]
    public void Overlay_that_fails_to_appear_is_not_left_in_the_active_list()
    {
        var manager = NewManager(out var factory);
        factory.FailOnShow = true;

        Assert.Throws<GifLoadException>(() => manager.ShowGif(CatGif));

        Assert.Empty(manager.ActiveOverlays);
        Assert.True(factory.Created.Single().Disposed);
    }

    // --- Scale ---------------------------------------------------------------

    [Fact]
    public void Scale_change_is_pushed_to_every_active_overlay()
    {
        var manager = NewManager(out _);
        var cat = manager.ShowGif(CatGif);
        var dog = manager.ShowGif(DogGif);

        manager.SetScalePercent(175);

        Assert.Equal(175, cat.ScalePercent);
        Assert.Equal(175, dog.ScalePercent);
        Assert.Equal(1.75, manager.ScaleFactor);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(5, 10)]
    [InlineData(10, 10)]
    [InlineData(150, 150)]
    [InlineData(300, 300)]
    [InlineData(400, 300)]
    public void Scale_is_clamped_to_the_supported_range(double requested, double expected)
    {
        var manager = NewManager(out _);

        manager.SetScalePercent(requested);

        Assert.Equal(expected, manager.ScalePercent);
    }

    [Fact]
    public void Scale_change_with_no_overlays_is_harmless()
    {
        var manager = NewManager(out _);

        manager.SetScalePercent(120);

        Assert.Equal(120, manager.ScalePercent);
        Assert.Empty(manager.ActiveOverlays);
    }

    // --- Click-through -------------------------------------------------------

    [Fact]
    public void Click_through_toggle_is_pushed_to_every_active_overlay()
    {
        var manager = NewManager(out _);
        var cat = manager.ShowGif(CatGif);
        var dog = manager.ShowGif(DogGif);

        manager.SetClickThroughEnabled(false);
        Assert.False(cat.ClickThroughEnabled);
        Assert.False(dog.ClickThroughEnabled);

        manager.SetClickThroughEnabled(true);
        Assert.True(cat.ClickThroughEnabled);
        Assert.True(dog.ClickThroughEnabled);
    }

    // --- Closing -------------------------------------------------------------

    [Fact]
    public void CloseGif_closes_every_instance_of_that_gif_only()
    {
        var manager = NewManager(out _);
        var cat1 = manager.ShowGif(CatGif);
        var cat2 = manager.ShowGif(CatGif);
        var dog = manager.ShowGif(DogGif);

        var closed = manager.CloseGif(CatGif);

        Assert.Equal(2, closed);
        Assert.True(cat1.IsClosed);
        Assert.True(cat2.IsClosed);
        Assert.False(dog.IsClosed);
        Assert.Equal(new[] { dog }, manager.ActiveOverlays);
    }

    [Fact]
    public void CloseGif_for_a_gif_that_is_not_displayed_does_nothing()
    {
        var manager = NewManager(out _);
        manager.ShowGif(CatGif);

        var closed = manager.CloseGif(DogGif);

        Assert.Equal(0, closed);
        Assert.Single(manager.ActiveOverlays);
    }

    [Fact]
    public void CloseAll_closes_everything()
    {
        var manager = NewManager(out _);
        manager.ShowGif(CatGif);
        manager.ShowGif(CatGif);
        manager.ShowGif(DogGif);

        var closed = manager.CloseAll();

        Assert.Equal(3, closed);
        Assert.Empty(manager.ActiveOverlays);
    }

    [Fact]
    public void Closing_an_overlay_directly_removes_it_from_the_active_list()
    {
        var manager = NewManager(out var factory);
        manager.ShowGif(CatGif);

        // Stands in for the user closing the overlay window itself.
        factory.Created.Single().SimulateUserClose();

        Assert.Empty(manager.ActiveOverlays);
    }

    [Fact]
    public void Overlay_requesting_close_all_closes_every_overlay()
    {
        var manager = NewManager(out var factory);
        manager.ShowGif(CatGif);
        manager.ShowGif(DogGif);

        // Stands in for Ctrl+Q pressed while an overlay has focus.
        factory.Created[0].RaiseCloseAll();

        Assert.Empty(manager.ActiveOverlays);
        Assert.All(factory.Created, overlay => Assert.True(overlay.IsClosed));
    }

    [Fact]
    public void Loaded_gif_list_is_kept_when_overlays_close()
    {
        var manager = NewManager(out _);
        manager.AddGifFile(CatGif);
        manager.ShowGif(CatGif);

        manager.CloseAll();

        Assert.Equal(new[] { CatGif }, manager.LoadedGifPaths);
    }

    // --- Queries and notifications -------------------------------------------

    [Fact]
    public void IsGifDisplayed_reports_what_is_on_screen()
    {
        var manager = NewManager(out _);
        manager.ShowGif(CatGif);

        Assert.True(manager.IsGifDisplayed(CatGif));
        Assert.False(manager.IsGifDisplayed(DogGif));
    }

    [Fact]
    public void StateChanged_fires_for_every_kind_of_change()
    {
        var manager = NewManager(out _);
        var raised = 0;
        manager.StateChanged += (_, _) => raised++;

        manager.AddGifFile(CatGif);
        manager.ShowGif(CatGif);
        manager.SetScalePercent(150);
        manager.SetClickThroughEnabled(false);
        manager.CloseAll();

        Assert.Equal(5, raised);
    }

    // --- Helpers -------------------------------------------------------------

    private static GifManager NewManager(out FakeOverlayFactory factory)
    {
        factory = new FakeOverlayFactory();
        return new GifManager(factory);
    }

    private sealed class FakeOverlayFactory : IGifOverlayFactory
    {
        public List<FakeOverlay> Created { get; } = new();

        public Func<string, Exception>? FailWith { get; set; }

        public bool FailOnShow { get; set; }

        public IGifOverlay Create(string gifPath, double scalePercent, bool clickThroughEnabled)
        {
            if (FailWith is not null)
            {
                throw FailWith(gifPath);
            }

            var overlay = new FakeOverlay(gifPath, scalePercent, clickThroughEnabled);
            if (FailOnShow)
            {
                overlay.ThrowOnShow = true;
            }

            Created.Add(overlay);
            return overlay;
        }
    }

    private sealed class FakeOverlay : IGifOverlay
    {
        public FakeOverlay(string gifPath, double scalePercent, bool clickThroughEnabled)
        {
            GifPath = gifPath;
            ScalePercent = scalePercent;
            ClickThroughEnabled = clickThroughEnabled;
        }

        public string GifPath { get; }

        public double ScalePercent { get; set; }

        public bool ClickThroughEnabled { get; set; }

        public bool SupportsClickThrough => true;

        public PixelPoint Position { get; set; }

        public double Rotation { get; set; }

        public double RotationDegrees
        {
            get => Rotation;
            set => Rotation = value;
        }

        public Color? ChromaKeyColor { get; set; }

        public Color? MagicWandColor
        {
            get => ChromaKeyColor;
            set => ChromaKeyColor = value;
        }

        public double OverlayOpacity { get; set; } = 1.0;

        public bool HoverFadeEnabled { get; set; }

        public bool IsClosed { get; private set; }

        public bool Disposed { get; private set; }

        public bool ThrowOnShow { get; set; }

        public int ShowCount { get; private set; }

        public event EventHandler? OverlayClosed;

        public event EventHandler? CloseAllRequested;

        public void ShowOverlay()
        {
            if (ThrowOnShow)
            {
                throw new InvalidOperationException("window could not be shown");
            }

            ShowCount++;
        }

        public void CloseOverlay()
        {
            if (IsClosed)
            {
                return;
            }

            IsClosed = true;
            OverlayClosed?.Invoke(this, EventArgs.Empty);
        }

        public void SimulateUserClose() => CloseOverlay();

        public void RaiseCloseAll() => CloseAllRequested?.Invoke(this, EventArgs.Empty);

        public void Dispose() => Disposed = true;
    }
}
