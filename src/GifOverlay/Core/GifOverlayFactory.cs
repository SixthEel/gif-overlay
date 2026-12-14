using GifOverlay.Views;

namespace GifOverlay.Core;

/// <summary>Creates the real Avalonia overlay windows.</summary>
public sealed class GifOverlayFactory : IGifOverlayFactory
{
    public IGifOverlay Create(string gifPath, double scalePercent, bool clickThroughEnabled) =>
        new GifOverlayWindow(gifPath, scalePercent, clickThroughEnabled);
}
