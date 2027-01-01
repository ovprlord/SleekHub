using System.Buffers.Binary;

namespace SleekHub.Core.Input;

public enum PadKind { Xbox, PlayStation, Nintendo, Vr, VrWand }

/// <summary>Understands what PlayStation and Nintendo controllers send, and puts it into the same order of buttons as Windows uses for Xbox controllers.</summary>
public static class PadReports
{
    public const ushort Sony = 0x054C, Nintendo = 0x057E;
    private const ushort Up = 1, Down = 2, Left = 4, Right = 8, Start = 0x10, View = 0x20, LeftStick = 0x40, RightStick = 0x80, Lb = 0x100, Rb = 0x200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

    private static bool IsPs5(ushort p) => p is 0x0CE6 or 0x0DF2;
    private static bool IsPs4(ushort p) => p is 0x05C4 or 0x09CC or 0x0BA0;
    public const ushort JoyConLeft = 0x2006, JoyConRight = 0x2007, SwitchPro = 0x2009;

    /// <summary>The name of a controller that can be read, or null.</summary>
    public static string? Name(ushort vendor, ushort product) => (vendor, product) switch
    {
        (Sony, 0x0CE6) => "DualSense", (Sony, 0x0DF2) => "DualSense Edge", (Sony, _) when IsPs4(product) => "DualShock 4",
        (Nintendo, SwitchPro) => "Switch Pro Controller", (Nintendo, JoyConLeft) => "Joy-Con (left)", (Nintendo, JoyConRight) => "Joy-Con (right)", _ => null,
    };
    public static PadKind Kind(ushort vendor) => vendor == Nintendo ? PadKind.Nintendo : PadKind.PlayStation;

    /// <param name="wire">Connected with a cable. The same controller lays its first report out differently over Bluetooth.</param>
    /// <returns>Null for a report about something else.</returns>
    public static PadState? Read(ushort vendor, ushort product, bool wire, ReadOnlySpan<byte> r)
    {
        if (r.Length < 10) return null;
        if (vendor == Nintendo) return r[0] switch { 0x3F when r.Length >= 12 => Simple(r), 0x30 or 0x21 when r.Length >= 12 => Full(product, r), _ => null };
        if (vendor != Sony) return null;
        if (IsPs5(product))
            return r[0] switch { 1 when wire && r.Length >= 11 => Ps(r[1..], 7, 4), 1 => Ps(r[1..], 4, 7), 0x31 when r.Length >= 12 => Ps(r[2..], 7, 4), _ => null };
        if (IsPs4(product)) return r[0] switch { 1 => Ps(r[1..], 4, 7), 0x11 when r.Length >= 12 => Ps(r[3..], 4, 7), _ => null };
        return null;
    }

    /// <param name="buttons">Where the two bytes of buttons are, counted from the sticks.</param>
    private static PadState Ps(ReadOnlySpan<byte> r, int buttons, int triggers)
    {
        var (one, two) = (r[buttons], r[buttons + 1]);
        int b = Hat(one & 15);
        if ((one & 0x10) != 0) b |= X;
        if ((one & 0x20) != 0) b |= A;
        if ((one & 0x40) != 0) b |= B;
        if ((one & 0x80) != 0) b |= Y;
        b |= Pick(two, Lb, Rb, 0, 0, View, Start, LeftStick, RightStick);
        static short S(byte v) => (short)Math.Clamp((v - 128) * 258, short.MinValue, short.MaxValue);
        return new((ushort)b, r[triggers], r[triggers + 1], S(r[0]), (short)-Math.Max(S(r[1]), (short)-32767), (short)-Math.Max(S(r[3]), (short)-32767), S(r[2]));
    }
    private static int Hat(int h) => h switch { 0 => Up, 1 => Up | Right, 2 => Right, 3 => Right | Down, 4 => Down, 5 => Down | Left, 6 => Left, 7 => Left | Up, _ => 0 };
    private static int Pick(int bits, params ReadOnlySpan<int> to) { var b = 0; for (var i = 0; i < to.Length; i++) if ((bits >> i & 1) != 0) b |= to[i]; return b; }

