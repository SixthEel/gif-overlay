using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Labs.Gif;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GifOverlay.Core;
using GifOverlay.Platform;
using SkiaSharp;

namespace GifOverlay.Views;

/// <summary>
/// One floating overlay: borderless, always on top, absent from the taskbar, genuinely
/// transparent, draggable with the left mouse button, and optionally click-through.
/// Supports animated GIFs and static images, with optional chroma key and opacity.
/// </summary>
public sealed class GifOverlayWindow : Window, IGifOverlay
{
    private readonly ClickThroughController _clickThrough;
    private readonly Cursor _dragCursor = new(StandardCursorType.SizeAll);
    private readonly Cursor _idleCursor = new(StandardCursorType.Hand);

    private bool _isGif;
    private GifStreamSource? _gifSource;
    private Bitmap? _staticBitmap;
    private PixelSize _originalSize;

    // Chroma-key rendering for GIFs (SkiaSharp-decoded frames).
    private SKBitmap[]? _gifFrames;
    private int[]? _gifDurations;
    private int _currentFrame;
    private DispatcherTimer? _frameTimer;
    private Image? _frameImage;
    private WriteableBitmap? _frameWriteable;

    private GifImage? _gifImageControl;

    private double _scalePercent;
    private bool _clickThroughEnabled;
    private Color? _chromaKeyColor;
    private double _overlayOpacity = 1.0;
    private bool _isDragging;
    private PixelPoint _dragGrabOffset;
    private bool _positioned;
    private bool _cleanedUp;

    public GifOverlayWindow(string gifPath, double scalePercent, bool clickThroughEnabled,
        Color? chromaKeyColor = null, double overlayOpacity = 1.0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gifPath);

        GifPath = gifPath;
        _scalePercent = Math.Clamp(scalePercent, GifManager.MinScalePercent, GifManager.MaxScalePercent);
        _clickThroughEnabled = clickThroughEnabled;
        _chromaKeyColor = chromaKeyColor;
        _overlayOpacity = Math.Clamp(overlayOpacity, 0.0, 1.0);

        Title = Path.GetFileName(gifPath);

        var ext = Path.GetExtension(gifPath).ToLowerInvariant();
        _isGif = ext == ".gif";

        if (_isGif)
        {
            _gifSource = LoadGifSource(gifPath);
            _originalSize = _gifSource.Size;
        }
        else
        {
            _staticBitmap = LoadStaticBitmap(gifPath, _chromaKeyColor);
            _originalSize = _staticBitmap.PixelSize;
        }

