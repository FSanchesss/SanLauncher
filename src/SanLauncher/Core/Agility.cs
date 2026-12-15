using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace SanLauncher.Core;

/// <summary>
/// Microsoft's Direct3D 12 Agility SDK runtime that larp/VODKA (and SanVr) load from D3D12\ beside
/// their executable: they export D3D12SDKVersion 620 and make no device without that folder.
/// A source build or a release zip brings none, so the launcher puts it there itself: a copy of the
/// same file from another installation, else the package Microsoft.Direct3D.D3D12 1.620.2 from
/// nuget.org (redistributable), checked against the SHA-256 digests VODKA's get-runtimes.ps1 pins.
/// </summary>
static class Agility
{
    public const int Sdk = 620;
    const string Package = "microsoft.direct3d.d3d12.1.620.2.nupkg";
    const string Url = "https://api.nuget.org/v3-flatcontainer/microsoft.direct3d.d3d12/1.620.2/" + Package;
    const string PackageSha256 = "70489669C2BBEAF318B62D72B0AC3E753D521387BFC848C9763791C4E920BFCC";
    const string CoreSha256 = "70A6D47D335B4A15180544C01A35B84474522A369DC582D85FE057313A3AEAA0";
    const long MaxBytes = 100L << 20;
    // Package path → name in D3D12\ (the core, and the license terms it comes with).
    static readonly (string From, string To, string? Sha)[] Files =
    {
        ("build/native/bin/x64/D3D12Core.dll", "D3D12Core.dll", CoreSha256),
        ("LICENSE.txt", "LICENSE.txt", null),
        ("LICENSE-CODE.txt", "LICENSE-CODE.txt", null),
    };
    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The D3D12\ folder beside a runtime's executable.</summary>
    public static string Dir(string exe) => Path.Combine(Path.GetDirectoryName(exe)!, "D3D12");

    /// <summary>Whether D3D12\D3D12Core.dll is there and is an Agility SDK 1.620 (another version makes Windows refuse Direct3D 12).</summary>
    public static bool Ready(string dir)
    {
        var core = Path.Combine(dir, "D3D12Core.dll");
        if (!File.Exists(core)) return false;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(core);
            return v.FileMajorPart == 1 && v.FileMinorPart == Sdk;
        }
        catch { return false; }
    }

    /// <summary>Puts the 1.620 runtime in D3D12\ beside <paramref name="exe"/> when it is not there.</summary>
    public static async Task EnsureAsync(string exe, IEnumerable<string> otherExes, Action<string> progress, CancellationToken ct)
    {
        var dir = Dir(exe);
        if (Ready(dir)) return;
        await Gate.WaitAsync(ct);
        try
        {
            if (Ready(dir)) return;
            // The same file from another installation (VIctory builds of other forks hold other versions: only this one's digest counts).
            var copy = otherExes.Where(e => !string.IsNullOrWhiteSpace(e) && File.Exists(e))
                .Select(e => Path.Combine(Dir(e), "D3D12Core.dll"))
                .FirstOrDefault(f => File.Exists(f) && Sha(File.ReadAllBytes(f)) == CoreSha256);
            if (copy != null)
            {
                Replace(dir, "D3D12Core.dll", File.ReadAllBytes(copy));
                Log.Write($"agility: copied {copy}");
                return;
            }

            // The package, once (kept, so another runtime needs no second download).
            var cache = Path.Combine(Settings.Home, "cache", Package);
            byte[] pkg;
            if (File.Exists(cache) && Sha(pkg = await File.ReadAllBytesAsync(cache, ct)) == PackageSha256) { }
            else
            {
                progress(L.T("AgilityDownloading"));
                pkg = await Download(ct);
                if (Sha(pkg) != PackageSha256) throw new InvalidOperationException(string.Format(L.T("AgilityFailed"), "SHA-256"));
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                await File.WriteAllBytesAsync(cache, pkg, ct);
            }

            using var zip = new ZipArchive(new MemoryStream(pkg), ZipArchiveMode.Read);
            foreach (var (from, to, sha) in Files)
            {
                var entry = zip.GetEntry(from);
                if (entry == null) { if (sha != null) throw new InvalidOperationException(string.Format(L.T("AgilityFailed"), from)); continue; }
                using var ms = new MemoryStream();
                using (var s = entry.Open()) await s.CopyToAsync(ms, ct);
                var bytes = ms.ToArray();
                if (sha != null && Sha(bytes) != sha) throw new InvalidOperationException(string.Format(L.T("AgilityFailed"), "SHA-256"));
                Replace(dir, to, bytes);
            }
            Log.Write($"agility: 1.620.2 into {dir}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException)
        {
            throw new InvalidOperationException(string.Format(L.T("AgilityFailed"), ex.Message), ex);
        }
        finally { Gate.Release(); }
        if (!Ready(dir)) throw new InvalidOperationException(string.Format(L.T("AgilityFailed"), "D3D12Core.dll"));
    }

    static async Task<byte[]> Download(CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher");
        using var r = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        if (r.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException("too large");
        await using var s = await r.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > MaxBytes) throw new InvalidDataException("too large");
        }
        return ms.ToArray();
    }

    /// <summary>Writes a file in D3D12\; a D3D12Core.dll of another version there is kept as .old.</summary>
    static void Replace(string dir, string name, byte[] bytes)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        if (name == "D3D12Core.dll" && File.Exists(path))
        {
            var old = path + ".old";
            try { File.Delete(old); } catch { }
            File.Move(path, old);
        }
        var tmp = path + ".part";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, true);
    }

    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
}
