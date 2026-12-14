using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace GifOverlay.Core;

/// <summary>
/// Application state for the manager window: which GIFs have been loaded, which overlays are
/// currently on screen, and the scale / click-through settings that are pushed to every overlay.
/// </summary>
public sealed class GifManager
{
    public const double MinScalePercent = 10;
    public const double MaxScalePercent = 300;
    public const double DefaultScalePercent = 100;

    /// <summary>
    /// Windows paths are case-insensitive; Unix paths are not. Matching on the right rules keeps
    /// "show" and "close" pointing at the same file a user actually picked.
    /// </summary>
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly IGifOverlayFactory _factory;
    private readonly List<string> _loadedGifPaths = new();
    private readonly List<IGifOverlay> _activeOverlays = new();

    public GifManager(IGifOverlayFactory factory)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
    }

    /// <summary>Raised whenever any of the observable state below changes.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Full paths of every GIF the user has loaded, in the order they were added.</summary>
    public IReadOnlyList<string> LoadedGifPaths => _loadedGifPaths;

    /// <summary>The overlays currently on screen.</summary>
    public IReadOnlyList<IGifOverlay> ActiveOverlays => _activeOverlays;

    /// <summary>Current scale percentage (10 - 300, default 100).</summary>
    public double ScalePercent { get; private set; } = DefaultScalePercent;

    /// <summary>Current scale as a factor (0.1 - 3.0).</summary>
    public double ScaleFactor => ScalePercent / 100.0;

    /// <summary>Whether overlays currently pass mouse input through to the windows underneath.</summary>
    public bool ClickThroughEnabled { get; private set; } = true;

    /// <summary>Magic wand color to remove from overlays, or null for none.</summary>
    public Color? MagicWandColor { get; private set; }

    /// <summary>Chroma key color to remove from overlays, or null for none (alias for <see cref="MagicWandColor"/>).</summary>
    public Color? ChromaKeyColor
    {
        get => MagicWandColor;
        private set => MagicWandColor = value;
    }

    /// <summary>Overall overlay opacity (0.0 - 1.0).</summary>
    public double OverlayOpacity { get; private set; } = 1.0;

    /// <summary>
    /// Records a GIF path. Nothing is decoded here - loading happens when the overlay is created.
    /// </summary>
    /// <returns><c>false</c> if the same path had already been added.</returns>
    public bool AddGifFile(string gifPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gifPath);

        if (_loadedGifPaths.Contains(gifPath, PathComparer))
        {
            return false;
        }

        _loadedGifPaths.Add(gifPath);
        OnStateChanged();
        return true;
    }

    /// <summary>
    /// Loads <paramref name="gifPath"/> and shows it as a new overlay, inheriting the manager's
    /// current scale and click-through settings.
    /// </summary>
    /// <exception cref="GifLoadException">The GIF could not be loaded or the overlay could not be shown.</exception>
    public IGifOverlay ShowGif(string gifPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gifPath);

        IGifOverlay overlay;
        try
        {
            overlay = _factory.Create(gifPath, ScalePercent, ClickThroughEnabled);
        }
        catch (GifLoadException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Any decoder / IO / platform failure surfaces the same way to the UI.
            throw new GifLoadException(gifPath, ex);
        }

        overlay.OverlayClosed += OnOverlayClosed;
        overlay.CloseAllRequested += OnOverlayCloseAllRequested;

        overlay.ChromaKeyColor = ChromaKeyColor;
        overlay.OverlayOpacity = OverlayOpacity;

        try
        {
            overlay.ShowOverlay();
        }
        catch (Exception ex)
        {
            DetachOverlayHandlers(overlay);
            overlay.Dispose();
            throw new GifLoadException(gifPath, ex);
        }

        _activeOverlays.Add(overlay);
        OnStateChanged();
        return overlay;
    }

    /// <summary>Closes every overlay showing <paramref name="gifPath"/>.</summary>
    /// <returns>How many overlays were closed.</returns>
    public int CloseGif(string gifPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gifPath);

        var matches = _activeOverlays
            .Where(overlay => PathComparer.Equals(overlay.GifPath, gifPath))
            .ToList();

        foreach (var overlay in matches)
        {
            overlay.CloseOverlay();
        }

        PruneClosedOverlays();
        return matches.Count;
    }

    /// <summary>Closes every active overlay.</summary>
    /// <returns>How many overlays were closed.</returns>
    public int CloseAll()
    {
        var overlays = _activeOverlays.ToList();

        foreach (var overlay in overlays)
        {
            overlay.CloseOverlay();
        }

        PruneClosedOverlays();
        return overlays.Count;
    }

    /// <summary>Sets the scale percentage and resizes every active overlay immediately.</summary>
    public void SetScalePercent(double percent)
    {
        var clamped = Math.Clamp(percent, MinScalePercent, MaxScalePercent);
        if (clamped.Equals(ScalePercent))
        {
            return;
        }

        ScalePercent = clamped;

        foreach (var overlay in _activeOverlays.ToList())
        {
            overlay.ScalePercent = clamped;
        }

        OnStateChanged();
    }

    /// <summary>Sets click-through mode and applies it to every active overlay immediately.</summary>
    public void SetClickThroughEnabled(bool enabled)
    {
        if (ClickThroughEnabled == enabled)
        {
            return;
        }

        ClickThroughEnabled = enabled;

        foreach (var overlay in _activeOverlays.ToList())
        {
            overlay.ClickThroughEnabled = enabled;
        }

        OnStateChanged();
    }

    /// <summary>Sets the magic wand color and applies it to every active overlay.</summary>
    public void SetMagicWandColor(Color? color)
    {
        if (MagicWandColor == color)
        {
            return;
        }

        MagicWandColor = color;

        foreach (var overlay in _activeOverlays.ToList())
        {
            overlay.MagicWandColor = color;
        }

        OnStateChanged();
    }

    /// <summary>Sets the chroma key color and applies it to every active overlay (alias).</summary>
    public void SetChromaKeyColor(Color? color) => SetMagicWandColor(color);

    /// <summary>Sets overlay opacity and applies it to every active overlay.</summary>
    public void SetOverlayOpacity(double opacity)
    {
        var clamped = Math.Clamp(opacity, 0.0, 1.0);
        if (clamped.Equals(OverlayOpacity))
        {
            return;
        }

        OverlayOpacity = clamped;

        foreach (var overlay in _activeOverlays.ToList())
        {
            overlay.OverlayOpacity = clamped;
        }

        OnStateChanged();
    }

    /// <summary>True when at least one overlay is showing <paramref name="gifPath"/>.</summary>
    public bool IsGifDisplayed(string gifPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gifPath);
        return _activeOverlays.Any(overlay => PathComparer.Equals(overlay.GifPath, gifPath));
    }

    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        if (sender is IGifOverlay overlay)
        {
            DetachOverlayHandlers(overlay);
            _activeOverlays.Remove(overlay);
            OnStateChanged();
        }
    }

    private void OnOverlayCloseAllRequested(object? sender, EventArgs e) => CloseAll();

    /// <summary>
    /// Drops overlays that report themselves closed even if they never raised
    /// <see cref="IGifOverlay.OverlayClosed"/>, so the active list can never leak.
    /// </summary>
    private void PruneClosedOverlays()
    {
        var removedAny = false;

        for (var i = _activeOverlays.Count - 1; i >= 0; i--)
        {
            if (_activeOverlays[i].IsClosed)
            {
                DetachOverlayHandlers(_activeOverlays[i]);
                _activeOverlays.RemoveAt(i);
                removedAny = true;
            }
        }

        // Overlays normally announce themselves, so only speak up if we cleaned up a silent one.
        if (removedAny)
        {
            OnStateChanged();
        }
    }

    private void DetachOverlayHandlers(IGifOverlay overlay)
    {
        overlay.OverlayClosed -= OnOverlayClosed;
        overlay.CloseAllRequested -= OnOverlayCloseAllRequested;
    }

    private void OnStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
