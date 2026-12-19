using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace SanLauncher.Core;

/// <summary>A VIctory build SanLauncher knows how to get and start.</summary>
public sealed record RuntimeKind(string Id, string Name, string Gpu, string Repo, bool PlayCommand, string Exe = "victory.exe", string? Cargo = null, bool Beta = false, string? Family = null, string EnvPrefix = "LARP_", bool Added = false)
{
    public string Url => Repo.Length > 0 ? "https://github.com/" + Repo : "";
    public string SourceDir => Path.Combine(Settings.Home, Repo.Length > 0 ? Repo.Replace('/', '_') : "runtime");
    public string BuiltExe => Path.Combine(SourceDir, "target", "release", Exe);
    /// <summary>The cargo package that builds <see cref="Exe"/>.</summary>
    public string Package => Cargo ?? Path.GetFileNameWithoutExtension(Exe);
    /// <summary>larp: its own `run` command, LARP_* switches and settings.ini instead of VIctory's F1 file.</summary>
    public bool IsLarp => Family == "larp" || Id is "larp" or "vodka" or "sanvr";
    /// <summary>VODKA: a larp fork with more options (FOV, HDR, traffic...) and its own keyboard mode to switch off for a pad.</summary>
    public bool IsVodka => Id is "vodka" or "sanvr";
    /// <summary>The runtime whose option list (vodkaitems/larpitems) this one uses: SanVr is VODKA with VR.</summary>
    public string OptionsId => Id == "sanvr" ? "vodka" : Family == "larp" ? "larp" : Id;
}

/// <summary>Which VIctory is in use, which ones exist, the PC's graphics card, and PortWatch's board.</summary>
public static class Runtime
{
    /// <summary>The public builds PortWatch ranks first for each vendor (2026-11-28).</summary>
    /// <summary>The builds SanLauncher knows, then the ones the person added by their GitHub link.</summary>
    public static RuntimeKind[] Kinds => Custom.Count == 0 ? Builtin : Builtin.Concat(Custom).ToArray();
    public static List<RuntimeKind> Custom { get; set; } = new();

    /// <summary>Executable names (without .exe) of every known build: the game's process is one of them.</summary>
    public static string[] ProcessNames => Kinds.Select(k => Path.GetFileNameWithoutExtension(k.Exe))
        .Where(n => n.Length > 0).Append("victory").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    static readonly RuntimeKind[] Builtin =
    {
        // NVIDIA: PortWatch #1, verified at about 20 fps; has `victory play` (DLSS, frame generation, F1 menu).
        new("nvidia", "VIctory-NVIDIA", "NVIDIA", "trustno1-coder/VIctory-NVIDIA", true),
        // AMD: PortWatch's best public AMD build (DexNom Runtime), verified with ray-traced lighting.
        new("amd", "DexNom VIctory", "AMD", "DexNom/VIctory", false),
        // larp: a GPL fork of VIctory with Darner's patches (DLSS/FSR, F10 menu, the title's graphics
        // settings in settings.ini). Not ranked by PortWatch: built from source and its mod loader kept off.
        new("larp", "larp", "NVIDIA · AMD", "gamingwithhomie/larp", false, "larp.exe"),
        // VODKA: PortWatch #1 (2026-12-12, 93.8%, tested on an RTX 3070), a GPL fork of larp; the cargo
        // package is still "larp" (binary vodka.exe). Built from source; its launcher and downloads not used.
        new("vodka", "VODKA", "NVIDIA · AMD", "skuza-oss/vodka", false, "vodka.exe", "larp"),
        // SanVr (beta): VODKA with a VR mode for OpenXR headsets, published with SanLauncher. Shown only when
        // the person turns on the VR beta.
        new("sanvr", "SanVr", "NVIDIA · AMD", "FSanchesss/SanVr", false, "SanVr.exe", "larp", Beta: true),
    };

    /// <summary>No runtime chosen yet: the launcher has no default build, each person picks the one they use.</summary>
    public static readonly RuntimeKind None = new("", "", "", "", false, "");

    public static RuntimeKind Kind(string id) => Kinds.FirstOrDefault(k => k.Id == id) ?? None;