    // On Nintendo's controllers A is on the right and B below. What counts is what is printed on them.

    /// <summary>What they send over Bluetooth until a program asks for more. A single Joy-Con says it the way it is held sideways.</summary>
    private static PadState Simple(ReadOnlySpan<byte> r)
    {
        var b = Pick(r[1], B, A, Y, X, Lb, Rb) | Pick(r[2], View, Start, LeftStick, RightStick) | Hat(r[3]);
        static short S(ReadOnlySpan<byte> x, bool turn) { var v = BinaryPrimitives.ReadUInt16LittleEndian(x) - 32768; return (short)Math.Clamp(turn ? -v : v, -32767, 32767); }
        return new((ushort)b, (byte)((r[1] & 0x40) != 0 ? 255 : 0), (byte)((r[1] & 0x80) != 0 ? 255 : 0), S(r[4..], false), S(r[6..], true), S(r[10..], true), S(r[8..], false));
    }
    private static PadState Full(ushort product, ReadOnlySpan<byte> r)
    {
        static (short X, short Y) Stick(ReadOnlySpan<byte> s)
        {
            static short S(int v) => (short)Math.Clamp((v - 2048) * 23, -32767, 32767); // the sticks turn about 1400 steps each way
            return (S(s[0] | (s[1] & 15) << 8), S(s[1] >> 4 | s[2] << 4));
        }
        var (right, mid, left) = (r[3], r[4], r[5]);
        var middle = Pick(mid, View, Start, RightStick, LeftStick);
        var (lx, ly) = Stick(r[6..]);
        var (rx, ry) = Stick(r[9..]);
        switch (product)
        {
            // Held sideways with the rail on top, which turns everything by a quarter. The button that is on the right then is A, as on the whole controller.
            case JoyConLeft: return new((ushort)(Pick(left, A, Y, X, B, Rb, Lb) | ((mid & 8) != 0 ? LeftStick : 0) | ((mid & 1) != 0 ? Start : 0)), 0, 0, (short)-ly, lx, 0);
            case JoyConRight: return new((ushort)(Pick(right, X, A, Y, B, Rb, Lb) | ((mid & 4) != 0 ? LeftStick : 0) | ((mid & 2) != 0 ? Start : 0)), 0, 0, ry, (short)-rx, 0);
        }
        var b = Pick(right, Y, X, B, A, 0, 0, Rb) | middle | Pick(left, Down, Up, Right, Left, 0, 0, Lb);
        return new((ushort)b, (byte)((left & 0x80) != 0 ? 255 : 0), (byte)((right & 0x80) != 0 ? 255 : 0), lx, ly, ry, rx);
    }

    // ---------- VR ----------

    /// <summary>One hand of a VR controller, as SteamVR tells it.</summary>
    /// <param name="Model">SteamVR's name for the kind, such as oculus_touch or vive_controller.</param>
    /// <param name="Buttons">Bit 1 is the menu button or B, 2 the grip (A on a Valve Index), 7 is A, 32 a pressed touchpad or stick.</param>
    public readonly record struct VrHand(string Model, ulong Buttons, float X, float Y, float StickX, float StickY);

    public static PadKind KindOf(VrHand h) => h.Model.Contains("vive", StringComparison.OrdinalIgnoreCase) && !h.Model.Contains("cosmos", StringComparison.OrdinalIgnoreCase) || h.Model.Contains("holographic", StringComparison.OrdinalIgnoreCase) ? PadKind.VrWand : PadKind.Vr;

