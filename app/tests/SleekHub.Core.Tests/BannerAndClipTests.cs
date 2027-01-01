using SleekHub.Core.Data;
using SleekHub.Core.Games;
using SleekHub.Core.Input;
using SleekHub.Core.Minecraft;
using SleekHub.Core.Recording;

namespace SleekHub.Core.Tests;

public sealed class BannerAndClipTests : IDisposable
{
    private readonly Sandbox _box = new();
    public void Dispose() => _box.Dispose();

    [Fact]
    public void Quiet_hours_can_cross_midnight_and_remind_every_half_hour()
    {
        DateTime At(int h, int m = 0) => new(2027, 1, 2, h, m, 0);
        Assert.True(QuietHours.Within(At(23), 23 * 60, 6 * 60));
        Assert.True(QuietHours.Within(At(2), 23 * 60, 6 * 60));
        Assert.False(QuietHours.Within(At(6), 23 * 60, 6 * 60));
        Assert.True(QuietHours.Within(At(13), 12 * 60, 14 * 60));
        Assert.False(QuietHours.Within(At(13), 60, 60));
        var q = new QuietHours();
        Assert.False(q.Due(At(1), false, 23 * 60, 6 * 60, true));
        Assert.False(q.Due(At(1), true, 23 * 60, 6 * 60, false));
        Assert.True(q.Due(At(1), true, 23 * 60, 6 * 60, true));
        Assert.False(q.Due(At(1, 29), true, 23 * 60, 6 * 60, true));
        Assert.True(q.Due(At(1, 30), true, 23 * 60, 6 * 60, true));
        Assert.False(q.Due(At(7), true, 23 * 60, 6 * 60, true));
        Assert.True(q.Due(At(23, 1), true, 23 * 60, 6 * 60, true));
    }

    [Fact]
    public void Frames_are_kept_and_judged_without_selling_noise()
    {
        Assert.Null(FpsTest.Of([60, 60]));
        var r = FpsTest.Of([.. Enumerable.Repeat(100.0, 18), 20, 40])!.Value;
        Assert.Equal((93, 30), (r.Average, r.Low));
        Assert.True(FpsTest.Same(144, 141));
        Assert.False(FpsTest.Same(60, 66));
        var t = new FpsTests(new Database(Path.Combine(_box.Root, "a.db")));
        t.Add(new(0, new(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc), "Hades", "Before", 90.5, 60, 60));
        t.Add(new(0, new(2027, 1, 1, 11, 0, 0, DateTimeKind.Utc), "Hades", "After", 99, 70, 60));
        Assert.Equal(["After", "Before"], t.All().Select(x => x.Note));
        t.Remove(t.All()[0].Id);
        Assert.Equal(90.5, Assert.Single(t.All()).Average);
    }

    [Theory]
    [InlineData("Tall", false, null, 1080, 1920)]
    [InlineData("Tall", true, null, 1080, 1920)]
    [InlineData("Square", false, 720, 720, 720)]
    [InlineData("", false, 540, 960, 540)]
    public void New_shapes_stay_inside_both_pictures(string shape, bool whole, int? lines, int w, int h)
    {
        foreach (var (sw, sh) in new[] { (1920, 1080), (2560, 1440), (3440, 1440), (1281, 721), (1080, 1920), (640, 480) })
        {
            var p = FramePlan.Of(sw, sh, shape, whole, lines);
            if (sw == 1920) Assert.Equal((w, h), (p.Width, p.Height));
            Assert.Equal((0, 0), (p.Width % 2, p.Height % 2));
            Assert.True(p.Cut.X >= 0 && p.Cut.Y >= 0 && p.Cut.X + p.Cut.W <= sw && p.Cut.Y + p.Cut.H <= sh, $"{p}");
            Assert.True(p.Place.X >= 0 && p.Place.Y >= 0 && p.Place.X + p.Place.W <= p.Width && p.Place.Y + p.Place.H <= p.Height, $"{p}");
            // Nothing is stretched.
            Assert.InRange(p.Cut.W / (double)p.Cut.H / (p.Place.W / (double)p.Place.H), 0.98, 1.02);
            new FramePainter(p).Paint(new byte[sw * sh * 4], sw * 4, sh, new byte[p.Width * p.Height * 4], [], default);
        }
    }

