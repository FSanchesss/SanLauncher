using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SanLauncher.Core;

/// <summary>One way to start the game (like a Minecraft "installation").</summary>
public sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Series S";
    /// <summary>"series-s" or "series-x".</summary>
    public string Console { get; set; } = "series-s";
    /// <summary>Series X only: "1440", "1080to1440" or "4k".</summary>
    public string Resolution { get; set; } = "1440";
    /// <summary>"off", "dlaa", "quality", "balanced" or "performance".</summary>
    public string Dlss { get; set; } = "off";
    public int Fps { get; set; } = 1000;
    /// <summary>
    /// Frame generation (DLSS FG on RTX 40+, else AMD FSR 3). Off by default: with FSR 3's files
    /// present, VIctory-NVIDIA's start crashed the title at "Game Init" on an RTX 3070 Ti (2026-11-28).
    /// </summary>
    public bool FrameGen { get; set; }
    /// <summary>"auto", "dlss", "fsr" or "fsr4" (experimental).</summary>
    public string FgType { get; set; } = "auto";
    /// <summary>Frames shown for each one rendered when frame generation is on (2 to 6).</summary>
    public int FrameGenX { get; set; } = 2;
    /// <summary>
    /// The F1 menu's other switches for this installation (ray tracing, light, reflections, full screen,
    /// controls...): name → value, "" meaning off/unset; a switch not listed keeps VIctory's default.
    /// Null until first filled (then it is taken from what F1 already saved).
    /// </summary>
    public Dictionary<string, string>? F1 { get; set; }
    /// <summary>Extra VIctory switches, NAME=VALUE per line.</summary>
    public string Extra { get; set; } = "";
    /// <summary>
    /// larp: the options of its settings.ini (the title's graphics settings and the layer's own: upscaler,
    /// shadows, lighting...), key → value; a key not listed stays at "default". Null until first read
    /// from the file larp keeps (LarpSync).
    /// </summary>
    public Dictionary<string, string>? Larp { get; set; }
    /// <summary>VODKA: the same, for VODKA's settings.ini (it lists more options than larp).</summary>
    public Dictionary<string, string>? Vodka { get; set; }
    /// <summary>
    /// VR mode (VODKA only, its "vr" branch): the game in an OpenXR headset (Meta Quest through Link,
    /// Air Link or Steam Link), first person, the head turning the camera, DLSS Performance.
    /// </summary>
    public bool Vr { get; set; }
    /// <summary>larp: --stream-budget in MB; 0 picks one by the card's memory, -1 leaves the title's own.</summary>
    public int StreamBudget { get; set; }
    public DateTime LastPlayed { get; set; }
    /// <summary>The settings the shaders were last made for (`play --preload`); null: never.</summary>
    public string? ShaderKey { get; set; }

    /// <summary>What the shader cache depends on: a start with other values makes them again.</summary>
    [JsonIgnore]
    public string ShaderKeyNow => System.Text.Json.JsonSerializer.Serialize(new { Console, Resolution, Dlss, FrameGen, FgType, FrameGenX, F1 = F1 == null ? null : new SortedDictionary<string, string>(F1) });

    [JsonIgnore]
    public string Summary =>
        (Vr ? "VR · " : "") + (Console == "series-x" ? "Series X " + Resolution : "Series S")
        + (Dlss == "off" ? "" : " · DLSS " + Dlss)
        + (Fps < 1000 ? $" · {Fps} fps" : "");

    public Profile Clone() => (Profile)MemberwiseClone();
}