    /// <summary>
    /// The runtime an executable belongs to. The repository it was built from comes first (the git checkout
    /// above it): a known one gives its family; a fork or another repo keeps the family it looks like (by file
    /// name, else the setting) but its own repository, so updates and news follow the repo the person uses.
    /// </summary>
    public static RuntimeKind ForExe(string exe, string fallback)
    {
        // SanVr is a VODKA checkout: its file name says which it is.
        if (Path.GetFileName(exe).Equals("SanVr.exe", StringComparison.OrdinalIgnoreCase)) return Kind("sanvr");
        var repo = RepoOf(exe);
        var known = repo == null ? null : Kinds.FirstOrDefault(k => k.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase));
        if (known != null) return known;
        var family = Kinds.FirstOrDefault(k => k.Exe != "victory.exe" && Path.GetFileName(exe).Equals(k.Exe, StringComparison.OrdinalIgnoreCase)) ?? Kind(fallback);
        if (repo == null) return family;
        return family == None
            ? None with { Id = "custom", Name = repo.Split('/').Last(), Repo = repo, Exe = Path.GetFileName(exe) }
            : family with { Repo = repo };
    }

    static readonly Dictionary<string, (DateTime Seen, string? Repo)> RepoCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"owner/name" of the GitHub checkout an executable sits in (up to five folders up), or null.</summary>
    public static string? RepoOf(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return null;
        lock (RepoCache)
            if (RepoCache.TryGetValue(exe, out var c) && DateTime.UtcNow - c.Seen < TimeSpan.FromMinutes(1)) return c.Repo;
        string? repo = null;
        try
        {
            var dir = Path.GetDirectoryName(exe);
            for (int i = 0; i < 5 && dir != null; i++, dir = Path.GetDirectoryName(dir))
            {
                var cfg = Path.Combine(dir, ".git", "config");
                if (!File.Exists(cfg)) continue;
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(cfg), @"url\s*=\s*\S*github\.com[/:]([^/\s]+/[^/\s]+?)(?:\.git)?\s");
                if (m.Success) repo = m.Groups[1].Value;
                break;
            }
        }
        catch { }
        lock (RepoCache) RepoCache[exe] = (DateTime.UtcNow, repo);
        return repo;
    }

    /// <summary>The largest dedicated memory of the PC's graphics cards in MB (0 when the registry does not say).</summary>
    public static long VramMb()
    {
        long best = 0;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var sub in cls?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (!int.TryParse(sub, out _)) continue;
                using var k = cls!.OpenSubKey(sub);
                var v = k?.GetValue("HardwareInformation.qwMemorySize");
                long bytes = v switch { long l => l, byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0), byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0), int i => (uint)i, _ => 0 };
                best = Math.Max(best, bytes / (1024 * 1024));
            }
        }
        catch { }
        return best;
    }

    /// <summary>The PC's graphics cards from the display class in the registry (virtual displays left out).</summary>
    public static List<string> Gpus()
    {
        var list = new List<string>();
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var sub in cls?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (!int.TryParse(sub, out _)) continue;
                using var k = cls!.OpenSubKey(sub);
                var desc = k?.GetValue("DriverDesc") as string;
                if (string.IsNullOrWhiteSpace(desc)) continue;
                if (new[] { "Virtual", "Parsec", "Meta ", "Basic Display", "Remote", "spacedesk", "Indirect", "Mirror", "DisplayLink" }.Any(x => desc.Contains(x, StringComparison.OrdinalIgnoreCase))) continue;
                if (!list.Contains(desc)) list.Add(desc);
            }
        }
        catch { }
        // The real graphics cards first.
        return list.OrderBy(g => g.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || g.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
                                 || g.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || g.Contains("AMD", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
    }

    public static string Vendor(IEnumerable<string> gpus)
    {
        foreach (var g in gpus)
        {
            if (g.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || g.Contains("GeForce", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
            if (g.Contains("AMD", StringComparison.OrdinalIgnoreCase) || g.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return "AMD";
        }
        return "";
    }

    /// <summary>Where victory.exe came from: the git checkout above it (remote, commit) and when it was built.</summary>
    public static object Describe(string exe)
    {
        if (!Paths.VictoryOk(exe)) return new { found = false };
        string? repo = null, commit = null;
        var dir = Path.GetDirectoryName(exe);
        for (int i = 0; i < 5 && dir != null; i++, dir = Path.GetDirectoryName(dir))
        {
            var git = Path.Combine(dir, ".git");
            if (!Directory.Exists(git)) continue;
            try
            {
                var cfg = File.ReadAllText(Path.Combine(git, "config"));
                var m = System.Text.RegularExpressions.Regex.Match(cfg, @"url\s*=\s*\S*github\.com[/:]([^/\s]+/[^/\s]+?)(?:\.git)?\s");
                if (m.Success) repo = m.Groups[1].Value;
                var head = File.ReadAllText(Path.Combine(git, "HEAD")).Trim();
                if (head.StartsWith("ref: "))
                {
                    var name = head[5..];
                    var loose = Path.Combine(git, name.Replace('/', Path.DirectorySeparatorChar));
                    commit = File.Exists(loose) ? File.ReadAllText(loose).Trim()
                        : File.ReadLines(Path.Combine(git, "packed-refs")).FirstOrDefault(l => l.EndsWith(" " + name))?.Split(' ')[0];
                }
                else commit = head;
            }
            catch { }
            break;
        }
        var kind = Kinds.FirstOrDefault(k => repo != null && k.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase));
        return new
        {
            found = true,
            repo = repo ?? Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(exe)))) ?? "victory.exe",
            name = kind?.Name ?? repo?.Split('/').Last() ?? "VIctory",
            gpu = kind?.Gpu ?? (repo?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true ? "NVIDIA" : repo?.Contains("AMD", StringComparison.OrdinalIgnoreCase) == true ? "AMD" : ""),
            commit = commit?.Length >= 7 ? commit[..7] : commit,
            built = File.GetLastWriteTime(exe).ToString("dd/MM/yy · HH:mm"),
            url = repo != null ? "https://github.com/" + repo : null,
        };
    }

    /// <summary>PortWatch's public board: the latest news and the public builds with their numbers.</summary>
    /// <summary>A PortWatch figure: a number, a number in a string, or a word ("rarely", "unknown") that counts as 0.</summary>
    static double Num(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<double>(out var d) ? d
          : v.TryGetValue<string>(out var str) && double.TryParse(str, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : 0
        : 0;

    public static async Task<object> PortWatchAsync(CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 SanLauncher");
        var j = JsonNode.Parse(await http.GetStringAsync("https://portwatch-vi.xyz/data/tracker.json", ct));
        var news = (j?["news"]?.AsArray() ?? new JsonArray()).Take(14).Select(n => new
        {
            title = (string?)n?["title"] ?? "",
            dek = (string?)n?["dek"] ?? "",
            category = (string?)n?["category"] ?? "",
            date = DateTime.TryParse((string?)n?["date"], out var d) ? d.ToString("dd/MM/yy") : "",
            url = "https://portwatch-vi.xyz/news/" + (string?)n?["id"] + ".html",
        }).ToList();
        var ports = (j?["efforts"]?.AsArray() ?? new JsonArray())
            .Where(e => !string.IsNullOrEmpty((string?)e?["repo"]))
            .Select(e => new
            {
                name = (string?)e?["name"] ?? "",
                repo = (string?)e?["repo"] ?? "",
                gpu = e?["gpu"] is JsonArray a ? string.Join(" · ", a.Select(x => (string?)x)) : (string?)e?["gpu"] ?? "",
                fps = Num(e?["gta"]?["fps"]),
                playable = Num(e?["gta"]?["playable"]),
                stability = Num(e?["gta"]?["stability"]),
                summary = (string?)e?["summary"] ?? "",
                url = "https://github.com/" + (string?)e?["repo"],
            })
            .OrderByDescending(p => p.playable).ThenByDescending(p => p.fps)
            .Take(10).ToList();
        // Every build PortWatch tracks, for the installations page: removed ones stay listed, marked.
        var builds = (j?["efforts"]?.AsArray() ?? new JsonArray())
            .Where(e => (string?)e?["tier"] == "tracked" && !string.IsNullOrEmpty((string?)e?["repo"]))
            .Select(e => new
            {
                id = (string?)e?["id"] ?? "",
                name = (string?)e?["name"] ?? "",
                repo = (string?)e?["repo"] ?? "",
                gpu = e?["gpu"] is JsonArray a ? string.Join(" · ", a.Select(x => (string?)x)) : (string?)e?["gpu"] ?? "",
                fps = Num(e?["gta"]?["fps"]),
                playable = Num(e?["gta"]?["playable"]),
                story = Num(e?["gta"]?["story"]),
                summary = (string?)e?["summary"] ?? "",
                gone = (bool?)e?["stats"]?["missing"] == true || e?["stats"]?["dmca"] is JsonObject,
                url = "https://github.com/" + (string?)e?["repo"],
            })
            .ToList();
        // The Lab's board (PortWatch's main ranking since 2026-11-30): scores from testers' reports. Builds
        // only there (Project Kovak...) are added; the ones in both take the Lab's score and FPS.
        var lab = new Dictionary<string, (double Score, double Fps, bool Playable, string Gpu, int Reports)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var c = JsonNode.Parse(await http.GetStringAsync("https://portwatch-vi.xyz/data/community.json", ct));
            if (c?["builds"] is JsonObject all)
                foreach (var (_, b) in all)
                {
                    var repo = (string?)b?["repo"];
                    // Only GitHub's owner/name: a build hosted elsewhere (PengVIn on Radicle, "rad:...@node") has no
                    // GitHub page to open or clone, and its address has no "/" to split.
                    if (string.IsNullOrEmpty(repo) || repo.Split('/').Length != 2 || repo.Contains(':')) continue;
                    var vendors = b?["byVendor"] is JsonObject v ? string.Join(" · ", v.Select(x => x.Key)) : "";
                    lab[repo] = (Num(b?["lab"]?["score"]), Num(b?["gta"]?["fps"]), (bool?)b?["lab"]?["playable"] == true, vendors, (int?)b?["reports"] ?? 0);
                }
        }
        catch { }
        var merged = builds.Select(b => lab.TryGetValue(b.repo, out var l)
                ? new { b.id, b.name, b.repo, gpu = b.gpu.Length > 0 ? b.gpu : l.Gpu, fps = l.Fps > 0 ? l.Fps : b.fps, playable = l.Playable ? 1 : b.playable, b.story, b.summary, b.gone, b.url, score = l.Score, reports = l.Reports }
                : new { b.id, b.name, b.repo, b.gpu, b.fps, b.playable, b.story, b.summary, b.gone, b.url, score = 0.0, reports = 0 })
            .Concat(lab.Where(l => !builds.Any(b => b.repo.Equals(l.Key, StringComparison.OrdinalIgnoreCase)))
                .Select(l => new { id = l.Key, name = l.Key.Split('/')[1], repo = l.Key, gpu = l.Value.Gpu, fps = l.Value.Fps, playable = l.Value.Playable ? 1.0 : 0, story = 0.0,
                    summary = "PortWatch Lab", gone = false, url = "https://github.com/" + l.Key, score = l.Value.Score, reports = l.Value.Reports }))
            .OrderBy(p => p.gone).ThenByDescending(p => p.score).ThenByDescending(p => p.playable).ThenByDescending(p => p.fps)
            .ToList();
        return new { news, ports, builds = merged, updated = (string?)j?["updated"] ?? "" };
    }

    /// <summary>PortWatch's mod catalogue, each mod marked if testers saw it work on <paramref name="runtime"/>.</summary>
    public static async Task<object> ModsAsync(string runtime, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 SanLauncher");
        var j = JsonNode.Parse(await http.GetStringAsync("https://portwatch-vi.xyz/data/mods.json", ct));
        var mods = (j?["mods"]?.AsArray() ?? new JsonArray()).Select(m => new
        {
            name = (string?)m?["name"] ?? "",
            repo = (string?)m?["repo"] ?? "",
            category = (string?)m?["category"] ?? "other",
            likes = (int?)m?["likes"] ?? 0,
            desc = (string?)m?["gh"]?["description"] ?? "",
            works = (m?["works"]?.AsArray() ?? new JsonArray()).Any(w => (string?)w?["build"] == runtime && ((int?)w?["yes"] ?? 0) > 0),
            url = "https://github.com/" + (string?)m?["repo"],
        })
        .Where(m => m.repo.Length > 0)
        .OrderByDescending(m => m.works).ThenByDescending(m => m.likes)
        .ToList();
        return new { mods, updated = (string?)j?["updated"] ?? "" };
    }

    /// <summary>VI:MP's public server list (the community multiplayer listed on PortWatch).</summary>
    public static async Task<object> ServersAsync(CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 SanLauncher");
        var j = JsonNode.Parse(await http.GetStringAsync("https://masterlist.vimp.app/servers", ct));
        var servers = (j?["servers"]?.AsArray() ?? new JsonArray()).Select(s => new
        {
            name = (string?)s?["name"] ?? "",
            players = (int?)s?["players"] ?? 0,
            max = (int?)s?["max_players"] ?? 0,
            version = (string?)s?["version"] ?? "",
            official = (bool?)s?["official"] == true,
            locked = (bool?)s?["locked"] == true,
            verified = (bool?)s?["verified"] == true,
        })
        .OrderByDescending(s => s.official).ThenByDescending(s => s.players)
        .ToList();
        return new { servers };
    }
}
