using System.Runtime.InteropServices;
using SleekHub.Core.Recording;

namespace SleekHub.Core.Tests;

public sealed class RecordingTests
{
    private const long Sec = TimeSpan.TicksPerSecond;
    private static byte[] Tone(int frames, short v = 1000) { var s = new short[frames * 2]; Array.Fill(s, v); return MemoryMarshal.AsBytes<short>(s).ToArray(); }

    [Theory, InlineData(false), InlineData(true)]
    public void The_buffer_forgets_what_is_too_old_and_starts_at_a_key_picture(bool disk)
    {
        var dir = disk ? Directory.CreateTempSubdirectory().FullName : null;
        using (var b = new ClipBuffer(TimeSpan.FromSeconds(10), dir))
        {
            for (var i = 0; i < 600; i++) // a minute at ten pictures a second, a key picture every two seconds
            {
                b.Add(0, i * Sec / 10, i % 20 == 0, BitConverter.GetBytes(i));
                b.Add(1, i * Sec / 10, true, Tone(4800));
            }
            Assert.Equal(10, b.Held.TotalSeconds, 0.2);
            Assert.InRange(b.Bytes, 10 * 192000, 16 * 192000);
            using var cut = b.Take(TimeSpan.FromSeconds(5))!;
            var first = cut.Pictures[0];
            Assert.True(first.Key);
            Assert.InRange((cut.End - first.Time) / (double)Sec, 5, 7);
            // Recording goes on for long enough to push all of it out; what was taken stays readable.
            for (var i = 600; i < 1200; i++) b.Add(0, i * Sec / 10, i % 20 == 0, BitConverter.GetBytes(i));
            var d = new byte[4];
            foreach (var p in cut.Pictures) { p.Read(d); Assert.Equal(p.Time * 10 / Sec, BitConverter.ToInt32(d)); }
            Assert.Equal([1], cut.Tracks);
            b.Clear();
            Assert.Null(b.Take(TimeSpan.FromSeconds(5)));
        }
        if (dir is not null) Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public void Sound_lands_where_it_belongs()
    {
        using var b = new ClipBuffer(TimeSpan.FromSeconds(60));
        b.Add(0, 0, true, [1]);
        b.Add(2, Sec, true, Tone(480));
        b.Add(2, Sec + Sec / 100 + 20000, true, Tone(480)); // 2 ms late: a clock that drifts, not a gap
        b.Add(2, 2 * Sec, true, Tone(480));
        b.Add(0, 3 * Sec, false, [1]);
        using var cut = b.Take(TimeSpan.FromSeconds(60))!;
        var line = new SoundLine(cut.Sound(2), cut.Start);
        var all = new short[3 * 48000 * 2];
        for (var i = 0; i < 30; i++) line.Read(i * 4800, all.AsSpan(i * 9600, 9600));
        var on = Enumerable.Range(0, all.Length / 2).Where(i => all[i * 2] != 0).ToList();
        Assert.Equal(1440, on.Count);
        Assert.Equal((48000, 48959, 96000, 96479), (on[0], on[959], on[960], on[^1]));
    }

    [Fact]
    public void Many_loud_sounds_do_not_break()
    {
        var mix = new float[] { 100, -100, 30000, 90000, -90000 };
        var to = new short[5];
        SoundLine.Limit(mix, to);
        Assert.Equal((100, -100), (to[0], to[1]));
        Assert.InRange(to[2], 24577, 30000);
        Assert.InRange(to[3], to[2] + 1, 32767);
        Assert.Equal(to[3], -to[4]);
        Assert.True(SoundLine.Silent([0, 1, -2, 0]));
        Assert.False(SoundLine.Silent([0, 1, -30, 0]));
    }

    private static Mp4Track Fake(bool video, string name, int n, bool on = true) => new()
    {
        Video = video, Name = name, On = on, Scale = video ? 90000u : 48000u, Width = video ? 640u : 0, Height = video ? 360u : 0, LastLength = video ? 1500 : 1024, Lead = video ? 0 : 1024,
        Format = video ? Mp4Track.Avc(640, 360, [0x67, 0x42, 0, 0x1f, 1], [0x68, 1, 2]) : Mp4Track.Aac(160000),
        // Two pictures in three change places, as with B pictures.
        Samples = [.. Enumerable.Range(0, n).Select(i => new Mp4Sample(video ? (i % 3 == 1 ? i + 1 : i % 3 == 2 ? i - 1 : i) * 1500L : i * 1024L, 5 + i % 7, i % 60 == 0))],
        Load = s => Enumerable.Repeat((byte)(s.Time / 1000), s.Size).ToArray(),
    };

    /// <summary>Videos come from anywhere, so a broken or hostile one may cost nothing but a "no".</summary>
    [Fact]
    public void Damaged_videos_do_no_harm()
    {
        var m = new MemoryStream();
        Mp4.Write(m, [Fake(true, "Video", 90), Fake(false, "All sounds", 60), Fake(false, "Rally", 60, false)], [new("Rally", null, 1)]);
        var ok = m.ToArray();
        var from = ok.AsSpan().LastIndexOf("moov"u8);
        var r = new Random(7);
        var before = GC.GetTotalAllocatedBytes();
        for (var i = 0; i < 4000; i++)
        {
            var b = (byte[])ok.Clone();
            for (var k = r.Next(1, 5); k > 0; k--) if (r.Next(2) == 0) b[r.Next(from, b.Length)] = (byte)r.Next(256); else System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(r.Next(from, b.Length - 4)), 0xFFFFFFF0);
            if (Mp4.Read(new MemoryStream(b)) is { } f) foreach (var t in f.Tracks) foreach (var x in t.Samples.Take(3)) t.Load(x);
        }
        Assert.True(GC.GetTotalAllocatedBytes() - before < 3_000_000_000);
        // Boxes inside boxes, half a million deep.
        var deep = new MemoryStream();
        void U(uint v) { Span<byte> x = stackalloc byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(x, v); deep.Write(x); }
        const uint n = 500_000;
        U(n * 8 + 16); deep.Write("moov"u8); U(n * 8 + 8); deep.Write("trak"u8);
        for (var i = n; i > 0; i--) { U(i * 8); deep.Write("mdia"u8); }
        Assert.Null(Mp4.Read(deep));
    }

