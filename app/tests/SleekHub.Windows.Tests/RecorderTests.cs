using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SleekHub.Core;
using SleekHub.Core.Recording;
using SleekHub.Platform;
using SleekHub.Platform.Recording;
using Xunit.Abstractions;

namespace SleekHub.Windows.Tests;

public sealed class RecorderTests(ITestOutputHelper o) : IDisposable
{
    private const long Sec = TimeSpan.TicksPerSecond;
    private readonly string _dir = Directory.CreateTempSubdirectory("sleekhub-rec-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class Log(ITestOutputHelper o) : IAppLog
    {
        public void Info(string m) => o.WriteLine(m);
        public void Error(string m, Exception? e = null) => o.WriteLine($"{m}: {e}");
    }

    private static void WithWindow(Action<nint, Action<double, double>> use)
    {
        nint h = 0; Window? w = null; Exception? bad = null;
        var ready = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            var ball = new System.Windows.Shapes.Ellipse { Width = 120, Height = 120, Fill = Brushes.Orange };
            var c = new Canvas { Background = new LinearGradientBrush(Colors.Navy, Colors.Teal, 45), Children = { ball } };
            w = new Window { Width = 1000, Height = 640, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = 5, Top = 5, Content = c, Topmost = true };
            w.Loaded += (_, _) => { h = new WindowInteropHelper(w).Handle; ball.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(0, 850, TimeSpan.FromSeconds(1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }); ready.Set(); };
            w.Show();
            Dispatcher.Run();
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(ready.Wait(20000));
        try { Thread.Sleep(500); use(h, (a, b) => w!.Dispatcher.Invoke(() => (w.Width, w.Height) = (a, b))); } catch (Exception e) { bad = e; }
        w!.Dispatcher.InvokeShutdown();
        t.Join();
        if (bad is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(bad).Throw();
    }

    [Theory, InlineData(0, false), InlineData(1, false), InlineData(0, true)]
    public void A_window_is_recorded_and_saved(int way, bool disk)
    {
        if (!Recorder.Possible) { o.WriteLine("SKIPPED: this Windows cannot capture windows"); return; }
        WithWindow((h, size) =>
        {
            var folder = disk ? Path.Combine(_dir, "parts") : null;
            using var r = new Recorder(h, false, new(TimeSpan.FromSeconds(5), 480, 60, 8, true, true, [], folder), new Log(o), null, way);
            Thread.Sleep(9000);
            o.WriteLine($"way {way}: held {r.Held.TotalSeconds:0.0} s, {r.Bytes / 1e6:0.0} MB, dropped {r.Dropped}, card {r.OnGraphicsCard}, mic {r.HasMicrophone}, sounds [{string.Join(", ", r.Sounds)}], problem {r.Problem}");
            Assert.Null(r.Problem);
            Assert.InRange(r.Held.TotalSeconds, 4.5, 5.1);
            var file = Path.Combine(_dir, "clip.mp4");
            var t = System.Diagnostics.Stopwatch.StartNew();
            r.Save(file, TimeSpan.FromSeconds(5));
            var i = VideoTool.InfoAsync(file).GetAwaiter().GetResult();
            o.WriteLine($"saved in {t.ElapsedMilliseconds} ms, {new FileInfo(file).Length / 1e6:0.0} MB: {i}");
            Assert.InRange(i.Length.TotalSeconds, 4.9, 7.5);
            Assert.Equal(480u, i.Height);
            // Two sounds beside a real picture, then one of them switched off, and cut: what is left is what was chosen.
            var from = SoundSource.Now() + Sec / 10;
            for (var n = 0; n < 30; n++) { r.Pretend(90, "Rally", from + n * Sec / 10, Click(4800, 0, 4800, 1000)); if (n >= 10) r.Pretend(91, "Friend", from + n * Sec / 10, Click(4800, 0, 4800, 300)); }
            Thread.Sleep(3500);
            var two = Path.Combine(_dir, "sounds.mp4");
            r.Save(two, TimeSpan.FromSeconds(4));
            Assert.Equal(["Rally", "Friend"], ClipFile.Sounds(two).Select(x => x.Name));
            Assert.True(VideoTool.InfoAsync(two).GetAwaiter().GetResult().HasSound);
            ClipFile.Remix(two, two + ".new", [0, 1], false);
            File.Move(two + ".new", two, true);
            var cut = Path.Combine(_dir, "sounds cut.mp4");
            VideoTool.WriteAsync(two, cut, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(4), null, null, default).GetAwaiter().GetResult();
            var heard = All(cut);
            var loud = Enumerable.Range(0, heard.Length / 4800).Count(k => heard.AsSpan(k * 4800, 4800).ContainsAnyExceptInRange((short)-6000, (short)6000)) * 0.05;
            o.WriteLine($"heard after the cut: {loud:0.0} s");
            Assert.InRange(loud, 1, 2.4); // the friend's two seconds, not the game's three
            // Another size starts anew and still gives a good file.
            size(800, 700);
            Thread.Sleep(6000);
            r.Save(file, TimeSpan.FromSeconds(3));
            i = VideoTool.InfoAsync(file).GetAwaiter().GetResult();
            o.WriteLine($"after a new size: {i}");
            Assert.Equal((548u, 480u), (i.Width, i.Height));
            // Cutting and shrinking has to work with it like with any other video.
            var small = Path.Combine(_dir, "small.mp4");
            VideoTool.WriteAsync(file, small, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), new(600_000, 96_000, 360), null, default).GetAwaiter().GetResult();
            Assert.InRange(VideoTool.InfoAsync(small).GetAwaiter().GetResult().Length.TotalSeconds, 1.7, 2.4);
        });
    }

    private static byte[] Click(int frames, int at, int length, double hz) { var s = new short[frames * 2]; for (var i = at; i < at + length && i < frames; i++) s[i * 2] = s[i * 2 + 1] = (short)(20000 * Math.Sin((i - at) * hz * 2 * Math.PI / 48000)); return MemoryMarshal.AsBytes<short>(s).ToArray(); }
    private static int Begin(ReadOnlySpan<short> s, int threshold = 6000) { for (var i = 0; i < s.Length; i++) if (Math.Abs((int)s[i]) > threshold) return i / 2; return -1; }
    private static short[] All(string file, uint stream = 0xFFFFFFFD) { using var r = new ClipFile.Reader(file, stream); var b = new short[48000 * 2 * 4]; r.Read(b); return b; }

    [Fact]
    public void Sounds_stay_apart_and_can_be_mixed_again()
    {
        using var b = new ClipBuffer(TimeSpan.FromSeconds(60));
        // A picture that is only there to have one; no player looks at it here.
        byte[] key = [0, 0, 0, 1, 0x67, 0x42, 0xC0, 0x1E, 0xDA, 0, 0, 0, 1, 0x68, 0xCE, 0x3C, 0x80, 0, 0, 0, 1, 0x65, 0x88, 0x84, 1, 2, 3];
        var (sps, pps) = Mp4.Heads(key, key.Length)!.Value;
        for (var i = 0; i <= 90; i++) b.Add(0, i * Sec / 30, i % 30 == 0, key);
        for (var i = 0; i < 30; i++)
        {
            b.Add(1, i * Sec / 10, true, Click(4800, i == 10 ? 0 : 4800, 4800, 440)); // the microphone, for a tenth of a second after one second
            b.Add(2, i * Sec / 10, true, Click(4800, i == 20 ? 0 : 4800, 4800, 1000)); // the game, after two
        }
        var file = Path.Combine(_dir, "two.mp4");
        using (var cut = b.Take(TimeSpan.FromSeconds(60))!) ClipFile.Save(file, cut, new(640, 360, sps, pps), new Dictionary<int, (string, string?)> { [1] = ("Microphone", null), [2] = ("Rally", "rally.exe") });
        Assert.Equal(["Microphone", "Rally"], ClipFile.Sounds(file).Select(s => s.Name));
        void Say(string what, string f)
        {
            var t = new List<string>();
            for (uint k = 0; k < 5; k++) try { t.Add(Begin(All(f, k)).ToString()); } catch (Exception) { t.Add("-"); }
            o.WriteLine($"ORDER {what}: {ClipFile.Reader.Chosen(f)} / {string.Join(" ", t)}");
        }
        Say("as it is", file);
        using (var f = File.OpenRead(file))
        {
            var t = Mp4.Read(f)!.Tracks;
            Mp4Track With(Mp4Track x, long lead = 0, ushort group = 0, bool? on = null) => new() { Video = x.Video, Name = x.Name, On = on ?? x.On, Scale = x.Scale, Width = x.Width, Height = x.Height, Format = x.Format, LastLength = x.LastLength, Samples = x.Samples, Load = x.Load, Lead = lead, Group = group };
            void Try(string what, IEnumerable<Mp4Track> l) { var p = Path.Combine(_dir, "try.mp4"); try { using (var w = File.Create(p)) Mp4.Write(w, [.. l], []); Say(what, p); } catch (Exception e) { o.WriteLine($"ORDER {what}: {e.Message}"); } }
            Try("lead 1024 on all sounds", t.Select(x => With(x, x.Video ? 0 : 1024)));
            Try("lead 1 on all sounds", t.Select(x => With(x, x.Video ? 0 : 1)));
            Try("lead 1 on the mix", t.Select((x, i) => With(x, i == 1 ? 1 : 0)));
            Try("group 1", t.Select(x => With(x, 0, (ushort)(x.Video ? 0 : 1))));
            Try("group 1, video 2", t.Select(x => With(x, 0, (ushort)(x.Video ? 2 : 1))));
            Try("group 1, lead 1024", t.Select(x => With(x, x.Video ? 0 : 1024, (ushort)(x.Video ? 0 : 1))));
            Try("all on", t.Select(x => With(x, 0, 0, true)));
            Try("sounds backwards", [t[0], .. t.Skip(1).Reverse()]);
            Try("sounds backwards, group", [With(t[0]), .. t.Skip(1).Reverse().Select(x => With(x, 0, 1))]);
            Try("mix before the video", [t[1], t[0], .. t.Skip(2)]);
        }
        var both = All(file);
        var without = Path.Combine(_dir, "without.mp4");
        ClipFile.Remix(file, without, [0, 1], false);
        var mix = All(without);
        o.WriteLine($"both begin {Begin(both)}, without microphone {Begin(mix)}");
        Assert.InRange(Begin(both), 47900, 48100);
        Assert.InRange(Begin(mix), 95900, 96100);
        Assert.Equal([0.0, 1.0], ClipFile.Sounds(without).Select(s => s.Level));
        // Nothing is lost: switched on again it is there again, and in its place.
        ClipFile.Remix(without, without, [1, 1], false);
        Assert.InRange(Begin(All(without)) - Begin(both), -200, 200);
        var share = Path.Combine(_dir, "share.mp4");
        ClipFile.Remix(without, share, [0, 1], true);
        Assert.Empty(ClipFile.Sounds(share));
        Assert.InRange(Begin(All(share)), 95900, 96100);
        Assert.InRange(new FileInfo(share).Length, 1000, new FileInfo(without).Length * 2 / 3);
    }

    [Fact]
    public void The_sound_of_one_program_can_be_asked_for()
    {
        using var s = SoundSource.Of(Environment.ProcessId);
        o.WriteLine($"PROGRAM SOUND {(s is null ? "not possible here" : "opened")}, microphone {(SoundSource.Microphone() is { } m ? "there" : "none")}, programs in the mixer {Volumes.Apps().Count}");
        if (s is null) return;
        using var b = new ClipBuffer(TimeSpan.FromSeconds(5));
        Thread.Sleep(300);
        Assert.True(s.Drain(2, b));
    }
}
