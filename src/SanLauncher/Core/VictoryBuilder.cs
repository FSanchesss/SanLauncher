using System.Diagnostics;
using System.IO;

namespace SanLauncher.Core;

/// <summary>Gets a VIctory build from its source: clone (or update), then cargo build --release.</summary>
public static class VictoryBuilder
{
    public static string? Find(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var extra = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin"),
            @"C:\Program Files\Git\cmd",
        };
        foreach (var dir in path.Split(';').Concat(extra))
        {
            try
            {
                var f = Path.Combine(dir.Trim(), exe);
                if (File.Exists(f)) return f;
            }
            catch { }
        }
        return null;
    }

    public static List<string> MissingTools()
    {
        var missing = new List<string>();
        if (Find("git.exe") == null) missing.Add("Git (git-scm.com)");
        if (Find("cargo.exe") == null) missing.Add("Rust (rustup.rs)");
        return missing;
    }

    /// <summary>
    /// Opens a console that clones or updates the chosen build's source and builds it; the
    /// window stays open so the person sees how it went. Returns the process to wait on.
    /// </summary>
    public static Process Start(RuntimeKind kind)
    {
        var dir = kind.SourceDir;
        var script = Path.Combine(Settings.Home, "build-victory.cmd");
        File.WriteAllText(script, string.Join("\r\n", new[]
        {
            "@echo off",
            "setlocal",
            $"echo SanLauncher: {kind.Name} ({kind.Gpu}) from source, {kind.Url}",
            $"if exist \"{dir}\\.git\" (",
            $"  git -C \"{dir}\" pull --ff-only || goto :fail",
            ") else (",
            $"  git clone --depth 1 {kind.Url}.git \"{dir}\" || goto :fail",
            ")",
            $"cd /d \"{dir}\"",
            $"cargo build --release --locked -p {kind.Package} || cargo build --release -p {kind.Package} || goto :fail",
            "echo.",
            "echo Done: " + kind.BuiltExe,
            "pause",
            "exit /b 0",
            ":fail",
            "echo.",
            "echo The build did not finish. Read the lines above.",
            "pause",
            "exit /b 1",
        }));
        var psi = new ProcessStartInfo("cmd.exe", $"/c \"\"{script}\"\"") { UseShellExecute = true };
        return Process.Start(psi)!;
    }
}
