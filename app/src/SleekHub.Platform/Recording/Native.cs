using System.Runtime.InteropServices;

namespace SleekHub.Platform.Recording;

/// <summary>The few calls into Direct3D and Media Foundation that recording needs, both documented parts of Windows. Interfaces are plain pointers here, because a frame every few milliseconds should leave nothing for the garbage collector.</summary>
internal static unsafe partial class Native
{
    [LibraryImport("d3d11.dll")] private static partial int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, nint levels, uint count, uint sdk, out nint device, out int level, out nint context);
    [LibraryImport("d3d11.dll")] public static partial int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
    [LibraryImport("mfplat.dll")] private static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateDXGIDeviceManager(out uint token, out nint manager);
    [LibraryImport("mfplat.dll")] public static partial int MFCreateMediaType(out nint type);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateAttributes(out nint attributes, uint size);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateDXGISurfaceBuffer(in Guid iid, nint surface, uint index, int bottomUp, out nint buffer);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMemoryBuffer(uint size, out nint buffer);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateSample(out nint sample);
    [LibraryImport("mf.dll")] public static partial int MFCreateSampleGrabberSinkActivate(nint type, nint callback, out nint activate);
    [LibraryImport("mfreadwrite.dll")] public static partial int MFCreateSinkWriterFromMediaSink(nint sink, nint attributes, out nint writer);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);

    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int MFCreateSinkWriterFromURL(string url, nint stream, nint attributes, out nint writer);

    public static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    private static int _started;
    public static void Start() { if (Interlocked.Exchange(ref _started, 1) == 0) Check(MFStartup(0x20070, 0)); }

    /// <summary>The function at a place in the table every COM object begins with.</summary>
    public static void* Fn(nint o, int slot) => (*(void***)o)[slot];
    public static void Release(ref nint o) { if (Interlocked.Exchange(ref o, 0) is var p && p != 0) Marshal.Release(p); }
    public static int Refs(nint o) { Marshal.AddRef(o); return Marshal.Release(o); }
    public static nint Query(nint o, Guid iid) { Check(Marshal.QueryInterface(o, in iid, out var r)); return r; }

    // ---------- attributes and types ----------

    private static Guid G(string s) => new(s);
    private static Guid Four(uint c) => new(c, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);
    public static readonly Guid Video = Four(0x73646976), Audio = Four(0x73647561), H264 = Four(0x34363248), Nv12 = Four(0x3231564E), Rgb32 = Four(22), Pcm = Four(1), Aac = Four(0x1610);
    public static readonly Guid Major = G("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = G("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), Bitrate = G("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = G("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"),
        FrameSize = G("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = G("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), PixelShape = G("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Stride = G("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"), Profile = G("ad76a80b-2d5c-4e0b-b375-64e520137036"),
        Independent = G("c9173739-5e56-461c-b713-46fb995cb95f"), Matrix = G("3e23d450-2c75-4d25-a00e-b91670d12327"), Primaries = G("dbfbe4d7-0740-4ee0-8192-850ab0e21935"), Transfer = G("5fb0fce9-be5c-4935-a811-ec838f8eed93"), Range = G("c21b8ee5-b956-4071-8daf-325edf5cab11"),
        Channels = G("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Rate = G("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), BytesPerSecond = G("1aab75c8-cfef-451c-ab95-ac034b8e1731"), Block = G("322de230-9eeb-43bd-ab7a-ff412251541d"), Bits = G("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"),
        NoClock = G("0efda2c0-2b69-4e2e-ab8d-46dcbff7d25d"), Manager = G("ec822da2-e1e9-4b29-a0d8-563c719f5269"), Hardware = G("a634a91c-822b-41b9-a494-4de4643612b0"), LowLatency = G("9c27891a-ed7a-40e1-88e8-b22727a024ee"), NoThrottle = G("08b845d8-2b74-4afe-9d53-be16d2d5ae4f"),
        Gop = G("95f31b26-95a4-41aa-9303-246a7fc6eef1"), BPictures = G("8d390aac-dc5c-4200-b57f-814d04babab2"), RateControl = G("1c0608e9-370c-4710-8a58-cb6181c42423"), MeanRate = G("f7222374-2144-4815-b550-a37f8e12ee52"), MaxRate = G("9651eae4-39b9-4ebf-85ef-d7f444ec7465"),
        HardwareUrl = G("2fb866ac-b078-4942-ab6c-003d05cda674"), Async = G("f81a699a-649a-497d-8c73-29f8fed6ad7a");

    public static void Set(nint a, Guid key, uint v) => Check(((delegate* unmanaged<nint, Guid*, uint, int>)Fn(a, 21))(a, &key, v));
    public static void Set(nint a, Guid key, uint high, uint low) => Check(((delegate* unmanaged<nint, Guid*, ulong, int>)Fn(a, 22))(a, &key, (ulong)high << 32 | low));
    public static void Set(nint a, Guid key, Guid v) => Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)Fn(a, 24))(a, &key, &v));
    public static void SetObject(nint a, Guid key, nint o) => Check(((delegate* unmanaged<nint, Guid*, nint, int>)Fn(a, 27))(a, &key, o));
    public static bool Has(nint a, Guid key) => ((delegate* unmanaged<nint, Guid*, nint, int>)Fn(a, 3))(a, &key, 0) == 0;
    public static nint Attributes() { Check(MFCreateAttributes(out var a, 4)); return a; }
    public static nint PictureType(Guid sub, uint w, uint h, uint fps)
    {
        Check(MFCreateMediaType(out var t));
        Set(t, Major, Video); Set(t, Sub, sub); Set(t, FrameSize, w, h); Set(t, FrameRate, fps, 1); Set(t, PixelShape, 1, 1); Set(t, Interlace, 2);
        return t;
    }
    public static nint SoundType(Guid sub, uint bytesPerSecond, uint block)
    {
        Check(MFCreateMediaType(out var t));
        Set(t, Major, Audio); Set(t, Sub, sub); Set(t, Channels, 2); Set(t, Rate, 48000); Set(t, Bits, 16); Set(t, BytesPerSecond, bytesPerSecond); Set(t, Block, block); Set(t, Independent, 1);
        return t;
    }

    // ---------- samples ----------

    public static nint Sample(nint buffer, long time, long length)
    {
        Check(MFCreateSample(out var s));
        Check(((delegate* unmanaged<nint, nint, int>)Fn(s, 42))(s, buffer));
        Time(s, time, length);
        return s;
    }
    public static void Time(nint s, long time, long length) { Check(((delegate* unmanaged<nint, long, int>)Fn(s, 36))(s, time)); Check(((delegate* unmanaged<nint, long, int>)Fn(s, 38))(s, length)); }
    public static nint Buffer(ReadOnlySpan<byte> d)
    {
        Check(MFCreateMemoryBuffer((uint)d.Length, out var b));
        d.CopyTo(Lock(b, d.Length));
        Unlock(b);
        SetLength(b, d.Length);
        return b;
    }
    public static nint Buffer(int size) { Check(MFCreateMemoryBuffer((uint)size, out var b)); SetLength(b, size); return b; }
    public static Span<byte> Lock(nint b, int length = -1) { byte* p; uint max, now; Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Fn(b, 3))(b, &p, &max, &now)); return new(p, length < 0 ? (int)now : length); }
    public static void Unlock(nint b) => ((delegate* unmanaged<nint, int>)Fn(b, 4))(b);
    public static void SetLength(nint b, int n) => Check(((delegate* unmanaged<nint, uint, int>)Fn(b, 6))(b, (uint)n));
    public static nint OfTexture(nint texture, int bytes) { Check(MFCreateDXGISurfaceBuffer(new("6f15aaf2-d208-4e89-9ab4-489535d34f9c"), texture, 0, 0, out var b)); SetLength(b, bytes); return b; }

    // ---------- Direct3D ----------

    [StructLayout(LayoutKind.Sequential)] private struct TextureDesc { public uint Width, Height, Mips, Array, Format, SampleCount, SampleQuality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] private struct Box3 { public uint Left, Top, Front, Right, Bottom, Back; }
    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public byte* Data; public uint Row, Depth; }

    public static (nint Device, nint Context) Gpu()
    {
        // The video flag is what encoders want. Without a real graphics card there is no such device, only one for pictures.
        nint d = 0, c = 0;
        if (D3D11CreateDevice(0, 1, 0, 0x820, 0, 0, 7, out d, out _, out c) < 0 && D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out d, out _, out c) < 0) Check(D3D11CreateDevice(0, 5, 0, 0x20, 0, 0, 7, out d, out _, out c));
        var m = Query(d, new("9B7E4E00-342C-4106-A19F-4F2704F689F0"));
        _ = ((delegate* unmanaged<nint, int, int>)Fn(m, 5))(m, 1); // the encoder works on threads of its own
        Release(ref m);
        return (d, c);
    }
    public static nint GpuManager(nint device)
    {
        Check(MFCreateDXGIDeviceManager(out var token, out var m));
        Check(((delegate* unmanaged<nint, nint, uint, int>)Fn(m, 7))(m, device, token));
        return m;
    }
    /// <param name="read">For reading by the processor. Otherwise a picture the graphics card draws and encodes from.</param>
    public static nint Texture(nint device, uint w, uint h, bool read)
    {
        var d = new TextureDesc { Width = w, Height = h, Mips = 1, Array = 1, Format = 87 /* BGRA */, SampleCount = 1, Usage = read ? 3u : 0, Bind = read ? 0 : 0x28u, Cpu = read ? 0x20000u : 0 };
        nint t;
        Check(((delegate* unmanaged<nint, TextureDesc*, nint, nint*, int>)Fn(device, 5))(device, &d, 0, &t));
        return t;
    }
    public static void Copy(nint context, nint to, nint from, uint w, uint h)
    {
        var b = new Box3 { Right = w, Bottom = h, Back = 1 };
        ((delegate* unmanaged<nint, nint, uint, uint, uint, uint, nint, uint, Box3*, void>)Fn(context, 46))(context, to, 0, 0, 0, 0, from, 0, &b);
    }
    public static void Read(nint context, nint texture, Span<byte> to, int w, int h)
    {
        Mapped m;
        Check(((delegate* unmanaged<nint, nint, uint, uint, uint, Mapped*, int>)Fn(context, 14))(context, texture, 0, 1, 0, &m));
        for (var y = 0; y < h; y++) new ReadOnlySpan<byte>(m.Data + (long)y * m.Row, w * 4).CopyTo(to[(y * w * 4)..]);
        ((delegate* unmanaged<nint, nint, uint, void>)Fn(context, 15))(context, texture, 0);
    }
}