public sealed class Settings
{
    public string GameDir { get; set; } = "";
    public string VictoryExe { get; set; } = "";
    /// <summary>The runtime in use (Runtime.Kinds id: nvidia, amd, larp, vodka). Empty until the person picks one: there is no default.</summary>
    public string Runtime { get; set; } = "";
    /// <summary>VICTORY_DATA_DIR; empty keeps VIctory's default (%LOCALAPPDATA%\victory\data).</summary>
    public string DataDir { get; set; } = "";
    public string BackgroundDir { get; set; } = "";
    /// <summary>Fetch Rockstar's official artwork from rockstargames.com into this PC's cache.</summary>
    public bool OfficialArt { get; set; } = true;
    public string Language { get; set; } = "auto";
    public bool MinimizeOnPlay { get; set; } = true;
    /// <summary>"Jogar com mods": off, the game starts with none of the installed mods.</summary>
    public bool ModsOn { get; set; } = true;
    /// <summary>Frosted glass: the desktop shows through the window, blurred.</summary>
    public bool Glass { get; set; } = true;
    public List<Profile> Profiles { get; set; } = new();
    public string SelectedProfile { get; set; } = "";
    /// <summary>The ready-made VR installation was offered once (deleting it keeps it deleted).</summary>
    public bool VrProfileAdded { get; set; }
    /// <summary>Each runtime's executable and data folder, so switching runtimes keeps both (VictoryExe/DataDir are the selected one's).</summary>
    public Dictionary<string, string> RuntimeExes { get; set; } = new();
    public Dictionary<string, string> RuntimeData { get; set; } = new();
    /// <summary>larp's shader and pipeline cache (LARP_CACHE_DIR); empty keeps %LOCALAPPDATA%\larp\cache.</summary>
    public string LarpCacheDir { get; set; } = "";
    /// <summary>Each larp-family runtime's cache folder (LarpCacheDir is the selected one's).</summary>
    public Dictionary<string, string> RuntimeCache { get; set; } = new();
    /// <summary>Store ids of add-ons the user bought on their console account (LARP_OWNED, comma-separated),
    /// e.g. 9PN4LLBR8RCH for the Ultimate Edition Upgrade. Empty: none.</summary>
    public string OwnedAddons { get; set; } = "";

    /// <summary>The folder the co-op files (Menyoo DX12) were last installed from, for updates (Coop).</summary>
    public string CoopSource { get; set; } = "";
    /// <summary>Builds added by their GitHub link (see CustomRuntimes).</summary>
    public List<CustomRuntime> CustomRuntimes { get; set; } = new();
    /// <summary>Beta features are on: the VR mode (SanVr and the VR installation).</summary>
    public bool Beta { get; set; }
    /// <summary>The first-start setup was finished (or skipped): it is not shown again.</summary>
    public bool SetupDone { get; set; }

    /// <summary>Makes <paramref name="id"/> the selected runtime, keeping the previous one's paths for later.</summary>
    public void UseRuntime(string id)
    {
        Remember();
        Runtime = id;
        VictoryExe = RuntimeExes.GetValueOrDefault(id, "");
        DataDir = RuntimeData.GetValueOrDefault(id, "");
        LarpCacheDir = RuntimeCache.GetValueOrDefault(id, "");
    }

    /// <summary>Stores the selected runtime's paths under its id.</summary>
    public void Remember()
    {
        if (string.IsNullOrEmpty(Runtime)) return;
        RuntimeExes[Runtime] = VictoryExe;
        RuntimeData[Runtime] = DataDir;
        RuntimeCache[Runtime] = LarpCacheDir;
    }

    [JsonIgnore]
    public Profile Current =>
        Profiles.FirstOrDefault(p => p.Id == SelectedProfile && (Beta || !p.Vr)) ?? Profiles.FirstOrDefault(p => Beta || !p.Vr) ?? AddDefaults();

    /// <summary>The installations shown: VR ones only with the beta on.</summary>
    [JsonIgnore]
    public List<Profile> Shown => Profiles.Where(p => Beta || !p.Vr).ToList();

    /// <summary>Adds the ready-made VR installation once: Series S, DLSS Performance, VR on.</summary>
    public void EnsureVrProfile()
    {
        if (VrProfileAdded || !Beta) return;
        if (!Profiles.Any(p => p.Vr))
            Profiles.Add(new Profile { Name = "VR (Meta Quest)", Console = "series-s", Dlss = "performance", Vr = true });
        VrProfileAdded = true;
    }

    private Profile AddDefaults()
    {
        var s = new Profile { Name = "Series S", Console = "series-s" };
        Profiles.Add(s);
        Profiles.Add(new Profile { Name = "Series S + DLSS", Console = "series-s", Dlss = "quality" });
        Profiles.Add(new Profile { Name = "Series X 1440p + DLSS", Console = "series-x", Resolution = "1440", Dlss = "quality" });
        SelectedProfile = s.Id;
        return s;
    }

    // ---- storage ----

    static string? _home;

