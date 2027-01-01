using System.Text;
using System.Text.RegularExpressions;
using SleekHub.Core.Text;

namespace SleekHub.Core.Minecraft;

[Flags]
public enum SettingPart { None = 0, Keys = 1, Mouse = 2, Sound = 4, Picture = 8, Chat = 16, Servers = 32, All = 63 }
/// <param name="Lines">New lines of options.txt by their name.</param>
/// <param name="Servers">Servers to add at the end of the list.</param>
public sealed record SettingPlan(string GameDir, IReadOnlyDictionary<string, string> Lines, IReadOnlyList<Dictionary<string, object?>> Servers)
{
    public int Count => Lines.Count + Servers.Count;
}
/// <summary>What the settings of an installation were at some moment.</summary>
public sealed record SettingsThen(IReadOnlyDictionary<string, string> Lines, IReadOnlySet<string> Servers);
/// <summary>The files as they were, to put them back.</summary>
public sealed record SettingUndo(string GameDir, string? Options, string? Servers);

/// <summary>
/// Carries settings from one Minecraft installation to others. Every version and every mod writes its own options.txt, so the file is never
/// copied: only settings the other installation has as well take the new value, and everything else in it stays as it is.
/// </summary>
public sealed partial class SameSettings(string backups)
{
    private const long MaxFile = 4 << 20;

    [GeneratedRegex(@"^(invertYMouse|invertMouseX|invertMouseY|mouseSensitivity|mouseWheelSensitivity|discrete_mouse_scroll|rawMouseInput|touchscreen|toggleCrouch|toggleSprint|toggleAttack|toggleUse|sprintWindow|autoJump|operatorItemsTab|allowCursorChanges|reducedDebugInfo)$")] private static partial Regex MouseKeys();
    [GeneratedRegex(@"^(soundCategory_.+|soundDevice|directionalAudio|showSubtitles|musicToast|musicFrequency|narrator|narratorHotkey|showNowPlayingToast|music|sound)$")] private static partial Regex SoundKeys();
    [GeneratedRegex(@"^(fov|fovEffectScale|screenEffectScale|darknessEffectScale|glintSpeed|glintStrength|damageTiltStrength|bobView|gamma|guiScale|renderDistance|simulationDistance|entityDistanceScaling|maxFps|enableVsync|graphicsMode|graphicsPreset|ao|particles|mipmapLevels|biomeBlendRadius|entityShadows|renderClouds|cloudRange|fullscreen|attackIndicator|highContrast|highContrastBlockOutline|hideLightningFlash|hideLightningFlashes|hideSplashTexts|darkMojangStudiosBackground|menuBackgroundBlurriness|prioritizeChunkUpdates|inactivityFpsLimit|cutoutLeaves|vignette|weatherRadius|improvedTransparency|chunkSectionFadeInTime|textureFiltering|maxAnisotropyBit)$")] private static partial Regex PictureKeys();
    [GeneratedRegex(@"^(lang|forceUnicodeFont|japaneseGlyphVariants|mainHand|chat.+|autoSuggestions|backgroundForChatOnly|textBackgroundOpacity|notificationDisplayTime|onboardAccessibility|realmsNotifications|modelPart_.+|saveChatDrafts)$")] private static partial Regex ChatKeys();

    public static SettingPart PartOf(string name) => name.StartsWith("key_", StringComparison.Ordinal) ? SettingPart.Keys : MouseKeys().IsMatch(name) ? SettingPart.Mouse : SoundKeys().IsMatch(name) ? SettingPart.Sound : PictureKeys().IsMatch(name) ? SettingPart.Picture : ChatKeys().IsMatch(name) ? SettingPart.Chat : SettingPart.None;

