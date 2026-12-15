// The Xbox app's own sign-in, through xbox_broker.ps1 (copied unchanged from Noamb15/gta6-ps5-to-victory
// @ 4be1c05, MIT; see THIRD_PARTY_NOTICES.md). The broker runs inside the Xbox app's package
// (Invoke-CommandInDesktopPackage), as the user and never as administrator, signs each request there and
// sends it. No token leaves that process: this side only sees status codes, a few headers and bodies.
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SanLauncher.Core;

namespace SanLauncher.Xbox;

public sealed class XboxAppException(string message) : Exception(message);

/// <summary>One reply from the broker: the HTTP status, the headers it keeps and the body.</summary>
public sealed record BrokerReply(int Status, Dictionary<string, string> Headers, byte[] Body)
{
    public string Text => Encoding.UTF8.GetString(Body);
    public string Header(string name) => Headers.GetValueOrDefault(name.ToLowerInvariant(), "");
}

public sealed class XboxAppBroker : IDisposable
{
    const string XboxAppFamily = "Microsoft.GamingApp_8wekyb3d8bbwe";
    const string ScriptResource = "xbox/xbox_broker.ps1";

    NamedPipeClientStream? _pipe;
    StreamReader? _reader;
    StreamWriter? _writer;
    readonly SemaphoreSlim _gate = new(1, 1);

    public string Xuid { get; private set; } = "";
    public string Gamertag { get; private set; } = "";

    /// <summary>The broker script, written out of the exe each time so it is always the reviewed copy.</summary>
    static string WriteScript()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(ScriptResource)
                      ?? throw new XboxAppException("xbox_broker.ps1 is missing from the build");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var path = Path.Combine(Settings.Home, "xbox_broker.ps1");
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    static string Quote(string s) => s.Replace("'", "''");

    public static async Task<XboxAppBroker> StartAsync(CancellationToken ct)
    {
        var pipe = "GTA6SaveToAnything-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var script = WriteScript();
        var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var args = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\" -PipeName {pipe}";
        var cmd = $"Invoke-CommandInDesktopPackage -PackageFamilyName '{XboxAppFamily}' -AppId 'Microsoft.Xbox.App' " +
                  $"-Command '{Quote(ps)}' -Args '{Quote(args)}' -PreventBreakaway -ErrorAction Stop";
        var psi = new ProcessStartInfo(ps) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", cmd }) psi.ArgumentList.Add(a);
        using (var p = Process.Start(psi) ?? throw new XboxAppException(L.T("XboxAppMissing")))
        {
            var err = await p.StandardError.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0)
            {
                Log.Write("xbox broker start: " + err.Split('\n').FirstOrDefault()?.Trim());
                throw new XboxAppException(L.T("XboxAppMissing"));
            }
        }

        var b = new XboxAppBroker();
        var until = DateTime.UtcNow.AddSeconds(45);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var c = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await c.ConnectAsync(500, ct);
                b._pipe = c;
                break;
            }
            catch (TimeoutException) { c.Dispose(); }
            catch (IOException) { c.Dispose(); await Task.Delay(250, ct); }
            if (DateTime.UtcNow > until) throw new XboxAppException(L.T("XboxAppSlow"));
        }
        var utf8 = new UTF8Encoding(false);
        b._reader = new StreamReader(b._pipe, utf8, false, 65536, true);
        b._writer = new StreamWriter(b._pipe, utf8, 65536, true) { AutoFlush = true, NewLine = "\n" };

        var hello = await b.ReadAsync(ct);
        if ((bool?)hello["ok"] != true)
        {
            b.Dispose();
            var reason = (string?)hello["reason"] ?? "";
            Log.Write($"xbox broker: {reason} {(string?)hello["detail"]}");
            throw new XboxAppException(reason == "not_signed_in" ? L.T("XboxAppSignIn") : L.T("XboxAppMissing"));
        }
        b.Xuid = (string?)hello["xuid"] ?? "";
        b.Gamertag = (string?)hello["gamertag"] ?? "";
        if (!b.Xuid.All(char.IsAsciiDigit) || b.Xuid.Length == 0) { b.Dispose(); throw new XboxAppException(L.T("XboxAppSignIn")); }
        return b;
    }

    async Task<JsonObject> ReadAsync(CancellationToken ct)
    {
        var line = await _reader!.ReadLineAsync(ct) ?? throw new XboxAppException(L.T("XboxAppClosed"));
        return JsonNode.Parse(line)?.AsObject() ?? throw new XboxAppException(L.T("XboxAppClosed"));
    }

    /// <summary>Sends one request through the broker. sign=false only for the upload address the save service gave.</summary>
    public async Task<BrokerReply> SendAsync(string method, string url, IDictionary<string, string> headers, byte[]? body,
                                             CancellationToken ct, bool sign = true, bool refresh = false)
    {
        var h = new JsonObject();
        foreach (var kv in headers) h[kv.Key] = kv.Value;
        var q = new JsonObject
        {
            ["method"] = method, ["url"] = url, ["headers"] = h, ["sign"] = sign, ["refresh"] = refresh,
            ["body"] = body is { Length: > 0 } ? Convert.ToBase64String(body) : "",
        };
        await _gate.WaitAsync(ct);
        try
        {
            await _writer!.WriteLineAsync(q.ToJsonString().AsMemory(), ct);
            var r = await ReadAsync(ct);
            if (r["error"] is JsonNode e) throw new XboxAppException($"{method}: {(string?)e}");
            var kept = new Dictionary<string, string>();
            if (r["headers"] is JsonObject ho)
                foreach (var kv in ho) kept[kv.Key.ToLowerInvariant()] = kv.Value?.ToString() ?? "";
            var b64 = (string?)r["body"] ?? "";
            return new BrokerReply((int?)r["status"] ?? 0, kept, b64.Length > 0 ? Convert.FromBase64String(b64) : []);
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        try { _writer?.WriteLine("{\"close\": true}"); } catch { }
        try { _pipe?.Dispose(); } catch { }
        _gate.Dispose();
    }
}
