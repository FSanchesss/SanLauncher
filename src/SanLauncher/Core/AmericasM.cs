using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SanLauncher.Core;

/// <summary>
/// AmericasM (https://americasm.tech): its public server list and its americasm:// links. Nothing of it ships here or is
/// downloaded by the launcher; its own installer registers the link for the user, and joining hands the server over to it.
/// </summary>
public static partial class AmericasM
{
    public const string DownloadPage = "https://americasm.tech/download";

    [GeneratedRegex("^cta:[0-9a-f]{32}$")]
    private static partial Regex ServerId();

    public static async Task<object> ServersAsync(CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 SanLauncher");
        var j = JsonNode.Parse(await http.GetStringAsync("https://americasm.tech/v1/directory", ct));
        var servers = (j?.AsArray() ?? new JsonArray()).Select(s => new
        {
            id = (string?)s?["server_id"] ?? "",
            name = (string?)s?["name"] ?? "",
            players = (int?)s?["players"] ?? 0,
            max = (int?)s?["max_players"] ?? 0,
            version = (string?)s?["server_version"] ?? "",
            whitelist = (bool?)s?["whitelisted"] == true,
            tags = (s?["tags"] as JsonArray ?? new JsonArray()).Select(t => (string?)t ?? "").ToList(),
        })
        .Where(s => ServerId().IsMatch(s.id))
        .OrderByDescending(s => s.players)
        .ToList();
        return new { servers, installed = Installed() };
    }

    /// <summary>The program behind americasm:// links is on this PC.</summary>
    public static bool Installed()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\americasm\shell\open\command");
        var exe = (key?.GetValue(null) as string)?.Split('"') is { Length: > 1 } parts ? parts[1] : null;
        return exe != null && File.Exists(exe);
    }

    /// <summary>Opens AmericasM on a server of the list. It uses the game and build set up in AmericasM itself.</summary>
    public static void Join(string id)
    {
        if (!ServerId().IsMatch(id)) throw new ArgumentException("Unknown server id", nameof(id));
        if (!Installed()) throw new InvalidOperationException(L.T("AmNeed"));
        Process.Start(new ProcessStartInfo("americasm://connect/" + id) { UseShellExecute = true });
    }
}
