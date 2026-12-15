// Story saves between this PC and the Xbox cloud (Connected Storage), through the Xbox app's sign-in.
// The protocol is the console's, as gta6-ps5-to-victory (Noamb15, MIT) uses it: back the cloud up, lock it,
// upload new atoms, point the container at them (If-Match), read them back, unlock.
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SanLauncher.Core;

namespace SanLauncher.Xbox;

/// <summary>A container in the cloud with its atom map and every atom's bytes.</summary>
public sealed record CloudSlot(JsonObject Entry, JsonObject Manifest, string Etag, List<(string Name, string Ref, byte[] Data)> Atoms)
{
    public string FileName => (string?)Entry["fileName"] ?? "";
    public string Name => FileName.Split(',')[0];
    public string Display => (string?)Entry["displayName"] ?? "";
    public byte[]? Atom(string name) => Atoms.FirstOrDefault(a => a.Name == name).Data;
}

/// <summary>A story slot as each side has it, for the side-by-side list.</summary>
public sealed record SlotView(string Slot, string? PcTitle, DateTime? PcWhen, string? XboxTitle, DateTime? XboxWhen);

sealed class ConnectedStorage(XboxAppBroker b)
{
    public const string Pfn = "RockstarGamesInc.28872443D20A7_k2ss7vbb13xte";
    const int Block = 4 * 1024 * 1024;
    readonly string _root = $"https://titlestorage.xboxlive.com/connectedstorage/users/xuid({b.Xuid})/scids/{Paths.Scid}";
    string? _lock;

    async Task<BrokerReply> CallAsync(string method, string suffix, JsonNode? body, CancellationToken ct, Dictionary<string, string>? extra = null)
    {
        var h = new Dictionary<string, string>
        {
            ["x-xbl-contract-version"] = "107", ["Accept"] = "application/json, */*", ["Accept-Language"] = "en-US",
            ["x-xbl-pfn"] = Pfn, ["Accept-Encoding"] = "identity",
        };
        byte[]? raw = null;
        if (body != null)
        {
            h["Content-Type"] = "application/json";
            raw = Encoding.UTF8.GetBytes(body.ToJsonString());
        }
        if (_lock != null) h["x-xbl-lock-ext"] = _lock;
        foreach (var kv in extra ?? new()) h[kv.Key] = kv.Value;
        var r = await b.SendAsync(method, _root + suffix, h, raw, ct);
        if (r.Status == 401) r = await b.SendAsync(method, _root + suffix, h, raw, ct, refresh: true);
        return r;
    }

    static BrokerReply Ok(BrokerReply r, int[] codes, string what) =>
        codes.Contains(r.Status) ? r : throw new XboxAppException($"Xbox: {what} ({r.Status})");

    public async Task<List<JsonObject>> ListAsync(CancellationToken ct)
    {
        var all = new List<JsonObject>();
        string? token = null;
        while (true)
        {
            var q = "?maxItems=100" + (token != null ? "&continuationToken=" + Uri.EscapeDataString(token) : "");
            var p = JsonNode.Parse(Ok(await CallAsync("GET", q, null, ct), [200], "list").Text)!.AsObject();
            foreach (var e in p["blobs"]?.AsArray() ?? []) if (e is JsonObject o) all.Add((JsonObject)o.DeepClone());
            token = (string?)p["pagingInfo"]?["continuationToken"];
            if (string.IsNullOrEmpty(token)) return all;
        }
    }

    static string Esc(string s, string safe) =>
        string.Concat(s.Select(c => char.IsAsciiLetterOrDigit(c) || safe.Contains(c) ? c.ToString() : Uri.EscapeDataString(c.ToString())));

    public async Task<(JsonObject Manifest, string Etag)> ManifestAsync(string fileName, CancellationToken ct)
    {
        var r = Ok(await CallAsync("GET", "/" + Esc(fileName, ",._-"), null, ct), [200], "read " + fileName);
        return (JsonNode.Parse(r.Text)!.AsObject(), r.Header("etag"));
    }

    public async Task<byte[]> DownloadAsync(string atom, CancellationToken ct)
    {
        var reference = atom.Contains(',') ? atom : atom + ",binary";
        return Ok(await CallAsync("GET", "/" + Esc(reference, ",-"), null, ct), [200], "download").Body;
    }

    public async Task<bool> TryLockAsync(CancellationToken ct)
    {
        _lock = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        var r = await CallAsync("PUT", "/lock?friendlyName=GTA6%20Save%20to%20Anything", null, ct, new() { ["x-xbl-lock-ver"] = "1" });
        if (r.Status is 200 or 201) return true;
        _lock = null;
        if (r.Status is 409 or 423) return false;
        throw new XboxAppException($"Xbox: lock ({r.Status})");
    }

