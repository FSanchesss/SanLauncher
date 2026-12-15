using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace SanLauncher.Core;

/// <summary>
/// A picture for each mod of the catalogue: the first real image of its GitHub README (badges and icons
/// skipped). Read from raw.githubusercontent.com, which has no API rate limit, and kept in
/// Settings.Home\modimg, so each repository is looked up once; "owner_repo.none" marks one without a picture.
/// </summary>
static class ModImages
{
    static readonly HttpClient Http = MakeHttp();
    static readonly ConcurrentDictionary<string, Task<string?>> Pending = new();
    static readonly Regex Valid = new(@"^[A-Za-z0-9_.-]{1,100}$");
    static readonly string[] Readmes = { "README.md", "readme.md", "Readme.md", "README.MD", "README.markdown" };
    const int MaxBytes = 4 << 20;

    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher");
        return h;
    }

    static string Dir
    {
        get
        {
            var d = Path.Combine(Settings.Home, "modimg");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>The cached picture file for github.com/owner/repo, fetching it first if needed; null when there is none.</summary>
    public static Task<string?> GetAsync(string owner, string repo)
    {
        if (!Valid.IsMatch(owner) || !Valid.IsMatch(repo) || owner.StartsWith('.') || repo.StartsWith('.')) return Task.FromResult<string?>(null);
        var key = owner + "_" + repo;
        var hit = Directory.EnumerateFiles(Dir, key + ".*").FirstOrDefault();
        // "No picture" is asked again after a week: the README may have gained one.
        if (hit != null && !(hit.EndsWith(".none") && File.GetLastWriteTimeUtc(hit) < DateTime.UtcNow.AddDays(-7)))
            return Task.FromResult(hit.EndsWith(".none") ? null : hit);
        return Pending.GetOrAdd(key, _ => Task.Run(() => FetchAsync(owner, repo, key)));
    }

    static async Task<string?> FetchAsync(string owner, string repo, string key)
    {
        try
        {
            var raw = $"https://raw.githubusercontent.com/{owner}/{repo}/HEAD/";
            string? md = null;
            foreach (var name in Readmes)
            {
                using var r = await Http.GetAsync(raw + name);
                if (r.IsSuccessStatusCode) { md = await r.Content.ReadAsStringAsync(); break; }
                if ((int)r.StatusCode != 404) return null; // offline or throttled: try again next time
            }
            foreach (var src in Pictures(md ?? ""))
            {
                var url = Resolve(src, raw, owner, repo);
                if (url == null) continue;
                var (bytes, ext) = await DownloadAsync(url);
                if (bytes == null) continue;
                var file = Path.Combine(Dir, key + ext);
                await File.WriteAllBytesAsync(file, bytes);
                File.Delete(Path.Combine(Dir, key + ".none"));
                return file;
            }
            File.WriteAllText(Path.Combine(Dir, key + ".none"), "");
            return null;
        }
        catch (Exception ex)
        {
            Log.Write($"modimg: {owner}/{repo}: {ex.Message}");
            return null;
        }
        finally { Pending.TryRemove(key, out _); }
    }

    /// <summary>Image sources in README order: markdown ![](src) and HTML &lt;img src&gt;, minus badges and icons.</summary>
    static IEnumerable<string> Pictures(string md)
    {
        var found = Regex.Matches(md, @"!\[[^\]]*\]\(\s*<?([^)\s>]+)>?(?:\s+""[^""]*"")?\s*\)|<img\b[^>]*?\bsrc\s*=\s*[""']([^""']+)[""'][^>]*>", RegexOptions.IgnoreCase)
            .Select(m => new { m.Index, Src = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, Tag = m.Value });
        foreach (var f in found.OrderBy(f => f.Index))
        {
            var s = f.Src.Trim();
            var low = s.ToLowerInvariant();
            if (low.Contains("shields.io") || low.Contains("badge") || low.Contains("/workflows/") || low.Contains("img.youtube.com")
                || low.Contains("visitor") || low.Contains("star-history") || low.EndsWith(".svg") || low.Contains(".svg?")) continue;
            // Tiny pictures (icons next to text) say so in the tag.
            var w = Regex.Match(f.Tag, @"\bwidth\s*=\s*[""']?(\d+)", RegexOptions.IgnoreCase);
            if (w.Success && int.TryParse(w.Groups[1].Value, out var px) && px < 120) continue;
            yield return s;
        }
    }

    static string? Resolve(string src, string raw, string owner, string repo)
    {
        if (src.StartsWith("//")) src = "https:" + src;
        if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) src = "https://" + src[7..];
        if (!src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || src.StartsWith('#')) return null;
            src = src.StartsWith('/') ? $"https://raw.githubusercontent.com/{owner}/{repo}/HEAD{src}" : raw + src.TrimStart('.', '/');
        }
        // A picture's page on GitHub (github.com/o/r/blob/branch/path) → the file itself.
        var blob = Regex.Match(src, @"^https://github\.com/([^/]+)/([^/]+)/(?:blob|raw)/(.+)$", RegexOptions.IgnoreCase);
        if (blob.Success) src = $"https://raw.githubusercontent.com/{blob.Groups[1].Value}/{blob.Groups[2].Value}/{blob.Groups[3].Value.Split('?')[0]}";
        return Uri.TryCreate(src, UriKind.Absolute, out _) ? src : null;
    }

    /// <summary>The bytes when the answer is a PNG, JPEG, GIF or WebP picture (by its first bytes) under 4 MB.</summary>
    static async Task<(byte[]?, string)> DownloadAsync(string url)
    {
        try
        {
            using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            if (!r.IsSuccessStatusCode || r.Content.Headers.ContentLength > MaxBytes) return (null, "");
            await using var s = await r.Content.ReadAsStreamAsync();
            using var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(buf)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > MaxBytes) return (null, "");
            }
            var b = ms.ToArray();
            var ext = Kind(b);
            return ext == null ? (null, "") : (b, ext);
        }
        catch (Exception) { return (null, ""); }
    }

    static string? Kind(byte[] b)
    {
        if (b.Length < 12) return null;
        if (b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return ".png";
        if (b[0] == 0xFF && b[1] == 0xD8) return ".jpg";
        if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return ".gif";
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return ".webp";
        return null;
    }

    public static string ContentType(string file) => Path.GetExtension(file) switch
    {
        ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp", _ => "image/jpeg",
    };
}
