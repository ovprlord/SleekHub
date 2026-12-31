using Microsoft.Win32.SafeHandles;

namespace SleekHub.Core.Recording;

/// <param name="Track">0 is the picture, 1 the microphone, 2 and up one program each.</param>
/// <param name="Time">In units of 100 nanoseconds, all tracks on the same clock.</param>
public readonly record struct Piece(int Track, long Time, int Size, bool Key, ClipBuffer.Part Part, long Offset)
{
    public void Read(Span<byte> to) => Part.Read(Offset, to[..Size]);
}

/// <summary>
/// Holds the last seconds of a recording and forgets what is older. Short lengths stay in memory. Longer ones go into files that Windows removes
/// by itself when SleekHub closes, however it closes.
/// </summary>
public sealed class ClipBuffer : IDisposable
{
    private const long PartLength = 20_000_000; // two seconds
    private readonly Lock _gate = new();
    private readonly LinkedList<Part> _parts = new();
    private readonly Stack<Part> _spare = new();
    private readonly string? _folder;
    private long _keep, _newest;
    private bool _gone;

    /// <param name="folder">Where to keep it on disk. Null keeps it in memory.</param>
    public ClipBuffer(TimeSpan keep, string? folder = null)
    {
        (_keep, _folder) = (keep.Ticks, folder);
        if (folder is not null) Directory.CreateDirectory(folder);
    }

    public sealed class Part : IDisposable
    {
        internal readonly List<Piece> Pieces = [];
        internal long Start, Length;
        internal int Pins;
        internal bool Dropped;
        private readonly SafeFileHandle? _file;
        private byte[] _bytes = [];
        internal Part(string? folder)
        {
            if (folder is not null) _file = File.OpenHandle(Path.Combine(folder, Guid.NewGuid().ToString("N") + ".part"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
        }
        internal long Write(ReadOnlySpan<byte> d)
        {
            var at = Length;
            if (_file is not null) RandomAccess.Write(_file, d, at);
            else
            {
                if (at + d.Length > _bytes.Length) Array.Resize(ref _bytes, (int)Math.Max((at + d.Length) * 5 / 4, 1 << 16));
                d.CopyTo(_bytes.AsSpan((int)at));
            }
            Length += d.Length;
            return at;
        }
        internal void Read(long at, Span<byte> to)
        {
            if (_file is null) { _bytes.AsSpan((int)at, to.Length).CopyTo(to); return; }
            for (var n = 0; n < to.Length;)
                if (RandomAccess.Read(_file, to[n..], at + n) is > 0 and var r) n += r; else throw new EndOfStreamException();
        }
        internal void Clear(long start) { Pieces.Clear(); (Start, Length, Dropped) = (start, 0, false); }
        public void Dispose() { _file?.Dispose(); _bytes = []; }
    }

    public TimeSpan Keep { get => new(_keep); set { lock (_gate) _keep = value.Ticks; } }
    /// <summary>How much picture there is to save right now.</summary>
    public TimeSpan Held { get { lock (_gate) return FirstKey(long.MinValue) is { } k ? new TimeSpan(Math.Min(_newest - k, _keep)) : TimeSpan.Zero; } }
    public long Bytes { get { lock (_gate) return _parts.Sum(p => p.Length); } }

    public void Add(int track, long time, bool key, ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            if (_gone) return;
            var last = _parts.Last?.Value;
            if (last is null || time - last.Start >= PartLength) { last = _spare.TryPop(out var s) ? s : new Part(_folder); last.Clear(time); _parts.AddLast(last); }
            last.Pieces.Add(new(track, time, data.Length, key, last, last.Write(data)));
            if (track == 0) _newest = Math.Max(_newest, time);
            Forget();
        }
    }

    /// <summary>The oldest part goes once a later one has a picture to start from that is old enough.</summary>
    private void Forget()
    {
        while (_parts.Count > 1 && FirstKey(_parts.First!.Next!.Value.Start) is { } k && k <= _newest - _keep) Drop(_parts.First!.Value);
        // Without any picture, sound alone must not pile up.
        while (_parts.Count > 1 && _parts.Last!.Value.Start - _parts.First!.Value.Start > _keep + 60 * TimeSpan.TicksPerSecond) Drop(_parts.First!.Value);
    }
    private void Drop(Part p)
    {
        _parts.Remove(p);
        if (p.Pins > 0) p.Dropped = true; else Reuse(p);
    }
    private void Reuse(Part p) { if (_gone || _spare.Count >= 2) p.Dispose(); else _spare.Push(p); }
    private long? FirstKey(long from)
    {
        foreach (var p in _parts) if (p.Start >= from) foreach (var i in p.Pieces) if (i is { Track: 0, Key: true }) return i.Time;
        return null;
    }

    public void Clear() { lock (_gate) { while (_parts.First is { } p) Drop(p.Value); _newest = 0; } }

    /// <summary>What is held now, from the last picture that can start a video at least <paramref name="length"/> ago. Recording goes on meanwhile.</summary>
    public Cut? Take(TimeSpan length)
    {
        lock (_gate)
        {
            var from = _newest - Math.Min(length.Ticks, _keep);
            long? start = null;
            foreach (var p in _parts) foreach (var i in p.Pieces) if (i is { Track: 0, Key: true } && (start is null || i.Time <= from)) start = i.Time;
            if (start is not { } s || _newest <= s) return null;
            // What comes next goes into a new part, so nobody writes where the saving reads.
            var parts = _parts.ToList();
            var fresh = _spare.TryPop(out var f) ? f : new Part(_folder);
            fresh.Clear(parts[^1].Pieces.Max(i => i.Time) + 1);
            _parts.AddLast(fresh);
            foreach (var p in parts) p.Pins++;
            return new Cut(this, parts, s, _newest);
        }
    }

    public sealed class Cut : IDisposable
    {
        private readonly ClipBuffer _b;
        private readonly List<Part> _parts;
        private bool _done;
        public long Start { get; }
        public long End { get; }
        internal Cut(ClipBuffer b, List<Part> parts, long start, long end) => (_b, _parts, Start, End) = (b, parts, start, end);
        public IReadOnlyList<Piece> Pictures => [.. _parts.SelectMany(p => p.Pieces).Where(i => i.Track == 0 && i.Time >= Start)];
        /// <summary>Sound also from just before the start, because a packet can reach into it.</summary>
        public IReadOnlyList<Piece> Sound(int track) => [.. _parts.SelectMany(p => p.Pieces).Where(i => i.Track == track && i.Time >= Start - TimeSpan.TicksPerSecond && i.Time < End)];
        public IReadOnlyList<int> Tracks => [.. _parts.SelectMany(p => p.Pieces).Where(i => i.Track > 0 && i.Time >= Start && i.Time < End).Select(i => i.Track).Distinct().Order()];
        public void Dispose()
        {
            lock (_b._gate)
            {
                if (_done) return;
                _done = true;
                foreach (var p in _parts) if (--p.Pins == 0 && (p.Dropped || _b._gone)) _b.Reuse(p);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _gone = true;
            foreach (var p in _parts) if (p.Pins == 0) p.Dispose();
            _parts.Clear();
            while (_spare.TryPop(out var s)) s.Dispose();
        }
    }
}
