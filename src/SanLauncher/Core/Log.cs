using System.IO;

namespace SanLauncher.Core;

/// <summary>A small log at %LOCALAPPDATA%\SanLauncher\sanlauncher.log (kept under 1 MB) for "it did not work" reports.</summary>
public static class Log
{
    static readonly object Gate = new();

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                var f = Path.Combine(Settings.Home, "sanlauncher.log");
                if (File.Exists(f) && new FileInfo(f).Length > 1_000_000) File.Delete(f);
                File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