        // Real per-pixel transparency.
        Background = Brushes.Transparent;
        TransparencyBackgroundFallback = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };

        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Cursor = _idleCursor;
        Opacity = _overlayOpacity;

        _clickThrough = new ClickThroughController(this);

        RebuildContent();

        ApplyScale();

        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
    }

    public PixelSize OriginalSize => _originalSize;

    public string GifPath { get; }

    public bool IsClosed { get; private set; }

    public bool SupportsClickThrough => _clickThrough.IsSupported;

    public event EventHandler? OverlayClosed;
    public event EventHandler? CloseAllRequested;

    public string? DescribeClickThroughState() => _clickThrough.DescribeState();

    public double ScalePercent
    {
        get => _scalePercent;
        set
        {
            var clamped = Math.Clamp(value, GifManager.MinScalePercent, GifManager.MaxScalePercent);
            if (clamped.Equals(_scalePercent))
            {
                return;
            }

            _scalePercent = clamped;
            ApplyScale();
        }
    }

    public bool ClickThroughEnabled
    {
        get => _clickThroughEnabled;
        set
        {
            if (_clickThroughEnabled == value)
            {
                return;
            }

            _clickThroughEnabled = value;
            ApplyClickThrough();
        }
    }

    public Color? ChromaKeyColor
    {
        get => _chromaKeyColor;
        set
        {
            if (_chromaKeyColor == value)
            {
                return;
            }

            _chromaKeyColor = value;

            if (!_isGif && _staticBitmap is not null)
            {
                // Reload static bitmap with new key.
                try
                {
                    _staticBitmap.Dispose();
                }
                catch
                {
                }
                _staticBitmap = LoadStaticBitmap(GifPath, _chromaKeyColor);
            }

            RebuildContent();
        }
    }

    public double OverlayOpacity
    {
        get => _overlayOpacity;
        set
        {
            _overlayOpacity = Math.Clamp(value, 0.0, 1.0);
            Opacity = _overlayOpacity;
        }
    }

    public void ShowOverlay() => Show();

    public void CloseOverlay() => Close();

    public void Dispose()
    {
        if (!IsClosed && IsVisible)
        {
            Close();
        }

        CleanUp();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _positioned = true;
        ApplyClickThrough();

        if (_isGif && _chromaKeyColor is not null)
        {
            StartFrameTimer();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Q && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            CloseAllRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);

        if (IsClosed)
        {
            return;
        }

        IsClosed = true;
        CleanUp();
        OverlayClosed?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildContent()
    {
        StopFrameTimer();

        if (_isGif)
        {
            if (_chromaKeyColor is null)
            {
                _gifImageControl ??= new GifImage
                {
                    Source = _gifSource,
                    Stretch = Stretch.Fill,
                    StretchDirection = StretchDirection.Both,
                };
                _gifImageControl.Source = _gifSource;
                Content = _gifImageControl;
            }
            else
            {
                EnsureGifFrames();
                _frameImage ??= new Image { Stretch = Stretch.Fill };
                UpdateFrameImage();
                Content = _frameImage;
                if (IsVisible)
                {
                    StartFrameTimer();
                }
            }
        }
        else
        {
            var img = new Image
            {
                Source = _staticBitmap,
                Stretch = Stretch.Fill,
            };
            Content = img;
        }
    }

    private void EnsureGifFrames()
    {
        if (_gifFrames is not null)
        {
            return;
        }

        if (_gifSource is null)
        {
            return;
        }

        try
        {
            using var stream = File.OpenRead(GifPath);
            using var codec = SKCodec.Create(stream);
            if (codec is null)
            {
                return;
            }

            var info = codec.Info;
            var count = Math.Max(1, codec.FrameCount);
            var frames = new SKBitmap[count];
            var durations = new int[count];

            int prior = -1;
            for (int i = 0; i < count; i++)
            {
                var bitmap = new SKBitmap(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                var opts = new SKCodecOptions(i, prior);
                codec.GetPixels(info, bitmap.GetPixels(), opts);

                // Chroma key: make matching pixels transparent.
                if (_chromaKeyColor is { } key)
                {
                    ApplyChromaKey(bitmap, key);
                }

                frames[i] = bitmap;
                durations[i] = Math.Max(10, codec.FrameInfo[i].Duration);
                prior = i;
            }

            _gifFrames = frames;
            _gifDurations = durations;
            _currentFrame = 0;
        }
        catch
        {
            // Fall back to original GifImage if decoding fails.
            _chromaKeyColor = null;
            _isGif = true;
            _gifImageControl ??= new GifImage { Source = _gifSource, Stretch = Stretch.Fill, StretchDirection = StretchDirection.Both };
            Content = _gifImageControl;
        }
    }

    private void ApplyChromaKey(SKBitmap bitmap, Color key)
    {
        var pixels = bitmap.GetPixels();
        int w = bitmap.Width;
        int h = bitmap.Height;
        unsafe
        {
            var ptr = (byte*)pixels.ToPointer();
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int idx = (y * w + x) * 4;
                    byte b = ptr[idx];
                    byte g = ptr[idx + 1];
                    byte r = ptr[idx + 2];
                    // Simple color distance.
                    int dr = r - key.R;
                    int dg = g - key.G;
                    int db = b - key.B;
                    if (dr * dr + dg * dg + db * db < 30 * 30)
                    {
                        ptr[idx + 3] = 0;
                    }
                }
            }
        }
    }

    private void UpdateFrameImage()
    {
        if (_gifFrames is null || _frameImage is null)
        {
            return;
        }

        var sk = _gifFrames[_currentFrame];
        using var data = sk.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = data.AsStream();
        var bmp = new Bitmap(ms);

        _frameWriteable?.Dispose();
        _frameWriteable = null;
        _frameImage.Source = bmp;
    }

    private void StartFrameTimer()
    {
        if (_frameTimer is not null)
        {
            return;
        }

        _frameTimer = new DispatcherTimer();
        int duration = 100;
        if (_gifDurations is not null && _gifDurations.Length > 0)
        {
            duration = _gifDurations[0];
        }
        _frameTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(10, duration));
        _frameTimer.Tick += (_, _) =>
        {
            if (_gifFrames is null || _gifDurations is null)
            {
                return;
            }

            _currentFrame = (_currentFrame + 1) % _gifFrames.Length;
            UpdateFrameImage();
            _frameTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(10, _gifDurations[_currentFrame]));
        };
        _frameTimer.Start();
    }

    private void StopFrameTimer()
    {
        _frameTimer?.Stop();
        _frameTimer = null;
    }

    private static Bitmap LoadStaticBitmap(string path, Color? chromaKey)
    {
        if (chromaKey is null)
        {
            return new Bitmap(path);
        }

        using var sk = SKBitmap.Decode(path);
        if (sk is null)
        {
            return new Bitmap(path);
        }

        var clone = sk.Copy();
        ApplyChromaKeyStatic(clone, chromaKey.Value);

        using var data = clone.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = data.AsStream();
        var bmp = new Bitmap(ms);
        clone.Dispose();
        return bmp;
    }

    private static void ApplyChromaKeyStatic(SKBitmap bitmap, Color key)
    {
        var pixels = bitmap.GetPixels();
        int w = bitmap.Width;
        int h = bitmap.Height;
        unsafe
        {
            var ptr = (byte*)pixels.ToPointer();
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int idx = (y * w + x) * 4;
                    byte b = ptr[idx];
                    byte g = ptr[idx + 1];
                    byte r = ptr[idx + 2];
                    int dr = r - key.R;
                    int dg = g - key.G;
                    int db = b - key.B;
                    if (dr * dr + dg * dg + db * db < 30 * 30)
                    {
                        ptr[idx + 3] = 0;
                    }
                }
            }
        }
    }

    private static GifStreamSource LoadGifSource(string gifPath)
    {
        try
        {
            return GifStreamSource.FromStream(File.OpenRead(gifPath));
        }
        catch (Exception ex)
        {
            throw new GifLoadException(gifPath, ex);
        }
    }

    private void ApplyScale()
    {
        var factor = _scalePercent / 100.0;
        var width = Math.Max(1.0, _originalSize.Width * factor);
        var height = Math.Max(1.0, _originalSize.Height * factor);

        if (!_positioned || !IsVisible)
        {
            Width = width;
            Height = height;
            return;
        }

        var scaling = RenderScaling > 0 ? RenderScaling : 1.0;

        var centreX = Position.X + (Width * scaling / 2.0);
        var centreY = Position.Y + (Height * scaling / 2.0);

        Width = width;
        Height = height;

        Position = new PixelPoint(
            (int)Math.Round(centreX - (width * scaling / 2.0)),
            (int)Math.Round(centreY - (height * scaling / 2.0)));
    }

    private void ApplyClickThrough()
    {
        _clickThrough.TrySet(_clickThroughEnabled);
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_clickThroughEnabled)
        {
            return;
        }

        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _isDragging = true;
        _dragGrabOffset = ToPhysicalPixels(point.Position);
        Cursor = _dragCursor;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        var offset = ToPhysicalPixels(e.GetPosition(this));

        Position = new PixelPoint(
            Position.X + offset.X - _dragGrabOffset.X,
            Position.Y + offset.Y - _dragGrabOffset.Y);

        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        Cursor = _idleCursor;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private PixelPoint ToPhysicalPixels(Point logical)
    {
        var scaling = RenderScaling > 0 ? RenderScaling : 1.0;
        return new PixelPoint(
            (int)Math.Round(logical.X * scaling),
            (int)Math.Round(logical.Y * scaling));
    }

    private void CleanUp()
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;

        StopFrameTimer();

        _clickThrough.Dispose();

        if (_gifSource is not null)
        {
            try { _gifSource.Dispose(); } catch { }
        }

        if (_staticBitmap is not null)
        {
            try { _staticBitmap.Dispose(); } catch { }
        }

        if (_gifFrames is not null)
        {
            foreach (var f in _gifFrames)
            {
                try { f.Dispose(); } catch { }
            }
        }

        try { _frameWriteable?.Dispose(); } catch { }
    }
}
