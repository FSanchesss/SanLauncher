using System.Diagnostics;
using System.IO;

namespace SanLauncher.Core;

/// <summary>Starts the title through `victory play` with a profile's options.</summary>
public static class GameRunner
{
    public static bool IsRunning() => Runtime.ProcessNames.Any(n => Process.GetProcessesByName(n).Length > 0);

    /// <summary>Is this very executable running (an update rebuilds it, so only that one is in the way)?</summary>
    public static bool IsRunning(string exe)
    {
        var full = Path.GetFullPath(exe);
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            try { if (string.Equals(p.MainModule?.FileName, full, StringComparison.OrdinalIgnoreCase)) return true; }
            catch { return true; } // cannot read it: assume it is, to be safe
            finally { p.Dispose(); }
        }
        return false;
    }

    /// <summary>The runtime the selected executable is (larp.exe is larp whatever the setting says).</summary>
    static RuntimeKind KindOf(Settings s) => Runtime.ForExe(s.VictoryExe, s.Runtime);

    /// <summary>larp's --stream-budget: the installation's, or by the card's memory (8-10 GB cards: 2500 MB, larp's advice).</summary>
    public static int StreamBudget(Profile p)
    {
        if (p.StreamBudget < 0) return 0;
        if (p.StreamBudget > 0) return Math.Clamp(p.StreamBudget, 1000, 8000);
        var vram = Runtime.VramMb();
        return vram is > 0 and <= 6 * 1024 + 512 ? 1500 : vram is > 0 and <= 10 * 1024 + 512 ? 2500 : vram is > 0 and <= 12 * 1024 + 512 ? 3000 : 0;
    }

    /// <summary>larp's `run` arguments: the console it shows the title and the streaming budget.</summary>
    static List<string> LarpArguments(Settings s, Profile p)
    {
        var a = new List<string> { "run", Path.Combine(s.GameDir, Paths.GameExe), "--execute", "--console", p.Console == "series-x" ? "series-x" : "series-s" };
        var budget = StreamBudget(p);
        if (budget > 0) { a.Add("--stream-budget"); a.Add(budget.ToString()); }
        return a;
    }

    /// <summary>
    /// larp's switches: its folders, the NVIDIA and AMD files VIctory fetched (DLSS, FSR), the controls
    /// and button pictures of the installation, and its mod loader and MFG Unlocker off.
    /// </summary>
    static void LarpEnvironment(Settings s, Profile p, IDictionary<string, string?> env)
    {
        foreach (var key in env.Keys.Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToList()) env.Remove(key);
        var exeDir = Path.GetDirectoryName(s.VictoryExe)!;
        env["LARP_GAME_DIR"] = s.GameDir;
        env["LARP_DATA_DIR"] = Paths.DataDir(s);
        if (!string.IsNullOrWhiteSpace(s.LarpCacheDir)) env["LARP_CACHE_DIR"] = s.LarpCacheDir;
        // A source build puts the replacement shaders in target\shader-replace (a release package beside the exe).
        var replace = new[] { Path.Combine(exeDir, "shader-replace"), Path.Combine(exeDir, "..", "shader-replace"), Path.Combine(exeDir, "..", "..", "shader-replace") }
            .Select(Path.GetFullPath).FirstOrDefault(Directory.Exists);
        if (replace != null) env["LARP_SHADER_REPLACE"] = replace;
        var dlss = new[] { Path.Combine(exeDir, "dlss"), Path.Combine(Paths.VictoryHome, "nvidia-sdk", "Streamline", "bin", "x64") }
            .FirstOrDefault(d => File.Exists(Path.Combine(d, "nvngx_dlss.dll")));
        if (dlss != null) env["LARP_DLSS_PATH"] = dlss;
        // AMD's FidelityFX runtime (FSR upscaling and frame generation, on any card): where VIctory-NVIDIA's
        // frame generation download puts it (amd-fidelityfx) or its SDK fetcher (amd-sdk).
        var fsr = FindFile(new[] { Path.Combine(exeDir, "fsr"), Path.Combine(Paths.VictoryHome, "amd-fidelityfx"), Path.Combine(Paths.VictoryHome, "amd-sdk") }, "amd_fidelityfx_loader_dx12.dll");
        if (fsr != null) env["LARP_FSR_PATH"] = fsr;
        // Intel XeSS (upscaling and frame generation), when the launcher fetched it (Xess).
        if (Xess.Ready) env["LARP_XESS_PATH"] = Xess.Dir;
        var f1 = p.F1 ?? new();
        f1.TryGetValue("VICTORY_CONTROLS", out var controls);
        var keys = controls == "keyboard" || (string.IsNullOrEmpty(controls) && f1.GetValueOrDefault("VICTORY_MNK") == "1");
        env["LARP_CONTROLS"] = keys ? "mnk" : "pad";
        env["LARP_PROMPTS"] = keys ? "keys" : controls == "dualsense" ? "playstation" : "xbox";
        // Only the mods installed and switched on in SanLauncher, from its own folder (ModStore).
        env.Remove("LARP_MODS_DIR");
        if (ModStore.AnyOn(s)) env["LARP_MODS_DIR"] = ModStore.ActiveDir(s);
        else env["LARP_NO_MODS"] = "1";
        // Add-ons the user bought on their Xbox account: only these durables get a valid licence.
        if (!string.IsNullOrWhiteSpace(s.OwnedAddons)) env["LARP_OWNED"] = s.OwnedAddons.Trim();
        if (KindOf(s).IsVodka)
        {
            // VODKA turns its keyboard+mouse layer on by itself (bindings.ini), which also drives the pad's
            // buttons (A held for its auto-sprint): off unless the installation plays on the keyboard.
            if (!keys) env["LARP_MNK"] = "0";
            // VODKA loads any non-empty LARP_MFG_UNLOCKER as a DLL path, so the third-party mod stays off by
            // leaving it unset.
        }
        else env["LARP_MFG_UNLOCKER"] = "0";
        if (p.Vr)
        {
            // VR mode (VODKA's "vr" branch): first person, DLSS Performance for frame rate, no generated
            // frames (each real frame goes to one eye). The profile's Extra lines can still override.
            env["LARP_VR"] = "1";
            env["LARP_FIRST_PERSON"] = "1";
            env["LARP_UPSCALER"] = "dlss";
            env["LARP_UPSCALER_SCALE"] = "0.5";
            // Sharper in the headset: 1440p, the most VODKA takes on the Series S profile (Extra can override).
            env["LARP_RESOLUTION"] = "2560x1440";
            env["LARP_FRAME_GENERATION"] = "off";
        }
        foreach (var line in p.Extra.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = line.IndexOf('=');
            if (line.StartsWith('#') || eq <= 0) continue;
            env[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
    }

    static string? FindFile(IEnumerable<string> roots, string name)
    {
        foreach (var root in roots.Where(Directory.Exists))
        {
            try
            {
                var f = Directory.EnumerateFiles(root, name, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true }).FirstOrDefault();
                if (f != null) return Path.GetDirectoryName(f);
            }
            catch { }
        }
        return null;
    }

    /// <summary>
    /// Before a larp/VODKA start: the Agility SDK 1.620 runtime it loads from D3D12\ beside its
    /// executable (a source build or release zip has none), copied or downloaded by <see cref="Agility"/>.
    /// </summary>
    public static async Task PrepareAsync(Settings s, Action<string> progress, CancellationToken ct)
    {
        if (!KindOf(s).IsLarp || string.IsNullOrWhiteSpace(s.VictoryExe) || !File.Exists(s.VictoryExe)) return;
        var others = s.RuntimeExes.Values.Concat(Runtime.Kinds.Select(k => k.BuiltExe));
        await Agility.EnsureAsync(s.VictoryExe, others, progress, ct);
        // Intel's XeSS files, fetched once for VODKA, so XeSS also works when it is picked in F10. When the
        // installation picks XeSS, the start waits for them; otherwise a failed download only waits for the next start.
        if (KindOf(s).IsVodka && !Xess.Ready)
        {
            try { await Xess.InstallAsync(progress, ct); }
            catch (InvalidOperationException ex) when (!Xess.Wanted(s, s.Current)) { Log.Write("xess: " + ex.Message); }
        }
    }

    /// <summary>Does this runtime prepare its shaders before a start (VIctory's `play --preload`, VODKA's `prepare-shaders`)?</summary>
    public static bool CanPreload(Settings s) => KindOf(s).IsVodka || Runtime.Kind(s.Runtime).PlayCommand;

    /// <summary>
    /// What the prepared shaders depend on. VIctory: the installation's picture settings. VODKA: its own
    /// build, the game's build and the console (its pipeline cache is keyed by these), so an update asks again.
    /// </summary>
    public static string ShaderKey(Settings s, Profile p)
    {
        if (!KindOf(s).IsVodka) return p.ShaderKeyNow;
        static string Stamp(string f) { var i = new FileInfo(f); return i.Exists ? $"{i.Length}:{i.LastWriteTimeUtc.Ticks}" : ""; }
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            vodka = Stamp(s.VictoryExe),
            game = Stamp(Path.Combine(s.GameDir, Paths.GameExe)),
            console = p.Console == "series-x" ? "series-x" : "series-s",
        });
    }

    /// <summary>
    /// VODKA: `prepare-shaders --pipelines`, as VODKA's own launcher runs it ("Full"): every shader is
    /// translated and its D3D12 pipeline made before the game opens, so new places do not stutter the first time.
    /// </summary>
    public static async Task PrepareShadersAsync(Settings s, Profile p, Action<string> progress, CancellationToken ct)
    {
        if (!KindOf(s).IsVodka) return;
        if (!Paths.GameDirOk(s.GameDir)) throw new InvalidOperationException(L.T("InvalidGame"));
        if (!Paths.VictoryOk(s.VictoryExe)) throw new InvalidOperationException(L.T("InvalidVictory"));
        if (IsRunning()) throw new InvalidOperationException(L.T("AlreadyRunning"));
        EnsureAgility(s);
        var psi = new ProcessStartInfo(s.VictoryExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(s.VictoryExe)!,
        };
        foreach (var arg in new[] { "prepare-shaders", s.GameDir, "--console", p.Console == "series-x" ? "series-x" : "series-s", "--pipelines" })
            psi.ArgumentList.Add(arg);
        // The same folders and screen effects as the start (the cache key depends on them).
        LarpSync.Write(s, p);
        LarpEnvironment(s, p, psi.Environment);
        progress(L.T("PreloadStart"));
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException(Path.GetFileName(s.VictoryExe) + " did not start");
        string? last = null;
        var gate = new object();
        void Line(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            text = text.Trim();
            Log.Write("prepare: " + text);
            if (ShaderProgress(text) is var (done, total)) progress(L.F("PreloadPct", (int)(done * 100 / total)));
            else lock (gate) last = text;
        }
        proc.OutputDataReceived += (_, e) => Line(e.Data);
        proc.ErrorDataReceived += (_, e) => Line(e.Data);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        try { await proc.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { proc.Kill(true); } catch { } throw; }
        if (proc.ExitCode != 0) throw new InvalidOperationException(L.F("PreloadFailed", last ?? ("code " + proc.ExitCode)));
    }

    /// <summary>VODKA's progress lines: "PROGRESS 64/129" (or an older "programs 64 translated of 129").</summary>
    static (long, long)? ShaderProgress(string text)
    {
        string a, b;
        if (text.StartsWith("PROGRESS ") && text[9..].Split(' ')[0].Split('/') is [var x, var y]) (a, b) = (x, y);
        else if (text.StartsWith("programs ") && text[9..].Split(" translated of ") is [var u, var v]) (a, b) = (u.Trim(), v.Trim().Split(' ')[0]);
        else return null;
        return long.TryParse(a, out var done) && long.TryParse(b, out var total) && total > 0 ? (Math.Min(done, total), total) : null;
    }

    static void EnsureAgility(Settings s)
    {
        if (!Agility.Ready(Agility.Dir(s.VictoryExe))) throw new InvalidOperationException(L.T("LarpNoAgility"));
    }

    /// <summary>
    /// The arguments for `victory play`. Switches the launcher always sets:
    /// MFG Unlocker off (a third-party mod that would be downloaded and injected) and no
    /// automatic warm-up restart (a restart would look like the game closing).
    /// </summary>
    public static List<string> Arguments(Settings s, Profile p)
    {
        var exe = Path.Combine(s.GameDir, Paths.GameExe);
        if (KindOf(s).IsLarp) return LarpArguments(s, p);
        if (!Runtime.Kind(s.Runtime).PlayCommand)
        {
            // Builds on Marvis's VIctory without `play`: the plain start, the console profile and
            // the extra switches (which go into the environment, see Start).
            return new List<string> { "run", exe, "--execute", "--console", p.Console == "series-x" ? "series-x" : "series-s" };
        }
        var a = new List<string> { "play", exe };
        if (p.Console != "series-x") a.Add("--series-s");
        else { a.Add("--res"); a.Add(p.Resolution); }
        a.Add("--dlss"); a.Add(p.Dlss);
        a.Add("--fps"); a.Add(Math.Clamp(p.Fps, 1, 1000).ToString());
        // Frame generation only when the installation asks for it.
        if (p.FrameGen)
        {
            a.Add("--framegen"); a.Add(Math.Clamp(p.FrameGenX, 2, 6).ToString());
            a.Add("--fg-type"); a.Add(p.FgType is "dlss" or "fsr" or "fsr4" ? p.FgType : "auto");
        }
        else a.Add("--no-framegen-ready");
        var sets = new List<string> { "VICTORY_MFG_UNLOCKER=0", "VICTORY_WARMUP_RESTART=0", "VICTORY_PROMPTS=" + Prompts(p) };
        // The picture and control options travel in the F1 menu's own file (F1Sync), not here: a
        // switch passed with --set would win over a change made in F1 and saved with "save and restart".
        foreach (var line in p.Extra.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('#') || !line.Contains('=')) continue;
            sets.Add(line);
        }
        foreach (var x in sets) { a.Add("--set"); a.Add(x); }
        return a;
    }

    /// <summary>
    /// The button pictures the game shows. VIctory-NVIDIA draws keyboard keys over the
    /// controller's pictures unless VICTORY_PROMPTS=gamepad (since fea7bb3c), whatever the
    /// controls mode is: so keys only when the profile plays with keyboard and mouse.
    /// </summary>
    public static string Prompts(Profile p)
    {
        var f1 = p.F1 ?? new();
        f1.TryGetValue("VICTORY_CONTROLS", out var controls);
        f1.TryGetValue("VICTORY_MNK", out var mnk);
        var keys = controls == "keyboard" || (string.IsNullOrEmpty(controls) && mnk == "1");
        return keys ? "keys" : "gamepad";
    }

    /// <summary>Starts the game with its console window hidden (VIctory asks its one-time questions there: "Show console" on the loading screen).</summary>
    public static Process Start(Settings s, Profile p, bool preload = false, bool coop = false)
    {
        if (!Paths.GameDirOk(s.GameDir)) throw new InvalidOperationException(L.T("InvalidGame"));
        if (!Paths.VictoryOk(s.VictoryExe)) throw new InvalidOperationException(L.T("InvalidVictory"));
        if (IsRunning()) throw new InvalidOperationException(L.T("AlreadyRunning"));
        var kind = KindOf(s);
        if (p.Vr && !kind.IsVodka) throw new InvalidOperationException(L.T("VrNeedsVodka"));
        if (p.Vr && !s.Beta) throw new InvalidOperationException(L.T("VrBetaOff"));
        if (coop && !kind.IsVodka) throw new InvalidOperationException(L.T("CoopNeedsVodka"));
        if (coop && !Coop.Installed) throw new InvalidOperationException(L.T("CoopNotInstalled"));
        if (coop) Coop.EnsureData(s);
        // The mods folder of this runtime gets exactly the mods that are on (the runtime may have changed).
        try { ModStore.Sync(s); } catch (Exception ex) { Log.Write("mods: " + ex.Message); }
        var psi = new ProcessStartInfo(s.VictoryExe)
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            // The console starts hidden: SanLauncher shows its own loading screen, and "Show console" brings it back.
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetDirectoryName(s.VictoryExe)!,
        };
        foreach (var arg in Arguments(s, p)) psi.ArgumentList.Add(arg);
        if (kind.IsLarp)
        {
            EnsureAgility(s);
            // First start of this installation on larp: it takes what larp's file already holds.
            if (LarpSync.Get(s, p) == null) LarpSync.ReadBack(s, p);
            LarpSync.Write(s, p);
            LarpEnvironment(s, p, psi.Environment);
            // Co-op: Menyoo from its own folder, on a copy of the saves (the profile's Extra lines stay under it).
            if (coop) Coop.Apply(psi.Environment);
            // A larp fork that renamed its switches (Project Kovak reads KOVAK_*): same switches, its prefix.
            if (!kind.EnvPrefix.Equals("LARP_", StringComparison.OrdinalIgnoreCase))
                foreach (var key in psi.Environment.Keys.Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    psi.Environment[kind.EnvPrefix + key[5..]] = psi.Environment[key];
                    psi.Environment.Remove(key);
                }
            return Process.Start(psi) ?? throw new InvalidOperationException(Path.GetFileName(s.VictoryExe) + " did not start");
        }
        // The installation goes into F1's file, so the game starts with it and F1 shows it.
        if (kind.PlayCommand) F1Sync.Write(p);
        // `play --preload`: every shader is made with this start's settings first (the cache key
        // depends on them, so a bare `victory preload` does not help a start with other settings).
        if (preload && Runtime.Kind(s.Runtime).PlayCommand) psi.ArgumentList.Add("--preload");
        // A clean environment for VIctory: none of the caller's VICTORY_* switches leak in.
        foreach (var key in psi.Environment.Keys.Where(k => k.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            if (key.Equals("VICTORY_HOME", StringComparison.OrdinalIgnoreCase)) continue;
            psi.Environment.Remove(key);
        }
        if (!string.IsNullOrWhiteSpace(s.DataDir)) psi.Environment["VICTORY_DATA_DIR"] = s.DataDir;
        if (!Runtime.Kind(s.Runtime).PlayCommand)
        {
            // No `play` command to pass switches to: they go into the environment instead.
            foreach (var line in p.Extra.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = line.IndexOf('=');
                if (line.StartsWith('#') || eq <= 0) continue;
                psi.Environment[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }
        }
        return Process.Start(psi) ?? throw new InvalidOperationException("victory.exe did not start");
    }

    /// <summary>Runs a victory.exe command (like get-dlss) in its own console window that stays open.</summary>
    public static void RunTool(Settings s, string command)
    {
        if (!Paths.VictoryOk(s.VictoryExe)) throw new InvalidOperationException(L.T("InvalidVictory"));
        // cmd strips the outer quotes of /k "..." and keeps the inner ones around the path.
        var psi = new ProcessStartInfo("cmd.exe", $"/k \"\"{s.VictoryExe}\" {command}\"")
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(s.VictoryExe)!,
        };
        Process.Start(psi);
    }
}
