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
    private Bitmap[]? _gifFrameBitmaps;
    private int[]? _gifDurations;
    private int _currentFrame;
    private DispatcherTimer? _frameTimer;
    private Image? _frameImage;

    private GifImage? _gifImageControl;

    private double _scalePercent;
    private double _rotation;
    private bool _clickThroughEnabled;
    private bool _hoverFadeEnabled;
    private bool _isHovering;
    private DispatcherTimer? _fadeTimer;
    private double _fadeTarget;
    private Color? _magicWandColor;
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
        _magicWandColor = chromaKeyColor;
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
            _staticBitmap = LoadStaticBitmap(gifPath, _magicWandColor);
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

        var hoverItem = new MenuItem { Header = "Fade on hover", ToggleType = MenuItemToggleType.CheckBox, IsChecked = false };
        hoverItem.Click += (_, _) => HoverFadeEnabled = hoverItem.IsChecked == true;
        var menu = new ContextMenu();
        menu.Items.Add(hoverItem);
        ContextMenu = menu;

        RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        RebuildContent();

        ApplyScale();

        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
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
        get => _magicWandColor;
        set => MagicWandColor = value;
    }

    public Color? MagicWandColor
    {
        get => _magicWandColor;
        set
        {
            if (_magicWandColor == value)
            {
                return;
            }

            _magicWandColor = value;

            if (_isGif && _gifFrameBitmaps is not null)
            {
                foreach (var b in _gifFrameBitmaps)
                {
                    try { b.Dispose(); } catch { }
                }
                _gifFrameBitmaps = null;
                _gifDurations = null;
                _currentFrame = 0;
            }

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
                _staticBitmap = LoadStaticBitmap(GifPath, _magicWandColor);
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
            if (_fadeTimer is null || !_isHovering)
            {
                Opacity = _overlayOpacity;
            }
        }
    }

    public bool HoverFadeEnabled
    {
        get => _hoverFadeEnabled;
        set
        {
            _hoverFadeEnabled = value;
            if (!_hoverFadeEnabled)
            {
                StopFade();
                Opacity = _overlayOpacity;
            }
        }
    }

    public double Rotation
    {
        get => _rotation;
        set
        {
            _rotation = value;
            UpdateTransform();
        }
    }

    public double RotationDegrees
    {
        get => _rotation;
        set => Rotation = value;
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

        if (_isGif && _magicWandColor is not null)
        {
            StartFrameTimer();
        }
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        if (!_hoverFadeEnabled || _clickThroughEnabled)
        {
            return;
        }

        _isHovering = true;
        _fadeTarget = _overlayOpacity * 0.5;
        StartFade();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!_hoverFadeEnabled)
        {
            return;
        }

        _isHovering = false;
        _fadeTarget = _overlayOpacity;
        StartFade();
    }

    private void StartFade()
    {
        _fadeTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _fadeTimer.Tick -= OnFadeTick;
        _fadeTimer.Tick += OnFadeTick;
        _fadeTimer.Start();
    }

    private void StopFade()
    {
        _fadeTimer?.Stop();
    }

    private void OnFadeTick(object? sender, EventArgs e)
    {
        var diff = _fadeTarget - Opacity;
        if (Math.Abs(diff) < 0.01)
        {
            Opacity = _fadeTarget;
            _fadeTimer?.Stop();
            return;
        }

        Opacity += diff * 0.2;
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
            if (_magicWandColor is null)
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
        if (_gifFrameBitmaps is not null)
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
            var frames = new Bitmap[count];
            var durations = new int[count];

            int prior = -1;
            for (int i = 0; i < count; i++)
            {
                using var bitmap = new SKBitmap(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                var opts = new SKCodecOptions(i, prior);
                codec.GetPixels(info, bitmap.GetPixels(), opts);

                // Magic wand: remove the selected color connected to the four corners.
                if (_magicWandColor is { } key)
                {
                    ApplyMagicWand(bitmap, key);
                }

                using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                using var ms = data.AsStream();
                frames[i] = new Bitmap(ms);

                durations[i] = Math.Max(10, codec.FrameInfo[i].Duration);
                prior = i;
            }

            _gifFrameBitmaps = frames;
            _gifDurations = durations;
            _currentFrame = 0;
        }
        catch
        {
            // Fall back to original GifImage if decoding fails.
            _magicWandColor = null;
            _isGif = true;
            _gifImageControl ??= new GifImage { Source = _gifSource, Stretch = Stretch.Fill, StretchDirection = StretchDirection.Both };
            Content = _gifImageControl;
        }
    }

    private static void ApplyMagicWand(SKBitmap bitmap, Color key, int tolerance = 20)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;
        if (w == 0 || h == 0)
        {
            return;
        }

        int rowBytes = bitmap.RowBytes;
        var pixels = bitmap.GetPixels();
        unsafe
        {
            byte* basePtr = (byte*)pixels.ToPointer();
            var visited = new bool[w * h];
            int tol2 = tolerance * tolerance;

            bool Matches(int x, int y)
            {
                int idx = y * rowBytes + x * 4;
                byte b = basePtr[idx];
                byte g = basePtr[idx + 1];
                byte r = basePtr[idx + 2];
                int dr = r - key.R;
                int dg = g - key.G;
                int db = b - key.B;
                return dr * dr + dg * dg + db * db <= tol2;
            }

            var seeds = new (int x, int y)[]
            {
                (0, 0),
                (w - 1, 0),
                (0, h - 1),
                (w - 1, h - 1),
            };

            foreach (var (sx, sy) in seeds)
            {
                if (sx < 0 || sy < 0 || sx >= w || sy >= h)
                {
                    continue;
                }
                if (visited[sy * w + sx])
                {
                    continue;
                }
                if (!Matches(sx, sy))
                {
                    continue;
                }

                var queue = new Queue<(int x, int y)>();
                queue.Enqueue((sx, sy));
                visited[sy * w + sx] = true;

                while (queue.Count > 0)
                {
                    var (x, y) = queue.Dequeue();
                    int idx = y * rowBytes + x * 4;
                    basePtr[idx + 3] = 0;

                    if (x > 0 && !visited[y * w + (x - 1)] && Matches(x - 1, y))
                    {
                        visited[y * w + (x - 1)] = true;
                        queue.Enqueue((x - 1, y));
                    }
                    if (x < w - 1 && !visited[y * w + (x + 1)] && Matches(x + 1, y))
                    {
                        visited[y * w + (x + 1)] = true;
                        queue.Enqueue((x + 1, y));
                    }
                    if (y > 0 && !visited[(y - 1) * w + x] && Matches(x, y - 1))
                    {
                        visited[(y - 1) * w + x] = true;
                        queue.Enqueue((x, y - 1));
                    }
                    if (y < h - 1 && !visited[(y + 1) * w + x] && Matches(x, y + 1))
                    {
                        visited[(y + 1) * w + x] = true;
                        queue.Enqueue((x, y + 1));
                    }
                }
            }
        }
    }

    private void UpdateFrameImage()
    {
        if (_gifFrameBitmaps is null || _frameImage is null)
        {
            return;
        }

        _frameImage.Source = _gifFrameBitmaps[_currentFrame];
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
            if (_gifFrameBitmaps is null || _gifDurations is null)
            {
                return;
            }

            _currentFrame = (_currentFrame + 1) % _gifFrameBitmaps.Length;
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
        ApplyMagicWandStatic(clone, chromaKey.Value);

        using var data = clone.Encode(SKEncodedImageFormat.Png, 100);
        using var ms = data.AsStream();
        var bmp = new Bitmap(ms);
        clone.Dispose();
        return bmp;
    }

    private static void ApplyMagicWandStatic(SKBitmap bitmap, Color key, int tolerance = 20)
    {
        ApplyMagicWand(bitmap, key, tolerance);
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

    private void UpdateTransform()
    {
        RenderTransform = new RotateTransform(_rotation);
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

    private bool _isRotating;
    private double _rotationStart;
    private double _pointerStartAngle;

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_clickThroughEnabled)
        {
            return;
        }

        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed)
        {
            _isDragging = true;
            _dragGrabOffset = ToPhysicalPixels(point.Position);
            Cursor = _dragCursor;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (point.Properties.IsRightButtonPressed)
        {
            _isRotating = true;
            _rotationStart = _rotation;
            _pointerStartAngle = Math.Atan2(point.Position.Y - Height / 2.0, point.Position.X - Width / 2.0);
            Cursor = _dragCursor;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_isDragging)
        {
            var offset = ToPhysicalPixels(e.GetPosition(this));

            Position = new PixelPoint(
                Position.X + offset.X - _dragGrabOffset.X,
                Position.Y + offset.Y - _dragGrabOffset.Y);

            e.Handled = true;
            return;
        }

        if (_isRotating)
        {
            var pos = e.GetPosition(this);
            var angle = Math.Atan2(pos.Y - Height / 2.0, pos.X - Width / 2.0);
            Rotation = _rotationStart + (angle - _pointerStartAngle) * 180.0 / Math.PI;
            e.Handled = true;
        }
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            Cursor = _idleCursor;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (_isRotating)
        {
            _isRotating = false;
            Cursor = _idleCursor;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_clickThroughEnabled)
        {
            return;
        }

        ScalePercent = ScalePercent + e.Delta.Y * 10;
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
        _fadeTimer?.Stop();

        _clickThrough.Dispose();

        if (_gifSource is not null)
        {
            try { _gifSource.Dispose(); } catch { }
        }

        if (_staticBitmap is not null)
        {
            try { _staticBitmap.Dispose(); } catch { }
        }

        if (_gifFrameBitmaps is not null)
        {
            foreach (var f in _gifFrameBitmaps)
            {
                try { f.Dispose(); } catch { }
            }
        }


    }
}
