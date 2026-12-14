namespace GifOverlay.Core;

/// <summary>
/// Creates overlay windows. Separated from <see cref="GifManager"/> so that the manager's
/// state rules can be tested with a stub factory.
/// </summary>
public interface IGifOverlayFactory
{
    /// <summary>
    /// Creates (but does not show) an overlay for <paramref name="gifPath"/>.
    /// </summary>
    /// <exception cref="GifLoadException">The GIF could not be loaded.</exception>
    IGifOverlay Create(string gifPath, double scalePercent, bool clickThroughEnabled);
}
