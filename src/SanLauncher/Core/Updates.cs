using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>
/// The git checkout an installation was built in. Target is the branch it follows on the remote: the local
/// branch's upstream, else a branch of the same name on the remote, else the remote's default branch.
/// </summary>
public sealed record Checkout(string Dir, string Repo, string Remote, string Branch, string Target, string Commit)
{
    public string TargetRef => $"{Remote}/{Target}";
}

/// <summary>Is an installation behind its GitHub repository, and bringing it up to date. Uses git itself
/// (fetch, then local refs), so GitHub's API rate limit never applies and local-only commits cannot break it.</summary>
public static partial class Updates
{
    [GeneratedRegex(@"github\.com[/:]([^/\s]+/[^/\s]+?)(?:\.git)?/?$")]
    private static partial Regex GithubRepo();

    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The repository root above the exe (target\release\x.exe → the checkout), if there is one.</summary>
    public static string? Root(string exe)
    {
        if (!Paths.VictoryOk(exe)) return null;
        var dir = Path.GetDirectoryName(exe);
        for (int i = 0; i < 5 && dir != null; i++, dir = Path.GetDirectoryName(dir))
            if (Directory.Exists(Path.Combine(dir, ".git"))) return dir;
        return null;
    }

    static async Task<(int Code, string Out)> Git(string dir, string args, CancellationToken ct, int seconds = 20)
    {
        var git = VictoryBuilder.Find("git.exe") ?? throw new InvalidOperationException(L.F("NeedTools", "Git (git-scm.com)"));
        var psi = new ProcessStartInfo(git, $"-C \"{dir}\" {args}")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GCM_INTERACTIVE"] = "never";
        using var p = Process.Start(psi)!;
        using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
        to.CancelAfter(TimeSpan.FromSeconds(seconds));
        var outTask = p.StandardOutput.ReadToEndAsync(to.Token);
        var errTask = p.StandardError.ReadToEndAsync(to.Token);
        try { await p.WaitForExitAsync(to.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException($"git {args.Split(' ')[0]}"); }
        var output = await outTask;
        var err = await errTask;
        return (p.ExitCode, (p.ExitCode == 0 ? output : output + err).Trim());
    }

    static async Task<string> GitOk(string dir, string args, CancellationToken ct, int seconds = 20)
    {
        var (code, output) = await Git(dir, args, ct, seconds);
        return code == 0 ? output : throw new InvalidOperationException($"git {args.Split(' ')[0]}: {output.Split('\n')[0]}");
    }

    /// <summary>Reads the checkout; with fetch, first brings the remote's refs and tags up to date (the work tree is not touched).</summary>
    public static async Task<(Checkout? Co, string? FetchError)> FindAsync(string exe, bool fetch, CancellationToken ct)
    {
        var dir = Root(exe);
        if (dir == null) return (null, null);
        var branch = await GitOk(dir, "rev-parse --abbrev-ref HEAD", ct);
        if (branch == "HEAD") branch = "";
        string remote = "", target = "";
        if (branch.Length > 0)
        {
            var (code, up) = await Git(dir, "rev-parse --abbrev-ref --symbolic-full-name @{u}", ct);
            var slash = up.IndexOf('/');
            if (code == 0 && slash > 0) { remote = up[..slash]; target = up[(slash + 1)..]; }
        }
        var remotes = (await GitOk(dir, "remote", ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (remote.Length == 0) remote = remotes.Contains("origin") ? "origin" : remotes.FirstOrDefault() ?? "";
        if (remote.Length == 0) return (null, null);
        var url = await GitOk(dir, $"remote get-url {remote}", ct);
        var m = GithubRepo().Match(url.Trim());
        var repo = m.Success ? m.Groups[1].Value : url.Trim();

        string? fetchError = null;
        if (fetch)
        {
            var (code, output) = await Git(dir, $"fetch {remote} --tags --quiet", ct, 180);
            if (code != 0) fetchError = output.Split('\n').FirstOrDefault(l => l.Length > 0) ?? "git fetch";
        }
        if (target.Length == 0)
        {
            if (branch.Length > 0 && (await Git(dir, $"rev-parse --verify --quiet refs/remotes/{remote}/{branch}", ct)).Code == 0) target = branch;
            else
            {
                var (code, head) = await Git(dir, $"symbolic-ref --short refs/remotes/{remote}/HEAD", ct);
                if (code != 0 && fetch && fetchError == null)
                {
                    await Git(dir, $"remote set-head {remote} --auto", ct, 60);
                    (code, head) = await Git(dir, $"symbolic-ref --short refs/remotes/{remote}/HEAD", ct);
                }
                if (code == 0 && head.StartsWith(remote + "/")) target = head[(remote.Length + 1)..];
                else foreach (var b in new[] { "main", "master" })
                    if ((await Git(dir, $"rev-parse --verify --quiet refs/remotes/{remote}/{b}", ct)).Code == 0) { target = b; break; }
            }
        }
        if (target.Length == 0) return (null, fetchError ?? "no remote branch");
        var commit = await GitOk(dir, "rev-parse HEAD", ct);
        return (new Checkout(dir, repo, remote, branch, target, commit), fetchError);
    }

    static async Task<string> Version(string dir, string rev, CancellationToken ct)
    {
        var (code, tag) = await Git(dir, $"describe --tags --abbrev=0 {rev}", ct);
        if (code == 0 && tag.Length > 0) return tag;
        return (await Git(dir, $"rev-parse --short {rev}", ct)).Out;
    }

    /// <summary>
    /// Where an installation stands against the branch it follows: versions (nearest tag, else short commit),
    /// commits it does not have yet, local commits that are not on the remote, and changed files in the folder.
    /// </summary>
    public static async Task<object> InspectAsync(string exe, bool fetch, CancellationToken ct)
    {
        if (VictoryBuilder.Find("git.exe") == null) return new { state = "nogit" };
        await Gate.WaitAsync(ct);
        try
        {
            var (c, fetchError) = await FindAsync(exe, fetch, ct);
            if (c == null) return new { state = fetchError == null ? "nocheckout" : "error", error = fetchError };
            var counts = (await GitOk(c.Dir, $"rev-list --left-right --count HEAD...{c.TargetRef}", ct)).Split('\t', ' ');
            int ahead = int.Parse(counts[0]), behind = int.Parse(counts[^1]);
            var log = behind == 0 ? "" : await GitOk(c.Dir, $"log -n 30 --format=%s%x1f%an%x1f%cI HEAD..{c.TargetRef}", ct);
            var commits = log.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l =>
            {
                var p = l.Split('\x1f');
                return new
                {
                    title = p[0],
                    who = p.Length > 1 ? p[1] : "",
                    when = p.Length > 2 && DateTime.TryParse(p[2], out var d) ? d.ToLocalTime().ToString("dd/MM/yyyy") : "",
                };
            }).ToList();
            var status = await GitOk(c.Dir, "status --porcelain=v1 --untracked-files=all", ct);
            // "XY path" lines; the first one may have lost its leading space to Trim, so split on the status token.
            var changed = status.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimStart().Split(' ', 2, StringSplitOptions.TrimEntries) is [_, var f] ? f.Trim('"') : l).ToList();
            var local = await Version(c.Dir, "HEAD", ct);
            var remote = behind == 0 ? local : await Version(c.Dir, c.TargetRef, ct);
            // Local commits on the very branch that would be fast-forwarded: those are the person's own work.
            var diverged = ahead > 0 && c.Branch == c.Target;
            return new
            {
                state = diverged ? "diverged" : behind > 0 ? "behind" : "ok",
                available = behind > 0 && !diverged,
                behind, ahead,
                repo = c.Repo, dir = c.Dir, branch = c.Branch, target = c.Target,
                local, remote,
                localSha = c.Commit[..7],
                commits,
                changed = changed.Take(15).ToList(),
                changedCount = changed.Count,
                fetchError,
                url = c.Repo.Contains("://") || c.Repo.Contains(':') ? "" : $"https://github.com/{c.Repo}/compare/{c.Commit[..7]}...{c.Target}",
            };
        }
        catch (Exception e) when (e is not OperationCanceledException) { return new { state = "error", error = e.Message }; }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// Brings one installation up to date, in a console the person sees: keeps a copy of the exe, sets local changes
    /// aside with git stash (recoverable with git stash pop), moves to the followed branch if needed, fast-forwards
    /// it, and builds. Returns null when it is already up to date.
    /// </summary>
    public static async Task<Process?> StartAsync(string exe, RuntimeKind kind, CancellationToken ct)
    {
        Checkout c;
        await Gate.WaitAsync(ct);
        try
        {
            var (found, fetchError) = await FindAsync(exe, true, ct);
            c = found ?? throw new InvalidOperationException(L.T("NoCheckout"));
            if (fetchError != null) throw new InvalidOperationException(L.F("UpdFetchFail", fetchError));
            var counts = (await GitOk(c.Dir, $"rev-list --left-right --count HEAD...{c.TargetRef}", ct)).Split('\t', ' ');
            int ahead = int.Parse(counts[0]), behind = int.Parse(counts[^1]);
            if (behind == 0) return null;
            if (ahead > 0 && c.Branch == c.Target) throw new InvalidOperationException(L.F("UpdDiverged", c.Branch));
            var dirty = (await GitOk(c.Dir, "status --porcelain=v1 --untracked-files=all", ct)).Length > 0;
            var hasLocalTarget = (await Git(c.Dir, $"rev-parse --verify --quiet refs/heads/{c.Target}", ct)).Code == 0;

            Directory.CreateDirectory(Paths.BackupDir);
            var backup = Path.Combine(Paths.BackupDir, $"{kind.Package}-{c.Commit[..7]}.exe");
            if (!File.Exists(backup)) File.Copy(exe, backup);
            var lines = new List<string>
            {
                "@echo off",
                "setlocal",
                $"echo SanLauncher: updating {kind.Name} from {c.Repo} ({c.Target}) in {c.Dir}",
                $"echo The current {Path.GetFileName(exe)} is kept in {backup}",
                $"cd /d \"{c.Dir}\" || goto :fail",
            };
            if (dirty)
            {
                lines.Add("echo Your local changes are set aside with git stash. Get them back with: git stash pop");
                lines.Add($"git stash push --include-untracked -m \"SanLauncher: local changes before updating ({DateTime.Now:yyyy-MM-dd HH:mm})\" || goto :fail");
            }
            if (c.Branch != c.Target)
            {
                lines.Add(c.Branch.Length > 0 ? $"echo Branch {c.Branch} stays as it is; switching to {c.Target}." : $"echo Switching to {c.Target}.");
                lines.Add(hasLocalTarget ? $"git checkout {c.Target} || goto :fail" : $"git checkout -b {c.Target} --track {c.TargetRef} || goto :fail");
                lines.Add($"git branch --set-upstream-to={c.TargetRef} >nul 2>&1");
            }
            lines.AddRange(new[]
            {
                $"git merge --ff-only {c.TargetRef} || goto :fail",
                $"cargo build --release --locked -p {kind.Package} || cargo build --release -p {kind.Package} || goto :fail",
                "echo.",
                "echo Up to date.",
                "timeout /t 4 >nul",
                "exit /b 0",
                ":fail",
                "echo.",
                $"echo The update did not finish. Read the lines above; the old {Path.GetFileName(exe)} is in {backup}",
                "pause",
                "exit /b 1",
            });
            var script = Path.Combine(Settings.Home, "update-runtime.cmd");
            File.WriteAllText(script, string.Join("\r\n", lines));
            Log.Write($"update: {kind.Id} {c.Repo} {c.Branch}->{c.Target} behind {behind} dirty {dirty}");
            return Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"\"{script}\"\"") { UseShellExecute = true })!;
        }
        finally { Gate.Release(); }
    }
}
