using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>A build the person added by its GitHub link: SanLauncher downloads its source, works out which
/// executable it makes and how it starts, and then builds it like the known ones.</summary>
public sealed class CustomRuntime
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Repo { get; set; } = "";
    public string Exe { get; set; } = "";
    public string Package { get; set; } = "";
    /// <summary>"larp" (larp, VODKA and their forks: `run`, settings.ini, env switches) or "victory".</summary>
    public string Family { get; set; } = "larp";
    /// <summary>The prefix of its env switches: LARP_ for larp and VODKA, KOVAK_ for Project Kovak...</summary>
    public string EnvPrefix { get; set; } = "LARP_";
}

public static partial class CustomRuntimes
{
    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?github\.com/([A-Za-z0-9-]{1,39})/([A-Za-z0-9._-]{1,100}?)(?:\.git)?(?:[/?#].*)?$")]
    private static partial Regex GithubUrl();
    [GeneratedRegex(@"^([A-Za-z0-9-]{1,39})/([A-Za-z0-9._-]{1,100})$")]
    private static partial Regex OwnerRepo();
    [GeneratedRegex(@"\[package\][^\[]*?\bname\s*=\s*""([^""]+)""", RegexOptions.Singleline)]
    private static partial Regex PackageName();
    [GeneratedRegex(@"\[\[bin\]\][^\[]*?\bname\s*=\s*""([^""]+)""", RegexOptions.Singleline)]
    private static partial Regex BinName();
    [GeneratedRegex(@"""([A-Z][A-Z0-9]{1,15})_(?:GAME_DIR|DATA_DIR|CACHE_DIR|MODS_DIR|NO_MODS|UPSCALER|CONTROLS|PROMPTS|RESOLUTION|FRAME_RATE)""")]
    private static partial Regex EnvSwitch();

    static readonly string[] SkipDirs = { "target", ".git", "vendor", "third-party", "third_party", "node_modules", "linux", "docs", "tests", "benches", "examples" };

    /// <summary>"owner/repo" from a GitHub link (or "owner/repo" typed as is), or null.</summary>
    public static string? ParseRepo(string text)
    {
        text = (text ?? "").Trim();
        var m = GithubUrl().Match(text);
        if (m.Success) return m.Groups[1].Value + "/" + m.Groups[2].Value;
        m = OwnerRepo().Match(text);
        return m.Success ? text : null;
    }

    public static string IdFor(string repo) => "gh-" + Regex.Replace(repo.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

    public static RuntimeKind ToKind(CustomRuntime c) =>
        new(c.Id, c.Name, "NVIDIA · AMD", c.Repo, false, c.Exe, c.Package, Family: c.Family, EnvPrefix: c.EnvPrefix, Added: true);

    /// <summary>Makes the added builds known to <see cref="Runtime.Kinds"/>.</summary>
    public static void Register(Settings s) => Runtime.Custom = s.CustomRuntimes.Select(ToKind).ToList();

    /// <summary>Downloads (or updates) the repository's source and adds it. A repository SanLauncher already knows
    /// gives that build instead. Returns the runtime id to build.</summary>
    public static async Task<string> AddAsync(Settings s, string repo, CancellationToken ct)
    {
        var known = Runtime.Kinds.FirstOrDefault(k => k.Repo.Equals(repo, StringComparison.OrdinalIgnoreCase));
        if (known != null && !known.Added) return known.Id;
        if (VictoryBuilder.Find("git.exe") is not { } git) throw new InvalidOperationException(L.F("NeedTools", "Git (git-scm.com)"));

        // The repository as GitHub names it (its case, whether it exists).
        using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher");
            using var r = await http.GetAsync("https://api.github.com/repos/" + repo, ct);
            if ((int)r.StatusCode is 404 or 451) throw new InvalidOperationException(L.F((int)r.StatusCode == 451 ? "AddBlocked" : "AddNotFound", repo));
            if (r.IsSuccessStatusCode)
            {
                var j = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
                repo = (string?)j?["full_name"] ?? repo;
            }
        }

        var dir = Path.Combine(Settings.Home, repo.Replace('/', '_'));
        if (Directory.Exists(Path.Combine(dir, ".git")))
            await Git(git, ct, "-C", dir, "pull", "--ff-only");
        else
        {
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()) throw new InvalidOperationException(L.F("AddFolderBusy", dir));
            await Git(git, ct, "clone", "--depth", "1", "https://github.com/" + repo + ".git", dir);
        }

        var (exe, package, family, prefix) = await Task.Run(() => Detect(dir, repo.Split('/')[1]), ct);
        var id = IdFor(repo);
        s.CustomRuntimes.RemoveAll(c => c.Id == id);
        s.CustomRuntimes.Add(new CustomRuntime { Id = id, Name = repo.Split('/')[1], Repo = repo, Exe = exe, Package = package, Family = family, EnvPrefix = prefix });
        Register(s);
        s.Save();
        Log.Write($"runtime.add: {repo} -> {exe} (-p {package}, {family}, {prefix})");
        return id;
    }

    static async Task Git(string git, CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo(git) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync(ct);
        _ = p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0)
        {
            var last = (await err).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";
            throw new InvalidOperationException(L.F("AddGitFail", last));
        }
    }

