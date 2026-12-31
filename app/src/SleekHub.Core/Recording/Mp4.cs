using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using SleekHub.Core.Data;

namespace SleekHub.Core.Recording;

/// <param name="Time">In the units of its track.</param>
public readonly record struct Mp4Sample(long Time, int Size, bool Key, long Offset = 0);

/// <summary>One picture or sound track. <see cref="Load"/> brings the data of a sample, so a long video never has to fit into memory.</summary>
public sealed class Mp4Track
{
    public required bool Video { get; init; }
    public required string Name { get; init; }
    /// <summary>Only one sound track is on: the one players play. The others are there for editing.</summary>
    public bool On { get; init; } = true;
    public required uint Scale { get; init; }
    public uint Width { get; init; }
    public uint Height { get; init; }
    /// <summary>The box that says how the data is packed, as it stands in the file.</summary>
    public required byte[] Format { get; init; }
    /// <summary>What an encoder puts before the first real sound, in the units of the track. Players leave it out.</summary>
    public long Lead { get; init; }
    /// <summary>Tracks with the same number, other than 0, are there to choose one from.</summary>
    public ushort Group { get; init; }
    public required IReadOnlyList<Mp4Sample> Samples { get; init; }
    public required Func<Mp4Sample, ReadOnlyMemory<byte>> Load { get; init; }
    /// <summary>How long the last sample lasts.</summary>
    public required long LastLength { get; init; }

    public static byte[] Avc(uint w, uint h, byte[] sps, byte[] pps)
    {
        var c = new Mp4.Box("avcC").B(1).B(sps[1]).B(sps[2]).B(sps[3]).B(0xFF).B(0xE1).U16((ushort)sps.Length).Raw(sps).B(1).U16((ushort)pps.Length).Raw(pps);
        // Full HD colours, as Windows' encoders write them.
        var colr = new Mp4.Box("colr").Raw("nclx"u8).U16(1).U16(1).U16(1).B(0);
        return new Mp4.Box("avc1").Zero(6).U16(1).Zero(16).U16((ushort)w).U16((ushort)h).U32(0x480000).U32(0x480000).U32(0).U16(1).Zero(32).U16(24).U16(0xFFFF).Add(c).Add(colr).Done();
    }
    public static byte[] Aac(uint bitrate)
    {
        byte[] asc = [0x11, 0x90]; // AAC-LC, 48000, stereo
        var dec = new Mp4.Box(null).B(0x40).B(0x15).Zero(3).U32(bitrate).U32(bitrate).B(5).B((byte)asc.Length).Raw(asc).Done();
        var es = new Mp4.Box(null).U16(1).B(0).B(4).B((byte)dec.Length).Raw(dec).B(6).B(1).B(2).Done();
        var esds = new Mp4.Box("esds").U32(0).B(3).B((byte)es.Length).Raw(es);
        return new Mp4.Box("mp4a").Zero(6).U16(1).Zero(8).U16(2).U16(16).U32(0).U32(48000u << 16).Add(esds).Done();
    }
}

/// <summary>What a clip of ours says about its sounds, so they can be switched on and off later.</summary>
public sealed record ClipSound(string Name, string? File, double Level);

public sealed record Mp4File(IReadOnlyList<Mp4Track> Tracks, IReadOnlyList<ClipSound> Sounds, TimeSpan Length);

