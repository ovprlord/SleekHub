using SleekHub.Core.Games;
using SleekHub.Core.Input;
using SleekHub.Core.Minecraft;

namespace SleekHub.Core.Tests;

public class NewToolsTests
{
    private static readonly DateTime T = new(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Turning_off_at_a_time_warns_first_and_can_be_stopped()
    {
        var o = new OffTimer();
        Assert.Equal(OffStep.None, o.Tick(T, false));
        o.Start(OffWhen.Time, OffHow.Sleep, TimeSpan.FromMinutes(30), T);
        Assert.Equal(OffStep.None, o.Tick(T.AddMinutes(20), false));
        Assert.Equal(OffStep.Warn, o.Tick(T.AddMinutes(28.1), false));
        Assert.Equal(OffStep.None, o.Tick(T.AddMinutes(29), false));
        o.Later(TimeSpan.FromMinutes(30), T.AddMinutes(29));
        Assert.Equal(OffStep.None, o.Tick(T.AddMinutes(31), false));
        Assert.Equal(OffStep.Warn, o.Tick(T.AddMinutes(59), false));
        Assert.Equal(OffStep.Go, o.Tick(T.AddMinutes(60.1), false));
        Assert.False(o.On);
        o.Start(OffWhen.Time, OffHow.ShutDown, TimeSpan.FromMinutes(1), T);
        Assert.Equal(OffStep.Warn, o.Tick(T, false));
        o.Stop();
        Assert.Equal(OffStep.None, o.Tick(T.AddMinutes(2), false));
    }

    [Fact]
    public void A_pc_that_slept_past_the_time_stays_on()
    {
        var o = new OffTimer();
        o.Start(OffWhen.Time, OffHow.ShutDown, TimeSpan.FromMinutes(30), T);
        Assert.Equal(OffStep.None, o.Tick(T.AddHours(9), false));
        Assert.False(o.On);
    }

    [Fact]
    public void Never_turns_off_without_a_warning()
    {
        var o = new OffTimer();
        o.Start(OffWhen.Time, OffHow.ShutDown, TimeSpan.FromMinutes(30), T);
        Assert.Equal(OffStep.Warn, o.Tick(T.AddMinutes(31), false)); // the check itself came late
        Assert.Equal(OffStep.None, o.Tick(T.AddMinutes(31.5), false));
        Assert.Equal(OffStep.Go, o.Tick(T.AddMinutes(32.1), false));
    }

    [Fact]
    public void Waits_for_downloads_and_starts_over_when_another_begins()
    {
        var o = new OffTimer();
        o.Start(OffWhen.Downloads, OffHow.ShutDown, default, T);
        Assert.Equal(OffStep.None, o.Tick(T.AddHours(3), true));
        Assert.Equal(OffStep.None, o.Tick(T.AddHours(3).AddSeconds(30), false));
        Assert.Equal(OffStep.Warn, o.Tick(T.AddHours(3).AddSeconds(95), false));
        Assert.Equal(OffStep.None, o.Tick(T.AddHours(3).AddSeconds(120), true));
        Assert.Null(o.AtUtc);
        Assert.Equal(OffStep.None, o.Tick(T.AddHours(4), false));
        Assert.Equal(OffStep.Warn, o.Tick(T.AddHours(4).AddMinutes(1), false));
        Assert.Equal(OffStep.Go, o.Tick(T.AddHours(4).AddMinutes(3), false));
    }

    [Theory, InlineData(4, false), InlineData(6, false), InlineData(1026, true), InlineData(1030, true), InlineData(1542, true), InlineData(1048578, true)]
    public void Knows_when_steam_downloads(int flags, bool yes) =>
        Assert.Equal(yes, SteamUpdates.Downloading($"\"AppState\"\n{{\n\"appid\" \"440\"\n\"StateFlags\" \"{flags}\"\n}}"));

    [Fact]
    public void Converts_sensitivity()
    {
        AimGame G(string n) => Sensitivity.Games.First(g => g.Name == n);
        Assert.Equal(0.314, Sensitivity.Convert(G("Counter-Strike 2"), 1, 800, G("VALORANT"), 800), 3);
        Assert.Equal(3.33, Sensitivity.Convert(G("Counter-Strike 2"), 1, 800, G("Overwatch 2"), 800), 2);
        Assert.Equal(0.5, Sensitivity.Convert(G("Counter-Strike 2"), 1, 800, G("Apex Legends"), 1600), 3);
        Assert.Equal(51.95, Sensitivity.Turn(G("Counter-Strike 2"), 1, 800), 2);
        Assert.False(Sensitivity.Sensible(0, 800));
    }

    [Fact]
    public void Middle_time_ignores_one_slip()
    {
        Assert.Equal(210, Reaction.Middle([200, 900, 210, 205, 230]));
        Assert.Equal(0, Reaction.Middle([]));
    }

    [Fact]
    public void Does_minecraft_sums()
    {
        Assert.Equal(12, Sums.ToNether(100)); Assert.Equal(-13, Sums.ToNether(-100)); Assert.Equal(-800, Sums.ToOverworld(-100));
        Assert.Equal((1L, 1L, 5), Sums.Stacks(27 * 64 + 64 + 5, 64));
        Assert.Equal((0L, 3L, 2), Sums.Stacks(50, 16));
        Assert.Equal(352, Sums.Points(16)); Assert.Equal(394, Sums.Points(17)); Assert.Equal(1395, Sums.Points(30)); Assert.Equal(1507, Sums.Points(31)); Assert.Equal(1628, Sums.Points(32)); Assert.Equal(30970, Sums.Points(100));
        Assert.Equal(8, Sums.Fuel(64, 8)); Assert.Equal(9, Sums.Fuel(65, 8));
        Assert.Equal([9, 34, 83, 164], Enumerable.Range(1, 4).Select(Sums.Beacon));
    }

    [Fact]
    public void Splits_teams_fairly()
    {
        var n = Teams.Names("Ana, Ben\nCem;ana\n\n Dee ");
        Assert.Equal(["Ana", "Ben", "Cem", "ana 2", "Dee"], n);
        Assert.Equal([3, 2], Teams.Split(n, 2).Select(t => t.Count));
        Assert.Equal(5, Teams.Split(n, 9).Count);
        Assert.Equal(n.Order(), Teams.Mix(n, new Random(1)).Order());
    }

    [Fact]
    public void A_bracket_gives_free_places_and_can_be_corrected()
    {
        var b = new Bracket(["A", "B", "C", "D", "E"]);
        Assert.Equal([4, 2, 1], b.Rounds.Select(r => r.Count));
        Assert.Equal(3, b.Rounds[0].Count(m => m.Free));
        Assert.Equal(["A", "B", "C", "D", "E"], b.Rounds[0].SelectMany(m => new[] { m.A, m.B }).OfType<string>().Order());
        Assert.False(b.CanWin(0, 0, true));
        b.Win(0, 3, false); b.Win(1, 0, true); b.Win(1, 1, false);
        Assert.Equal(("A", "E"), (b.Rounds[2][0].A, b.Rounds[2][0].B));
        b.Win(2, 0, false);
        Assert.Equal("E", b.Champion);
        b.Win(0, 3, true); // it was D after all
        Assert.Null(b.Champion);
        Assert.Equal("D", b.Rounds[1][1].B);
        Assert.Null(b.Rounds[1][1].Winner); Assert.Null(b.Rounds[2][0].B);
        for (var n = 2; n < 20; n++) { var t = new Bracket([.. Enumerable.Range(0, n).Select(i => $"P{i}")]); for (var r = 0; r < t.Rounds.Count; r++) for (var m = 0; m < t.Rounds[r].Count; m++) if (t.CanWin(r, m, true)) t.Win(r, m, true); Assert.NotNull(t.Champion); }
    }
}
