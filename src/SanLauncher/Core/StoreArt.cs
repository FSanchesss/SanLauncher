using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace SanLauncher.Core;

/// <summary>
/// The covers of the game's editions and add-ons, as the Microsoft Store shows them: the product's
/// poster, read from the Store's public catalogue and kept small in Settings.Home\storeimg. Nothing of it
/// ships with the launcher; only the products below are ever asked for.
/// </summary>
static class StoreArt
{
    /// <summary>The game (9NL3WWNZLZZN), its Ultimate Edition, and the add-ons the game asks a licence for.</summary>
    public static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
        { "9NL3WWNZLZZN", "9NNZSNHLR63L", "9PN4LLBR8RCH", "9PLVSSH8849X" };

    static readonly HttpClient Http = MakeHttp();
    static readonly ConcurrentDictionary<string, Task<string?>> Pending = new();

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
            var d = Path.Combine(Settings.Home, "storeimg");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static Task<string?> GetAsync(string id)
    {
        // ID-LOGO: the product's logo (the game's title on black), for the screen shown while the game opens.
        var logo = id.EndsWith("-LOGO", StringComparison.OrdinalIgnoreCase);
        if (!Known.Contains(logo ? id[..^5] : id)) return Task.FromResult<string?>(null);
        var file = Path.Combine(Dir, id.ToUpperInvariant() + ".jpg");
        if (File.Exists(file)) return Task.FromResult<string?>(file);
        return Pending.GetOrAdd(id.ToUpperInvariant(), _ => Task.Run(() => FetchAsync(id.ToUpperInvariant(), file)));
    }

    static async Task<string?> FetchAsync(string id, string file)
    {
        try
        {
            var logo = id.EndsWith("-LOGO");
            var j = JsonNode.Parse(await Http.GetStringAsync($"https://displaycatalog.mp.microsoft.com/v7.0/products?bigIds={(logo ? id[..^5] : id)}&market=US&languages=en-us"));
            var images = j?["Products"]?[0]?["LocalizedProperties"]?[0]?["Images"]?.AsArray();
            var uri = logo ? images?.FirstOrDefault(i => (string?)i?["ImagePurpose"] == "Logo")?["Uri"]?.ToString()
                   : images?.FirstOrDefault(i => (string?)i?["ImagePurpose"] == "Poster")?["Uri"]?.ToString()
                   ?? images?.FirstOrDefault(i => (string?)i?["ImagePurpose"] == "BoxArt")?["Uri"]?.ToString();
            if (uri == null || !uri.StartsWith("//store-images.s-microsoft.com/")) return null;
            var bytes = await Http.GetByteArrayAsync("https:" + uri + (logo ? "?w=600&h=600&q=92&format=jpg" : "?w=360&h=540&q=85&format=jpg"));
            if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return null;
            await File.WriteAllBytesAsync(file, bytes);
            return file;
        }
        catch (Exception ex)
        {
            Log.Write($"storeimg {id}: {ex.Message}");
            return null;
        }
        finally { Pending.TryRemove(id, out _); }
    }
}
