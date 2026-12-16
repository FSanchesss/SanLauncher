using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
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
/// Mods for VISE (letilav0/VISE, the script extender: .luau scripts and plugins\*.asi) go beside the
/// runtime's exe instead, where VISE loads them from; VISE itself is installed there too when one needs it.
/// </summary>
static class ModStore
{
    const long MaxBytes = 1L << 30;
    /// <summary>VISE, the script extender the .luau mods run on.</summary>
    public const string ViseRepo = "letilav0/VISE";
    // Release files that are an update for an install already there, not the mod itself.
    static readonly Regex Partial = new(@"hotfix|patch|update|upgrade", RegexOptions.IgnoreCase);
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
        /// <summary>Where it goes: "" the runtime's mods folder; "vise" a VISE mod (plugins\, scripts\ beside
        /// the exe); "vise-core" VISE itself, beside the exe.</summary>
        public string Layout { get; set; } = "";
        public bool Vise => Layout.StartsWith("vise");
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

    /// <summary>The folder VISE and its mods go in: the runtime's own, beside its exe.</summary>
    static string? ViseDir(Settings s) => Paths.VictoryOk(s.VictoryExe) ? Path.GetDirectoryName(Path.GetFullPath(s.VictoryExe)) : null;

    /// <summary>Whether any installed mod is on: larp and VODKA load their mods folder only then.</summary>
    public static bool AnyOn(Settings s) => s.ModsOn && List().Any(m => m.Enabled && !m.Coop && !m.Vise);