    public async Task UnlockAsync(bool uploaded)
    {
        if (_lock == null) return;
        for (int i = 0; i < 2; i++)
        {
            try
            {
                var r = await CallAsync("DELETE", $"/lock?newSavesUploaded={(uploaded ? "true" : "false")}", null, CancellationToken.None);
                if (r.Status is 200 or 204 or 404) break;
            }
            catch { }
        }
        _lock = null;
    }

    static string NewAtomId()
    {
        var h = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToCharArray();
        h[12] = '4';
        h[16] = "89AB"[Convert.ToInt32(h[16].ToString(), 16) & 3];
        var s = new string(h);
        return $"{s[..8]}-{s[8..12]}-{s[12..16]}-{s[16..20]}-{s[20..]}";
    }

    public async Task<string> UploadAtomAsync(byte[] data, CancellationToken ct)
    {
        var id = NewAtomId();
        var p = JsonNode.Parse(Ok(await CallAsync("POST", $"/atoms/{id}", new JsonObject { ["size"] = data.Length }, ct), [200, 201], "create file").Text)!;
        var uri = (string?)p["blobUri"] ?? (string?)p["BlobUri"] ?? "";
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Scheme != "https" || !u.Host.EndsWith(".blob.core.windows.net", StringComparison.OrdinalIgnoreCase))
            throw new XboxAppException(L.T("XboxBadUpload"));
        var ids = new JsonArray();
        for (int at = 0, n = 0; at < Math.Max(data.Length, 1); at += Block, n++)
        {
            var block = Convert.ToBase64String(BitConverter.GetBytes(n));
            var url = $"{uri}{(uri.Contains('?') ? '&' : '?')}comp=block&blockid={Uri.EscapeDataString(block)}";
            var part = data.AsSpan(at, Math.Min(Block, data.Length - at)).ToArray();
            Ok(await b.SendAsync("PUT", url, new Dictionary<string, string> { ["Content-Type"] = "application/octet-stream", ["x-ms-blob-type"] = "BlockBlob" }, part, ct, sign: false),
               [200, 201], "upload");
            ids.Add(block);
        }
        Ok(await CallAsync("POST", $"/atoms/{id}?commit=true", new JsonObject { ["blockIds"] = ids, ["size"] = data.Length }, ct), [200, 201, 204], "commit file");
        return id;
    }

    public async Task UpdateAsync(string fileName, string display, List<(string Name, string Ref)> atoms, string etag, CancellationToken ct)
    {
        var name = fileName.EndsWith(",savedgame") ? fileName[..^",savedgame".Length] : fileName.Split(',')[0];
        var when = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffff") + "+00:00";
        var q = $"/savedgames/{Uri.EscapeDataString(name)}?clientFileTime={Uri.EscapeDataString(when)}&displayName={Uri.EscapeDataString(display.Length > 0 ? display : name)}";
        var wire = new JsonArray();
        foreach (var (n, r) in atoms) wire.Add(new JsonObject { ["name"] = n, ["atom"] = r.Split(',')[0].ToUpperInvariant() });
        Ok(await CallAsync("PUT", q, new JsonObject { ["atoms"] = wire }, ct, new() { ["If-Match"] = etag }), [200, 201, 204], "update " + name);
    }
}

public static class XboxSaveSync
{
    public static bool IsStory(string name) => name.StartsWith("SARC", StringComparison.OrdinalIgnoreCase);
    static string AtomId(string r) => r.Split(',')[0].Trim().ToLowerInvariant();

    static List<(string Name, string Ref)> AtomRefs(JsonObject manifest) =>
        (manifest["atoms"] as JsonObject ?? []).Select(kv => (kv.Key, kv.Value?.ToString() ?? "")).ToList();

    /// <summary>The cloud, every container and atom, as it is now.</summary>
    static async Task<List<CloudSlot>> SnapshotAsync(ConnectedStorage cloud, Action<string> say, CancellationToken ct)
    {
        var all = new List<CloudSlot>();
        foreach (var e in await cloud.ListAsync(ct))
        {
            var file = (string?)e["fileName"] ?? "";
            say(file.Split(',')[0]);
            var (m, etag) = await cloud.ManifestAsync(file, ct);
            var atoms = new List<(string, string, byte[])>();
            foreach (var (n, r) in AtomRefs(m)) atoms.Add((n, r, await cloud.DownloadAsync(r, ct)));
            all.Add(new CloudSlot(e, m, etag, atoms));
        }
        return all;
    }

