// Xbox Live sign-in for reading your own Connected Storage saves.
// Protocol ported from ardax12/xbox-cloud-save-downloader (MIT, see THIRD_PARTY_NOTICES.md):
// Microsoft account device-code sign-in, then a proof-of-possession DeviceToken, a UserToken
// and an XSTS token for http://xboxlive.com. Tokens are kept in memory only, never on disk.
using System.Buffers.Binary;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SanLauncher.Xbox;

public sealed record DeviceCode(string UserCode, string DeviceCodeValue, string VerificationUri, int ExpiresIn, int Interval);

public sealed record XboxToken(string Token, DateTime NotAfter, string? UserHash, string? Xuid, string? Gamertag)
{
    public string Authorization => $"XBL3.0 x={UserHash};{Token}";
}

public sealed class XboxAuthException(string message) : Exception(message);

/// <summary>ECDSA P-256 key and the Xbox Live `Signature` header.</summary>
public sealed class XboxSigner : IDisposable
{
    readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public JsonObject ProofKey()
    {
        var p = _key.ExportParameters(false);
        return new JsonObject
        {
            ["crv"] = "P-256", ["alg"] = "ES256", ["use"] = "sig", ["kty"] = "EC",
            ["x"] = B64Url(p.Q.X!), ["y"] = B64Url(p.Q.Y!),
        };
    }

    /// <summary>Policy 1, FILETIME, method, path+query, authorization, body, each followed by a zero byte.</summary>
    public string Sign(string method, Uri url, byte[] body, string authorization = "")
    {
        long filetime = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 11644473600L) * 10_000_000L;
        using var ms = new MemoryStream();
        Span<byte> u32 = stackalloc byte[4];
        Span<byte> u64 = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(u32, 1); ms.Write(u32); ms.WriteByte(0);
        BinaryPrimitives.WriteInt64BigEndian(u64, filetime); ms.Write(u64); ms.WriteByte(0);
        ms.Write(Encoding.ASCII.GetBytes(method.ToUpperInvariant())); ms.WriteByte(0);
        ms.Write(Encoding.UTF8.GetBytes(url.PathAndQuery)); ms.WriteByte(0);
        ms.Write(Encoding.UTF8.GetBytes(authorization)); ms.WriteByte(0);
        ms.Write(body); ms.WriteByte(0);
        var sig = _key.SignData(ms.ToArray(), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var header = new byte[12 + sig.Length];
        BinaryPrimitives.WriteUInt32BigEndian(header, 1);
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(4), filetime);
        sig.CopyTo(header, 12);
        return Convert.ToBase64String(header);
    }

    public void Dispose() => _key.Dispose();
}

public sealed class XboxAuth : IDisposable
{
    // Public Xbox/Minecraft client id that supports the device-code flow with the Xbox Live scope.
    const string ClientId = "0000000048183522";
    const string Scope = "service::user.auth.xboxlive.com::MBI_SSL";

    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    readonly XboxSigner _signer = new();

    public XboxToken? Xsts { get; private set; }