    /// <summary>
    /// %LOCALAPPDATA%\SanLauncher. The launcher was called Starlet before: the first start moves
    /// %LOCALAPPDATA%\Starlet here whole (settings, backups, art, source folders, WebView2 data). If
    /// that cannot happen yet (an old Starlet.exe still open holds files), this start keeps using the
    /// old folder and the next one tries again, so nothing is ever split between the two.
    /// </summary>
    public static string Home
    {
        get
        {
            if (_home != null) return _home;
            // SANLAUNCHER_LOCALAPPDATA: another folder in place of %LOCALAPPDATA%, to try the move without touching the real one.
            var local = Environment.GetEnvironmentVariable("SANLAUNCHER_LOCALAPPDATA") is { Length: > 0 } t ? t : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var d = Path.Combine(local, "SanLauncher");
            var old = Path.Combine(local, "Starlet");
            bool moved = false;
            if (!Directory.Exists(d) && Directory.Exists(old))
            {
                // _home is set before logging: Log writes into Home.
                try { Directory.Move(old, d); moved = true; }
                catch (Exception e) { _home = old; Log.Write("renamed: %LOCALAPPDATA%\\Starlet stays in use for now: " + e.Message); return old; }
            }
            Directory.CreateDirectory(d);
            _home = d;
            if (moved) Log.Write("renamed: moved %LOCALAPPDATA%\\Starlet to %LOCALAPPDATA%\\SanLauncher");
            return d;
        }
    }

    /// <summary>Portable mode: a sanlauncher.settings.json beside SanLauncher.exe is used instead of %LOCALAPPDATA%\SanLauncher.
    /// A starlet.settings.json from before the rename is copied to it once (the old file stays, for an old Starlet.exe beside it).</summary>
    static string PortableFile
    {
        get
        {
            var f = Path.Combine(AppContext.BaseDirectory, "sanlauncher.settings.json");
            var old = Path.Combine(AppContext.BaseDirectory, "starlet.settings.json");
            if (!File.Exists(f) && File.Exists(old))
                try { File.Copy(old, f); } catch (Exception) { return old; }
            return f;
        }
    }

    private static string FilePath => File.Exists(PortableFile) ? PortableFile : Path.Combine(Home, "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json);
                if (s != null)
                {
                    SanLauncher.Core.CustomRuntimes.Register(s);
                    _ = s.Current;
                    s.EnsureVrProfile();
                    // Settings from before per-runtime paths: the selected runtime's become its own.
                    if (!s.RuntimeExes.ContainsKey(s.Runtime)) s.Remember();
                    // Settings from before per-runtime caches: the cache folder is the selected runtime's.
                    if (!string.IsNullOrEmpty(s.Runtime) && !s.RuntimeCache.ContainsKey(s.Runtime)) s.RuntimeCache[s.Runtime] = s.LarpCacheDir;
                    return s;
                }
            }
        }
        catch
        {
            // A broken file starts over with defaults; the old one is kept beside it.
            try { File.Copy(FilePath, FilePath + ".broken", true); } catch { }
        }
        var fresh = new Settings();
        _ = fresh.Current;
        fresh.EnsureVrProfile();
        fresh.AutoDetect();
        return fresh;
    }

    public void Save()
    {
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, true);
    }

    /// <summary>First start: look for a dump and a victory.exe next to the launcher or one folder up.</summary>
    public void AutoDetect()
    {
        var here = AppContext.BaseDirectory;
        foreach (var root in new[] { here, Path.GetFullPath(Path.Combine(here, "..")) })
        {
            try
            {
                if (string.IsNullOrEmpty(GameDir))
                {
                    var exe = Directory.EnumerateFiles(root, Paths.GameExe, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }).FirstOrDefault();
                    if (exe != null) GameDir = Path.GetDirectoryName(exe)!;
                }
            }
            catch { }
        }
        if (string.IsNullOrEmpty(VictoryExe))
        {
            // A runtime this launcher built before (any of them), and then that one is the runtime in use.
            var built = SanLauncher.Core.Runtime.Kinds.FirstOrDefault(k => File.Exists(k.BuiltExe));
            if (built != null) { VictoryExe = built.BuiltExe; Runtime = built.Id; }
        }
        if (string.IsNullOrEmpty(VictoryExe))
        {
            // A victory.exe beside the launcher or a few folders below its parent (release builds first).
            try
            {
                var parent = Path.GetFullPath(Path.Combine(here, ".."));
                VictoryExe = Directory.EnumerateFiles(parent, "victory.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true })
                    .OrderBy(f => f.Contains(@"\release\", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .FirstOrDefault() ?? "";
            }
            catch { }
        }
    }
}
