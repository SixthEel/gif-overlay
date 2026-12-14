using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace GifOverlay.Core;

/// <summary>Persisted state for one overlay shown on screen.</summary>
public sealed class OverlayState
{
    public string Path { get; set; } = string.Empty;

    public int X { get; set; }

    public int Y { get; set; }

    public double ScalePercent { get; set; } = 100;

    public double Rotation { get; set; }

    public bool ClickThrough { get; set; } = true;

    public double Opacity { get; set; } = 1.0;

    public string? MagicWandColor { get; set; }

    public bool HoverFade { get; set; }
}

/// <summary>Persisted application state, restored on the next start.</summary>
public sealed class AppState
{
    public List<string> LoadedGifs { get; set; } = new();

    public List<OverlayState> Overlays { get; set; } = new();

    public double GlobalScale { get; set; } = 100;

    public bool ClickThrough { get; set; } = true;

    public double Opacity { get; set; } = 1.0;

    public string? MagicWandColor { get; set; }
}
