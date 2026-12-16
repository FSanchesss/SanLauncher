using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>
/// Story-mode co-op with friends: Menyoo DX12's co-op (MIT, github.com/joeplenty/menyoo-dx12) loaded by
/// VODKA from a folder of its own, with a copy of the saves of its own. The normal game is untouched:
/// there the mods stay as the Mods page has them (off by default).
///   Settings.Home\coop\mods  MenyooDX12.dll + menyooStuff\ (rvas.json, names.json, menyooConfig.ini...)
///   Settings.Home\coop\data  copied from the normal data folder the first time, so the mod never writes
///                            to the main saves.
/// The files come either from a folder that holds MenyooDX12.dll and menyooStuff\ (a build of the
/// reviewed source: <see cref="InstallFrom"/>) or from Menyoo's official release, installed from the Mods
/// page (<see cref="InstallReleaseAsync"/>, its zip checked against the release's SHA256SUMS.txt).
/// Either way the Mods page lists it as installed, but it never goes into the normal game's mods folder.
/// </summary>
public static class Coop
{
    /// <summary>The co-op mod's repository, as PortWatch's catalogue names it.</summary>
    public const string Repo = "joeplenty/menyoo-dx12";
    public static bool IsRepo(string repo) => repo.Equals(Repo, StringComparison.OrdinalIgnoreCase);
    public const string Dll = "MenyooDX12.dll";
    const string Stuff = "menyooStuff";
    static readonly string[] Needed = { "rvas.json", "names.json" };

    public static string Root => Path.Combine(Settings.Home, "coop");
    public static string ModsDir => Path.Combine(Root, "mods");
    public static string DataDir => Path.Combine(Root, "data");
    static string InfoFile => Path.Combine(Root, "installed.json");

    public sealed class Info
    {
        public string Source { get; set; } = "";
        public DateTime Installed { get; set; }
        public string DllDate { get; set; } = "";
    }

    public static bool Installed =>
        File.Exists(Path.Combine(ModsDir, Dll)) && Needed.All(n => File.Exists(Path.Combine(ModsDir, Stuff, n)));

    static Info? ReadInfo()
    {
        try { return File.Exists(InfoFile) ? JsonSerializer.Deserialize<Info>(File.ReadAllText(InfoFile)) : null; }
        catch { return null; }
    }