    /// <summary>
    /// The right hand chooses and goes back, the left one changes the tab, and both sticks move. The triggers stay unused on purpose: SteamVR
    /// clicks the mouse with them when it shows the desktop, and one pull would count twice.
    /// </summary>
    public static PadState Vr(VrHand? left, VrHand? right)
    {
        // A single controller does everything, whichever hand it is in.
        if (right is null) (left, right) = (null, left);
        int b = 0; float x = 0, y = 0;
        void Hand(VrHand h, bool main)
        {
            bool On(int bit) => (h.Buttons >> bit & 1) != 0;
            var (hx, hy) = (h.X, h.Y);
            if (KindOf(h) == PadKind.VrWand)
            {
                // A touchpad only counts while it is pressed: at its rim as a direction, in the middle as a choice.
                if (On(2)) b |= main && left is not null ? Rb : main ? Start : Lb;
                if (On(1)) b |= B;
                if (!On(32)) (hx, hy) = (0, 0);
                else if (Math.Max(Math.Abs(hx), Math.Abs(hy)) < 0.5f) { b |= A; (hx, hy) = (0, 0); }
                else (hx, hy) = (hx * 2, hy * 2);
            }
            else
            {
                if (Math.Abs(h.StickX) + Math.Abs(h.StickY) > Math.Abs(hx) + Math.Abs(hy)) (hx, hy) = (h.StickX, h.StickY);
                var index = h.Model.Contains("knuckles", StringComparison.OrdinalIgnoreCase);
                if (On(index ? 2 : 7)) b |= main ? A : Lb;
                if (On(1)) b |= main ? B : Rb;
                if (!index && On(2)) b |= Start;
            }
            if (Math.Abs(hx) + Math.Abs(hy) > Math.Abs(x) + Math.Abs(y)) (x, y) = (hx, hy);
        }
        if (right is { } r) Hand(r, true);
        if (left is { } l) Hand(l, false);
        static short S(float v) => (short)(Math.Clamp(v, -1, 1) * 32767);
        return new((ushort)b, 0, 0, S(x), S(y), 0);
    }
}

/// <summary>What is printed on the buttons, for the hints on the screen.</summary>
public static class PadCaps
{
    /// <param name="key">The Xbox name.</param>
    /// <returns>Null when this controller has no such button.</returns>
    public static string? Of(PadKind kind, string key) => (kind, key) switch
    {
        (PadKind.PlayStation, "A") => "✕", (PadKind.PlayStation, "B") => "○", (PadKind.PlayStation, "X") => "□", (PadKind.PlayStation, "Y") => "△",
        (PadKind.PlayStation, "LB  RB") => "L1  R1", (PadKind.PlayStation, "LT  RT") => "L2  R2", (PadKind.PlayStation, "≡") => "Options",
        (PadKind.Nintendo, "LB  RB") => "L  R", (PadKind.Nintendo, "LT  RT") => "ZL  ZR", (PadKind.Nintendo, "≡") => "+",
        (PadKind.Vr, "LB  RB") => "X  Y", (PadKind.Vr, "≡") => "Grip",
        (PadKind.VrWand, "A") => "Pad", (PadKind.VrWand, "B") => "Menu", (PadKind.VrWand, "LB  RB") => "Grip",
        (PadKind.Vr or PadKind.VrWand, "X" or "Y" or "LT  RT" or "≡") => null,
        _ => key,
    };
}

/// <summary>Decides which of several controllers counts: the one in use, until another one is pressed while this one rests.</summary>
public sealed class PadPick
{
    private object? _now, _asks;
    private int _for;
    public object? Now => _now;

    public PadState? Read(IReadOnlyList<(object Pad, PadState? State)> all)
    {
        PadState? mine = null;
        foreach (var (p, s) in all) if (ReferenceEquals(p, _now)) mine = s;
        if (mine is null) { _now = null; foreach (var (p, s) in all) if (s is not null) { (_now, mine) = (p, s); break; } }
        object? other = null; PadState? its = null;
        foreach (var (p, s) in all) if (!ReferenceEquals(p, _now) && s is { Buttons: not 0 }) { (other, its) = (p, s); break; }
        // Some programs show one controller twice, as itself and as an Xbox one. Then both are pressed together and nothing changes.
        if (other is null || mine is { Buttons: not 0 }) { _asks = null; return mine; }
        (_asks, _for) = (other, ReferenceEquals(other, _asks) ? _for + 1 : 1);
        if (_for < 2) return mine;
        (_now, _asks) = (other, null);
        return its;
    }
}