    [Fact]
    public void A_picture_is_cut_framed_and_written_on()
    {
        // Left third red, middle green, right blue; the lowest lines are darker.
        const int W = 192, H = 108;
        var px = new byte[W * H * 4];
        for (var y = 0; y < H; y++) for (var x = 0; x < W; x++) px[(y * W + x) * 4 + (x < 64 ? 2 : x < 128 ? 1 : 0)] = (byte)(y < 54 ? 200 : 100);
        var fill = FramePlan.Of(W, H, "Tall", false, null);
        var to = new byte[fill.Width * fill.Height * 4];
        (byte B, byte G, byte R, byte A) At(FramePlan p, int x, int y) { var i = (y * p.Width + x) * 4; return (to[i], to[i + 1], to[i + 2], to[i + 3]); }
        new FramePainter(fill).Paint(px, W * 4, H, to, [], default);
        Assert.Equal(((byte)0, (byte)200, (byte)0, (byte)255), At(fill, 5, 5));
        Assert.Equal(((byte)0, (byte)100, (byte)0, (byte)255), At(fill, fill.Width - 5, fill.Height - 5));
        // The same picture, stored upside down.
        var turned = new byte[px.Length];
        for (var y = 0; y < H; y++) px.AsSpan(y * W * 4, W * 4).CopyTo(turned.AsSpan((H - 1 - y) * W * 4));
        new FramePainter(fill).Paint(turned, -W * 4, H, to, [], default);
        Assert.Equal((byte)200, At(fill, 5, 5).G);

        var whole = FramePlan.Of(W, H, "Tall", true, null);
        to = new byte[whole.Width * whole.Height * 4];
        var half = new byte[] { 0, 0, 128, 128 };
        new FramePainter(whole).Paint(px, W * 4, H, to, [new(half, 10, 10, 1, 1, TimeSpan.FromSeconds(3)), new([1, 1, 1, 255], -1, 0, 1, 1, TimeSpan.MaxValue)], TimeSpan.FromSeconds(1));
        var mid = whole.Height / 2 - 20;
        Assert.Equal((200, 200, 200), (At(whole, 20, mid).R, At(whole, whole.Width / 2, mid).G, At(whole, whole.Width - 20, mid).B));
        Assert.InRange(At(whole, whole.Width / 2, 20).G, 60, 115); // the soft border
        Assert.InRange(At(whole, 10, 10).R, 128, 190);
        new FramePainter(whole).Paint(px, W * 4, H, to, [new(half, 10, 10, 1, 1, TimeSpan.FromSeconds(3))], TimeSpan.FromSeconds(3));
        Assert.True(At(whole, 10, 10).R < 128);
    }

    [Fact]
    public void Automatic_server_backups_come_in_time_and_only_they_are_thinned()
    {
        var st = new ServerStore(new HttpClient(), Path.Combine(_box.Root, "servers"), new Quiet());
        var s = new ServerInfo("one", "One", "1.21", null, null, 21, 2048, [], DateTime.UtcNow) { BackupHours = 2, BackupsKept = 2 };
        Directory.CreateDirectory(Path.Combine(st.Dir(s), "world"));
        File.WriteAllText(Path.Combine(st.Dir(s), "world", "level.dat"), "x");
        var now = DateTime.UtcNow;
        Assert.False(st.BackupDue(s with { BackupHours = 0 }, now, now.AddDays(-1)));
        Assert.False(st.BackupDue(s, now, now.AddMinutes(-5)));
        Assert.True(st.BackupDue(s, now, now.AddHours(-1)));
        var hand = st.BackUp(s, null, default);
        Assert.False(ServerStore.IsAutomatic(hand));
        Assert.False(st.BackupDue(s, now, now.AddHours(-1)));
        Assert.True(st.BackupDue(s, now.AddHours(3), now));
        for (var i = 1; i <= 4; i++) { var f = st.BackUp(s, null, default, true); f.MoveTo(Path.Combine(f.DirectoryName!, $"2030-01-0{i} 10.00.00 auto.zip"), true); }
        Assert.Equal(2, st.Thin(s));
        Assert.Equal(["2030-01-04 10.00.00 auto.zip", "2030-01-03 10.00.00 auto.zip", hand.Name], st.Backups(s).Select(f => f.Name));
    }
    private sealed class Quiet : IAppLog { public void Info(string m) { } public void Error(string m, Exception? e = null) { } }