    public XboxAuth()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher/0.1");
    }

    public async Task<DeviceCode> StartAsync(CancellationToken ct)
    {
        var r = await _http.PostAsync("https://login.live.com/oauth20_connect.srf", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId, ["scope"] = Scope, ["response_type"] = "device_code",
        }), ct);
        var j = await ReadJson(r, ct);
        if (!r.IsSuccessStatusCode) throw new XboxAuthException($"Microsoft sign-in did not start ({(int)r.StatusCode} {j?["error"]})");
        return new DeviceCode(
            (string)j!["user_code"]!, (string)j["device_code"]!,
            (string?)j["verification_uri"] ?? "https://www.microsoft.com/link",
            (int?)j["expires_in"] ?? 900, Math.Max(1, (int?)j["interval"] ?? 5));
    }

    /// <summary>Waits for the person to finish signing in, then exchanges the tokens.</summary>
    public async Task<XboxToken> FinishAsync(DeviceCode code, CancellationToken ct)
    {
        var interval = code.Interval;
        var deadline = DateTime.UtcNow.AddSeconds(code.ExpiresIn);
        string? access = null;
        while (access == null)
        {
            if (DateTime.UtcNow > deadline) throw new XboxAuthException("The sign-in code expired.");
            await Task.Delay(TimeSpan.FromSeconds(interval), ct);
            var r = await _http.PostAsync("https://login.live.com/oauth20_token.srf", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientId,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["device_code"] = code.DeviceCodeValue,
            }), ct);
            var j = await ReadJson(r, ct);
            if (r.IsSuccessStatusCode) { access = (string?)j?["access_token"]; break; }
            var err = (string?)j?["error"];
            if (err == "authorization_pending") continue;
            if (err == "slow_down") { interval += 5; continue; }
            throw new XboxAuthException($"Microsoft sign-in failed ({err ?? ((int)r.StatusCode).ToString()})");
        }

        var device = await PostToken("https://device.auth.xboxlive.com/device/authenticate", new JsonObject
        {
            ["RelyingParty"] = "http://auth.xboxlive.com",
            ["TokenType"] = "JWT",
            ["Properties"] = new JsonObject
            {
                ["AuthMethod"] = "ProofOfPossession",
                ["Id"] = "{" + Guid.NewGuid() + "}",
                ["DeviceType"] = "Win32",
                ["SerialNumber"] = "{" + Guid.NewGuid() + "}",
                ["Version"] = "0.0.0",
                ["ProofKey"] = _signer.ProofKey(),
            },
        }, ct);
        var user = await PostToken("https://user.auth.xboxlive.com/user/authenticate", new JsonObject
        {
            ["RelyingParty"] = "http://auth.xboxlive.com",
            ["TokenType"] = "JWT",
            ["Properties"] = new JsonObject
            {
                ["AuthMethod"] = "RPS",
                ["SiteName"] = "user.auth.xboxlive.com",
                ["RpsTicket"] = "t=" + access,
            },
        }, ct);
        Xsts = await PostToken("https://xsts.auth.xboxlive.com/xsts/authorize", new JsonObject
        {
            ["RelyingParty"] = "http://xboxlive.com",
            ["TokenType"] = "JWT",
            ["Properties"] = new JsonObject
            {
                ["SandboxId"] = "RETAIL",
                ["UserTokens"] = new JsonArray(user.Token),
                ["DeviceToken"] = device.Token,
            },
        }, ct);
        return Xsts;
    }

    async Task<XboxToken> PostToken(string url, JsonObject body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        var uri = new Uri(url);
        using var req = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new ByteArrayContent(bytes) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.Add("x-xbl-contract-version", "1");
        req.Headers.Add("Signature", _signer.Sign("POST", uri, bytes));
        using var r = await _http.SendAsync(req, ct);
        var j = await ReadJson(r, ct);
        if (!r.IsSuccessStatusCode)
        {
            var xerr = r.Headers.TryGetValues("x-err", out var v) ? v.FirstOrDefault() : (string?)j?["XErr"]?.ToString();
            throw new XboxAuthException(xerr switch
            {
                "2148916233" => "This Microsoft account has no Xbox profile.",
                "2148916235" => "Xbox Live is not available for this account or region.",
                "2148916238" => "A child account needs Family Safety approval.",
                _ => $"Xbox sign-in refused ({(int)r.StatusCode}{(xerr != null ? ", " + xerr : "")})",
            });
        }
        var xui = j?["DisplayClaims"]?["xui"]?[0];
        return new XboxToken(
            (string)j!["Token"]!,
            DateTime.TryParse((string?)j["NotAfter"], out var na) ? na.ToUniversalTime() : DateTime.UtcNow.AddHours(1),
            (string?)xui?["uhs"], (string?)xui?["xid"], (string?)xui?["gtg"] ?? (string?)xui?["mgt"]);
    }

    internal static async Task<JsonNode?> ReadJson(HttpResponseMessage r, CancellationToken ct)
    {
        try { return JsonNode.Parse(await r.Content.ReadAsStringAsync(ct)); } catch (JsonException) { return null; }
    }

    public void SignOut() => Xsts = null;

    public void Dispose()
    {
        _http.Dispose();
        _signer.Dispose();
    }
}
