using System.IO;

namespace SanLauncher.Core;

/// <summary>Names and places of the title and of VIctory's files.</summary>
public static class Paths
{
    public const string GameExe = "game_scarlett_master.exe";
    public const string TitleId = "7952987A";
    /// <summary>Decimal title id as Xbox Title Hub reports it (0x7952987A).</summary>
    public const string TitleIdDecimal = "2035456122";
    /// <summary>The service configuration id the title passes to XGameSave (also its cloud save id).</summary>
    public const string Scid = "00000000-0000-0000-0000-00007952987a";
    /// <summary>The user VIctory signs every title in as.</summary>
    public const string VictoryUser = "0009000000000001";

    public static string VictoryHome =>
        Environment.GetEnvironmentVariable("VICTORY_HOME") is { Length: > 0 } h
            ? h
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");


    public static string BackupDir
    {
        get
        {
            var d = Path.Combine(Settings.Home, "backups");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>larp's own default folders (%LOCALAPPDATA%\larp\data and \cache).</summary>
    public static string LarpHome => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "larp");

    /// <summary>The selected runtime's data folder (saves): larp keeps its own, apart from VIctory's.</summary>
    public static string DataDir(Settings s) =>
        !string.IsNullOrWhiteSpace(s.DataDir) ? s.DataDir
        : Path.Combine(Runtime.Kind(s.Runtime).IsLarp ? LarpHome : VictoryHome, "data");

    /// <summary>The title's saves root: &lt;data&gt;\7952987A\saves.</summary>
    public static string SavesRoot(Settings s) => Path.Combine(DataDir(s), TitleId, "saves");

    /// <summary>
    /// The provider folder holding the containers: an existing user folder if there is one,
    /// else VIctory's own user; the title's SCID below it.
    /// </summary>
    public static string ProviderDir(Settings s)
    {
        var root = SavesRoot(s);
        string user = VictoryUser;
        if (Directory.Exists(root))
        {
            var withScid = Directory.EnumerateDirectories(root)
                .FirstOrDefault(u => Directory.Exists(Path.Combine(u, Scid)));
            if (withScid != null) user = Path.GetFileName(withScid);
        }
        return Path.Combine(root, user, Scid);
    }

    public static string LogsDir => Path.Combine(VictoryHome, "logs");

    public static bool GameDirOk(string dir) =>
        !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, GameExe));

    /// <summary>A runtime executable: victory.exe, or larp.exe for larp.</summary>
    public static bool VictoryOk(string exe) =>
        !string.IsNullOrWhiteSpace(exe) && File.Exists(exe) &&
        (Path.GetFileName(exe).Equals("victory.exe", StringComparison.OrdinalIgnoreCase)
         || Path.GetFileName(exe).Equals("larp.exe", StringComparison.OrdinalIgnoreCase)
         || Path.GetFileName(exe).Equals("vodka.exe", StringComparison.OrdinalIgnoreCase)
         || Path.GetFileName(exe).Equals("SanVr.exe", StringComparison.OrdinalIgnoreCase)
         || Runtime.Kinds.Any(k => k.Added && Path.GetFileName(exe).Equals(k.Exe, StringComparison.OrdinalIgnoreCase)));
}
