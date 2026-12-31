using System.Buffers.Binary;
using System.Text;

namespace SleekHub.Core.Games;

/// <summary>What a Windows program says about itself: 32 or 64 bit, and which files it cannot start without. Only read, never run.</summary>
public sealed record PeParts(ushort Machine, IReadOnlyList<string> Needs)
{
    public const ushort X86 = 0x14c, X64 = 0x8664, Arm64 = 0xAA64;
    private const int MostNeeds = 2000;

    /// <returns>Null when this is not a program Windows could start.</returns>
    public static PeParts? Read(string file)
    {
        try
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] At(long pos, int n) { if (pos < 0 || pos + n > f.Length) throw new InvalidDataException(); f.Position = pos; var b = new byte[n]; f.ReadExactly(b); return b; }
            uint U32(byte[] b, int i) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i));
            ushort U16(byte[] b, int i) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(i));
            var dos = At(0, 64);
            if (dos[0] != 'M' || dos[1] != 'Z') return null;
            long pe = U32(dos, 60);
            var head = At(pe, 24);
            if (U32(head, 0) != 0x4550) return null;
            var (machine, sections, optional) = (U16(head, 4), (int)U16(head, 6), (int)U16(head, 20));
            if (optional < 96 || sections > 96) return null;
            var opt = At(pe + 24, optional);
            var dirs = U16(opt, 0) switch { 0x20b => 112, 0x10b => 96, _ => -1 };
            if (dirs < 0 || optional < dirs + 16) return new(machine, []);
            var table = At(pe + 24 + optional, sections * 40);
            long Find(uint rva)
            {
                for (var i = 0; i < sections; i++)
                {
                    uint va = U32(table, i * 40 + 12), size = Math.Max(U32(table, i * 40 + 8), U32(table, i * 40 + 16)), raw = U32(table, i * 40 + 20);
                    if (rva >= va && rva - va < size) return (long)raw + (rva - va);
                }
                return -1;
            }
            var l = new List<string>();
            var at = U32(opt, dirs + 8);
            if (at == 0 || Find(at) is var pos && pos < 0) return new(machine, []);
            for (var i = 0; i < MostNeeds; i++)
            {
                var e = At(pos + i * 20, 20);
                var name = U32(e, 12);
                if (name == 0) break;
                if (Find(name) is >= 0 and var n && Text(n) is { Length: > 0 } s) l.Add(s);
            }
            string Text(long p) { var b = At(p, (int)Math.Min(260, f.Length - p)); var end = Array.IndexOf(b, (byte)0); return end is <= 0 or > 250 ? "" : Encoding.ASCII.GetString(b, 0, end); }
            return new(machine, [.. l.Distinct(StringComparer.OrdinalIgnoreCase)]);
        }
        catch (Exception e) when (SafeIo.IsExpected(e) || e is InvalidDataException or OverflowException) { return null; }
    }
}