    /// <summary>A folder holds the co-op files: MenyooDX12.dll and menyooStuff\ with the game's addresses.</summary>
    public static bool IsSource(string dir) =>
        !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, Dll)) && Needed.All(n => File.Exists(Path.Combine(dir, Stuff, n)));

    public static object State(Settings s)
    {
        var info = ReadInfo();
        var src = s.CoopSource;
        return new
        {
            installed = Installed,
            when = info?.Installed.ToString("dd/MM/yy · HH:mm") ?? "",
            // An update is there when the source folder's DLL is newer than the one installed.
            update = Installed && IsSource(src) && File.GetLastWriteTimeUtc(Path.Combine(src, Dll)) > File.GetLastWriteTimeUtc(Path.Combine(ModsDir, Dll)),
            hasSource = IsSource(src),
            vodka = Runtime.ForExe(s.VictoryExe, s.Runtime).IsVodka,
            savesCopied = Directory.Exists(Path.Combine(DataDir, Paths.TitleId, "saves")),
        };
    }

    /// <summary>
    /// Copies the co-op files from <paramref name="src"/> into the co-op mods folder. The player's own
    /// Menyoo settings (menyooConfig.ini, keybinds.ini, saved outfits and vehicles) already there stay.
    /// </summary>
    public static void InstallFrom(Settings s, string src, string? tag = null)
    {
        if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
        if (!IsSource(src)) throw new InvalidOperationException(L.T("CoopBadFolder"));
        Directory.CreateDirectory(ModsDir);
        File.Copy(Path.Combine(src, Dll), Path.Combine(ModsDir, Dll), true);
        var from = Path.Combine(src, Stuff);
        var to = Path.Combine(ModsDir, Stuff);
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(from, f);
            if (rel.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) continue; // the source's own run logs
            var dest = Path.Combine(to, rel);
            var keep = rel.Equals("menyooConfig.ini", StringComparison.OrdinalIgnoreCase) || rel.Equals("keybinds.ini", StringComparison.OrdinalIgnoreCase);
            if (keep && File.Exists(dest)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, true);
        }
        // Menyoo in the launcher's language, when nothing set it yet (no BOM: Menyoo reads plain UTF-8).
        var cfg = Path.Combine(to, "menyooConfig.ini");
        if (!File.Exists(cfg) && L.I.Lang == "pt")
            File.WriteAllText(cfg, "[settings]\r\nlanguage = pt-BR\r\n", new UTF8Encoding(false));
        // A folder of the person's own is remembered for updates; a release unpacked in a temporary folder is not.
        if (tag == null) { s.CoopSource = src; s.Save(); }
        File.WriteAllText(InfoFile, JsonSerializer.Serialize(new Info
        {
            Source = src,
            Installed = DateTime.Now,
            DllDate = File.GetLastWriteTimeUtc(Path.Combine(src, Dll)).ToString("o"),
        }));
        ModStore.RegisterCoop(tag ?? L.T("CoopLocal"));
        Log.Write("coop: installed from " + src);
    }

    /// <summary>Takes the co-op files away (its saves stay) and from the Mods page's list.</summary>
    public static void Remove()
    {
        if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
        if (Directory.Exists(ModsDir)) Directory.Delete(ModsDir, true);
        if (File.Exists(InfoFile)) File.Delete(InfoFile);
        Log.Write("coop: removed");
    }

    static readonly HttpClient Http = MakeHttp();
    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher");
        return h;
    }

    /// <summary>
    /// Menyoo DX12's newest release: its Windows zip, checked against the SHA256SUMS.txt published with it,
    /// laid out the way VODKA loads it (MenyooDX12.dll from bins\both, menyooStuff from the zip's root;
    /// the rest of the zip, other loaders and add-ons, stays out). Returns the release's tag.
    /// </summary>
    public static async Task<string> InstallReleaseAsync(Settings s, Action<string> progress, CancellationToken ct)
    {
        if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
        progress(L.T("ModFinding"));
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases?per_page=5");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await Http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(L.T("ModNoRelease") + $" (GitHub {(int)res.StatusCode})");
        var releases = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))?.AsArray() ?? new JsonArray();
        foreach (var rel in releases)
        {
            if ((bool?)rel?["draft"] == true) continue;
            var assets = (rel?["assets"]?.AsArray() ?? new JsonArray())
                .Select(a => (name: (string?)a?["name"] ?? "", url: (string?)a?["browser_download_url"] ?? ""))
                .Where(a => a.url.StartsWith("https://github.com/" + Repo + "/", StringComparison.OrdinalIgnoreCase)).ToList();
            var zip = assets.FirstOrDefault(a => Regex.IsMatch(a.name, @"^Menyoo-DX12-.*Windows-x64\.zip$", RegexOptions.IgnoreCase));
            var sums = assets.FirstOrDefault(a => a.name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
            // A release without its checksums is skipped: nothing unchecked is installed.
            if (zip.url == null || zip.url.Length == 0 || sums.url == null || sums.url.Length == 0) continue;
            var tag = (string?)rel?["tag_name"] ?? "";

            var sumsText = await Http.GetStringAsync(sums.url, ct);
            var want = SumFor(sumsText, zip.name) ?? throw new InvalidOperationException(L.T("CoopNoSum"));

            var tmp = Path.Combine(Root, "download");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            try
            {
                var file = Path.Combine(tmp, zip.name);
                progress(L.T("ModDownloading"));
                await ModStore.DownloadAsync(zip.url, file, ct);
                string got;
                await using (var f = File.OpenRead(file)) got = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
                if (!got.Equals(want, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(L.T("CoopBadSum"));
                progress(L.T("ModExtracting"));
                InstallZip(s, file, tag);
                return tag;
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
        throw new InvalidOperationException(L.T("ModNoRelease"));
    }

    /// <summary>The expected SHA256 of a file, from a SHA256SUMS.txt ("hash  name" lines).</summary>
    public static string? SumFor(string sumsText, string name) =>
        sumsText.Split('\n').Select(l => l.Trim().Split((char[])[' ', '\t', '*'], StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(p => p.Length >= 2 && p[^1].Equals(name, StringComparison.OrdinalIgnoreCase))?[0];

    /// <summary>
    /// A checked release zip laid out for VODKA. Only MenyooDX12.dll (from bins\both) and menyooStuff\ come out
    /// of it: the zip's DLL-proxy loaders for other setups (version.dll, dxgi.dll) are never written to disk,
    /// since SanLauncher does not use them and antivirus programs flag that kind of loader.
    /// </summary>
    public static void InstallZip(Settings s, string file, string tag)
    {
        var tmp = Path.GetDirectoryName(file)!;
        var stage = Path.Combine(tmp, "stage");
        Directory.CreateDirectory(stage);
        var root = Path.GetFullPath(stage) + Path.DirectorySeparatorChar;
        using (var z = ZipFile.OpenRead(file))
        {
            static string Norm(string n) => n.Replace('\\', '/');
            var dll = z.Entries.Where(e => Path.GetFileName(Norm(e.FullName)).Equals(Dll, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => Regex.IsMatch(Norm(e.FullName), "(^|/)both/", RegexOptions.IgnoreCase)).FirstOrDefault();
            // The menyooStuff folder that holds the game's addresses (the shallowest, if there are several).
            var stuff = z.Entries.Select(e => Norm(e.FullName))
                .Select(n => Regex.Match(n, "^(.*?(?:^|/)" + Stuff + "/)" + "(?:rvas|names)\\.json$", RegexOptions.IgnoreCase))
                .Where(m => m.Success).Select(m => m.Groups[1].Value)
                .GroupBy(p => p, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() >= Needed.Length).Select(g => g.Key)
                .OrderBy(p => p.Length).FirstOrDefault();
            if (dll == null || stuff == null) throw new InvalidOperationException(L.T("ModNoBinary"));
            long total = 0;
            void Put(ZipArchiveEntry e, string rel)
            {
                var dst = Path.GetFullPath(Path.Combine(stage, rel));
                if (!dst.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return;
                total += e.Length;
                if (total > 600L << 20) throw new InvalidOperationException("too big");
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                e.ExtractToFile(dst, true);
            }
            Put(dll, Dll);
            foreach (var e in z.Entries)
            {
                var n = Norm(e.FullName);
                if (n.EndsWith('/') || !n.StartsWith(stuff, StringComparison.OrdinalIgnoreCase)) continue;
                // Menyoo's data and settings only: no program files from inside menyooStuff either.
                if (Regex.IsMatch(n, @"\.(dll|asi|exe)$", RegexOptions.IgnoreCase)) continue;
                Put(e, Path.Combine(Stuff, n[stuff.Length..]));
            }
        }
        File.Delete(file);
        // Menyoo's settings start from its example file, in the launcher's language.
        var cfg = Path.Combine(stage, Stuff, "menyooConfig.ini");
        var example = Path.Combine(stage, Stuff, "menyooConfig.example.ini");
        if (!File.Exists(cfg) && File.Exists(example)) File.Copy(example, cfg);
        if (File.Exists(cfg) && L.I.Lang == "pt") SetLanguage(cfg, "pt-BR");
        InstallFrom(s, stage, tag);
    }

    /// <summary>language = ... under [settings] (written without a BOM: Menyoo reads plain UTF-8).</summary>
    static void SetLanguage(string ini, string lang)
    {
        var lines = File.ReadAllLines(ini).ToList();
        var sec = lines.FindIndex(l => l.Trim().Equals("[settings]", StringComparison.OrdinalIgnoreCase));
        if (sec < 0) { lines.Add("[settings]"); lines.Add("language = " + lang); }
        else
        {
            var end = lines.FindIndex(sec + 1, l => l.TrimStart().StartsWith('['));
            if (end < 0) end = lines.Count;
            var at = lines.FindIndex(sec + 1, end - sec - 1, l => Regex.IsMatch(l, @"^\s*;?\s*language\s*=", RegexOptions.IgnoreCase));
            if (at >= 0) lines[at] = "language = " + lang; else lines.Insert(sec + 1, "language = " + lang);
        }
        File.WriteAllLines(ini, lines, new UTF8Encoding(false));
    }

    /// <summary>The co-op saves: a copy of the normal data folder, made once.</summary>
    public static void EnsureData(Settings s)
    {
        if (Directory.Exists(Path.Combine(DataDir, Paths.TitleId, "saves"))) return;
        var from = Paths.DataDir(s);
        Directory.CreateDirectory(DataDir);
        if (!Directory.Exists(from)) return;
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(DataDir, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, true);
        }
        Log.Write("coop: saves copied from " + from);
    }

    /// <summary>The switches a co-op start changes over a normal VODKA start.</summary>
    public static void Apply(IDictionary<string, string?> env)
    {
        env.Remove("LARP_NO_MODS");
        env["LARP_NO_MODS"] = "0";
        env["LARP_MODS_DIR"] = ModsDir;
        env["LARP_DATA_DIR"] = DataDir;
    }
}
