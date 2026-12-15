using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>The git checkout a victory.exe was built in.</summary>
public sealed record Checkout(string Dir, string Repo, string Branch, string Commit);

/// <summary>Is the VIctory in use behind its GitHub repository, and bringing it up to date.</summary>
public static partial class Updates
{
    [GeneratedRegex(@"url\s*=\s*\S*github\.com[/:]([^/\s]+/[^/\s]+?)(?:\.git)?\s")]
    private static partial Regex RemoteUrl();

    /// <summary>The checkout above victory.exe (target\release\victory.exe → the repository root), if it is one.</summary>
    public static Checkout? Find(string exe)
    {
        if (!Paths.VictoryOk(exe)) return null;
        var dir = Path.GetDirectoryName(exe);
        for (int i = 0; i < 5 && dir != null; i++, dir = Path.GetDirectoryName(dir))
        {
            var git = Path.Combine(dir, ".git");
            if (!Directory.Exists(git)) continue;
            try
            {
                var m = RemoteUrl().Match(File.ReadAllText(Path.Combine(git, "config")) + "\n");
                if (!m.Success) return null;
                var head = File.ReadAllText(Path.Combine(git, "HEAD")).Trim();
                string branch = "main", commit;
                if (head.StartsWith("ref: "))
                {
                    var name = head[5..];
                    branch = name.Replace("refs/heads/", "");
                    var loose = Path.Combine(git, name.Replace('/', Path.DirectorySeparatorChar));
                    commit = File.Exists(loose) ? File.ReadAllText(loose).Trim()
                        : File.ReadLines(Path.Combine(git, "packed-refs")).FirstOrDefault(l => l.EndsWith(" " + name))?.Split(' ')[0] ?? "";
                }
                else commit = head;
                return commit.Length >= 7 ? new Checkout(dir, m.Groups[1].Value, branch, commit) : null;
            }
            catch { return null; }
        }
        return null;
    }

    static HttpClient Http()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>
    /// How many commits the branch on GitHub has that this checkout does not, and the newest of them
    /// (GitHub's compare API: the local commit ... the branch).
    /// </summary>
    public static async Task<object> CheckAsync(Checkout c, CancellationToken ct)
    {
        using var http = Http();
        var r = await http.GetAsync($"https://api.github.com/repos/{c.Repo}/compare/{c.Commit}...{c.Branch}", ct);
        if (!r.IsSuccessStatusCode)
            throw new InvalidOperationException($"GitHub ({(int)r.StatusCode}): {c.Repo}");
        var j = JsonNode.Parse(await r.Content.ReadAsStringAsync(ct));
        var ahead = (int?)j?["ahead_by"] ?? 0;
        var commits = (j?["commits"]?.AsArray() ?? new JsonArray())
            .Reverse()
            .Take(25)
            .Select(x => new
            {
                title = ((string?)x?["commit"]?["message"] ?? "").Split('\n')[0],
                who = (string?)x?["commit"]?["author"]?["name"] ?? "",
                when = DateTime.TryParse((string?)x?["commit"]?["author"]?["date"], out var d) ? d.ToLocalTime().ToString("dd/MM · HH:mm") : "",
            })
            .ToList();
        var latest = (string?)j?["commits"]?.AsArray().LastOrDefault()?["sha"];
        return new
        {
            available = ahead > 0,
            behind = ahead,
            repo = c.Repo,
            branch = c.Branch,
            local = c.Commit[..7],
            remote = latest?.Length >= 7 ? latest[..7] : c.Commit[..7],
            commits,
            url = $"https://github.com/{c.Repo}/compare/{c.Commit[..7]}...{c.Branch}",
        };
    }

    /// <summary>
    /// Keeps a copy of the current victory.exe, then opens a console that sets local changes aside
    /// (git stash), pulls the branch and builds it. The window stays open to show how it went.
    /// </summary>
    public static Process Start(Checkout c, string exe)
    {
        var kind = Runtime.ForExe(exe, "");
        var backup = Path.Combine(Paths.BackupDir, $"{kind.Package}-{c.Commit[..7]}.exe");
        if (!File.Exists(backup)) File.Copy(exe, backup);
        var script = Path.Combine(Settings.Home, "update-victory.cmd");
        File.WriteAllText(script, string.Join("\r\n", new[]
        {
            "@echo off",
            "setlocal",
            $"echo SanLauncher: updating {c.Repo} ({c.Branch}) in {c.Dir}",
            $"echo The current {kind.Exe} is kept in {backup}",
            $"cd /d \"{c.Dir}\" || goto :fail",
            "git diff --quiet || git stash push -m \"SanLauncher: local changes before an update\" || goto :fail",
            $"git pull --ff-only origin {c.Branch} || goto :fail",
            $"cargo build --release --locked -p {kind.Package} || cargo build --release -p {kind.Package} || goto :fail",
            "echo.",
            "echo Up to date. Preload the shaders once (SanLauncher, Settings) before playing.",
            "pause",
            "exit /b 0",
            ":fail",
            "echo.",
            $"echo The update did not finish. Read the lines above; the old {kind.Exe} is in the backups folder.",
            "pause",
            "exit /b 1",
        }));
        return Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"\"{script}\"\"") { UseShellExecute = true })!;
    }
}
