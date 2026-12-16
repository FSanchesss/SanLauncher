using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace SanLauncher.Core;

/// <summary>A newer SanLauncher on its GitHub releases, and swapping this exe for it.</summary>
public static class SelfUpdate
{
    /// <summary>Where SanLauncher's own releases are published.</summary>
    public const string Repo = "FSanchesss/SanLauncher";
    public const string Page = "https://github.com/" + Repo + "/releases/latest";
    const string Asset = "SanLauncher.exe";

    public sealed record Release(Version Version, string Tag, string Url, long Size, string? Sha256, string Page, string Notes);

    public static Version Current => typeof(SelfUpdate).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, Asset);
    static string Old => Exe + ".old";

    static HttpClient Http(int seconds)
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(seconds) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher/" + Current);
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// <summary>The latest published release (pre-releases and drafts are never offered), or null.</summary>
    public static async Task<Release?> LatestAsync(CancellationToken ct)
    {
        using var http = Http(15);
        var j = JsonNode.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct));
        return j == null || (bool?)j["prerelease"] == true ? null : Parse(j);
    }

    /// <summary>
    /// The newest pre-release (a test version), or null. Never part of the update notice: it is offered
    /// only in Settings, to whoever goes there for it.
    /// </summary>
    public static async Task<Release?> PreAsync(CancellationToken ct)
    {
        using var http = Http(15);
        var list = JsonNode.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases?per_page=20", ct))?.AsArray() ?? new JsonArray();
        return list.Where(j => j != null && (bool?)j["prerelease"] == true).Select(j => Parse(j!)).OfType<Release>()
            .OrderByDescending(r => r.Version).FirstOrDefault();
    }

    /// <summary>A release's version and its SanLauncher.exe; null for a draft or a release without one.</summary>
    static Release? Parse(JsonNode j)
    {
        if ((bool?)j["draft"] == true) return null;
        var tag = (string?)j["tag_name"] ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V').Split('-')[0], out var v)) return null;
        var asset = j["assets"]?.AsArray().FirstOrDefault(a => string.Equals((string?)a?["name"], Asset, StringComparison.OrdinalIgnoreCase));
        var url = (string?)asset?["browser_download_url"];
        if (url == null || !url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) return null;
        var digest = (string?)asset?["digest"];
        var sha = digest != null && digest.StartsWith("sha256:") ? digest[7..].ToLowerInvariant() : null;
        return new Release(new Version(v.Major, v.Minor, Math.Max(0, v.Build)), tag, url, (long?)asset?["size"] ?? 0, sha,
            (string?)j["html_url"] ?? Page, (string?)j["body"] ?? "");
    }

    /// <summary>The release if it is newer than this exe.</summary>
    public static async Task<Release?> CheckAsync(CancellationToken ct)
    {
        var r = await LatestAsync(ct);
        return r != null && r.Version > Current ? r : null;
    }

    /// <summary>Downloads the release beside this exe, checks it, and swaps the files. Windows lets a running exe be
    /// renamed, so this exe moves to SanLauncher.exe.old and the new one takes its name; the caller then starts it
    /// and closes. Returns the path to start.</summary>
    public static async Task<string> InstallAsync(Release r, IProgress<int>? progress, CancellationToken ct)
    {
        var exe = Exe;
        var dir = Path.GetDirectoryName(exe)!;
        var part = Path.Combine(dir, Asset + ".download");
        try
        {
            using var http = Http(600);
            using (var resp = await http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? r.Size;
                if (total > 300L * 1024 * 1024) throw new InvalidOperationException(L.T("SelfBad"));
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(part);
                var buf = new byte[1 << 16];
                long got = 0; int n, last = -1;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    got += n;
                    if (got > 300L * 1024 * 1024) throw new InvalidOperationException(L.T("SelfBad"));
                    var pct = total > 0 ? (int)(got * 100 / total) : 0;
                    if (pct != last) { last = pct; progress?.Report(pct); }
                }
            }
            var info = new FileInfo(part);
            if (r.Size > 0 && info.Length != r.Size) throw new InvalidOperationException(L.T("SelfBad"));
            using (var f = File.OpenRead(part))
            {
                var head = new byte[2];
                if (f.Read(head, 0, 2) != 2 || head[0] != 'M' || head[1] != 'Z') throw new InvalidOperationException(L.T("SelfBad"));
                if (r.Sha256 != null)
                {
                    f.Position = 0;
                    if (Convert.ToHexString(await SHA256.HashDataAsync(f, ct)).ToLowerInvariant() != r.Sha256)
                        throw new InvalidOperationException(L.T("SelfBad"));
                }
            }
            if (File.Exists(Old)) File.Delete(Old);
            File.Move(exe, Old);
            try { File.Move(part, exe); }
            catch { File.Move(Old, exe); throw; }
            Log.Write($"self.update: {Current} -> {r.Version}");
            return exe;
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            throw;
        }
    }

    /// <summary>Starts the new exe, which waits for this process to close.</summary>
    public static void Restart(string exe)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        psi.ArgumentList.Add("--after-update");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        Process.Start(psi);
    }

    /// <summary>At start: wait for the old process after an update, then remove the old exe.</summary>
    public static void AfterStart(string[] args)
    {
        var at = Array.IndexOf(args, "--after-update");
        if (at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], out var pid))
        {
            try { using var p = Process.GetProcessById(pid); p.WaitForExit(15000); } catch { }
        }
        for (int i = 0; i < 5; i++)
        {
            try { if (File.Exists(Old)) File.Delete(Old); break; }
            catch { Thread.Sleep(400); }
        }
    }
}
