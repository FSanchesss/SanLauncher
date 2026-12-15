using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>One background: a local file and the caption shown with it.</summary>
public sealed record Art(string Path, string Caption);

/// <summary>
/// Backgrounds for the loading-screen carousel. None ship with SanLauncher:
/// <list type="bullet">
/// <item>Rockstar's official artwork, fetched at run time from the public artwork and wallpapers
/// page (rockstargames.com/VI/media/artwork-wallpapers) into this PC's cache, as a browser would;</item>
/// <item>the splash screen of the person's own copy of the game;</item>
/// <item>an optional folder of the person's own images.</item>
/// </list>
/// </summary>
public static partial class ArtService
{
    public const string Page = "https://www.rockstargames.com/VI/media/artwork-wallpapers";
    const string Site = "https://www.rockstargames.com";

    public static string CacheDir
    {
        get
        {
            var d = System.IO.Path.Combine(Settings.Home, "art");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    [GeneratedRegex(@"/VI/_next/static/media/(?<name>[A-Za-z0-9_\-]+)_landscape\.[A-Za-z0-9._~\-]+\.jpg")]
    private static partial Regex Landscape();

    /// <summary>
    /// Only the character artwork (Jason and Lucia, Cal, Boobie, Dre'Quan, Real Dimez, Raul...):
    /// no postcards, covers, album art, maps, and no versions with logos on them.
    /// </summary>
    public static bool IsCharacterArt(string name) =>
        !new[] { "With_Logo", "Postcard", "Cover", "Album", "Poster", "Map" }
            .Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase));

    /// <summary>"Jason_and_Lucia_Motel" → "Jason and Lucia Motel".</summary>
    public static string Caption(string name) => name.Replace('_', ' ').Replace("Postcard", "").Trim();

    /// <summary>Art already on this PC: the cache, the person's dump and their own folder.</summary>
    public static List<Art> Local(Settings s)
    {
        var list = new List<Art>();
        if (s.OfficialArt)
        {
            foreach (var f in Directory.EnumerateFiles(CacheDir, "*.jpg").OrderBy(f => f))
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(f);
                if (!IsCharacterArt(name))
                {
                    try { File.Delete(f); } catch { }
                    continue;
                }
                list.Add(new Art(f, Caption(name)));
            }
        }
        // The dump's splash (a collage with the logo) only when there is no official art.
        if (list.Count == 0 && Paths.GameDirOk(s.GameDir))
        {
            var splash = System.IO.Path.Combine(s.GameDir, "xbs_splash.png");
            if (File.Exists(splash)) list.Add(new Art(splash, ""));
        }
        if (Directory.Exists(s.BackgroundDir))
        {
            foreach (var f in Directory.EnumerateFiles(s.BackgroundDir).Where(f =>
                         f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                         f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                         f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f))
                list.Add(new Art(f, ""));
        }
        return list;
    }

    /// <summary>
    /// Reads the official page and downloads, one at a time, each artwork not cached yet
    /// (the versions without logos, 1920 px wide). Calls <paramref name="added"/> for each new one.
    /// </summary>
    public static async Task FetchOfficialAsync(Action<Art> added, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) SanLauncher");
        var html = await http.GetStringAsync(Page, ct);
        var seen = new HashSet<string>();
        foreach (Match m in Landscape().Matches(html))
        {
            var name = m.Groups["name"].Value;
            if (!IsCharacterArt(name) || !seen.Add(name)) continue;
            var file = System.IO.Path.Combine(CacheDir, name + ".jpg");
            if (File.Exists(file)) continue;
            try
            {
                var bytes = await http.GetByteArrayAsync(Site + m.Value + "?akim=1&imdensity=1&imwidth=1920", ct);
                if (bytes.Length < 20_000) continue;
                var tmp = file + ".part";
                await File.WriteAllBytesAsync(tmp, bytes, ct);
                File.Move(tmp, file, true);
                added(new Art(file, Caption(name)));
            }
            catch (HttpRequestException) { }
            await Task.Delay(250, ct);
        }
    }
}
