using System.Runtime.InteropServices;
using static SleekHub.Platform.Recording.Native;

namespace SleekHub.Platform.Recording;

/// <summary>
/// Counts the pictures a window shows, by asking Windows to hand each one over and letting it go at once. No administrator rights, nothing inside the game.
/// Windows hands over what reaches the screen, so the number ends at the screen's own rate.
/// </summary>
public sealed class FrameCounter : IDisposable
{
    private readonly PictureSource _source;
    private nint _device, _context;
    public nint Window { get; }
    public FrameCounter(nint window)
    {
        Window = window;
        (_device, _context) = Gpu();
        try { _source = new(_device, window, false, false, null); } catch { Release(ref _context); Release(ref _device); throw; }
    }
    public long Shown => _source.Count;
    public void Dispose() { _source.Dispose(); Release(ref _context); Release(ref _device); }
    /// <summary>Null where Windows does not allow it.</summary>
    public static FrameCounter? Of(nint window)
    {
        try { return PictureSource.Possible ? new(window) : null; }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or UnauthorizedAccessException or TypeLoadException or DllNotFoundException) { return null; }
    }
}
