using System;
using Avalonia;
using Avalonia.Media;

namespace GifOverlay.Core;

/// <summary>
/// One floating GIF overlay window. Implemented by the Avalonia view, but kept free of
/// Avalonia types so the manager's behaviour can be exercised without a display.
/// </summary>
public interface IGifOverlay : IDisposable
{
    /// <summary>Full path of the GIF this overlay is showing.</summary>
    string GifPath { get; }

    /// <summary>Scale as a percentage (10 - 300). Setting it resizes the overlay live.</summary>
    double ScalePercent { get; set; }

    /// <summary>When true, mouse input passes through the overlay to windows underneath.</summary>
    bool ClickThroughEnabled { get; set; }

    /// <summary>Color to remove (magic wand), or null for none.</summary>
    Color? MagicWandColor { get; set; }

    /// <summary>Color to remove (chroma key), or null for none (alias for <see cref="MagicWandColor"/>).</summary>
    Color? ChromaKeyColor { get; set; }

    /// <summary>Overall overlay opacity (0.0 - 1.0).</summary>
    double OverlayOpacity { get; set; }

    /// <summary>When true, the overlay fades to half opacity while the mouse hovers over it.</summary>
    bool HoverFadeEnabled { get; set; }

    /// <summary>Window position in physical pixels.</summary>
    PixelPoint Position { get; set; }

    /// <summary>Rotation in degrees.</summary>
    double Rotation { get; set; }

    /// <summary>Rotation in degrees (alias for <see cref="Rotation"/>).</summary>
    double RotationDegrees { get; set; }

    /// <summary>
    /// Whether this platform actually implements click-through for this overlay.
    /// Only meaningful once the overlay has been shown.
    /// </summary>
    bool SupportsClickThrough { get; }

    /// <summary>True once the overlay window has been closed.</summary>
    bool IsClosed { get; }

    /// <summary>Raised when the overlay has been closed by any means.</summary>
    event EventHandler? OverlayClosed;

    /// <summary>Raised when the overlay asks the application to close every GIF (Ctrl+Q).</summary>
    event EventHandler? CloseAllRequested;

    /// <summary>Makes the overlay visible.</summary>
    void ShowOverlay();

    /// <summary>Closes the overlay.</summary>
    void CloseOverlay();
}