    private static (string Name, string Value)? Split(string line)
    {
        line = line.TrimEnd('\r');
        if (line.Length == 0) return null;
        if (line.StartsWith("key_", StringComparison.Ordinal))
            // The name of a key can hold colons itself.
            return GameKeys.Parse(line) is { } k ? ("key_" + k.Id, line["key_".Length..][(k.Id.Length + 1)..].Trim()) : null;
        var at = line.IndexOf(':');
        return at <= 0 ? null : (line[..at], line[(at + 1)..]);
    }
    /// <summary>The settings in options.txt by their name. Empty when there is no such file.</summary>
    public static IReadOnlyDictionary<string, string> Read(string gameDir) => Options(gameDir);
    private static Dictionary<string, string> Options(string gameDir)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        var f = GameKeys.OptionsOf(gameDir);
        try { if (!File.Exists(f) || new FileInfo(f).Length > MaxFile) return d; } catch (Exception e) when (SafeIo.IsExpected(e)) { return d; }
        foreach (var l in (SafeIo.ReadText(f) ?? "").Split('\n')) if (Split(l) is var (n, v)) d.TryAdd(n, v);
        return d;
    }

    /// <summary>Whether an installation was played at least once, so that it has settings to change.</summary>
    public static bool HasSettings(string gameDir) => File.Exists(GameKeys.OptionsOf(gameDir));

    // Versions write some values in another way: a number here, a word there. Such a value would be thrown away by the game, or worse.
    private static bool Fits(string name, string from, string to, bool forge)
    {
        if (from == to) return false;
        if (name.StartsWith("key_", StringComparison.Ordinal))
        {
            var number = int.TryParse(from.Split(':')[0], out _);
            if (number != int.TryParse(to.Split(':')[0], out _)) return false;
            return forge || !from.Contains(':') || from.EndsWith(":NONE", StringComparison.Ordinal); // only Forge and NeoForge know "with Ctrl"
        }
        return Kind(from) == Kind(to);
        static int Kind(string v) => v is "true" or "false" ? 1 : double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _) ? v.Contains('.') ? 2 : 3 : v.StartsWith('"') ? 4 : 5;
    }

    /// <summary>The settings as they are now, to see later what was changed while playing. Null for an installation that was never played.</summary>
    public static SettingsThen? Look(string gameDir) => HasSettings(gameDir) ? new(Options(gameDir), (Servers(gameDir) ?? []).Select(Address).ToHashSet(StringComparer.OrdinalIgnoreCase)) : null;

    /// <param name="since">Only carry what is different from then.</param>
    public static SettingPlan Plan(MinecraftTargetDir from, MinecraftTargetDir to, SettingPart parts, SettingsThen? since = null)
    {
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Path.GetFullPath(from.GameDir).Equals(Path.GetFullPath(to.GameDir), StringComparison.OrdinalIgnoreCase)) return new(to.GameDir, lines, []);
        var (mine, theirs) = (Options(from.GameDir), Options(to.GameDir));
        foreach (var (n, v) in mine)
        {
            if ((PartOf(n) & parts) == 0 || !theirs.TryGetValue(n, out var now) || since?.Lines.GetValueOrDefault(n) == v) continue;
            // 0.5 and 1 are both numbers with a comma somewhere else, but only where the game writes them so.
            if (!Fits(n, v, now, to.Loader is "Forge" or "NeoForge")) continue;
            lines[n] = n.StartsWith("key_", StringComparison.Ordinal) && to.Loader is not ("Forge" or "NeoForge") && v.EndsWith(":NONE", StringComparison.Ordinal) ? v[..^5] : v;
            if (lines[n] == now) lines.Remove(n);
        }
        var servers = new List<Dictionary<string, object?>>();
        if ((parts & SettingPart.Servers) != 0 && Servers(from.GameDir) is { Count: > 0 } have && Servers(to.GameDir) is { } there)
        {
            var known = there.Select(Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
            servers.AddRange(have.Where(s => s.GetValueOrDefault("hidden") is not (sbyte and not 0) && Address(s) is { Length: > 0 } a && PrismService.IsValidServer(a) && since?.Servers.Contains(a) != true && known.Add(a)));
        }
        return new(to.GameDir, lines, servers);
    }
    private static string Address(Dictionary<string, object?> s) => (s.GetValueOrDefault("ip") as string ?? "").Trim();
    /// <returns>Null when there is a list that cannot be read, so that it is left alone.</returns>
    private static List<Dictionary<string, object?>>? Servers(string gameDir)
    {
        var f = Path.Combine(gameDir, "servers.dat");
        if (!File.Exists(f)) return [];
        return Nbt.ReadFile(f) is not { } root ? null : root.GetValueOrDefault("servers") is List<object?> l ? [.. l.OfType<Dictionary<string, object?>>()] : [];
    }

    /// <summary>Writes the changes. The files as they were stay in SleekHub's folder until the next time.</summary>
    public SettingUndo Apply(SettingPlan p)
    {
        var dir = Path.Combine(backups, Convert.ToHexString(global::System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(p.GameDir).ToUpperInvariant())))[..16]);
        Directory.CreateDirectory(dir);
        string? Keep(string name)
        {
            var f = Path.Combine(p.GameDir, name);
            if (!File.Exists(f)) return null;
            var to = Path.Combine(dir, name);
            File.Copy(f, to, true);
            return to;
        }
        var undo = new SettingUndo(p.GameDir, p.Lines.Count > 0 ? Keep("options.txt") : null, p.Servers.Count > 0 ? Keep("servers.dat") : null);
        if (p.Lines.Count > 0) SetLines(p.GameDir, p.Lines);
        if (p.Servers.Count > 0)
        {
            var f = Path.Combine(p.GameDir, "servers.dat");
            var root = File.Exists(f) ? Nbt.ReadFile(f) ?? throw new InvalidDataException("The server list cannot be read.") : [];
            var l = root.GetValueOrDefault("servers") as List<object?> ?? [];
            l.AddRange(p.Servers);
            root["servers"] = l;
            Write(f, t => File.WriteAllBytes(t, Nbt.Write(root)));
        }
        return undo;
    }
    /// <summary>Changes single settings that are in options.txt already. Every other line stays as it is.</summary>
    public static void SetLines(string gameDir, IReadOnlyDictionary<string, string> lines)
    {
        var f = GameKeys.OptionsOf(gameDir);
        var left = new Dictionary<string, string>(lines, StringComparer.Ordinal);
        var all = File.ReadAllText(f).Split('\n');
        for (var i = 0; i < all.Length; i++)
            if (Split(all[i]) is var (n, _) && left.Remove(n, out var v)) all[i] = $"{n}:{v}" + (all[i].EndsWith('\r') ? "\r" : "");
        Write(f, t => File.WriteAllText(t, string.Join('\n', all), new UTF8Encoding(false)));
    }
    public static void PutBack(SettingUndo u)
    {
        if (u.Options is { } o && File.Exists(o)) Write(GameKeys.OptionsOf(u.GameDir), t => File.Copy(o, t, true));
        if (u.Servers is { } s && File.Exists(s)) Write(Path.Combine(u.GameDir, "servers.dat"), t => File.Copy(s, t, true));
    }
    /// <summary>Nothing half written: the finished file takes the place of the old one.</summary>
    private static void Write(string file, Action<string> make)
    {
        var tmp = file + ".sleekhub-part";
        try { make(tmp); File.Move(tmp, file, true); }
        catch { try { File.Delete(tmp); } catch (Exception e) when (SafeIo.IsExpected(e)) { } throw; }
    }
}
public sealed record MinecraftTargetDir(string GameDir, string? Loader);
