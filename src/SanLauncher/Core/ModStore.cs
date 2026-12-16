using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>
/// Installs the catalogue's mods from their own GitHub releases, as their authors publish them.
/// Each mod is kept whole in Settings.Home\mods\lib\owner_repo; the files of the mods that are on are
/// copied into the folder the runtime in use loads mods from (VIctory: %LOCALAPPDATA%\victory\mods;
/// larp and VODKA: Settings.Home\mods\active, passed as LARP_MODS_DIR). Only files this class placed
/// are ever taken out of that folder again (mods\placed.json), so a person's own mods there stay.
/// </summary>
static class ModStore
{
    const long MaxBytes = 200L << 20;
    static readonly Regex Valid = new(@"^[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}$");
    // Release files that are never the mod for Windows: other systems, sources, symbols, checksums.
    static readonly Regex NotForUs = new(@"linux|macos|osx|aarch64|arm64|sdk|server|source|src\b|\.pdb$|sha256|\.txt$|\.md$|\.tar|\.gz$|\.7z$|\.rar$|\.exe$|\.luau?$", RegexOptions.IgnoreCase);
    // Folders inside a release that hold no mod: sources, docs, other runtimes' loaders.
    static readonly Regex SkipDir = new(@"(^|[\\/])(source|src|\.github|docs?|tools|assets|bin|sdl\d*|linux|__macosx)([\\/]|$)", RegexOptions.IgnoreCase);
    // DLL names Windows itself would load from the game's folder: these "proxy" loaders are not mods
    // to load by hand, and loading one beside the game could break it.
    static readonly HashSet<string> Proxies = new(StringComparer.OrdinalIgnoreCase)
        { "dinput8", "winmm", "version", "dsound", "d3d11", "d3d12", "dxgi", "xinput1_3", "xinput1_4", "xinput9_1_0", "winhttp", "wininet", "dbghelp" };
    static readonly HttpClient Http = MakeHttp();
    static readonly SemaphoreSlim Gate = new(1, 1);

    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher");
        return h;
    }

    public sealed class Mod
    {
        public string Repo { get; set; } = "";
        public string Name { get; set; } = "";
        public string Tag { get; set; } = "";
        public string Asset { get; set; } = "";
        /// <summary>The runtime family the release file was picked for: "victory" or "larp".</summary>
        public string Family { get; set; } = "";
        /// <summary>The folder inside lib\owner_repo whose contents go into the mods folder.</summary>
        public string Payload { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public DateTime Installed { get; set; }
        /// <summary>The co-op mod (Menyoo DX12): kept in Coop's own folder, loaded only by "Jogar co-op".</summary>
        public bool Coop { get; set; }
    }

    sealed class Placed
    {
        public string Dir { get; set; } = "";
        public List<string> Files { get; set; } = new();
        public List<string> Dirs { get; set; } = new();
    }

    static string Root => Path.Combine(Settings.Home, "mods");
    static string Lib(string repo) => Path.Combine(Root, "lib", repo.Replace('/', '_'));
    static string ListFile => Path.Combine(Root, "installed.json");
    static string PlacedFile => Path.Combine(Root, "placed.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    static string Family(Settings s) => Runtime.Kind(s.Runtime).IsLarp ? "larp" : "victory";

    /// <summary>The folder the runtime in use loads mods from.</summary>
    public static string ActiveDir(Settings s)
    {
        if (Runtime.Kind(s.Runtime).IsLarp) return Path.Combine(Root, "active");
        var home = Environment.GetEnvironmentVariable("VICTORY_HOME") is { Length: > 0 } h
            ? h
            : Path.Combine(Path.GetDirectoryName(Settings.Home)!, "victory");
        return Path.Combine(home, "mods");
    }

    public static List<Mod> List()
    {
        try { return File.Exists(ListFile) ? JsonSerializer.Deserialize<List<Mod>>(File.ReadAllText(ListFile)) ?? new() : new(); }
        catch { return new(); }
    }

    static void Save(List<Mod> mods)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(ListFile, JsonSerializer.Serialize(mods, Json));
    }

    /// <summary>Whether any installed mod is on: larp and VODKA load their mods folder only then.</summary>
    public static bool AnyOn(Settings s) => s.ModsOn && List().Any(m => m.Enabled && !m.Coop);

    /// <summary>For the page: each installed mod's state, by repository.</summary>
    public static object State(Settings s) => new
    {
        mods = List().Where(m => !m.Coop || Core.Coop.Installed).OrderBy(m => m.Installed).Select(m => new { repo = m.Repo, name = m.Name, tag = m.Tag, on = m.Enabled, coop = m.Coop }),
        family = Family(s),
        master = s.ModsOn,
    };

    public static async Task InstallAsync(Settings s, string repo, string name, Action<string> progress, CancellationToken ct)
    {
        if (!Valid.IsMatch(repo)) throw new InvalidOperationException("repo");
        if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
        await Gate.WaitAsync(ct);
        try
        {
            // Menyoo DX12 is the co-op: its own layout, its own folder (Coop), never in the normal game.
            // A build of the person's own (installed from a folder) is never replaced by the release.
            if (Core.Coop.IsRepo(repo))
            {
                if (Core.Coop.IsSource(s.CoopSource)) Core.Coop.InstallFrom(s, s.CoopSource);
                else await Core.Coop.InstallReleaseAsync(s, progress, ct);
                return;
            }
            var family = Family(s);
            progress(L.T("ModFinding"));
            var (tag, asset, url) = await PickAsync(repo, family, ct)
                ?? throw new InvalidOperationException(L.T("ModNoRelease"));

            var lib = Lib(repo);
            var tmp = lib + ".new";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            var file = Path.Combine(tmp, Path.GetFileName(asset));
            progress(L.T("ModDownloading"));
            await DownloadAsync(url, file, ct);

            var content = Path.Combine(tmp, "content");
            Directory.CreateDirectory(content);
            if (asset.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                progress(L.T("ModExtracting"));
                ExtractSafely(file, content);
                File.Delete(file);
            }
            else File.Move(file, Path.Combine(content, Path.GetFileName(asset)));

            var payload = PickPayload(content, family)
                ?? throw new InvalidOperationException(L.T("ModNoBinary"));

            if (Directory.Exists(lib)) Directory.Delete(lib, true);
            Directory.Move(tmp, lib);

            var mods = List();
            mods.RemoveAll(m => m.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase));
            mods.Add(new Mod
            {
                Repo = repo, Name = name, Tag = tag, Asset = asset, Family = family, Enabled = true, Installed = DateTime.Now,
                Payload = Path.GetRelativePath(lib, Path.Combine(lib, "content", Path.GetRelativePath(content, payload))),
            });
            Save(mods);
            Sync(s);
            Log.Write($"mod {repo} {tag} installed ({asset}, {family})");
        }
        finally { Gate.Release(); }
    }

    public static void SetEnabled(Settings s, string repo, bool on)
    {
        if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
        var mods = List();
        var m = mods.FirstOrDefault(x => x.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("mod");
        if (m.Coop) return; // the co-op mod is on only in "Jogar co-op"
        m.Enabled = on;
        Save(mods);
        Sync(s);
    }

    public static void Remove(Settings s, string repo)
    {
        if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
        var mods = List();
        if (Core.Coop.IsRepo(repo)) Core.Coop.Remove();
        mods.RemoveAll(m => m.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase));
        Save(mods);
        Sync(s);
        if (Valid.IsMatch(repo) && Directory.Exists(Lib(repo))) Directory.Delete(Lib(repo), true);
        Log.Write($"mod {repo} removed");
    }

    /// <summary>
    /// Makes the mods folder of the runtime in use hold exactly the mods that are on: what was placed
    /// before is taken out (wherever it went), then each mod on is copied in. Run before every start too,
    /// since the runtime can have changed. A file that is already there and was not placed here (the
    /// person's own) is left as it is.
    /// </summary>
    public static void Sync(Settings s)
    {
        Placed old;
        try { old = File.Exists(PlacedFile) ? JsonSerializer.Deserialize<Placed>(File.ReadAllText(PlacedFile)) ?? new() : new(); }
        catch { old = new(); }
        foreach (var f in old.Files) try { if (File.Exists(f)) File.Delete(f); } catch (Exception ex) { Log.Write("mod sync: " + ex.Message); }
        foreach (var d in old.Dirs.OrderByDescending(d => d.Length))
            try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }

        var dir = ActiveDir(s);
        var family = Family(s);
        var now = new Placed { Dir = dir };
        var on = s.ModsOn ? List().Where(m => m.Enabled && !m.Coop).ToList() : new();
        if (on.Count > 0 && !Directory.Exists(dir)) { Directory.CreateDirectory(dir); now.Dirs.Add(dir); }
        foreach (var m in on)
        {
            // The folder for the runtime in use: a release laid out for several (for-VODKA, for-Darner)
            // serves both, so changing runtime needs no new download.
            var content = Path.Combine(Lib(m.Repo), "content");
            var src = (Directory.Exists(content) ? PickPayload(content, family) : null) ?? Path.GetFullPath(Path.Combine(Lib(m.Repo), m.Payload));
            if (!Directory.Exists(src)) continue;
            // VIctory loads only .dll files: an .asi (a DLL by another name) goes in as .dll, unless the
            // mod brings its own script hook (ViceHook), which loads the .asi files beside it itself.
            var hosted = family == "victory" && File.Exists(Path.Combine(src, "ViceHook.dll"));
            foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(src, f);
                var top = !rel.Contains(Path.DirectorySeparatorChar);
                // Sources and docs stay in the library; a Windows proxy DLL is never loaded as a mod.
                if (!top && SkipDir.IsMatch(Path.GetDirectoryName(rel)!)) continue;
                if (top && rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && Proxies.Contains(Path.GetFileNameWithoutExtension(rel))) continue;
                if (top && family == "victory" && !hosted && rel.EndsWith(".asi", StringComparison.OrdinalIgnoreCase))
                    rel = Path.ChangeExtension(rel, ".dll");
                var dst = Path.Combine(dir, rel);
                if (File.Exists(dst) && !old.Files.Contains(dst, StringComparer.OrdinalIgnoreCase) && !now.Files.Contains(dst, StringComparer.OrdinalIgnoreCase))
                    continue;
                var parent = Path.GetDirectoryName(dst)!;
                if (!Directory.Exists(parent))
                {
                    for (var p = parent; p.Length > dir.Length && !Directory.Exists(p); p = Path.GetDirectoryName(p)!) now.Dirs.Add(p);
                    Directory.CreateDirectory(parent);
                }
                File.Copy(f, dst, true);
                if (!now.Files.Contains(dst, StringComparer.OrdinalIgnoreCase)) now.Files.Add(dst);
            }
        }
        Directory.CreateDirectory(Root);
        File.WriteAllText(PlacedFile, JsonSerializer.Serialize(now, Json));
    }

    /// <summary>The newest release (pre-releases too: many mods are alpha) and its file for this runtime.</summary>
    static async Task<(string tag, string asset, string url)?> PickAsync(string repo, string family, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases?per_page=5");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await Http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(L.T("ModNoRelease") + $" (GitHub {(int)res.StatusCode})");
        var list = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))?.AsArray() ?? new JsonArray();
        foreach (var rel in list)
        {
            if ((bool?)rel?["draft"] == true) continue;
            var best = (rel?["assets"]?.AsArray() ?? new JsonArray())
                .Select(a => (name: (string?)a?["name"] ?? "", url: (string?)a?["browser_download_url"] ?? "", size: (long?)a?["size"] ?? 0))
                .Where(a => a.url.StartsWith("https://github.com/") && a.size > 0 && a.size <= MaxBytes && !NotForUs.IsMatch(a.name)
                    && Regex.IsMatch(a.name, @"\.(zip|asi|dll)$", RegexOptions.IgnoreCase))
                .Select(a => (a, score: Score(a.name, family) + (a.name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    + (family == "victory" && a.name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? 1 : 0)))
                .OrderByDescending(x => x.score)
                .FirstOrDefault();
            if (best.a.url != null && best.score > -5) return ((string?)rel?["tag_name"] ?? "", best.a.name, best.a.url);
        }
        return null;
    }

    /// <summary>How well a file or folder name fits the runtime: its own name counts, another runtime's counts against.</summary>
    static int Score(string name, string family)
    {
        var n = name.ToLowerInvariant();
        bool victory = Regex.IsMatch(n, "victory|darner|foxhound"), larp = Regex.IsMatch(n, "larp|vodka|cnf|nerr|minixs");
        if (family == "victory") return (victory ? 4 : 0) - (larp && !victory ? 6 : 0);
        return (Regex.IsMatch(n, "vodka") ? 5 : larp ? 4 : 0) - (victory && !larp ? 6 : 0);
    }

    /// <summary>The co-op mod in the list, installed from a folder or from its release (Coop).</summary>
    public static void RegisterCoop(string tag)
    {
        var mods = List();
        mods.RemoveAll(m => m.Repo.Equals(Core.Coop.Repo, StringComparison.OrdinalIgnoreCase));
        mods.Add(new Mod { Repo = Core.Coop.Repo, Name = "Menyoo DX12 (co-op)", Tag = tag, Family = "larp", Enabled = true, Coop = true, Installed = DateTime.Now });
        Save(mods);
    }

    internal static async Task DownloadAsync(string url, string file, CancellationToken ct)
    {
        using var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > MaxBytes) throw new InvalidOperationException("too big");
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(file);
        var buf = new byte[81920];
        long total = 0;
        int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            total += n;
            if (total > MaxBytes) throw new InvalidOperationException("too big");
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }

    /// <summary>Unzips without letting an entry write outside the folder, or the whole thing grow past the limit.</summary>
    internal static void ExtractSafely(string zip, string dir)
    {
        var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        long total = 0;
        using var z = ZipFile.OpenRead(zip);
        foreach (var e in z.Entries)
        {
            var dst = Path.GetFullPath(Path.Combine(dir, e.FullName));
            if (!dst.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(dst); continue; }
            total += e.Length;
            if (total > MaxBytes * 3) throw new InvalidOperationException("too big");
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            e.ExtractToFile(dst, true);
        }
    }

    /// <summary>
    /// The folder of the release whose files are the mod: one that holds .asi or .dll files itself (not
    /// only Windows proxy DLLs), the one named for this runtime first, then "mods" or "plugins", then the
    /// shallowest. Null when there is none: a script, a tool or a mod with its own installer.
    /// </summary>
    static string? PickPayload(string content, string family)
    {
        var dirs = new[] { content }.Concat(Directory.EnumerateDirectories(content, "*", SearchOption.AllDirectories));
        return dirs
            .Select(d => (d, rel: Path.GetRelativePath(content, d)))
            .Where(x => x.rel == "." || !SkipDir.IsMatch(x.rel))
            .Where(x => Directory.EnumerateFiles(x.d).Any(f =>
                (f.EndsWith(".asi", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                && !Proxies.Contains(Path.GetFileNameWithoutExtension(f))))
            .Select(x => (x.d, score: Score(x.rel, family) * 10
                + (Regex.IsMatch(Path.GetFileName(x.d), "^(mods|plugins)$", RegexOptions.IgnoreCase) ? 5 : 0)
                - (x.rel == "." ? 0 : x.rel.Count(c => c == Path.DirectorySeparatorChar) + 1)))
            .Where(x => x.score > -30)
            .OrderByDescending(x => x.score)
            .Select(x => x.d)
            .FirstOrDefault();
    }
}