/// <summary>Writes and reads MP4 files with one picture track and any number of named sound tracks.</summary>
public static class Mp4
{
    internal sealed class Box(string? type)
    {
        private readonly MemoryStream _m = new();
        public Box B(byte v) { _m.WriteByte(v); return this; }
        public Box U16(ushort v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); _m.Write(b); return this; }
        public Box U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); _m.Write(b); return this; }
        public Box U64(ulong v) => U32((uint)(v >> 32)).U32((uint)v);
        public Box Zero(int n) { for (; n > 0; n--) _m.WriteByte(0); return this; }
        public Box Raw(ReadOnlySpan<byte> d) { _m.Write(d); return this; }
        public Box Add(Box b) => Raw(b.Done());
        public byte[] Done()
        {
            var d = _m.ToArray();
            if (type is null) return d;
            var r = new byte[d.Length + 8];
            BinaryPrimitives.WriteUInt32BigEndian(r, (uint)r.Length);
            Encoding.Latin1.GetBytes(type, r.AsSpan(4));
            d.CopyTo(r, 8);
            return r;
        }
    }

    public static void Write(Stream to, IReadOnlyList<Mp4Track> tracks, IReadOnlyList<ClipSound> sounds, CancellationToken ct = default)
    {
        var begin = to.Position;
        to.Write(new Box("ftyp").Raw("isom"u8).U32(0x200).Raw("isomiso2avc1mp41"u8).Done());
        var mdat = to.Position;
        to.Write(new Box("mdat").Zero(8).Done()); // its real length is filled in at the end
        // Picture and sound take turns, half a second each, so a player never has to jump around.
        // Windows plays the last sound of a file and everybody else the first. So the mix is listed twice, with the same data behind both.
        var twice = sounds.Count > 0 && tracks.Count > 2 ? tracks.ToList().FindIndex(t => !t.Video) : -1;
        var at = new int[tracks.Count];
        var size = tracks.Select(t => new uint[t.Samples.Count]).ToArray();
        var chunks = tracks.Select(_ => new List<(long Offset, uint Count)>()).ToArray();
        for (var until = 0.5; Enumerable.Range(0, tracks.Count).Any(i => at[i] < tracks[i].Samples.Count); until += 0.5)
            for (var i = 0; i < tracks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var t = tracks[i];
                var (offset, n) = (to.Position, 0u);
                while (at[i] < t.Samples.Count && t.Samples[at[i]] is var s && s.Time < until * t.Scale + t.Samples[0].Time)
                {
                    var d = t.Load(s);
                    to.Write(d.Span);
                    size[i][at[i]++] = (uint)d.Length;
                    n++;
                }
                if (n > 0) chunks[i].Add((offset, n));
            }
        var end = to.Position;
        double Seconds(Mp4Track t) => t.Samples.Count == 0 ? 0 : (t.Samples.Max(s => s.Time) - t.Samples[0].Time + t.LastLength - t.Lead) / (double)t.Scale;
        var length = (uint)(tracks.Max(Seconds) * 1000);
        var moov = new Box("moov").Add(new Box("mvhd").U32(0).U32(0).U32(0).U32(1000).U32(length).U32(0x10000).U16(0x100).Zero(10).Raw(Unity).Zero(24).U32((uint)tracks.Count + (twice < 0 ? 1u : 2u)));
        for (var i = 0; i < tracks.Count; i++) moov.Add(Track(tracks[i], (uint)i + 1, size[i], chunks[i], (uint)(Seconds(tracks[i]) * 1000)));
        if (twice >= 0) moov.Add(Track(tracks[twice], (uint)tracks.Count + 1, size[twice], chunks[twice], (uint)(Seconds(tracks[twice]) * 1000)));
        if (sounds.Count > 0) moov.Add(new Box("udta").Add(new Box("slkh").Raw(JsonSerializer.SerializeToUtf8Bytes(sounds, Json.Default.IReadOnlyListClipSound))));
        to.Write(moov.Done());
        var last = to.Position;
        // A length of 1 means that the real one follows in eight bytes, which leaves room for more than 4 GB.
        to.Position = mdat;
        to.Write(new Box(null).U32(1).Raw("mdat"u8).U64((ulong)(end - mdat)).Done());
        to.Position = last;
        to.SetLength(last);
        _ = begin;
    }
    private static readonly byte[] Unity = new Box(null).U32(0x10000).Zero(12).U32(0x10000).Zero(12).U32(0x40000000).Done();

    private static Box Track(Mp4Track t, uint id, uint[] size, List<(long Offset, uint Count)> chunks, uint ms)
    {
        // Pictures can be stored in another order than they are shown. They are read one after the other, and shown at their own time.
        var order = t.Samples.Select(s => s.Time).Order().ToArray();
        var first = order.Length > 0 ? order[0] : 0;
        var late = order.Length == 0 ? 0 : t.Samples.Select((s, i) => order[i] - s.Time).Max(); // how far the reading has to run ahead
        var stts = Runs(order.Select((o, i) => (uint)(i + 1 < order.Length ? order[i + 1] - o : t.LastLength)));
        var stbl = new Box("stbl").Add(new Box("stsd").U32(0).U32(1).Raw(t.Format));
        var b = new Box("stts").U32(0).U32((uint)stts.Count);
        foreach (var (n, v) in stts) b.U32(n).U32(v);
        stbl.Add(b);
        if (late > 0)
        {
            var ctts = Runs(t.Samples.Select((s, i) => (uint)(s.Time - order[i] + late)));
            b = new Box("ctts").U32(0).U32((uint)ctts.Count);
            foreach (var (n, v) in ctts) b.U32(n).U32(v);
            stbl.Add(b);
        }
        if (t.Video)
        {
            var keys = t.Samples.Index().Where(s => s.Item.Key).Select(s => (uint)s.Index + 1).ToList();
            b = new Box("stss").U32(0).U32((uint)keys.Count);
            foreach (var k in keys) b.U32(k);
            stbl.Add(b);
        }
        var stsc = new List<(uint First, uint Count)>();
        for (var i = 0; i < chunks.Count; i++) if (stsc.Count == 0 || stsc[^1].Count != chunks[i].Count) stsc.Add(((uint)i + 1, chunks[i].Count));
        b = new Box("stsc").U32(0).U32((uint)stsc.Count);
        foreach (var (f, n) in stsc) b.U32(f).U32(n).U32(1);
        stbl.Add(b);
        b = new Box("stsz").U32(0).U32(0).U32((uint)size.Length);
        foreach (var s in size) b.U32(s);
        stbl.Add(b);
        b = new Box("co64").U32(0).U32((uint)chunks.Count);
        foreach (var (o, _) in chunks) b.U64((ulong)o);
        stbl.Add(b);

        var name = Encoding.UTF8.GetBytes(t.Name);
        var length = order.Length == 0 ? 0 : (ulong)(order[^1] - first + t.LastLength);
        var minf = new Box("minf").Add(t.Video ? new Box("vmhd").U32(1).Zero(8) : new Box("smhd").Zero(8)).Add(new Box("dinf").Add(new Box("dref").U32(0).U32(1).Add(new Box("url ").U32(1)))).Add(stbl);
        var mdia = new Box("mdia").Add(new Box("mdhd").U32(0x01000000).U64(0).U64(0).U32(t.Scale).U64(length).U16(0x55C4).U16(0))
            .Add(new Box("hdlr").U32(0).U32(0).Raw(t.Video ? "vide"u8 : "soun"u8).Zero(12).Raw(name).B(0)).Add(minf);
        var trak = new Box("trak").Add(new Box("tkhd").U32(t.On ? 3u : 2u).U32(0).U32(0).U32(id).U32(0).U32(ms).Zero(8).U16(0).U16(t.Group).U16((ushort)(t.Video ? 0 : 0x100)).U16(0).Raw(Unity).U32(t.Width << 16).U32(t.Height << 16));
        if (t.Lead + late > 0) trak.Add(new Box("edts").Add(new Box("elst").U32(0).U32(1).U32(ms).U32((uint)(t.Lead + late)).U32(0x10000)));
        return trak.Add(mdia).Add(new Box("udta").Add(new Box("name").Raw(name)));
    }
    private static List<(uint Count, uint Value)> Runs(IEnumerable<uint> values)
    {
        var l = new List<(uint, uint)>();
        foreach (var v in values) if (l.Count > 0 && l[^1].Item2 == v) l[^1] = (l[^1].Item1 + 1, v); else l.Add((1, v));
        return l;
    }

    // ---------- reading ----------

    private static IEnumerable<(string Type, int From, int To)> Boxes(byte[] d, int from, int to)
    {
        while (from + 8 <= to)
        {
            long n = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(from));
            var type = Encoding.Latin1.GetString(d, from + 4, 4);
            var head = 8;
            if (n == 1) { if (from + 16 > to) yield break; n = BinaryPrimitives.ReadInt64BigEndian(d.AsSpan(from + 8)); head = 16; }
            if (n == 0) n = to - from;
            if (n < head || n > to - from) throw new InvalidDataException("This video is damaged.");
            yield return (type, from + head, from + (int)n);
            from += (int)n;
        }
    }

    /// <summary>Reads what is in a file that <see cref="Write"/> made. Null for any other video.</summary>
    public static Mp4File? Read(Stream s)
    {
        try
        {
            byte[]? moov = null;
            var boxes = 0;
            Span<byte> head = stackalloc byte[16];
            for (long at = 0; at + 8 <= s.Length;)
            {
                s.Position = at;
                var got = s.ReadAtLeast(head, 16, false);
                if (got < 8) break;
                long n = BinaryPrimitives.ReadUInt32BigEndian(head);
                if (n == 1 && got >= 16) n = BinaryPrimitives.ReadInt64BigEndian(head[8..]);
                if (n == 0) n = s.Length - at;
                if (n < 8 || n > s.Length - at || ++boxes > 10_000) return null;
                if (head[4..8].SequenceEqual("moov"u8))
                {
                    if (n > 64 << 20) return null;
                    moov = new byte[n - 8];
                    s.Position = at + 8;
                    s.ReadExactly(moov);
                }
                at += n;
            }
            if (moov is null) return null;
            var tracks = new List<Mp4Track>();
            IReadOnlyList<ClipSound> sounds = [];
            foreach (var (type, a, b) in Boxes(moov, 0, moov.Length))
                if (type == "trak") { if (ReadTrack(moov, a, b, s) is { } t) tracks.Add(t); }
                else if (type == "udta") foreach (var u in Boxes(moov, a, b)) if (u.Type == "slkh") sounds = JsonSerializer.Deserialize(moov.AsSpan(u.From, u.To - u.From), Json.Default.IReadOnlyListClipSound) ?? [];
            if (tracks.Count == sounds.Count + 3) tracks.RemoveAt(tracks.Count - 1); // the mix once more
            if (sounds.Count == 0 || tracks.Count(t => t.Video) != 1 || tracks.Count != sounds.Count + 2) return null;
            var v = tracks.First(t => t.Video);
            return new(tracks, sounds, TimeSpan.FromSeconds((v.Samples.Max(x => x.Time) - v.Samples.Min(x => x.Time) + v.LastLength) / (double)v.Scale));
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or JsonException or ArgumentException or IndexOutOfRangeException or OverflowException or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    private static Mp4Track? ReadTrack(byte[] d, int from, int to, Stream s)
    {
        uint U(int at) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at));
        var box = new Dictionary<string, (int From, int To)>();
        void Walk(int a, int b, int deep) { foreach (var x in Boxes(d, a, b)) { box[x.Type] = (x.From, x.To); if (deep < 4 && x.Type is ("mdia" or "minf" or "stbl" or "udta" or "edts")) Walk(x.From, x.To, deep + 1); } }
        Walk(from, to, 0);
        var hd = box["hdlr"].From;
        var type = Encoding.Latin1.GetString(d, hd + 8, 4);
        if (type is not ("vide" or "soun")) return null;
        // A list cannot have more entries than fit in its box, whatever it claims.
        var many = U(box["stsz"].From + 8);
        if (many > (box["stsz"].To - box["stsz"].From) / 4) throw new InvalidDataException("This video is damaged.");
        var sizes = new int[many];
        for (var i = 0; i < sizes.Length; i++) sizes[i] = checked((int)U(box["stsz"].From + 12 + i * 4));
        if (sizes.Length == 0) return null;
        var offsets = new long[sizes.Length];
        var (co, sc) = (box["co64"].From, box["stsc"].From);
        for (int c = 0, i = 0, r = 0, runs = (int)U(sc + 4); c < U(co + 4); c++)
        {
            while (r + 1 < runs && U(sc + 8 + (r + 1) * 12) <= c + 1) r++;
            var o = BinaryPrimitives.ReadInt64BigEndian(d.AsSpan(co + 8 + c * 8));
            for (var n = U(sc + 8 + r * 12 + 4); n > 0 && i < sizes.Length; n--) { offsets[i] = o; o += sizes[i++]; }
        }
        for (var i = 0; i < sizes.Length; i++) if (sizes[i] > 64 << 20 || offsets[i] < 0 || offsets[i] > s.Length - sizes[i]) throw new InvalidDataException("This video is damaged.");
        var times = new long[sizes.Length];
        long t = 0, last = 0;
        var tt = box["stts"].From;
        for (int r = 0, i = 0; r < U(tt + 4); r++) for (var n = U(tt + 8 + r * 8); n > 0 && i < times.Length; n--) { times[i++] = t; t += last = U(tt + 12 + r * 8); }
        long late = 0;
        if (box.TryGetValue("ctts", out var ct)) { late = long.MaxValue; for (int r = 0, i = 0; r < U(ct.From + 4); r++) for (var n = U(ct.From + 8 + r * 8); n > 0 && i < times.Length; n--) { times[i] += U(ct.From + 12 + r * 8); late = Math.Min(late, times[i++]); } }
        var keys = box.TryGetValue("stss", out var ss) ? Enumerable.Range(0, (int)Math.Min(U(ss.From + 4), many)).Select(i => U(ss.From + 8 + i * 4) - 1).ToHashSet() : null;
        var sd = box["stsd"];
        var tk = box["tkhd"].From;
        var scale = U(box["mdhd"].From + (d[box["mdhd"].From] == 1 ? 20 : 12));
        return new Mp4Track
        {
            Video = type == "vide", Name = Encoding.UTF8.GetString(d, hd + 24, box["hdlr"].To - hd - 24).TrimEnd('\0'), On = (d[tk + 3] & 1) == 1, Scale = scale, Width = U(box["tkhd"].To - 8) >> 16, Height = U(box["tkhd"].To - 4) >> 16,
            Format = d[(sd.From + 8)..sd.To], Lead = box.TryGetValue("elst", out var el) ? U(el.From + 12) - late : 0, LastLength = last,
            Samples = [.. sizes.Select((n, i) => new Mp4Sample(times[i] - late, n, keys?.Contains((uint)i) ?? true, offsets[i]))],
            Load = x => { var buf = new byte[x.Size]; lock (s) { s.Position = x.Offset; s.ReadExactly(buf); } return buf; },
        };
    }

    // ---------- H.264 ----------

    /// <summary>Encoders put a start mark before each unit; an MP4 file wants its length instead.</summary>
    public static IEnumerable<Range> Units(byte[] d, int length)
    {
        int Mark(int from) { var i = d.AsSpan(from, length - from).IndexOf((ReadOnlySpan<byte>)[0, 0, 1]); return i < 0 ? length : from + i; }
        for (var at = Mark(0); at < length;)
        {
            var next = Mark(at + 3);
            var end = next;
            while (end > at + 3 && next < length && d[end - 1] == 0) end--;
            if (end > at + 3) yield return (at + 3)..end;
            at = next;
        }
    }
    public static int KindOf(byte first) => first & 31;
    /// <summary>The picture data with lengths, without what is in the head of the file already.</summary>
    public static byte[] WithLengths(byte[] d, int length)
    {
        var m = new MemoryStream(length + 16);
        Span<byte> n = stackalloc byte[4];
        foreach (var r in Units(d, length))
        {
            if (KindOf(d[r.Start.Value]) is 7 or 8 or 9 or 12) continue;
            BinaryPrimitives.WriteInt32BigEndian(n, r.End.Value - r.Start.Value);
            m.Write(n);
            m.Write(d.AsSpan(r));
        }
        return m.ToArray();
    }
    public static bool IsKey(byte[] d, int length) { foreach (var r in Units(d, length)) if (KindOf(d[r.Start.Value]) is var k and (1 or 5)) return k == 5; return false; }
    public static (byte[] Sps, byte[] Pps)? Heads(byte[] d, int length)
    {
        byte[]? s = null, p = null;
        foreach (var r in Units(d, length)) { var k = KindOf(d[r.Start.Value]); if (k == 7) s ??= d[r]; else if (k == 8) p ??= d[r]; }
        return s is { Length: > 4 } && p is not null ? (s, p) : null;
    }
}
