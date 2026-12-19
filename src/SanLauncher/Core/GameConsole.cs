using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SanLauncher.Core;

/// <summary>
/// The runtime's console, kept out of sight while the launcher shows its own loading screen, and the
/// game's window, watched for so that screen knows when to go. The console is still there, only
/// hidden: "Show console" brings it back (for a runtime that asks something there, or to read it).
/// </summary>
static class GameConsole
{
    static readonly object Gate = new();

    /// <summary>The console window of <paramref name="pid"/>: attached to for a moment (SanLauncher has none of its own).</summary>
    public static IntPtr Of(int pid)
    {
        lock (Gate)
        {
            if (!AttachConsole((uint)pid)) return IntPtr.Zero;
            try { return GetConsoleWindow(); }
            finally { FreeConsole(); }
        }
    }

    /// <summary>Hides the console of <paramref name="game"/> as soon as it exists (it may flash for a frame where Windows ignores the hidden start).</summary>
    public static async Task HideAsync(Process game, CancellationToken ct)
    {
        for (var i = 0; i < 40 && !ct.IsCancellationRequested; i++)
        {
            try { if (game.HasExited) return; } catch { return; }
            var h = Of(game.Id);
            if (h != IntPtr.Zero)
            {
                if (IsWindowVisible(h)) ShowWindow(h, SW_HIDE);
                return;
            }
            await Task.Delay(50, ct);
        }
    }

    public static bool Show(Process? game)
    {
        if (game == null) return false;
        try { if (game.HasExited) return false; } catch { return false; }
        var h = Of(game.Id);
        if (h == IntPtr.Zero) return false;
        ShowWindow(h, SW_RESTORE);
        SetForegroundWindow(h);
        return true;
    }

    /// <summary>
    /// The game's own window: a visible, unowned window of a game process that is not its console and
    /// is bigger than a dialog. Zero until there is one.
    /// </summary>
    public static IntPtr GameWindow(Process? game)
    {
        var pids = new HashSet<uint>();
        try { if (game != null && !game.HasExited) pids.Add((uint)game.Id); } catch { }
        foreach (var n in Runtime.ProcessNames)
            foreach (var p in Process.GetProcessesByName(n)) pids.Add((uint)p.Id);
        if (pids.Count == 0) return IntPtr.Zero;
        var consoles = pids.Select(p => Of((int)p)).Where(h => h != IntPtr.Zero).ToHashSet();
        var found = IntPtr.Zero;
        var cls = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (!pids.Contains(pid) || consoles.Contains(h) || !IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
            cls.Clear(); GetClassName(h, cls, cls.Capacity);
            if (cls.ToString() == "ConsoleWindowClass") return true;
            if (!GetWindowRect(h, out var r) || r.Right - r.Left < 320 || r.Bottom - r.Top < 200) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    const int SW_HIDE = 0, SW_RESTORE = 9;
    const uint GW_OWNER = 4;
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int max);
}