    /// <summary>Writes the cloud copy to the backups folder, the same layout as xbox_save_send.py's.</summary>
    static string WriteBackup(List<CloudSlot> snap, string tag)
    {
        var dir = Path.Combine(Paths.BackupDir, $"xbox-nuvem-{DateTime.Now:yyyyMMdd-HHmmss}-{tag}");
        Directory.CreateDirectory(dir);
        var opts = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(Path.Combine(dir, "blobs.json"), new JsonArray(snap.Select(c => (JsonNode)c.Entry.DeepClone()).ToArray()).ToJsonString(opts));
        foreach (var c in snap)
        {
            var d = Path.Combine(dir, c.Name);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "manifest.json"), new JsonObject { ["manifest"] = c.Manifest.DeepClone(), ["etag"] = c.Etag }.ToJsonString(opts));
            foreach (var (n, _, data) in c.Atoms) File.WriteAllBytes(Path.Combine(d, n), data);
        }
        return dir;
    }

    static DateTime? CloudTime(JsonObject e) =>
        DateTime.TryParse((string?)e["clientFileTime"], null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : null;

    /// <summary>Read only: who is signed in, and each story slot on the PC and on the Xbox, side by side.</summary>
    public static async Task<(string Gamertag, List<SlotView> Slots)> CompareAsync(Settings s, CancellationToken ct)
    {
        using var b = await XboxAppBroker.StartAsync(ct);
        var cloud = new ConnectedStorage(b);
        var xbox = new Dictionary<string, (string Title, DateTime? When)>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in await cloud.ListAsync(ct))
        {
            var file = (string?)e["fileName"] ?? "";
            var name = file.Split(',')[0];
            if (!IsStory(name)) continue;
            var title = "";
            var (m, _) = await cloud.ManifestAsync(file, ct);
            var header = AtomRefs(m).FirstOrDefault(a => a.Name == SaveStore.HeaderBlob).Ref;
            if (!string.IsNullOrEmpty(header)) title = SaveStore.HeaderTitle(await cloud.DownloadAsync(header, ct));
            xbox[name] = (title, CloudTime(e));
        }
        var pc = SaveStore.List(s).Where(x => IsStory(x.Name)).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        var slots = pc.Keys.Union(xbox.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Select(k => new SlotView(k.ToUpperInvariant(),
                pc.TryGetValue(k, out var p) ? p.Title : null, pc.TryGetValue(k, out p) ? p.Modified : null,
                xbox.TryGetValue(k, out var x) ? x.Title : null, xbox.TryGetValue(k, out x) ? x.When : null))
            .ToList();
        return (b.Gamertag, slots);
    }

    /// <summary>
    /// Sends the PC's story slots to the Xbox cloud. Only SARC slots the Xbox already has; the cloud is backed
    /// up first, and every slot is read back and compared. Returns where the cloud backup went.
    /// </summary>
    public static async Task<string> SendAsync(Settings s, IReadOnlyList<string> slots, Action<string> say, CancellationToken ct)
    {
        var local = new Dictionary<string, (byte[] Data, byte[] Header)>(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in slots)
        {
            if (!IsStory(slot)) throw new XboxAppException(L.T("XboxOnlyStory"));
            var save = SaveStore.ReadStory(s, slot) ?? throw new XboxAppException(L.F("XboxNoPcSlot", slot));
            if (!BuildHeader(save.Data).AsSpan().SequenceEqual(save.Header)) throw new XboxAppException(L.F("XboxBadHeader", slot));
            local[slot] = save;
        }

        using var b = await XboxAppBroker.StartAsync(ct);
        var cloud = new ConnectedStorage(b);
        say(L.T("XboxStepBackup"));
        var snap = await SnapshotAsync(cloud, _ => { }, ct);
        var backup = WriteBackup(snap, "antes-de-enviar");
        var byName = snap.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var slot in local.Keys)
            if (!byName.ContainsKey(slot)) throw new XboxAppException(L.F("XboxNoCloudSlot", slot));

        var locked = false;
        foreach (var wait in new[] { 0, 15, 30, 30, 45 })
        {
            if (wait > 0) { say(L.F("XboxStepWaiting", wait)); await Task.Delay(TimeSpan.FromSeconds(wait), ct); }
            if (await cloud.TryLockAsync(ct)) { locked = true; break; }
        }
        if (!locked) throw new XboxAppException(L.T("XboxBusy"));

        var uploaded = false;
        try
        {
            foreach (var (slot, (data, header)) in local)
            {
                say(L.F("XboxStepSending", slot));
                var c = byName[slot];
                var (now, etag) = await cloud.ManifestAsync(c.FileName, ct);
                if (!JsonNode.DeepEquals(now, c.Manifest) || (c.Etag.Length > 0 && etag != c.Etag)) throw new XboxAppException(L.F("XboxChanged", slot));
                var old = AtomRefs(c.Manifest);
                var nd = await cloud.UploadAtomAsync(data, ct);
                var nh = await cloud.UploadAtomAsync(header, ct);
                var intended = old.Select(a => (a.Name, a.Name == SaveStore.DataBlob ? nd : a.Name == SaveStore.HeaderBlob ? nh : a.Ref)).ToList();
                var (again, etag2) = await cloud.ManifestAsync(c.FileName, ct);
                if (!JsonNode.DeepEquals(again, c.Manifest) || etag2 != etag) throw new XboxAppException(L.F("XboxChanged", slot));
                uploaded = true;
                await cloud.UpdateAsync(c.FileName, c.Display, intended, etag, ct);

                // read back: the new atoms are there, and their bytes are what was sent
                var (back, _) = await cloud.ManifestAsync(c.FileName, ct);
                var got = AtomRefs(back);
                if (got.Count != intended.Count || got.Any(g => !intended.Any(i => i.Name == g.Name && AtomId(i.Item2) == AtomId(g.Ref))))
                    throw new XboxAppException(L.F("XboxNotThere", slot));
                foreach (var (n, r) in got)
                {
                    var want = n == SaveStore.DataBlob ? data : n == SaveStore.HeaderBlob ? header : c.Atom(n) ?? [];
                    if (!(await cloud.DownloadAsync(r, ct)).AsSpan().SequenceEqual(want)) throw new XboxAppException(L.F("XboxNotThere", slot));
                }
            }
        }
        finally { await cloud.UnlockAsync(uploaded); }
        return backup;
    }

    /// <summary>
    /// Brings the Xbox cloud saves to this PC, as a new version of each container in the selected runtime's data
    /// folder. The cloud copy and the PC saves are both backed up first.
    /// </summary>
    public static async Task<(string? PcBackup, string CloudBackup, int Count)> PullAsync(Settings s, Action<string> say, CancellationToken ct)
    {
        using var b = await XboxAppBroker.StartAsync(ct);
        var cloud = new ConnectedStorage(b);
        var snap = await SnapshotAsync(cloud, n => say(L.F("XboxStepDownloading", n)), ct);
        // Story slots only: the PC keeps its own profile and settings containers.
        var story = snap.Where(c => IsStory(c.Name)).ToList();
        if (story.Count == 0) throw new XboxAppException(L.T("NoCloud"));
        var cloudBackup = WriteBackup(snap, "baixado");
        var pcBackup = SaveStore.Backup(s, "before-xbox");
        foreach (var c in story)
            SaveStore.WriteContainer(s, c.Name, c.Display.Length > 0 ? c.Display : c.Name, c.Atoms.Select(a => (a.Name, a.Data)).ToList());
        return (pcBackup, cloudBackup, story.Count);
    }

    // ---- the game's own header for a story save ----

    static uint Joaat(ReadOnlySpan<byte> data, uint seed = 0)
    {
        uint x = seed;
        foreach (var c in data)
        {
            x += (uint)(sbyte)c;
            x += x << 10;
            x ^= x >> 6;
        }
        x += x << 3;
        x ^= x >> 11;
        return x + (x << 15);
    }

    /// <summary>The "Save Game Header" the game writes for a story save (port of gta6-ps5-to-victory's).</summary>
    public static byte[] BuildHeader(byte[] f0)
    {
        if (f0.Length < 0x158) return [];
        var f1 = new byte[0x128];
        BitConverter.GetBytes(6u).CopyTo(f1, 0);
        BitConverter.GetBytes((uint)f0.Length).CopyTo(f1, 4);
        BitConverter.GetBytes(Joaat(f0)).CopyTo(f1, 8);
        f0.AsSpan(0x20, 8).CopyTo(f1.AsSpan(0x10));
        f0.AsSpan(0x154, 4).CopyTo(f1.AsSpan(0x18));
        f0.AsSpan(0x18, 4).CopyTo(f1.AsSpan(0x1C));
        f0.AsSpan(0x1C, 4).CopyTo(f1.AsSpan(0x20));
        f0.AsSpan(0x28, 0x100).CopyTo(f1.AsSpan(0x24));
        uint h = 0;
        foreach (var (a, e) in new[] { (0x10, 0x18), (0x24, 0x124), (0x18, 0x1C), (0x1C, 0x20), (0x20, 0x24), (0x08, 0x0C) })
            h = Joaat(f1.AsSpan(a, e - a), h);
        BitConverter.GetBytes(h).CopyTo(f1, 0x0C);
        return f1;
    }
}
