using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;
using static SleekHub.Platform.Recording.Native;

namespace SleekHub.Platform.Recording;

/// <summary>Pictures of one window or one screen, from Windows itself. Nothing is loaded into the game and nothing of it is read, so no anti-cheat has a reason to mind.</summary>
internal sealed unsafe partial class PictureSource : IDisposable
{
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int WindowsCreateString(string s, int n, out nint h);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint h);
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint name, in Guid iid, out nint factory);

    private readonly GraphicsCaptureItem _item;
    private readonly IDirect3DDevice _device;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly Action<nint, long, uint, uint>? _got;
    private readonly Lock _gate = new();
    private SizeInt32 _size;
    private bool _gone;
    private long _count;
    /// <summary>How many pictures there were so far.</summary>
    public long Count => Interlocked.Read(ref _count);
    /// <summary>The window was closed.</summary>
    public event Action? Closed;

    public static bool Possible { get { try { return GraphicsCaptureSession.IsSupported(); } catch (Exception e) when (e is COMException or TypeLoadException) { return false; } } }

    /// <param name="handle">Of a window, or with <paramref name="screen"/> of a screen.</param>
    /// <param name="got">Gets the picture, its time and its size, on a thread of Windows. The picture is only there during the call.</param>
    public PictureSource(nint device, nint handle, bool screen, bool mouse, Action<nint, long, uint, uint>? got)
    {
        _got = got;
        nint dxgi = 0, d = 0;
        try
        {
            dxgi = Query(device, new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"));
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out d));
            _device = MarshalInterface<IDirect3DDevice>.FromAbi(d);
        }
        finally { Release(ref d); Release(ref dxgi); }
        _item = Item(handle, screen);
        _size = _item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
        _pool.FrameArrived += Frame;
        _session = _pool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = mouse;
        // Windows 11 can leave out the yellow frame around what is recorded.
        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
            {
                // It has to be asked for first. That shows nothing to programs from outside the Store, and the answer comes at once.
                var a = AskBorderless();
                _session.IsBorderRequired = false;
                Frameless = $"{a}, {(_session.IsBorderRequired ? "kept" : "left out")}";
            }
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or AggregateException or InvalidCastException or TypeLoadException) { Frameless = (e.InnerException ?? e).Message; }
        // Newer versions of Windows stop at 60 pictures a second unless told otherwise.
        var own = ((IWinRTObject)_session).NativeObject.ThisPtr;
        var newer = new Guid("67C0EA62-1F85-5061-925A-239BE0AC09CB");
        nint five;
        if (((delegate* unmanaged<nint, Guid*, nint*, int>)Fn(own, 0))(own, &newer, &five) >= 0) { _ = ((delegate* unmanaged<nint, long, int>)Fn(five, 7))(five, TimeSpan.TicksPerMillisecond); Release(ref five); }
        _item.Closed += OnClosed;
        _session.StartCapture();
    }
    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.20348.0")]
    private static string AskBorderless()
    {
        var t = Task.Run(() => GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless).AsTask());
        return t.Wait(2000) ? $"{t.Result}" : "no answer";
    }
    /// <summary>What Windows said about recording without its yellow frame, for the log.</summary>
    public string Frameless { get; private set; } = "";
    private static GraphicsCaptureItem Item(nint handle, bool screen)
    {
        nint name = 0, f = 0, item = 0;
        try
        {
            Check(WindowsCreateString("Windows.Graphics.Capture.GraphicsCaptureItem", 44, out name));
            Check(RoGetActivationFactory(name, new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), out f));
            var iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            Check(((delegate* unmanaged<nint, nint, Guid*, nint*, int>)Fn(f, screen ? 4 : 3))(f, handle, &iid, &item));
            return GraphicsCaptureItem.FromAbi(item);
        }
        finally { Release(ref item); Release(ref f); if (name != 0) _ = WindowsDeleteString(name); }
    }
    private void OnClosed(GraphicsCaptureItem sender, object args) => Closed?.Invoke();

    private void Frame(Direct3D11CaptureFramePool pool, object args)
    {
        lock (_gate)
        {
            if (_gone) return;
            using var f = pool.TryGetNextFrame();
            if (f is null) return;
            Interlocked.Increment(ref _count);
            var size = f.ContentSize;
            if (_got is not null) using (var surface = f.Surface)
            {
                nint access = 0, texture = 0;
                try
                {
                    access = Query(((IWinRTObject)surface).NativeObject.ThisPtr, new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"));
                    var iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                    Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Fn(access, 3))(access, &iid, &texture));
                    _got(texture, f.SystemRelativeTime.Ticks, (uint)Math.Min(size.Width, _size.Width), (uint)Math.Min(size.Height, _size.Height));
                }
                finally { Release(ref texture); Release(ref access); }
            }
            if (size == _size || size.Width < 1 || size.Height < 1) return;
            _size = size;
            pool.Recreate(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
        }
    }
    public void Dispose()
    {
        lock (_gate) { if (_gone) return; _gone = true; }
        _item.Closed -= OnClosed;
        _pool.FrameArrived -= Frame;
        _session.Dispose();
        _pool.Dispose();
        _device.Dispose();
    }
}
