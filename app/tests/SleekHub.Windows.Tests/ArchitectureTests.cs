using System.IO;
using System.Runtime.InteropServices;
using SleekHub.Platform;
using Xunit;
using Xunit.Abstractions;

// These tests change and measure the same PC, so they take turns.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SleekHub.Windows.Tests;

/// <summary>Parts that read Windows' own structures, which are laid out differently on 32-bit Windows.</summary>
public sealed class ArchitectureTests(ITestOutputHelper o)
{
    [Fact]
    public void Running_programs_are_read_correctly()
    {
        o.WriteLine($"{RuntimeInformation.ProcessArchitecture} program on {RuntimeInformation.OSArchitecture} {RuntimeInformation.OSDescription}");
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        var all = ProcessList.Read();
        var p = all.Single(x => x.Pid == me.Id);
        Assert.True(all.Count > 15);
        Assert.Equal(me.SessionId, p.SessionId);
        Assert.Equal(Path.GetFileName(Environment.ProcessPath), p.Name, true);
        Assert.InRange(p.Memory, 1UL << 20, 4UL << 30);
        Assert.InRange(DateTime.FromFileTime(p.CreateTime), me.StartTime.AddSeconds(-2), me.StartTime.AddSeconds(2));
        Assert.True(p.CpuTicks > 0 && p.IoBytes > 0);
        Assert.True(ProcessList.Parents()[me.Id] > 0);
        Assert.Equal(Environment.ProcessPath, ProcessList.ImagePath(me.Id), true);
    }

    [Fact]
    public void A_file_goes_to_the_Recycle_Bin_and_is_counted()
    {
        var before = Shell.RecycleBin();
        Assert.NotNull(before);
        var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $"sleekhub test {Guid.NewGuid():N}.txt");
        File.WriteAllText(f, new string('x', 5000));
        Shell.MoveToRecycleBin(f);
        Assert.False(File.Exists(f));
        var after = Shell.RecycleBin()!.Value;
        o.WriteLine($"{before} then {after}");
        Assert.Equal(before!.Value.Count + 1, after.Count);
        Assert.True(after.Bytes >= before.Value.Bytes + 5000);
    }
}
