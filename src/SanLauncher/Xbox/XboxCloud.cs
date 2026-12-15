// Read-only Xbox Connected Storage client (HTTP GET only): lists the title's save containers,
// reads each one's atom map and downloads the atoms. Ported from
// ardax12/xbox-cloud-save-downloader (MIT, see THIRD_PARTY_NOTICES.md).
using System.Net.Http;
using System.Text.Json.Nodes;

namespace SanLauncher.Xbox;

public sealed record CloudBlob(string FileName, string DisplayName, DateTime? Modified, long Size)
{
    /// <summary>"SARC0015,savedgame" → "SARC0015": the container name the title uses.</summary>
    public string Container => FileName.Split(',')[0];
}

public sealed record CloudContainer(CloudBlob Blob, List<(string Blob, byte[] Data)> Atoms);

public sealed class XboxCloud(XboxToken xsts)
{
    const string Base = "https://titlestorage.xboxlive.com";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    HttpRequestMessage Get(string url, string? pfn)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("Authorization", xsts.Authorization);
        req.Headers.Add("x-xbl-contract-version", "107");
        req.Headers.Accept.ParseAdd("application/json, */*");
        req.Headers.AcceptLanguage.ParseAdd("en-US");
        if (!string.IsNullOrEmpty(pfn)) req.Headers.Add("x-xbl-pfn", pfn);
        return req;
    }

    static string Escape(string s) => Uri.EscapeDataString(s).Replace("%2C", ",");

    /// <summary>The title's package family name from the person's Title Hub history (needed by Connected Storage).</summary>
    public async Task<(string? Pfn, string? Scid, string? Name)> FindTitleAsync(string titleIdDecimal, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"https://titlehub.xboxlive.com/users/xuid({xsts.Xuid})/titles/titlehistory/decoration/scid,image,detail");
        req.Headers.Add("Authorization", xsts.Authorization);
        req.Headers.Add("x-xbl-contract-version", "2");
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.AcceptLanguage.ParseAdd("en-US");
        using var r = await Http.SendAsync(req, ct);
        if (!r.IsSuccessStatusCode) return (null, null, null);
        var j = await XboxAuth.ReadJson(r, ct);
        foreach (var t in j?["titles"]?.AsArray() ?? new JsonArray())
        {
            if ((string?)t?["titleId"] == titleIdDecimal)
                return ((string?)t?["pfn"], (string?)t?["serviceConfigId"], (string?)t?["name"]);
        }
        return (null, null, null);
    }

    public async Task<List<CloudBlob>> ListAsync(string scid, string? pfn, CancellationToken ct)
    {
        var list = new List<CloudBlob>();
        string? token = null;
        do
        {
            var url = $"{Base}/connectedstorage/users/xuid({xsts.Xuid})/scids/{scid}" + (token != null ? "?continuationToken=" + Uri.EscapeDataString(token) : "");
            using var r = await Http.SendAsync(Get(url, pfn), ct);
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound) return list;
            if (!r.IsSuccessStatusCode) throw new XboxAuthException($"Connected Storage refused the listing ({(int)r.StatusCode}).");
            var j = await XboxAuth.ReadJson(r, ct);
            foreach (var b in j?["blobs"]?.AsArray() ?? new JsonArray())
            {
                if (b == null) continue;
                list.Add(new CloudBlob(
                    (string?)b["fileName"] ?? "",
                    (string?)b["displayName"] ?? "",
                    DateTime.TryParse((string?)b["clientFileTime"], out var t) ? t.ToLocalTime() : null,
                    (long?)b["size"] ?? 0));
            }
            token = (string?)j?["pagingInfo"]?["continuationToken"];
        } while (!string.IsNullOrEmpty(token));
        return list;
    }

    /// <summary>One container: its atom map ("Save Game Data" → "GUID,binary"), then every atom's bytes.</summary>
    public async Task<CloudContainer> DownloadAsync(string scid, string? pfn, CloudBlob blob, CancellationToken ct)
    {
        var baseUrl = $"{Base}/connectedstorage/users/xuid({xsts.Xuid})/scids/{scid}/";
        using var r = await Http.SendAsync(Get(baseUrl + Escape(blob.FileName), pfn), ct);
        if (!r.IsSuccessStatusCode) throw new XboxAuthException($"Could not read {blob.FileName} ({(int)r.StatusCode}).");
        var j = await XboxAuth.ReadJson(r, ct);
        var atoms = new List<(string, byte[])>();
        foreach (var (name, id) in j?["atoms"]?.AsObject() ?? new JsonObject())
        {
            using var ar = await Http.SendAsync(Get(baseUrl + Escape((string)id!), pfn), ct);
            if (!ar.IsSuccessStatusCode) throw new XboxAuthException($"Could not download {name} of {blob.FileName} ({(int)ar.StatusCode}).");
            atoms.Add((name, await ar.Content.ReadAsByteArrayAsync(ct)));
        }
        // Data first, header second, as VIctory's containers have them.
        atoms.Sort((a, b) => Order(a.Item1).CompareTo(Order(b.Item1)));
        return new CloudContainer(blob, atoms);
    }

    static int Order(string blob) => blob switch
    {
        Core.SaveStore.DataBlob => 0,
        Core.SaveStore.HeaderBlob => 1,
        _ => 2,
    };
}
