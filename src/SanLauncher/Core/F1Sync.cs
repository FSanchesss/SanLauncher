using System.IO;
using System.Text.Json;

namespace SanLauncher.Core;

/// <summary>
/// Keeps an installation and VIctory-NVIDIA's F1 menu file (%LOCALAPPDATA%\victory\victory-settings.txt)
/// the same: before a start the installation is written into the file (so the game starts with it and
/// F1 shows it), after the game closes what was changed in F1 is read back into the installation.
/// The file: "NAME=value" lines, applied over the play settings at every start; an empty value unsets.
/// </summary>
public static class F1Sync
{
    public static string FilePath => Path.Combine(Paths.VictoryHome, "victory-settings.txt");

    const string Header = "# Saved by the F1 menu; applied over the play settings at every start (an empty value: unset).";

    // Keys the installation keeps in its own fields.
    const string Console = "VICTORY_MENU_CONSOLE", Res = "VICTORY_MENU_RES", Dlss = "VICTORY_MENU_DLSS",
        SRes = "VICTORY_MENU_S_RES", FrameGen = "VICTORY_MENU_FRAMEGEN", FgType = "VICTORY_MENU_FG_TYPE", Fps = "VICTORY_MENU_FPS",
        Mfg = "VICTORY_MFG_UNLOCKER";

    static readonly Dictionary<string, string> SHeight = new() { ["quality"] = "720", ["balanced"] = "626", ["performance"] = "540", ["ultraperformance"] = "360" };

    static HashSet<string>? _items;

    /// <summary>The F1 menu's switches (ui/f1items.json, built from VIctory's menu table).</summary>
    public static HashSet<string> Items
    {
        get
        {
            if (_items != null) return _items;
            var set = new HashSet<string>();
            try
            {
                using var s = typeof(F1Sync).Assembly.GetManifestResourceStream("ui/f1items.json");
                if (s != null)
                    foreach (var e in JsonDocument.Parse(s).RootElement.EnumerateArray())
                        set.Add(e.GetProperty("var").GetString() ?? "");
            }
            catch { }
            return _items = set;
        }
    }

    /// <summary>The file's lines as an ordered list of (name, value); the header and comments left out.</summary>
    public static List<KeyValuePair<string, string>> Read()
    {
        var list = new List<KeyValuePair<string, string>>();
        try
        {
            if (!File.Exists(FilePath)) return list;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                if (line.StartsWith('#')) continue;
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                var name = line[..i].Trim();
                list.RemoveAll(kv => kv.Key == name);
                list.Add(new(name, line[(i + 1)..].Trim()));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Writes the installation into the file. F1 switches it does not set are taken out (their play default applies).</summary>
    public static void Write(Profile p)
    {
        var current = Read();
        var keep = current.Where(kv => !Items.Contains(kv.Key) && kv.Key is not (Console or Res or Dlss or SRes or FrameGen or FgType or Fps or Mfg)).ToList();
        var lines = new List<string> { Header };
        lines.Add($"{Console}={(p.Console == "series-x" ? "series-x" : "series-s")}");
        lines.Add($"{Res}={p.Resolution}");
        lines.Add($"{Dlss}={p.Dlss}");
        if (p.Console != "series-x" && SHeight.TryGetValue(p.Dlss, out var h)) lines.Add($"{SRes}={h}");
        lines.Add($"{FrameGen}={(p.FrameGen ? Math.Clamp(p.FrameGenX, 2, 6) : 0)}");
        lines.Add($"{FgType}={(p.FgType is "dlss" or "fsr" or "fsr4" ? p.FgType : "auto")}");
        lines.Add($"{Fps}={Math.Clamp(p.Fps, 1, 1000)}");
        // A third-party mod SanLauncher never loads (it is also passed as VICTORY_MFG_UNLOCKER=0).
        lines.Add($"{Mfg}=");
        var f1 = new Dictionary<string, string>(p.F1 ?? new());
        // Controller prompts by default: the game sees the pad only (no keyboard or mouse device).
        if (!f1.ContainsKey("VICTORY_CONTROLS")) f1["VICTORY_CONTROLS"] = "gamepad";
        foreach (var (k, v) in f1) if (Items.Contains(k) && k != Mfg && !k.StartsWith("VICTORY_MENU_")) lines.Add($"{k}={v}");
        foreach (var (k, v) in keep) lines.Add($"{k}={v}");
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllLines(FilePath, lines);
    }

    /// <summary>Reads what F1 changed back into the installation. True when anything changed.</summary>
    public static bool ReadBack(Profile p)
    {
        var f = Read();
        if (f.Count == 0) return false;
        var before = JsonSerializer.Serialize(p);
        string? Get(string k) => f.FirstOrDefault(kv => kv.Key == k).Value;
        if (Get(Console) is "series-s" or "series-x") p.Console = Get(Console)!;
        if (Get(Res) is "1440" or "1080to1440" or "4k") p.Resolution = Get(Res)!;
        if (Get(Dlss) is "off" or "dlaa" or "quality" or "balanced" or "performance" or "ultraperformance") p.Dlss = Get(Dlss)!;
        if (int.TryParse(Get(FrameGen), out var fg)) { p.FrameGen = fg >= 1; if (fg >= 2) p.FrameGenX = Math.Min(fg, 6); }
        if (Get(FgType) is "auto" or "dlss" or "fsr" or "fsr4") p.FgType = Get(FgType)!;
        if (int.TryParse(Get(Fps), out var fps) && fps is >= 1 and <= 1000) p.Fps = fps;
        p.F1 = f.Where(kv => Items.Contains(kv.Key) && !kv.Key.StartsWith("VICTORY_MENU_") && kv.Key != Mfg)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
        return JsonSerializer.Serialize(p) != before;
    }
}
