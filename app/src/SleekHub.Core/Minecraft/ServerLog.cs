using System.Globalization;
using System.Text.RegularExpressions;

namespace SleekHub.Core.Minecraft;

/// <summary>
/// The servers of Minecraft 1.7 to 1.18 write their log with a library that runs code from any line that asks for it, chat included (CVE-2021-44228).
/// Mojang's own answer is an argument or another log setup, and nobody should have to know that. It is done at every start, so it also covers servers made before.
/// </summary>
public static partial class ServerLog
{
    public const string FileName = "sleekhub-log.xml";
    // Lines with ${ are left out altogether, because old versions of the library do not know "nolookups".
    private const string Setup = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!-- Written by SleekHub at every start. It keeps chat lines from running code in old versions of Minecraft. -->
        <Configuration status="WARN">
          <Appenders>
            <Console name="SysOut" target="SYSTEM_OUT">
              <PatternLayout pattern="[%d{HH:mm:ss}] [%t/%level]: %msg{nolookups}%n"/>
            </Console>
            <RollingRandomAccessFile name="File" fileName="logs/latest.log" filePattern="logs/%d{yyyy-MM-dd}-%i.log.gz">
              <PatternLayout pattern="[%d{HH:mm:ss}] [%t/%level]: %msg{nolookups}%n"/>
              <Policies>
                <TimeBasedTriggeringPolicy/>
                <OnStartupTriggeringPolicy/>
              </Policies>
            </RollingRandomAccessFile>
          </Appenders>
          <Loggers>
            <Root level="info">
              <RegexFilter regex="(?s).*\$\{.*" useRawMsg="false" onMatch="DENY" onMismatch="NEUTRAL"/>
              <AppenderRef ref="SysOut"/>
              <AppenderRef ref="File"/>
            </Root>
          </Loggers>
        </Configuration>
        """;

    [GeneratedRegex(@"^(\d{1,3})\.(\d{1,3})(?:\.(\d{1,3}))?$")] private static partial Regex Release();
    [GeneratedRegex(@"^(\d\d)w\d\d")] private static partial Regex Snapshot();

    /// <summary>What a version needs: the argument, the other log setup, or both where it cannot be told.</summary>
    public static (bool Argument, bool Setup) Needs(string version)
    {
        static int N(Group g) => g.Success ? int.Parse(g.ValueSpan, CultureInfo.InvariantCulture) : 0;
        if (Snapshot().Match(version) is { Success: true } s) return N(s.Groups[1]) is >= 13 and <= 21 ? (true, true) : (false, false);
        if (Release().Match(version) is not { Success: true } m) return (true, true);
        return (N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3])) switch
        {
            ( > 1, _, _) or (1, > 18, _) or (1, 18, > 0) or (1, < 7, _) => (false, false),
            (1, 17 or 18, _) => (true, false),
            _ => (false, true),
        };
    }

    /// <summary>The arguments for Java. Writes the log setup into the server's folder if that is needed; without it the server must not start.</summary>
    public static IReadOnlyList<string> Protect(string dir, string version)
    {
        var (argument, setup) = Needs(version);
        var l = new List<string>();
        if (argument) l.Add("-Dlog4j2.formatMsgNoLookups=true");
        // The server runs in that folder, so the name is enough, whatever signs the path has.
        if (setup) { File.WriteAllText(Path.Combine(dir, FileName), Setup); l.Add("-Dlog4j.configurationFile=" + FileName); }
        return l;
    }
}