    [Fact]
    public void Friends_are_read_from_what_the_mod_prints()
    {
        var l = SleekHost.Friends("Picked up something\r\nFRIEND: 0123456789abcdef\tWORLD\topen\tZoë\tHer castle\r\nFRIEND: 0123456789abcdee\tOFFLINE\t\tBob\t\r\nFRIEND: zz\tWORLD\topen\tX\t\r\n");
        Assert.Equal([new("0123456789abcdef", "Zoë", "WORLD", "Her castle", true), new("0123456789abcdee", "Bob", "OFFLINE", "", false)], l);
    }

    [Fact]
    public void A_waiting_update_is_found_for_one_game()
    {
        var steam = _box.Dir("Steam");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        void Acf(int id, int flags) => File.WriteAllText(Path.Combine(steam, "steamapps", $"appmanifest_{id}.acf"), $"\"AppState\"\n{{\n\"appid\" \"{id}\"\n\"name\" \"Hades\"\n\"StateFlags\" \"{flags}\"\n\"BytesToDownload\" \"5000\"\n\"BytesDownloaded\" \"0\"\n}}");
        Acf(1145360, 6); Acf(620, 4);
        Assert.Equal(5000, SteamUpdates.For(steam, "1145360")?.Bytes);
        Assert.Null(SteamUpdates.For(steam, "620"));
        Assert.Null(SteamUpdates.For(steam, "..\\x"));
    }
}

public sealed class PadReportTests
{
    private const ushort Sony = PadReports.Sony, Nin = PadReports.Nintendo;
    private static byte[] R(int length, params (int At, int Value)[] set) { var b = new byte[length]; foreach (var (i, v) in set) b[i] = (byte)v; return b; }
    private static (int, int)[] Rest(int at) => [(at, 128), (at + 1, 128), (at + 2, 128), (at + 3, 128)];

    [Fact]
    public void PlayStation_controllers_are_read_by_cable_and_bluetooth()
    {
        // Cross pressed, pad up, L2 half pulled, left stick fully up.
        PadState? s = PadReports.Read(Sony, 0x0CE6, true, R(64, [(0, 1), .. Rest(1), (2, 0), (5, 127), (8, 0x20), (9, 0x20)]));
        Assert.Equal((0x1000 | 1 | 0x10, 127, 32767, 0), ((int)s!.Value.Buttons, s.Value.LeftTrigger, s.Value.LeftY, s.Value.LeftX));
        s = PadReports.Read(Sony, 0x0CE6, false, R(78, [(0, 1), .. Rest(1), (5, 0x48), (8, 255)]));
        Assert.Equal((0x2000, 255), ((int)s!.Value.Buttons, s.Value.LeftTrigger));
        s = PadReports.Read(Sony, 0x0CE6, false, R(78, [(0, 0x31), .. Rest(2), (9, 0x82), (10, 2)]));
        Assert.Equal(0x8000 | 8 | 0x200, s!.Value.Buttons);
        s = PadReports.Read(Sony, 0x09CC, false, R(547, [(0, 0x11), .. Rest(3), (7, 0x18), (10, 9)]));
        Assert.Equal((0x4000, 9), ((int)s!.Value.Buttons, s.Value.LeftTrigger));
        Assert.Null(PadReports.Read(Sony, 0x09CC, true, R(64, (0, 7))));
        Assert.Null(PadReports.Read(Sony, 0x1234, true, R(64, (0, 1))));
        Assert.Null(PadReports.Name(0x045E, 0x02FF));
    }