    static IEnumerable<string> Files(string root, string pattern, int depth)
    {
        IEnumerable<string> here;
        try { here = Directory.EnumerateFiles(root, pattern); } catch { yield break; }
        foreach (var f in here) yield return f;
        if (depth <= 0) yield break;
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(root); } catch { yield break; }
        foreach (var d in dirs)
        {
            if (SkipDirs.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) continue;
            foreach (var f in Files(d, pattern, depth - 1)) yield return f;
        }
    }

    /// <summary>Which binary the repository makes for running the game, from its Cargo files, and the env
    /// prefix its switches use.</summary>
    public static (string Exe, string Package, string Family, string Prefix) Detect(string dir, string repoName)
    {
        var bins = new List<(string Bin, string Package, string Desc)>();
        foreach (var toml in Files(dir, "Cargo.toml", 3))
        {
            var text = File.ReadAllText(toml);
            var pkg = PackageName().Match(text);
            if (!pkg.Success) continue;
            var desc = Regex.Match(text, @"\bdescription\s*=\s*""([^""]*)""").Groups[1].Value;
            var named = BinName().Matches(text).Select(m => m.Groups[1].Value).ToList();
            if (named.Count == 0 && File.Exists(Path.Combine(Path.GetDirectoryName(toml)!, "src", "main.rs"))) named.Add(pkg.Groups[1].Value);
            foreach (var b in named) bins.Add((b, pkg.Groups[1].Value, desc));
        }
        if (bins.Count == 0) throw new InvalidOperationException(L.T("AddNoBin"));
        var key = Regex.Replace(repoName.ToLowerInvariant(), "^project[-_]?", "");
        int Score((string Bin, string Package, string Desc) b)
        {
            var n = b.Bin.ToLowerInvariant();
            var s = 0;
            if (n is "victory" or "larp" or "vodka") s += 10;
            if (n == key || key.Contains(n) || n.Contains(key)) s += 8;
            if (Regex.IsMatch(b.Desc, @"\brun\b", RegexOptions.IgnoreCase)) s += 3;
            if (Regex.IsMatch(n, "launcher|tool|xtask|test|bench|helper|replace|gen|build|bake|dump|probe|cli-")) s -= 10;
            return s;
        }
        var best = bins.OrderByDescending(Score).ThenBy(b => b.Bin.Length).First();
        var family = best.Bin.Equals("victory", StringComparison.OrdinalIgnoreCase) ? "victory" : "larp";

        // The prefix most used by its env switches (LARP_GAME_DIR, KOVAK_DATA_DIR...).
        var counts = new Dictionary<string, int>();
        var read = 0;
        foreach (var rs in Files(dir, "*.rs", 5))
        {
            if (++read > 4000) break;
            string text;
            try { text = File.ReadAllText(rs); } catch { continue; }
            foreach (Match m in EnvSwitch().Matches(text)) counts[m.Groups[1].Value] = counts.GetValueOrDefault(m.Groups[1].Value) + 1;
        }
        var prefix = counts.Count > 0 ? counts.OrderByDescending(kv => kv.Value).First().Key + "_" : "LARP_";
        return (best.Bin + ".exe", best.Package, family, prefix);
    }
}
