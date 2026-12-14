using System;
using System.IO;

namespace GifOverlay.Core;

/// <summary>
/// Raised when a GIF file could not be turned into a displayable animated image.
/// Carries a message that is safe to show directly to the user.
/// </summary>
public sealed class GifLoadException : Exception
{
    public GifLoadException(string gifPath, Exception? innerException)
        : base(
            $"'{Path.GetFileName(gifPath)}' could not be displayed. " +
            "The file is missing, unreadable, or is not a valid GIF image.",
            innerException)
    {
        GifPath = gifPath;
    }

    /// <summary>The full path of the GIF that failed to load.</summary>
    public string GifPath { get; }
}
