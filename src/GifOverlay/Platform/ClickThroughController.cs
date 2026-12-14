using System;
using Avalonia.Controls;

namespace GifOverlay.Platform;

/// <summary>
/// Binds one overlay window to its platform's native mouse pass-through mechanism.
/// <para>
/// Avalonia has no cross-platform click-through API (the docs state this explicitly and point at
/// native interop). This type resolves the backend lazily, once the window handle exists, and
/// reports honestly when the current platform has no implementation.
/// </para>
/// </summary>
public sealed class ClickThroughController : IDisposable
{
    private readonly Window _window;
    private INativeClickThrough? _backend;
    private bool _resolved;
    private bool? _appliedState;

    public ClickThroughController(Window window)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
    }

    /// <summary>False when this platform has no known click-through implementation.</summary>
    public bool IsSupported => Resolve() is not null;

    /// <summary>True when the last requested state was actually applied.</summary>
    public bool IsApplied => _appliedState == true;

    /// <summary>
    /// Reads the native state back where the platform allows it, so "we called the API" can be
    /// told apart from "the window is genuinely input-transparent". Null when unavailable.
    /// </summary>
    public string? DescribeState() => Resolve()?.DescribeState();

    /// <summary>
    /// Applies <paramref name="enabled"/>. Returns false when the platform cannot do it, or when
    /// the window handle does not exist yet (call again after the window opens).
    /// </summary>
    public bool TrySet(bool enabled)
    {
        var backend = Resolve();
        if (backend is null)
        {
            return false;
        }

        if (_appliedState == enabled)
        {
            return true;
        }

        if (!backend.TrySet(enabled))
        {
            return false;
        }

        _appliedState = enabled;
        return true;
    }

    private INativeClickThrough? Resolve()
    {
        if (_resolved)
        {
            return _backend;
        }

        // Before the window is opened there is no platform handle yet; stay unresolved so a
        // later call can still succeed.
        var handle = _window.TryGetPlatformHandle();
        if (handle is null)
        {
            return null;
        }

        _resolved = true;
        _backend = INativeClickThrough.ForHandle(handle);
        return _backend;
    }

    public void Dispose()
    {
        (_backend as IDisposable)?.Dispose();
        _backend = null;
        _resolved = true;
        _appliedState = null;
    }
}
