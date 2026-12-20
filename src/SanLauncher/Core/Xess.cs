using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace SanLauncher.Core;

/// <summary>
/// Intel XeSS 3.0.2 for VODKA: XeSS upscaling (libxess.dll) and XeSS frame generation (libxess_fg.dll with
/// its pacer libxell.dll; 2x on NVIDIA and AMD cards, up to 4x on Intel Arc). VODKA loads them from the
/// folder LARP_XESS_PATH names. They come from Intel's own SDK release on GitHub, checked against the
/// SHA-256 digests VODKA's launcher pins (launcher/src-tauri/src/runtimes.rs), and go into the launcher's
/// own folder, so a rebuild of the runtime does not lose them.
/// </summary>
static class Xess
{
    const string Version = "3.0.2";
    const string Url = "https://github.com/intel/xess/releases/download/v3.0.2/XeSS_SDK_3.0.2.zip";
    const string ZipSha256 = "88B8A373F30E33F3558A77A93E634F11B8132FC3047EA1A8EDEEAD32B8471990";
    const long MaxBytes = 200L << 20;
    // Path in Intel's archive → its digest (the license comes along with the libraries).
    static readonly (string From, string Sha)[] Files =
    {
        ("bin/libxess.dll", "251659DD84A3E84DE67C886A4186E01F3ECA49B00641906FE38BB6B807E5D5B7"),
        ("bin/libxess_fg.dll", "EC5E0C65E075570C6EDE72618BB666D0BE0C2E10B2EA9762C0FE8CB8E375AB27"),
        ("bin/libxell.dll", "D2030DCD694FDA8F2EC7E044B13E6DB8F0B56D4BA9113A5EFAD334E3F3DED8C7"),
        ("LICENSE.txt", "784BE42C39A4A4D03CF85D88E15E59D75828FCA773CE45B8DBFFFBD7EAF208DF"),
    };
    static readonly SemaphoreSlim Gate = new(1, 1);

    public static string Dir => Path.Combine(Settings.Home, "xess");

    /// <summary>The three libraries are in place.</summary>
    public static bool Ready => Files.Take(3).All(f => File.Exists(Path.Combine(Dir, Path.GetFileName(f.From))));

    /// <summary>Does this VODKA installation ask for XeSS (upscaler or frame generator), in the launcher or in F10's settings.ini?</summary>
    public static bool Wanted(Settings s, Profile p)
    {
        static bool Asks(IReadOnlyDictionary<string, string>? v) =>
            v != null && (v.GetValueOrDefault("upscaler") == "xess" || v.GetValueOrDefault("frame_generator") == "xess");
        if (Asks(LarpSync.Get(s, p))) return true;
        try { return Asks(LarpSync.Read(s)); } catch { return false; }
    }

    /// <summary>Downloads and checks Intel's package, then puts its libraries in <see cref="Dir"/>.</summary>
    public static async Task InstallAsync(Action<string> progress, CancellationToken ct)
    {
        if (Ready) return;
        await Gate.WaitAsync(ct);
        try
        {
            if (Ready) return;
            progress(L.T("XessDownloading"));
            var tmp = Path.Combine(Settings.Home, "cache", "XeSS_SDK_" + Version + ".zip.part");
            Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
            try
            {
                await Download(tmp, progress, ct);
                using (var f = File.OpenRead(tmp))
                    if (Convert.ToHexString(await SHA256.HashDataAsync(f, ct)) != ZipSha256) throw new InvalidDataException("SHA-256");
                using var zip = ZipFile.OpenRead(tmp);
                Directory.CreateDirectory(Dir);
                foreach (var (from, sha) in Files)
                {
                    // Intel's zip may hold everything under one top folder.
                    var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/') is var n && (n == from || n.EndsWith("/" + from)))
                        ?? throw new InvalidDataException(from);
                    using var ms = new MemoryStream();
                    using (var s = entry.Open()) await s.CopyToAsync(ms, ct);
                    var bytes = ms.ToArray();
                    if (Convert.ToHexString(SHA256.HashData(bytes)) != sha) throw new InvalidDataException("SHA-256 " + from);
                    var path = Path.Combine(Dir, Path.GetFileName(from));
                    await File.WriteAllBytesAsync(path + ".part", bytes, ct);
                    File.Move(path + ".part", path, true);
                }
                Log.Write($"xess: {Version} into {Dir}");
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(string.Format(L.T("XessFailed"), ex.Message), ex);
        }
        finally { Gate.Release(); }
    }

    static async Task Download(string to, Action<string> progress, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher");
        using var r = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        var total = r.Content.Headers.ContentLength ?? 0;
        if (total > MaxBytes) throw new InvalidDataException("too large");
        await using var s = await r.Content.ReadAsStreamAsync(ct);
        await using var f = File.Create(to);
        var buf = new byte[1 << 16];
        long done = 0;
        int n, shown = -1;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            await f.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            if (done > MaxBytes) throw new InvalidDataException("too large");
            var pct = total > 0 ? (int)(done * 100 / total) : -1;
            if (pct >= 0 && pct / 5 != shown) { shown = pct / 5; progress(L.F("XessDownloadingPct", pct)); }
        }
    }
}