    /// <summary>For the page: each installed mod's state, by repository.</summary>
    public static object State(Settings s) => new
    {
        mods = List().Where(m => !m.Coop || Core.Coop.Installed).OrderBy(m => m.Installed).Select(m => new { repo = m.Repo, name = m.Name, tag = m.Tag, on = m.Enabled, coop = m.Coop, vise = m.Vise }),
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
            var mod = await InstallOneAsync(s, repo, name, progress, ct);
            // A VISE mod needs VISE: installed with it, unless it is there already (the person's own too).
            if (mod.Layout == "vise" && !HasVise(s))
            {
                progress(L.T("ModVise"));
                await InstallOneAsync(s, ViseRepo, "VISE", progress, ct);
            }
            else if (mod.Layout == "vise") EnableVise();
            Sync(s);
        }
        finally { Gate.Release(); }
    }

    /// <summary>Whether VISE is installed here and on, or beside the exe by the person's own hand.</summary>
    static bool HasVise(Settings s)
    {
        if (List().Any(m => m.Layout == "vise-core")) return true;
        var dir = ViseDir(s);
        return dir != null && File.Exists(Path.Combine(dir, "vise_core.dll")) && !PlacedNow().Files.Contains(Path.Combine(dir, "vise_core.dll"), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A VISE mod switched on turns VISE on with it.</summary>
    static void EnableVise()
    {
        var mods = List();
        var v = mods.FirstOrDefault(m => m.Layout == "vise-core");
        if (v == null || v.Enabled) return;
        v.Enabled = true;
        Save(mods);
    }

    static async Task<Mod> InstallOneAsync(Settings s, string repo, string name, Action<string> progress, CancellationToken ct)
    {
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
        await DownloadAsync(url, file, ct, (pct) => progress($"{L.T("ModDownloading")} {pct}%"));

        var content = Path.Combine(tmp, "content");
        Directory.CreateDirectory(content);
        if (asset.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            progress(L.T("ModExtracting"));
            ExtractSafely(file, content);
            File.Delete(file);
        }
        else File.Move(file, Path.Combine(content, Path.GetFileName(asset)));

        var (payload, layout) = repo.Equals(ViseRepo, StringComparison.OrdinalIgnoreCase)
            ? (ViseCore(content), "vise-core")
            : ViseRoot(content) is { } vr ? (vr, "vise") : (PickPayload(content, family), "");
        if (payload == null) throw new InvalidOperationException(L.T("ModNoBinary"));

        if (Directory.Exists(lib)) Directory.Delete(lib, true);
        Directory.Move(tmp, lib);

        var mods = List();
        mods.RemoveAll(m => m.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase));
        var mod = new Mod
        {
            Repo = repo, Name = name, Tag = tag, Asset = asset, Family = family, Enabled = true, Installed = DateTime.Now, Layout = layout,
            Payload = Path.GetRelativePath(lib, Path.Combine(lib, "content", Path.GetRelativePath(content, payload))),
        };
        mods.Add(mod);
        Save(mods);
        Log.Write($"mod {repo} {tag} installed ({asset}, {(layout == "" ? family : layout)})");
        return mod;
    }

    public static void SetEnabled(Settings s, string repo, bool on)
    {
        if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
        var mods = List();
        var m = mods.FirstOrDefault(x => x.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("mod");
        if (m.Coop) return; // the co-op mod is on only in "Jogar co-op"
        m.Enabled = on;
        Save(mods);
        if (on && m.Layout == "vise") EnableVise();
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

    static Placed PlacedNow()
    {
        try { return File.Exists(PlacedFile) ? JsonSerializer.Deserialize<Placed>(File.ReadAllText(PlacedFile)) ?? new() : new(); }
        catch { return new(); }
    }

    /// <summary>
    /// Makes the mods folder of the runtime in use hold exactly the mods that are on, and the folder beside
    /// its exe exactly the VISE files that are on: what was placed before and is no longer wanted is taken
    /// out (wherever it went), what is missing or changed is put in. Run before every start too, since the
    /// runtime can have changed. A file that is already there and was not placed here (the person's own)
    /// is left as it is, and so is a settings file once it is there (VISE and its mods keep theirs).
    /// </summary>
    public static void Sync(Settings s)
    {
        var old = PlacedNow();
        var oldFiles = new HashSet<string>(old.Files, StringComparer.OrdinalIgnoreCase);
        var dir = ActiveDir(s);
        var family = Family(s);
        var vise = ViseDir(s);
        var on = s.ModsOn ? List().Where(m => m.Enabled && !m.Coop).ToList() : new();

        // What each mod on puts where: (source, destination, the folder it goes under, a settings file).
        var want = new Dictionary<string, (string src, string root)>(StringComparer.OrdinalIgnoreCase);
        var keep = new List<(string src, string dst, string root)>();
        void Add(string src, string dst, string root, bool settings)
        {
            if (settings) { keep.Add((src, dst, root)); return; }
            // Someone's own file of that name: theirs stays.
            if (File.Exists(dst) && !oldFiles.Contains(dst) && !want.ContainsKey(dst)) return;
            want[dst] = (src, root);
        }
        foreach (var m in on)
        {
            if (m.Vise)
            {
                if (vise == null) continue;
                var src = Path.GetFullPath(Path.Combine(Lib(m.Repo), m.Payload));
                if (!Directory.Exists(src)) continue;
                foreach (var (f, rel) in ViseFiles(src, m.Layout))
                    Add(f, Path.Combine(vise, rel), vise, IsSettings(rel));
                continue;
            }
            // The folder for the runtime in use: a release laid out for several (for-VODKA, for-Darner)
            // serves both, so changing runtime needs no new download.
            var content = Path.Combine(Lib(m.Repo), "content");
            var from = (Directory.Exists(content) ? PickPayload(content, family) : null) ?? Path.GetFullPath(Path.Combine(Lib(m.Repo), m.Payload));
            if (!Directory.Exists(from)) continue;
            // VIctory loads only .dll files: an .asi (a DLL by another name) goes in as .dll, unless the
            // mod brings its own script hook (ViceHook), which loads the .asi files beside it itself.
            var hosted = family == "victory" && File.Exists(Path.Combine(from, "ViceHook.dll"));
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(from, f);
                var top = !rel.Contains(Path.DirectorySeparatorChar);
                // Sources and docs stay in the library; a Windows proxy DLL is never loaded as a mod.
                if (!top && SkipDir.IsMatch(Path.GetDirectoryName(rel)!)) continue;
                if (top && rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && Proxies.Contains(Path.GetFileNameWithoutExtension(rel))) continue;
                if (top && family == "victory" && !hosted && rel.EndsWith(".asi", StringComparison.OrdinalIgnoreCase))
                    rel = Path.ChangeExtension(rel, ".dll");
                Add(f, Path.Combine(dir, rel), dir, false);
            }
        }

        foreach (var f in old.Files.Where(f => !want.ContainsKey(f)))
            try { if (File.Exists(f)) File.Delete(f); } catch (Exception ex) { Log.Write("mod sync: " + ex.Message); }
        foreach (var d in old.Dirs.OrderByDescending(d => d.Length))
            try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }

        var now = new Placed { Dir = dir };
        var dirs = new HashSet<string>(old.Dirs.Where(Directory.Exists), StringComparer.OrdinalIgnoreCase);
        void Parent(string dst, string root)
        {
            var parent = Path.GetDirectoryName(dst)!;
            if (Directory.Exists(parent)) return;
            if (!Directory.Exists(root)) dirs.Add(root);
            for (var p = parent; p.Length > root.Length && !Directory.Exists(p); p = Path.GetDirectoryName(p)!) dirs.Add(p);
            Directory.CreateDirectory(parent);
        }
        foreach (var (dst, (src, root)) in want)
        {
            try
            {
                if (!Same(src, dst))
                {
                    Parent(dst, root);
                    // Never written over: a hard link would carry the change into the library's copy.
                    if (File.Exists(dst)) File.Delete(dst);
                    if (!CreateHardLink(dst, src, IntPtr.Zero)) File.Copy(src, dst);
                }
                now.Files.Add(dst);
            }
            catch (Exception ex) { Log.Write($"mod sync: {dst}: {ex.Message}"); if (File.Exists(dst)) now.Files.Add(dst); }
        }
        foreach (var (src, dst, root) in keep)
            try { if (!File.Exists(dst)) { Parent(dst, root); File.Copy(src, dst); } } catch (Exception ex) { Log.Write("mod sync: " + ex.Message); }
        now.Dirs = dirs.ToList();
        Directory.CreateDirectory(Root);
        File.WriteAllText(PlacedFile, JsonSerializer.Serialize(now, Json));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string link, string target, IntPtr security);

    /// <summary>The destination is the source already: the same size and time (a hard link, or a copy, which keeps the time).</summary>
    static bool Same(string src, string dst)
    {
        var a = new FileInfo(src);
        var b = new FileInfo(dst);
        return b.Exists && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc;
    }

    /// <summary>A settings file VISE or a mod keeps changing: put in once, then left to the person.</summary>
    static bool IsSettings(string rel) =>
        rel.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)
        || rel.Split(Path.DirectorySeparatorChar).Any(p => p.Equals(".data", StringComparison.OrdinalIgnoreCase));

    // What of VISE's own release goes beside the exe; its installer, docs, SDK and tools stay in the library.
    static readonly string[] ViseCoreDirs = { "plugins", "scripts", "profiles" };
    // The folders VISE loads mods from, beside the exe: plugins (.asi), scripts (.luau), mods (loose files).
    static readonly string[] ViseModDirs = { "plugins", "scripts", "mods" };

    /// <summary>Each file of a VISE layout and where it goes, relative to the folder beside the exe.</summary>
    static IEnumerable<(string file, string rel)> ViseFiles(string src, string layout)
    {
        if (layout == "vise-core")
        {
            foreach (var f in Directory.EnumerateFiles(src))
                if (Regex.IsMatch(Path.GetFileName(f), @"\.(dll|ini|json)$", RegexOptions.IgnoreCase)) yield return (f, Path.GetFileName(f));
        }
        // A mod laid out as VISE's folder (plugins\, scripts\): those folders as they are.
        // Otherwise loose .luau scripts, which go in scripts\.
        var tree = layout == "vise-core" ? ViseCoreDirs : ViseModDirs;
        if (layout == "vise-core" || tree.Any(d => Directory.Exists(Path.Combine(src, d))))
        {
            foreach (var d in tree)
            {
                var sub = Path.Combine(src, d);
                if (!Directory.Exists(sub)) continue;
                foreach (var f in Directory.EnumerateFiles(sub, "*", SearchOption.AllDirectories))
                    yield return (f, Path.GetRelativePath(src, f));
            }
            yield break;
        }
        foreach (var f in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
            yield return (f, Path.Combine("scripts", Path.GetRelativePath(src, f)));
    }

    /// <summary>VISE's own folder in its release: the one with vise_core.dll.</summary>
    static string? ViseCore(string content) =>
        Directory.EnumerateFiles(content, "vise_core.dll", SearchOption.AllDirectories).Select(Path.GetDirectoryName).OrderBy(d => d!.Length).FirstOrDefault();

    /// <summary>
    /// A mod for VISE: one with .luau scripts. Its root is the folder that holds its scripts\ folder (laid
    /// out like VISE's own: plugins\, scripts\), or, with no scripts\ folder, the folder of its scripts.
    /// Null for any other mod.
    /// </summary>
    static string? ViseRoot(string content)
    {
        var luau = Directory.EnumerateFiles(content, "*.luau", SearchOption.AllDirectories).ToList();
        if (luau.Count == 0) return null;
        var scripts = Directory.EnumerateDirectories(content, "scripts", SearchOption.AllDirectories)
            .Where(d => luau.Any(f => f.StartsWith(d + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(d => d.Length).FirstOrDefault();
        if (scripts != null) return Path.GetDirectoryName(scripts);
        return luau.Select(Path.GetDirectoryName).OrderBy(d => d!.Length).First();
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
                .Select(a => (a, score: Score(a.name, family) + (a.name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? 1 : 0) - (Partial.IsMatch(a.name) ? 3 : 0)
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

    internal static async Task DownloadAsync(string url, string file, CancellationToken ct, Action<int>? percent = null)
    {
        using var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        var size = res.Content.Headers.ContentLength;
        if (size > MaxBytes) throw new InvalidOperationException("too big");
        var shown = -1;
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
            if (percent != null && size > 0 && (int)(total * 100 / size.Value) is var pc && pc != shown) percent(shown = pc);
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
