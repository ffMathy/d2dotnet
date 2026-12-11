namespace D2Dotnet.Overlay;

/// <summary>
/// The overlay's last frame, for screenshots: the game's own capture (PrintWindow) leaves the overlay out, so the
/// screenshot lays this over it. Copied at most twice a second. Thread-safe.
/// </summary>
public sealed class OverlayImageStore
{
    private volatile OverlayImage? _latest;

    /// <summary>The last frame drawn, or null before the first.</summary>
    public OverlayImage? Latest
    {
        get => _latest;
        set => _latest = value;
    }
}

/// <summary>A frame of the overlay: premultiplied BGRA pixels, its own size (the game's client area's).</summary>
/// <param name="Width">Its width, in pixels.</param>
/// <param name="Height">Its height, in pixels.</param>
/// <param name="Pixels">Its pixels, row by row, four bytes each (premultiplied blue, green, red, alpha).</param>
#pragma warning disable CA1819 // (A frame's pixels, handed whole to Screenshot.WithLayer.)
public sealed record OverlayImage(int Width, int Height, byte[] Pixels);
#pragma warning restore CA1819
