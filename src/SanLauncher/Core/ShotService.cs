using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>
/// The game's screenshots from the official screenshots page (places and characters, not the editions'
/// promotional shots), for the home cards that have no picture of their own. Nothing ships with the
/// launcher: each one is fetched the first time a card shows it, 960 px wide, and kept in Settings.Home\shots.
/// </summary>
static partial class ShotService
{
    public const string Page = "https://www.rockstargames.com/VI/media/screenshots";
    const string Site = "https://www.rockstargames.com";

    [GeneratedRegex(@"/VI/_next/static/media/(?<name>[A-Za-z][A-Za-z_]*_\d{2})\.[A-Za-z0-9._~\-]+\.jpg")]
    private static partial Regex Shot();

    static readonly HttpClient Http = MakeHttp();
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly ConcurrentDictionary<string, Task<string?>> Pending = new();
    static Dictionary<string, string>? _paths;

    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) SanLauncher");
        return h;
    }

    static string Dir
    {
        get
        {
            var d = Path.Combine(Settings.Home, "shots");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>The screenshots' names ("Vice_City_03"): read from the page once per run; the ones kept on this PC without it.</summary>
    public static async Task<List<string>> ListAsync(CancellationToken ct)
    {
        try { return (await PathsAsync(ct)).Keys.ToList(); }
        catch (Exception ex)
        {
            Log.Write("shots: " + ex.Message);
            return Directory.EnumerateFiles(Dir, "*.jpg").Select(f => Path.GetFileNameWithoutExtension(f)).ToList();
        }
    }

    static async Task<Dictionary<string, string>> PathsAsync(CancellationToken ct)
    {
        if (_paths != null) return _paths;
        await Gate.WaitAsync(ct);
        try
        {
            if (_paths != null) return _paths;
            var html = await Http.GetStringAsync(Page, ct);
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Shot().Matches(html))
            {
                var name = m.Groups["name"].Value;
                // The editions' and packs' shots are adverts, not the game's places.
                if (name.StartsWith("ULTIMATE_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("VINTAGE_", StringComparison.OrdinalIgnoreCase)) continue;
                found.TryAdd(name, m.Value);
            }
            return _paths = found;
        }
        finally { Gate.Release(); }
    }

    /// <summary>The file of one screenshot, fetched the first time; null when it cannot be had.</summary>
    public static Task<string?> GetAsync(string name)
    {
        if (!Regex.IsMatch(name, @"^[A-Za-z][A-Za-z_]*_\d{2}$")) return Task.FromResult<string?>(null);
        var file = Path.Combine(Dir, name + ".jpg");
        if (File.Exists(file)) return Task.FromResult<string?>(file);
        return Pending.GetOrAdd(name, _ => Task.Run(() => FetchAsync(name, file)));
    }

    static async Task<string?> FetchAsync(string name, string file)
    {
        try
        {
            var paths = await PathsAsync(CancellationToken.None);
            if (!paths.TryGetValue(name, out var path)) return null;
            var bytes = await Http.GetByteArrayAsync(Site + path + "?akim=1&imdensity=1&imwidth=960");
            if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return null;
            await File.WriteAllBytesAsync(file, bytes);
            return file;
        }
        catch (Exception ex)
        {
            Log.Write($"shot {name}: {ex.Message}");
            return null;
        }
        finally { Pending.TryRemove(name, out _); }
    }
}