    [Fact]
    public void Nintendo_controllers_say_what_is_printed_on_them()
    {
        byte[] simple = R(12, (0, 0x3F), (1, 0x02), (2, 0x02), (3, 8), (5, 128), (7, 255), (6, 255), (9, 128), (11, 128));
        var s = PadReports.Read(Nin, PadReports.SwitchPro, false, simple)!.Value;
        Assert.Equal((0x1000 | 0x10, 0, -32767), ((int)s.Buttons, (int)s.LeftX, (int)s.LeftY));
        static (int, int)[] Mid(int at) => [(at, 0), (at + 1, 0x08), (at + 2, 0x80)];
        s = PadReports.Read(Nin, PadReports.SwitchPro, true, R(64, [(0, 0x30), (3, 0x08 | 0x80), (4, 0x01), (5, 0x04 | 0x40), .. Mid(6), .. Mid(9)]))!.Value;
        Assert.Equal((0x1000 | 0x20 | 8 | 0x100, 255, 0, 0), ((int)s.Buttons, s.RightTrigger, (int)s.LeftX, (int)s.LeftY));
        // A left Joy-Con held sideways: its arrow to the left points down, and its stick pushed "up" goes left.
        s = PadReports.Read(Nin, PadReports.JoyConLeft, false, R(49, [(0, 0x30), (5, 0x08), (6, 0), (7, 0x08), (8, 0xF0), .. Mid(9)]))!.Value;
        Assert.Equal((0x2000, -32767, 0), ((int)s.Buttons, (int)s.LeftX, (int)s.LeftY));
        s = PadReports.Read(Nin, PadReports.JoyConRight, false, R(49, [(0, 0x30), (3, 0x02), .. Mid(6), (9, 0), (10, 0x08), (11, 0xF0)]))!.Value;
        Assert.Equal((0x1000, 32767), ((int)s.Buttons, (int)s.LeftX));
        Assert.Null(PadReports.Read(Nin, PadReports.SwitchPro, true, R(64, (0, 0x81))));
    }

    [Fact]
    public void Vr_hands_choose_move_and_change_tabs()
    {
        PadReports.VrHand H(string model, int bit, float x = 0, float y = 0, float sx = 0) => new(model, bit < 0 ? 0 : 1UL << bit, x, y, sx, 0);
        Assert.Equal(0x1000, PadReports.Vr(H("oculus_touch", -1), H("oculus_touch", 7)).Buttons);
        Assert.Equal(0x100, PadReports.Vr(H("oculus_touch", 7), H("oculus_touch", -1)).Buttons);
        Assert.Equal(0x1000, PadReports.Vr(H("knuckles", 2), null).Buttons); // alone it does everything
        Assert.Equal(0x2000, PadReports.Vr(null, H("knuckles", 1)).Buttons);
        Assert.Equal(0, PadReports.Vr(H("knuckles", 33), H("knuckles", 33)).Buttons); // the trigger is the mouse's
        Assert.Equal(-32767, PadReports.Vr(H("knuckles", -1), H("knuckles", -1, sx: -1)).LeftX);
        Assert.Equal(0, PadReports.Vr(null, H("vive_controller", -1, 1)).LeftX);
        Assert.Equal(32767, PadReports.Vr(null, H("vive_controller", 32, 0.9f)).LeftX);
        Assert.Equal(0x1000, PadReports.Vr(null, H("vive_controller", 32, 0.1f)).Buttons);
        Assert.Equal(PadKind.VrWand, PadReports.KindOf(H("vive_controller", 0)));
        Assert.Equal(0, PadReports.Vr(null, null).Buttons);
    }

    [Fact]
    public void The_controller_in_use_stays_until_another_is_picked_up()
    {
        var (a, b) = (new object(), new object());
        var p = new PadPick();
        static PadState? S(int x) => new PadState((ushort)x, 0, 0, 0, 0, 0);
        Assert.Equal(S(0), p.Read([(a, S(0)), (b, S(0))]));
        Assert.Equal(S(1), p.Read([(a, S(1)), (b, S(1))])); // the same controller, shown twice
        p.Read([(a, S(0)), (b, S(2))]);
        Assert.Equal(S(2), p.Read([(a, S(0)), (b, S(2))]));
        Assert.Same(b, p.Now);
        Assert.Equal(S(0), p.Read([(a, S(0)), (b, null)]));
        Assert.Same(a, p.Now);
        Assert.Null(p.Read([]));
    }

    [Fact]
    public void Letters_are_jumped_to_both_ways()
    {
        string[] l = ["7 Days", "Éa", "Elden", "Hades", "Half-Life", "Portal"];
        Assert.Equal([1, 3, 5, 5], new[] { 0, 2, 3, 5 }.Select(i => BigLetters.Jump(l, i, 1)));
        Assert.Equal([0, 0, 1, 3, 3], new[] { 0, 1, 2, 4, 5 }.Select(i => BigLetters.Jump(l, i, -1)));
        Assert.Equal("Options", PadCaps.Of(PadKind.PlayStation, "≡"));
        Assert.Null(PadCaps.Of(PadKind.Vr, "X"));
    }
}
