using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>One option of larp's settings.ini (ui/larpitems.json, made from the comments larp writes there).</summary>
public sealed record LarpItem(string Key, string Section, string Label, string About, bool Restart, string[] Values);

/// <summary>
/// An installation's larp options in larp's own file, &lt;data&gt;\7952987A\settings.ini: written before
/// a start (so the game and its F10 menu start with them) and read back after it (so what was changed
/// in F10 becomes the installation's). Only the value of each "key = value" line changes; larp's
/// comments stay as they are.
/// </summary>
public static partial class LarpSync
{
    static readonly Dictionary<string, List<LarpItem>> ByKind = new();

    /// <summary>The options a runtime's settings.ini lists: ui/larpitems.json or ui/vodkaitems.json.</summary>
    public static List<LarpItem> ItemsOf(string kindId)
    {
        var file = kindId == "vodka" ? "vodkaitems.json" : "larpitems.json";
        lock (ByKind)
        {
            if (!ByKind.TryGetValue(file, out var list)) ByKind[file] = list = Load(file);
            return list;
        }
    }

    static string KindId(Settings s) => Runtime.ForExe(s.VictoryExe, s.Runtime).OptionsId;
    static List<LarpItem> Items(Settings s) => ItemsOf(KindId(s));

    /// <summary>The installation's options for the selected runtime (larp and VODKA keep theirs apart).</summary>
    public static Dictionary<string, string>? Get(Settings s, Profile p) => KindId(s) == "vodka" ? p.Vodka : p.Larp;
    static void Set(Settings s, Profile p, Dictionary<string, string> v) { if (KindId(s) == "vodka") p.Vodka = v; else p.Larp = v; }

    static List<LarpItem> Load(string file)
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(file, StringComparison.OrdinalIgnoreCase));
            if (name == null) return new();
            using var s = asm.GetManifestResourceStream(name)!;
            return JsonSerializer.Deserialize<List<LarpItem>>(s, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
        }
        catch { return new(); }
    }

    public static bool Known(string kindId, string key, string value) =>
        ItemsOf(kindId).FirstOrDefault(i => i.Key == key) is { } it && it.Values.Contains(value);

    public static string FilePath(Settings s) => Path.Combine(Paths.DataDir(s), Paths.TitleId, "settings.ini");

    [GeneratedRegex(@"^\s*([a-z0-9_]+)\s*=\s*(.*?)\s*$")]
    private static partial Regex Line();

    /// <summary>The "key = value" lines of the file now (values other than "default").</summary>
    public static Dictionary<string, string> Read(Settings s)
    {
        var d = new Dictionary<string, string>();
        var f = FilePath(s);
        if (!File.Exists(f)) return d;
        foreach (var l in File.ReadAllLines(f))
        {
            var m = Line().Match(l);
            if (!m.Success) continue;
            var (k, v) = (m.Groups[1].Value, m.Groups[2].Value);
            if (v != "default" && Known(KindId(s), k, v)) d[k] = v;
        }
        return d;
    }

    /// <summary>Writes the installation's options into larp's file; every other option goes back to "default".</summary>
    public static void Write(Settings s, Profile p)
    {
        var want = Get(s, p) ?? new();
        var items = Items(s);
        var f = FilePath(s);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        var lines = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>();
        var seen = new HashSet<string>();
        for (int i = 0; i < lines.Count; i++)
        {
            var m = Line().Match(lines[i]);
            if (!m.Success || items.All(it => it.Key != m.Groups[1].Value)) continue;
            var k = m.Groups[1].Value;
            seen.Add(k);
            lines[i] = $"{k} = {(want.TryGetValue(k, out var v) ? v : "default")}";
        }
        // A file larp has not written yet (or an option it did not list): under the option's section.
        foreach (var it in items.Where(it => !seen.Contains(it.Key) && want.ContainsKey(it.Key)))
        {
            var header = lines.FindIndex(l => l.Trim() == $"[{it.Section}]");
            if (header < 0) { lines.Add($"[{it.Section}]"); header = lines.Count - 1; }
            var end = lines.FindIndex(header + 1, l => l.TrimStart().StartsWith('['));
            lines.Insert(end < 0 ? lines.Count : end, $"{it.Key} = {want[it.Key]}");
        }
        File.WriteAllLines(f, lines, new UTF8Encoding(false));
    }

    /// <summary>What larp's file holds becomes the installation's options; true when they changed.</summary>
    public static bool ReadBack(Settings s, Profile p)
    {
        var now = Read(s);
        var old = Get(s, p);
        var before = old ?? new();
        var changed = old == null || now.Count != before.Count || now.Any(kv => !before.TryGetValue(kv.Key, out var v) || v != kv.Value);
        Set(s, p, now);
        return changed;
    }
}