    [Fact]
    public void A_file_reads_back_as_it_was_written()
    {
        var m = new MemoryStream();
        Mp4Track[] t = [Fake(true, "Video", 300), Fake(false, "All sounds", 240), Fake(false, "Rally Unlimited", 240, false), Fake(false, "Mikrofon ü", 200, false)];
        ClipSound[] s = [new("Rally Unlimited", @"C:\r.exe", 1), new("Mikrofon ü", null, 0.5)];
        Mp4.Write(m, t, s);
        var f = Mp4.Read(m)!;
        Assert.Equal(s, f.Sounds);
        Assert.Equal(t.Select(x => (x.Name, x.On, x.Video, x.Scale, x.Lead)), f.Tracks.Select(x => (x.Name, x.On, x.Video, x.Scale, x.Lead)));
        Assert.Equal(5, f.Length.TotalSeconds, 0.05);
        for (var i = 0; i < t.Length; i++)
        {
            Assert.Equal(t[i].Format, f.Tracks[i].Format);
            Assert.Equal(t[i].Samples.Select(x => (x.Time, x.Size, x.Key || !t[i].Video)), f.Tracks[i].Samples.Select(x => (x.Time, x.Size, x.Key)));
            foreach (var x in f.Tracks[i].Samples) Assert.Equal(t[i].Load(x).ToArray(), f.Tracks[i].Load(x).ToArray());
        }
        // Writing what was read gives the same file again.
        var again = new MemoryStream();
        Mp4.Write(again, f.Tracks, f.Sounds);
        Assert.Equal(m.ToArray(), again.ToArray());
        Assert.Null(Mp4.Read(new MemoryStream(m.ToArray()[..^40])));
        Assert.Null(Mp4.Read(new MemoryStream([1, 2, 3])));
    }

    [Fact]
    public void Other_videos_are_not_taken_for_ours() { using var f = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "samples", "clip.mp4")); Assert.Null(Mp4.Read(f)); }

    [Fact]
    public void Units_are_found_and_get_their_lengths()
    {
        byte[] d = [0, 0, 0, 1, 0x67, 1, 2, 3, 4, 0, 0, 0, 1, 0x68, 9, 0, 0, 1, 0x65, 7, 7, 7, 0xFF];
        var (sps, pps) = Mp4.Heads(d, 22)!.Value;
        Assert.Equal([0x67, 1, 2, 3, 4], sps);
        Assert.Equal([0x68, 9], pps);
        Assert.True(Mp4.IsKey(d, 22));
        Assert.Equal([0, 0, 0, 4, 0x65, 7, 7, 7], Mp4.WithLengths(d, 22));
    }
}
