using System.IO;

namespace GifOverlay.Core;

/// <summary>
/// One row in the "Loaded GIFs" list. The list shows <see cref="FileName"/> only; the full path
/// is kept separately so nothing platform-specific leaks into the UI.
/// </summary>
public sealed record GifListEntry(string FileName, string FullPath)
{
    public static GifListEntry FromPath(string fullPath) => new(Path.GetFileName(fullPath), fullPath);

    /// <summary>The ListBox renders items via ToString(), so this is the visible label.</summary>
    public override string ToString() => FileName;
}
