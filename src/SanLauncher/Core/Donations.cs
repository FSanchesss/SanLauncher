using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace SanLauncher.Core;

/// <summary>
/// The Support page's goal and supporters: one public file (donations.json on the repo's "donations" branch)
/// that a GitHub Actions job rebuilds from LivePix and the USDT address every 15 minutes
/// (tools/donations/donations.mjs). It holds the total, the goal, how many gave and the latest supporters' names,
/// messages and tiers, never an amount per person. The last copy is kept in Settings.Home for when offline.
/// </summary>
static class Donations
{
    const string Url = "https://raw.githubusercontent.com/FSanchesss/SanLauncher/donations/donations.json";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static JsonNode? _last;
    static DateTime _at;

    static string Cache => Path.Combine(Settings.Home, "donations.json");

    /// <summary>The goal and supporters, or null when there is no data yet (the page then shows the plain cards).</summary>
    public static async Task<JsonNode?> GetAsync(CancellationToken ct)
    {
        if (_last != null && DateTime.UtcNow - _at < TimeSpan.FromMinutes(2)) return _last;
        try
        {
            var text = await Http.GetStringAsync(Url + "?t=" + DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute, ct);
            var node = JsonNode.Parse(text);
            if (node?["goal"] == null) return Saved();
            (node as JsonObject)?.Remove("crypto");
            _last = node;
            _at = DateTime.UtcNow;
            try { File.WriteAllText(Cache, node.ToJsonString()); } catch { }
            return node;
        }
        catch (Exception ex)
        {
            Log.Write("donations: " + ex.Message);
            return Saved();
        }
    }

    static JsonNode? Saved()
    {
        try { return File.Exists(Cache) ? JsonNode.Parse(File.ReadAllText(Cache)) : null; }
        catch { return null; }
    }
}
