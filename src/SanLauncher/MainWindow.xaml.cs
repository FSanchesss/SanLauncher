using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using SanLauncher.Core;
using SanLauncher.Xbox;

namespace SanLauncher;

/// <summary>
/// Hosts the web UI (ui/, embedded, served as https://sanlauncher.app/) in WebView2 and answers
/// its messages: { id, cmd, args } in, { id, ok, data | error } out, plus { event, data } pushes.
/// </summary>
public partial class MainWindow : Window
{
    const string Origin = "https://sanlauncher.app/";
    /// <summary>
    /// Donation pages ("buy me a coffee"): LivePix takes Pix from Brazil, Ko-fi takes card and PayPal from
    /// anywhere. An empty address hides its button; with both empty the support buttons stay hidden.
    /// </summary>
    const string SupportPix = "https://livepix.gg/sanchesss", SupportKofi = "";
    /// <summary>Crypto donations: USDT on the Solana network, to this deposit address. Empty hides the card.</summary>
    const string SupportUsdtSol = "BxPXtTgR6YKzZwkeTBMNR5Tukppejm2d6S2QRKxPeyvD";
    const string ArtHost = "art";
    const string GameHost = "game";
    const string BgHost = "bg";
    const string ShotHost = "saveshot";

    readonly Settings _s;
    readonly CancellationTokenSource _life = new();
    XboxAuth? _xbox;
    CancellationTokenSource? _signInCts;
    List<CloudBlob> _cloud = new();
    string? _pfn;
    string _scid = Paths.Scid;

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public MainWindow()
    {
        InitializeComponent();
        _s = Settings.Load();
        L.I.Lang = _s.Language;
        // Maximized, the window overhangs the screen by 8 px. Otherwise the page reaches the edge: a frame
        // around it never matched the frosted page, and the page's own edge handles resize the window.
        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            Root.Margin = max ? new Thickness(8) : new Thickness(0);
            Glass.Round(this);
            Push("win.state", new { max });
        };
        SourceInitialized += (_, _) => { Glass.Apply(this, _s.Glass); Glass.Round(this); };
        Loaded += async (_, _) => await StartWeb();
    }

    // ================= hosting =================

    async Task StartWeb()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Home, "webview"));
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (Exception)
        {
            Web.Visibility = Visibility.Collapsed;
            NoRuntime.Visibility = Visibility.Visible;
            NoRuntime.Text = "SanLauncher needs the Microsoft Edge WebView2 Runtime: https://go.microsoft.com/fwlink/p/?LinkId=2124703";
            return;
        }
        var core = Web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = Environment.GetCommandLineArgs().Contains("--devtools");
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        MapFolders();

        core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            var path = Uri.UnescapeDataString(new Uri(e.Request.Uri).AbsolutePath.TrimStart('/'));
            if (path.Length == 0) path = "index.html";
            // /storeimg/ID: the Store cover of an edition or add-on of the game, fetched once and kept.
            if (path.StartsWith("storeimg/"))
            {
                var id = path["storeimg/".Length..];
                var deferral = e.GetDeferral();
                _ = Task.Run(async () =>
                {
                    var file = await StoreArt.GetAsync(id);
                    var bytes = file != null ? await File.ReadAllBytesAsync(file) : null;
                    Dispatcher.Invoke(() =>
                    {
                        e.Response = bytes != null
                            ? core.Environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", "Content-Type: image/jpeg\r\nCache-Control: max-age=604800")
                            : core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                        deferral.Complete();
                    });
                });
                return;
            }
            // /shot/NAME: one of the game's screenshots from the official page, fetched once and kept.
            if (path.StartsWith("shot/"))
            {
                var name = path["shot/".Length..];
                var deferral = e.GetDeferral();
                _ = Task.Run(async () =>
                {
                    var file = await ShotService.GetAsync(name);
                    var bytes = file != null ? await File.ReadAllBytesAsync(file) : null;
                    Dispatcher.Invoke(() =>
                    {
                        e.Response = bytes != null
                            ? core.Environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", "Content-Type: image/jpeg\r\nCache-Control: max-age=604800")
                            : core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                        deferral.Complete();
                    });
                });
                return;
            }
            // /modimg/owner/repo: the picture of a mod from its GitHub README, fetched once and kept.
            if (path.StartsWith("modimg/"))
            {
                var parts = path.Split('/');
                var deferral = e.GetDeferral();
                _ = Task.Run(async () =>
                {
                    var file = parts.Length == 3 ? await ModImages.GetAsync(parts[1], parts[2]) : null;
                    var bytes = file != null ? await File.ReadAllBytesAsync(file) : null;
                    Dispatcher.Invoke(() =>
                    {
                        e.Response = bytes != null
                            ? core.Environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", "Content-Type: " + ModImages.ContentType(file!) + "\r\nCache-Control: max-age=604800")
                            : core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                        deferral.Complete();
                    });
                });
                return;
            }
            // Pictures from this PC: /art/ (the official art cache), /game/ (the dump), /bg/ (own folder).
            var local = LocalPicture(path);
            if (local != null)
            {
                e.Response = File.Exists(local)
                    ? core.Environment.CreateWebResourceResponse(new MemoryStream(File.ReadAllBytes(local)), 200, "OK", "Content-Type: " + ContentType(local) + "\r\nCache-Control: max-age=86400")
                    : core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
                return;
            }
            // MSBuild's %(RecursiveDir) names subfolder resources with a backslash (ui/vendor\gsap.min.js).
            var asm = typeof(MainWindow).Assembly;
            var stream = asm.GetManifestResourceStream("ui/" + path) ?? asm.GetManifestResourceStream("ui/" + path.Replace('/', '\\'));
            e.Response = stream == null
                ? core.Environment.CreateWebResourceResponse(null, 404, "Not Found", "")
                : core.Environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: " + ContentType(path));
        };
        // Only the launcher's own pages load here; links go to the default browser.
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) { e.Cancel = true; OpenUrl(e.Uri); }
        };
        core.NewWindowRequested += (_, e) => { e.Handled = true; OpenUrl(e.Uri); };
        core.WebMessageReceived += OnMessage;
        // `--page saves` opens on that page; `--play` starts the selected installation at once.
        var args = Environment.GetCommandLineArgs();
        var query = new List<string>();
        var at = Array.IndexOf(args, "--page");
        if (at >= 0 && at + 1 < args.Length) query.Add("page=" + Uri.EscapeDataString(args[at + 1]));
        // `--setup` opens the first-start setup again.
        if (args.Contains("--setup")) query.Add("setup=1");
        if (args.Contains("--play")) query.Add("play=1");
        core.Navigate(Origin + "index.html" + (query.Count > 0 ? "?" + string.Join("&", query) : ""));
    }

    void MapFolders() { }

    /// <summary>The file behind /art/x, /game/x or /bg/x: only plain file names in those three folders, only pictures.</summary>
    string? LocalPicture(string path)
    {
        var slash = path.IndexOf('/');
        if (slash <= 0) return null;
        var (area, name) = (path[..slash], path[(slash + 1)..]);
        if (name.Length == 0 || name != Path.GetFileName(name)) return null;
        if (!new[] { ".jpg", ".jpeg", ".png" }.Contains(Path.GetExtension(name).ToLowerInvariant())) return null;
        var dir = area switch
        {
            ArtHost => ArtService.CacheDir,
            GameHost => Paths.GameDirOk(_s.GameDir) ? _s.GameDir : null,
            BgHost => Directory.Exists(_s.BackgroundDir) ? _s.BackgroundDir : null,
            ShotHost => SaveShots.Dir,
            _ => null,
        };
        return dir == null ? (area is ArtHost or GameHost or BgHost or ShotHost ? "" : null) : Path.Combine(dir, name);
    }

    static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" => "image/jpeg",
        ".woff2" => "font/woff2",
        _ => "application/octet-stream",
    };

    void Push(string evt, object? data) =>
        Web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { @event = evt, data }, Json));

    async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(Origin, StringComparison.OrdinalIgnoreCase)) return;
        JsonNode? msg;
        try { msg = JsonNode.Parse(e.WebMessageAsJson); } catch { return; }
        var id = (int?)msg?["id"] ?? 0;
        var cmd = (string?)msg?["cmd"] ?? "";
        var args = msg?["args"] as JsonObject ?? new JsonObject();
        object? result = null;
        string? error = null;
        try { result = await Handle(cmd, args); }
        catch (Exception ex) { error = ex.Message; Log.Write($"{cmd}: {ex.Message}"); }
        if (id != 0)
            Web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { id, ok = error == null, data = result, error }, Json));
    }

    // ================= commands =================

    async Task<object?> Handle(string cmd, JsonObject a)
    {
        switch (cmd)
        {
            case "init": return Init();
            case "art.fetch": _ = FetchArtAsync(); return null;
            case "shots": return await ShotService.ListAsync(_life.Token);
            case "donations": return await Donations.GetAsync(_life.Token);
            case "log": Log.Write("ui: " + (string?)a["text"]); return null;
            case "state": return State();
            case "win": Window((string?)a["action"] ?? ""); return null;

            case "profile.select":
                _s.SelectedProfile = (string?)a["id"] ?? _s.SelectedProfile;
                _s.Save();
                return Profiles();
            case "profile.save":
            {
                var incoming = a["profile"].Deserialize<Profile>(Json) ?? throw new InvalidOperationException("no profile");
                var p = _s.Profiles.FirstOrDefault(x => x.Id == incoming.Id);
                if (p == null) _s.Profiles.Add(p = incoming);
                p.Name = string.IsNullOrWhiteSpace(incoming.Name) ? "Series S" : incoming.Name.Trim();
                p.Console = incoming.Console == "series-x" ? "series-x" : "series-s";
                p.Resolution = incoming.Resolution is "1440" or "1080to1440" or "4k" ? incoming.Resolution : "1440";
                p.Dlss = incoming.Dlss is "off" or "dlaa" or "quality" or "balanced" or "performance" or "ultraperformance" ? incoming.Dlss : "off";
                p.FgType = incoming.FgType ?? "auto";
                p.FrameGenX = Math.Clamp(incoming.FrameGenX, 2, 6);
                p.F1 = (incoming.F1 ?? new()).Where(kv => F1Sync.Items.Contains(kv.Key) && !kv.Key.StartsWith("VICTORY_MENU_") && kv.Key != "VICTORY_MFG_UNLOCKER")
                                             .ToDictionary(kv => kv.Key, kv => kv.Value ?? "");
                p.Fps = Math.Clamp(incoming.Fps, 1, 1000);
                p.FrameGen = incoming.FrameGen;
                p.Extra = incoming.Extra ?? "";
                // larp's options: only the ones its settings.ini knows, with values it lists.
                if (incoming.Larp != null)
                    p.Larp = incoming.Larp.Where(kv => kv.Value != null && LarpSync.Known("larp", kv.Key, kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
                if (incoming.Vodka != null)
                    p.Vodka = incoming.Vodka.Where(kv => kv.Value != null && LarpSync.Known("vodka", kv.Key, kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
                p.StreamBudget = incoming.StreamBudget < 0 ? -1 : incoming.StreamBudget == 0 ? 0 : Math.Clamp(incoming.StreamBudget, 1000, 8000);
                _s.Save();
                return Profiles();
            }
            case "profile.new":
            {
                var p = new Profile { Name = L.T("NewProfile") };
                _s.Profiles.Add(p);
                _s.Save();
                return new { profiles = _s.Shown, selected = _s.SelectedProfile, created = p.Id };
            }
            case "profile.delete":
            {
                var p = _s.Profiles.FirstOrDefault(x => x.Id == (string?)a["id"]);
                if (p != null && _s.Profiles.Count > 1)
                {
                    _s.Profiles.Remove(p);
                    if (_s.SelectedProfile == p.Id) _s.SelectedProfile = _s.Profiles[0].Id;
                    _s.Save();
                }
                return Profiles();
            }

            case "game.console": return GameConsole.Show(_game);

            case "play":
                await GameRunner.PrepareAsync(_s, (text) => Dispatcher.Invoke(() => Push("play.progress", new { text })), _life.Token);
                Play();
                return null;

            case "saves.list": return SaveList();
            case "saves.backup": return SaveStore.Backup(_s, "manual");
            case "saves.restore":
            {
                EnsureClosed();
                var dlg = new OpenFileDialog { InitialDirectory = Paths.BackupDir, Filter = "Backup (*.zip)|*.zip" };
                if (dlg.ShowDialog(this) != true) return null;
                return SaveStore.Restore(_s, dlg.FileName) ?? "";
            }
            case "saves.open":
            {
                var dir = Paths.ProviderDir(_s);
                OpenPath(Directory.Exists(dir) ? dir : Paths.DataDir(_s));
                return null;
            }

            case "xbox.signin": return await SignIn();
            case "xbox.signout": SignOut(); return null;
            case "xbox.find": return await FindCloud();
            case "xbox.import": return await Import();
            case "xbox.compare": return await XboxCompare();
            case "xbox.send": return await XboxSend(a);
            case "xbox.pull": return await XboxPull();

            case "news": return await News();
            case "portwatch": return await Runtime.PortWatchAsync(_life.Token);
            case "portwatch.mods": return await Runtime.ModsAsync(_s.Runtime, _life.Token);
            case "mods.state": return ModStore.State(_s);
            case "addons.set":
            {
                // Only the add-ons the game asks a licence for: anything else is dropped.
                var ids = ((string?)a["ids"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(i => i is "9PN4LLBR8RCH" or "9PLVSSH8849X").Distinct();
                _s.OwnedAddons = string.Join(",", ids);
                _s.Save();
                return _s.OwnedAddons;
            }
            case "mods.install":
            {
                var repo = (string?)a["repo"] ?? "";
                await ModStore.InstallAsync(_s, repo, (string?)a["name"] ?? repo, (text) => Dispatcher.Invoke(() => Push("mods.progress", new { repo, text })), _life.Token);
                return ModStore.State(_s);
            }
            case "mods.link":
            {
                // A mod that is not in the catalogue: its GitHub link (or "owner/repo"), installed like one that is.
                var repo = CustomRuntimes.ParseRepo((string?)a["url"] ?? "") ?? throw new InvalidOperationException(L.T("ModLinkBad"));
                var name = repo.Split('/')[1];
                await ModStore.InstallAsync(_s, repo, name, (text) => Dispatcher.Invoke(() => Push("mods.progress", new { repo = "link", text })), _life.Token);
                return new { name, state = ModStore.State(_s) };
            }
            case "mods.toggle":
                ModStore.SetEnabled(_s, (string?)a["repo"] ?? "", (bool?)a["on"] ?? true);
                return ModStore.State(_s);
            case "mods.remove":
                ModStore.Remove(_s, (string?)a["repo"] ?? "");
                return ModStore.State(_s);
            case "mods.master":
                if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
                _s.ModsOn = (bool?)a["on"] ?? true;
                _s.Save();
                ModStore.Sync(_s);
                return ModStore.State(_s);
            case "mp.servers":
                return (string?)a["source"] == "americasm" ? await AmericasM.ServersAsync(_life.Token) : await Runtime.ServersAsync(_life.Token);
            case "mp.join":
                if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("ModGameOpen"));
                AmericasM.Join((string?)a["id"] ?? "");
                return null;
            case "coop.state": return Coop.State(_s);
            case "coop.install":
            {
                // From a folder: the one the player picks ("folder"), or the one used before (a build of their
                // own is never replaced by the release). Otherwise Menyoo's official release, as on the Mods page.
                var folder = (bool?)a["folder"] == true;
                if (!folder && Coop.IsSource(_s.CoopSource)) { Coop.InstallFrom(_s, _s.CoopSource); return Coop.State(_s); }
                if (folder)
                {
                    var dlg = new OpenFolderDialog { Title = L.T("CoopPick") };
                    if (Coop.IsSource(_s.CoopSource)) dlg.InitialDirectory = _s.CoopSource;
                    if (dlg.ShowDialog(this) != true) return Coop.State(_s);
                    Coop.InstallFrom(_s, dlg.FolderName);
                    return Coop.State(_s);
                }
                await ModStore.InstallAsync(_s, Coop.Repo, "Menyoo DX12", (text) => Dispatcher.Invoke(() => Push("coop.progress", new { text })), _life.Token);
                return Coop.State(_s);
            }
            case "coop.play":
                await GameRunner.PrepareAsync(_s, (text) => Dispatcher.Invoke(() => Push("play.progress", new { text })), _life.Token);
                Play(coop: true);
                return null;
            case "coop.saves":
                OpenPath(Directory.Exists(Coop.DataDir) ? Coop.DataDir : Coop.Root);
                return null;
            case "f1.get":
            {
                // What VIctory's F1 menu saved: applied over every start's options (console, DLSS,
                // frame generation and frame rate win over the launcher's; switches SanLauncher sets win over F1).
                var f = Path.Combine(Paths.VictoryHome, "victory-settings.txt");
                if (!File.Exists(f)) return new List<object>();
                return File.ReadAllLines(f)
                    .Where(l => !l.StartsWith('#') && l.Contains('='))
                    .Select(l => { var i = l.IndexOf('='); return (object)new { name = l[..i].Trim(), value = l[(i + 1)..].Trim() }; })
                    .ToList();
            }
            case "f1.reset":
            {
                var f = Path.Combine(Paths.VictoryHome, "victory-settings.txt");
                if (File.Exists(f)) File.Move(f, Path.Combine(Paths.BackupDir, $"victory-settings-{DateTime.Now:yyyyMMdd-HHmmss}.txt"));
                return null;
            }
            case "self.check":
            {
                var r = await SelfUpdate.CheckAsync(_life.Token);
                return r == null ? new { available = false, version = SelfUpdate.Current.ToString(3), next = "" }
                    : new { available = true, version = SelfUpdate.Current.ToString(3), next = r.Version.ToString(3) };
            }
            case "self.update":
            {
                if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("SelfGameOpen"));
                // Read the release again: its file may have been replaced since the check.
                var r = await SelfUpdate.CheckAsync(_life.Token) ?? throw new InvalidOperationException(L.T("SelfNone"));
                string exe;
                try { exe = await SelfUpdate.InstallAsync(r, new Progress<int>(p => Push("self.progress", p)), _life.Token); }
                catch (UnauthorizedAccessException) { OpenUrl(r.Page); throw new InvalidOperationException(L.T("SelfNoWrite")); }
                SelfUpdate.Restart(exe);
                _ = Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
                return new { ok = true };
            }
            case "self.pre":
            {
                // Test versions: only here (Settings), never in the update notice.
                var r = await SelfUpdate.PreAsync(_life.Token);
                return new { version = SelfUpdate.Current.ToString(3), pre = r?.Version.ToString(3) ?? "", tag = r?.Tag ?? "", newer = r != null && r.Version > SelfUpdate.Current, page = r?.Page ?? "" };
            }
            case "self.pre.update":
            {
                if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("SelfGameOpen"));
                var r = await SelfUpdate.PreAsync(_life.Token);
                if (r == null || r.Version <= SelfUpdate.Current) throw new InvalidOperationException(L.F("PreNone", SelfUpdate.Current.ToString(3)));
                string exe;
                try { exe = await SelfUpdate.InstallAsync(r, new Progress<int>(p => Push("self.progress", p)), _life.Token); }
                catch (UnauthorizedAccessException) { OpenUrl(r.Page); throw new InvalidOperationException(L.T("SelfNoWrite")); }
                SelfUpdate.Restart(exe);
                _ = Dispatcher.BeginInvoke(() => Application.Current.Shutdown());
                return new { ok = true };
            }
            case "updates.check":
            {
                // Every installation, side by side; with fetch, git first asks each remote what is new.
                var fetch = (bool?)a["fetch"] == true;
                var ids = _s.RuntimeExes.Keys.Append(_s.Runtime).Where(id => id.Length > 0).Distinct().ToList();
                var items = new Dictionary<string, object>();
                foreach (var id in ids)
                {
                    var exe = RuntimeExe(id);
                    if (Paths.VictoryOk(exe)) items[id] = await Updates.InspectAsync(exe, fetch, _life.Token);
                }
                return items;
            }
            case "update.check":
            {
                var exe = RuntimeExe((string?)a["id"] ?? _s.Runtime);
                return Paths.VictoryOk(exe) ? await Updates.InspectAsync(exe, (bool?)a["fetch"] != false, _life.Token) : new { state = "nocheckout" };
            }
            case "update.run":
            {
                var id = (string?)a["id"] ?? _s.Runtime;
                var exe = RuntimeExe(id);
                if (!Paths.VictoryOk(exe)) throw new InvalidOperationException(L.T("NoCheckout"));
                if (GameRunner.IsRunning(exe)) throw new InvalidOperationException(L.T("AlreadyRunning"));
                if (VictoryBuilder.MissingTools() is { Count: > 0 } missing) throw new InvalidOperationException(L.F("NeedTools", string.Join(", ", missing)));
                var kind = Runtime.Kind(id) is var k && k != Runtime.None ? k : Runtime.ForExe(exe, "");
                var p = await Updates.StartAsync(exe, kind, _life.Token);
                var ok = true;
                if (p != null) { await p.WaitForExitAsync(_life.Token); ok = p.ExitCode == 0 && File.Exists(exe); }
                // larp/VODKA/SanVr need the Agility SDK beside the exe; a fresh build or a branch switch must not lose it.
                if (ok && kind.IsLarp)
                {
                    var others = _s.RuntimeExes.Values.Concat(Runtime.Kinds.Select(x => x.BuiltExe)).Where(x => !string.Equals(x, exe, StringComparison.OrdinalIgnoreCase));
                    await Agility.EnsureAsync(exe, others, (text) => Dispatcher.Invoke(() => Push("upd.progress", new { text })), _life.Token);
                }
                return new { ok, runtime = RuntimeInfo(), info = await Updates.InspectAsync(exe, false, _life.Token) };
            }

            case "settings.save": return SaveSettings(a);
            case "runtime.add":
            {
                var repo = CustomRuntimes.ParseRepo((string?)a["url"] ?? "") ?? throw new InvalidOperationException(L.T("AddBadLink"));
                var id = await CustomRuntimes.AddAsync(_s, repo, _life.Token);
                return new { id, init = Init() };
            }
            case "beta.set":
            {
                _s.Beta = (bool?)a["on"] == true;
                if (_s.Beta) { _s.VrProfileAdded = false; _s.EnsureVrProfile(); }
                _s.Save();
                return Init();
            }
            case "runtime.info":
            {
                var id = (string?)a["id"] ?? "";
                var exe = RuntimeExe(id);
                var dir = OwnedSource(id, exe);
                long bytes = dir == null ? 0 : await Task.Run(() => FolderSize(dir));
                // A cargo build's exe sits in <repo>\target\release: name the repository folder.
                var shown = Path.GetDirectoryName(exe) ?? "";
                if (shown.EndsWith(@"\target\release", StringComparison.OrdinalIgnoreCase)) shown = Path.GetDirectoryName(Path.GetDirectoryName(shown)) ?? shown;
                return new { managed = dir != null, dir = dir ?? shown, mb = bytes / (1024 * 1024) };
            }
            case "runtime.remove":
            {
                if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("RmGameOpen"));
                var id = (string?)a["id"] ?? "";
                var exe = RuntimeExe(id);
                var dir = (bool?)a["files"] == true ? OwnedSource(id, exe) : null;
                _s.Remember();
                _s.RuntimeExes.Remove(id); _s.RuntimeData.Remove(id); _s.RuntimeCache.Remove(id);
                if (_s.CustomRuntimes.RemoveAll(c => c.Id == id) > 0) CustomRuntimes.Register(_s);
                if (_s.Runtime == id)
                {
                    // Another installed build takes its place, or none.
                    var next = _s.RuntimeExes.FirstOrDefault(p => Paths.VictoryOk(p.Value)).Key;
                    _s.Runtime = "";
                    _s.VictoryExe = ""; _s.DataDir = ""; _s.LarpCacheDir = "";
                    if (next != null) _s.UseRuntime(next);
                }
                _s.Save();
                if (dir != null) await Task.Run(() => RemoveBuildFolder(dir));
                Log.Write($"runtime.remove: {id}{(dir != null ? " + files" : "")}");
                return Init();
            }
            case "browse": return Browse((string?)a["kind"] ?? "folder");
            case "setup.lang":
                _s.Language = (string?)a["lang"] ?? "auto";
                L.I.Lang = _s.Language;
                _s.Save();
                return Init();
            case "setup.exe":
            {
                // A build the person already has: its repository (or its file name) says which one it is.
                var exe = ((string?)a["exe"] ?? "").Trim();
                if (!Paths.VictoryOk(exe)) throw new InvalidOperationException(L.T("InvalidVictory"));
                var kind = Runtime.ForExe(exe, "");
                var id = kind.Id is "" or "custom"
                    ? (Path.GetFileName(exe).Equals("victory.exe", StringComparison.OrdinalIgnoreCase) ? (Runtime.Vendor(Runtime.Gpus()) == "AMD" ? "amd" : "nvidia") : Runtime.ForExe(exe, "vodka").Id)
                    : kind.Id;
                _s.UseRuntime(id);
                _s.VictoryExe = exe;
                _s.Remember();
                _s.Save();
                return Init();
            }
            case "setup.quick":
            {
                // Controls go into every installation; the console picks which one is selected.
                var controls = (string?)a["controls"] ?? "gamepad";
                foreach (var p in _s.Profiles)
                {
                    p.F1 ??= new();
                    p.F1["VICTORY_CONTROLS"] = controls;
                    if (controls == "keyboard") p.F1["VICTORY_MNK"] = "1"; else p.F1.Remove("VICTORY_MNK");
                }
                var console = (string?)a["console"] == "series-x" ? "series-x" : "series-s";
                var pick = _s.Profiles.FirstOrDefault(p => !p.Vr && p.Console == console);
                if (pick != null) _s.SelectedProfile = pick.Id;
                _s.OfficialArt = (bool?)a["art"] ?? _s.OfficialArt;
                _s.MinimizeOnPlay = (bool?)a["minimize"] ?? _s.MinimizeOnPlay;
                _s.Save();
                return Init();
            }
            case "setup.done":
                _s.SetupDone = true;
                _s.Save();
                return null;
            case "game.set":
            {
                // The game's folder, from the base edition's card: the one with game_scarlett_master.exe.
                var dir = ((string?)a["dir"] ?? "").Trim();
                if (!Paths.GameDirOk(dir)) throw new InvalidOperationException(L.T("InvalidGame"));
                _s.GameDir = dir;
                _s.Save();
                MapFolders();
                return Init();
            }
            case "victory.build": return await BuildVictory((string?)a["runtime"] ?? _s.Runtime);
            case "victory.tool":
            {
                var name = (string?)a["name"];
                if (name == "preload")
                {
                    // Preload with the selected installation's settings, then the game starts.
                    void Progress(string text) => Dispatcher.Invoke(() => Push("play.progress", new { text }));
                    await GameRunner.PrepareAsync(_s, Progress, _life.Token);
                    // VODKA prepares in its own step (prepare-shaders); VIctory does it inside `play --preload`.
                    await GameRunner.PrepareShadersAsync(_s, _s.Current, Progress, _life.Token);
                    Play(preload: true);
                    return null;
                }
                if (name is not ("get-dlss" or "get-d3d12")) throw new InvalidOperationException("unknown tool");
                GameRunner.RunTool(_s, name);
                return null;
            }
            case "xess.install":
                await Xess.InstallAsync((text) => Dispatcher.Invoke(() => Push("upd.progress", new { text })), _life.Token);
                return Xess.Ready;
            case "copy":
                Clipboard.SetText((string?)a["text"] ?? "");
                return true;
            case "open":
                switch ((string?)a["target"])
                {
                    case "logs": OpenPath(Directory.Exists(Paths.LogsDir) ? Paths.LogsDir : Paths.VictoryHome); break;
                    case "backups": Directory.CreateDirectory(Paths.BackupDir); OpenPath(Paths.BackupDir); break;
                    case "repo": OpenUrl(Runtime.ForExe(_s.VictoryExe, _s.Runtime).Url); break;
                    case "portwatch": OpenUrl("https://portwatch-vi.xyz/"); break;
                    case "art": OpenUrl(ArtService.Page); break;
                    case "americasm": OpenUrl(AmericasM.DownloadPage); break;
                    case "url": OpenUrl((string?)a["url"] ?? ""); break;
                    case "runtime":
                    {
                        var exe = RuntimeExe((string?)a["id"] ?? "");
                        var dir = Updates.Root(exe) ?? Path.GetDirectoryName(exe);
                        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) OpenPath(dir);
                        break;
                    }
                    case "support:pix": if (SupportPix.Length > 0) OpenUrl(SupportPix); break;
                    case "support:kofi": if (SupportKofi.Length > 0) OpenUrl(SupportKofi); break;
                }
                return null;
        }
        throw new InvalidOperationException("unknown command " + cmd);
    }

    object Init()
    {
        // First start with this version: the current installation takes what F1 already saved.
        if (_s.Current.F1 == null)
        {
            _s.Current.F1 = new();
            if (Runtime.Kind(_s.Runtime).PlayCommand) F1Sync.ReadBack(_s.Current);
            _s.Save();
        }
        // On larp, the installation takes what larp's own file already holds the first time.
        if (Runtime.Kind(_s.Runtime).IsLarp && LarpSync.Get(_s, _s.Current) == null)
        {
            LarpSync.ReadBack(_s, _s.Current);
            _s.Save();
        }
        return InitData();
    }

    object InitData() => new
    {
        strings = L.All(),
        lang = L.I.Lang,
        version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3),
        settings = new
        {
            beta = _s.Beta,
            game = _s.GameDir, victory = _s.VictoryExe, data = _s.DataDir, bg = _s.BackgroundDir,
            officialArt = _s.OfficialArt, lang = _s.Language, minimize = _s.MinimizeOnPlay, runtime = _s.Runtime, glass = _s.Glass,
            larpCache = _s.LarpCacheDir, exes = _s.RuntimeExes, datas = _s.RuntimeData, caches = _s.RuntimeCache,
            owned = _s.OwnedAddons,
            gameOk = Paths.GameDirOk(_s.GameDir),
        },
        profiles = _s.Shown,
        selected = _s.Current.Id,
        art = ArtList(),
        tile = Paths.GameDirOk(_s.GameDir) && File.Exists(Path.Combine(_s.GameDir, "xbs_logo_480.png")) ? $"{Origin}{GameHost}/xbs_logo_480.png" : null,
        state = State(),
        fetchArt = _s.OfficialArt,
        // First start: the setup walks through the game, the build to play with and a few quick choices.
        setup = !_s.SetupDone && !(Paths.GameDirOk(_s.GameDir) && Paths.VictoryOk(_s.VictoryExe)),
        glass = Glass.Active,
        support = new { pix = SupportPix.Length > 0, kofi = SupportKofi.Length > 0, usdtSol = SupportUsdtSol },
        runtime = RuntimeInfo(),
    };

    object Profiles() => new { profiles = _s.Shown, selected = _s.Current.Id };

    object State()
    {
        var running = GameRunner.IsRunning();
        var ready = Paths.GameDirOk(_s.GameDir) && Paths.VictoryOk(_s.VictoryExe);
        LocalSave? last = null;
        try { last = SaveStore.List(_s).FirstOrDefault(x => x.Name.StartsWith("SARC", StringComparison.OrdinalIgnoreCase)); } catch { }
        var p = _s.Current;
        return new
        {
            running, ready,
            lastSave = last == null ? null : new { title = last.Title, when = last.Modified.ToString("dd/MM/yy · HH:mm"), ticks = last.Modified.Ticks },
            lastPlayed = p.LastPlayed == default ? null : p.LastPlayed.ToString("dd/MM/yy · HH:mm"),
            shaders = ready && GameRunner.CanPreload(_s) && p.ShaderKey != GameRunner.ShaderKey(_s, p),
        };
    }

    List<object> ArtList()
    {
        var list = new List<object>();
        foreach (var art in ArtService.Local(_s)) list.Add(ArtEntry(art));
        return list;
    }

    object ArtEntry(Art art)
    {
        string url, credit;
        if (art.Path.StartsWith(ArtService.CacheDir, StringComparison.OrdinalIgnoreCase))
        {
            url = $"{Origin}{ArtHost}/{Uri.EscapeDataString(Path.GetFileName(art.Path))}";
            credit = L.T("ArtCredit");
        }
        else if (Paths.GameDirOk(_s.GameDir) && art.Path.StartsWith(_s.GameDir, StringComparison.OrdinalIgnoreCase))
        {
            url = $"{Origin}{GameHost}/{Uri.EscapeDataString(Path.GetFileName(art.Path))}";
            credit = L.T("ArtOwn");
        }
        else
        {
            url = $"{Origin}{BgHost}/{Uri.EscapeDataString(Path.GetFileName(art.Path))}";
            credit = "";
        }
        return new { url, caption = art.Caption, credit };
    }

    // ================= window =================

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    void Window(string action)
    {
        switch (action)
        {
            case "min": WindowState = WindowState.Minimized; break;
            case "max": WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
            case "close": Close(); break;
            case "resize:n" or "resize:s" or "resize:e" or "resize:w" or "resize:ne" or "resize:nw" or "resize:se" or "resize:sw":
                if (WindowState != WindowState.Normal) break;
                int hit = action[7..] switch { "w" => 10, "e" => 11, "n" => 12, "nw" => 13, "ne" => 14, "s" => 15, "sw" => 16, _ => 17 };
                ReleaseCapture();
                SendMessage(new WindowInteropHelper(this).Handle, 0xA1 /* WM_NCLBUTTONDOWN */, hit /* HTLEFT..HTBOTTOMRIGHT */, IntPtr.Zero);
                break;
            case "drag":
                ReleaseCapture();
                SendMessage(new WindowInteropHelper(this).Handle, 0xA1 /* WM_NCLBUTTONDOWN */, 2 /* HTCAPTION */, IntPtr.Zero);
                break;
        }
    }

    string RuntimeExe(string id) => _s.Runtime == id && _s.VictoryExe.Length > 0 ? _s.VictoryExe : _s.RuntimeExes.GetValueOrDefault(id, "");

    /// <summary>The source folder SanLauncher cloned and built for this runtime, if the exe lives in it. Folders the
    /// person made themselves are never deleted.</summary>
    static string? OwnedSource(string id, string exe)
    {
        var kind = Runtime.Kind(id);
        if (kind == Runtime.None || exe.Length == 0) return null;
        var src = Path.GetFullPath(kind.SourceDir).TrimEnd('\\') + "\\";
        var home = Path.GetFullPath(Settings.Home).TrimEnd('\\') + "\\";
        if (!src.StartsWith(home, StringComparison.OrdinalIgnoreCase) || src.Length <= home.Length) return null;
        if (!Path.GetFullPath(exe).StartsWith(src, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(src)) return null;
        return src.TrimEnd('\\');
    }

    static long FolderSize(string dir)
    {
        long n = 0;
        try { foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)) n += f.Length; } catch { }
        return n;
    }

    static void RemoveBuildFolder(string dir)
    {
        // git keeps its objects read-only.
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
        Directory.Delete(dir, true);
    }

    static void OpenUrl(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    static void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    // ================= play =================

    async void Play(bool preload = false, bool coop = false)
    {
        var p = _s.Current;
        var game = GameRunner.Start(_s, p, preload, coop);
        _game = game;
        _ = GameConsole.HideAsync(game, _life.Token);
        p.LastPlayed = DateTime.Now;
        if (preload) p.ShaderKey = GameRunner.ShaderKey(_s, p);
        _s.Save();
        Push("game.start", new { coop });
        // Each story save written during this session gets a picture of the game window (not the co-op copy's).
        SaveShots.Taken = (name) => Push("saves.shot", new { name });
        if (!coop) SaveShots.Start(_s, game);
        // The loading screen stays until the game's own window is up; only then does the launcher step aside.
        _ = WatchGameWindow(game);
        await game.WaitForExitAsync();
        _game = null;
        SaveShots.Stop();
        int code = 0;
        try { code = game.ExitCode; } catch { }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        // The installation wins: what was changed in the game's own menu (F1 / F10) lasts for that session
        // only, and the next start writes the installation's options again (GameRunner.Start).
        Push("game.exit", new { code, state = State(), f1Changed = false, profiles = _s.Shown, selected = _s.Current.Id });
    }

    Process? _game;

    async Task WatchGameWindow(Process game)
    {
        var started = DateTime.Now;
        while (!_life.IsCancellationRequested)
        {
            try { if (game.HasExited) return; } catch { return; }
            var h = await Task.Run(() => GameConsole.GameWindow(game));
            if (h != IntPtr.Zero)
            {
                Push("game.window", new { seconds = (int)(DateTime.Now - started).TotalSeconds });
                if (_s.MinimizeOnPlay) WindowState = WindowState.Minimized;
                return;
            }
            try { await Task.Delay(400, _life.Token); } catch { return; }
        }
    }

    // ================= saves =================

    void EnsureClosed()
    {
        if (GameRunner.IsRunning()) throw new InvalidOperationException(L.T("GameRunningSaves"));
    }

    object SaveList() => SaveStore.List(_s).Select(x => new
    {
        title = string.IsNullOrEmpty(x.Title) ? x.Name : x.Title,
        name = x.Name,
        when = x.Modified.ToString("dd/MM/yy · HH:mm"),
        size = $"{Math.Max(1, x.Size / 1024):N0} KB",
        story = x.Name.StartsWith("SARC", StringComparison.OrdinalIgnoreCase),
        shot = SaveShots.For(x.Name, x.Modified) is { } f ? $"{Origin}{ShotHost}/{Uri.EscapeDataString(Path.GetFileName(f))}?v={File.GetLastWriteTime(f).Ticks}" : null,
    }).ToList();

    async Task<object> SignIn()
    {
        _signInCts?.Cancel();
        _signInCts = new CancellationTokenSource(TimeSpan.FromMinutes(16));
        _xbox?.Dispose();
        _xbox = new XboxAuth();
        var code = await _xbox.StartAsync(_signInCts.Token);
        try { Clipboard.SetText(code.UserCode); } catch { }
        OpenUrl(code.VerificationUri);
        var auth = _xbox;
        var ct = _signInCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                var xsts = await auth.FinishAsync(code, ct);
                Dispatcher.Invoke(() => Push("xbox.signedin", new { gamertag = xsts.Gamertag ?? xsts.Xuid }));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Dispatcher.Invoke(() => Push("xbox.error", new { message = ex.Message }));
            }
            catch (OperationCanceledException) { }
        });
        return new { code = code.UserCode, uri = code.VerificationUri };
    }

    void SignOut()
    {
        _signInCts?.Cancel();
        _xbox?.Dispose();
        _xbox = null;
        _cloud.Clear();
    }

    async Task<object> FindCloud()
    {
        var xsts = _xbox?.Xsts ?? throw new InvalidOperationException(L.T("SignIn"));
        var cloud = new XboxCloud(xsts);
        var (pfn, scid, _) = await cloud.FindTitleAsync(Paths.TitleIdDecimal, _life.Token);
        _pfn = pfn;
        _scid = string.IsNullOrEmpty(scid) ? Paths.Scid : scid;
        _cloud = await cloud.ListAsync(_scid, _pfn, _life.Token);
        return new
        {
            blobs = _cloud.OrderByDescending(b => b.Modified).Select(b => new { container = b.Container, when = b.Modified?.ToString("dd/MM/yy · HH:mm") ?? "", size = $"{Math.Max(1, b.Size / 1024):N0} KB" }),
            total = $"{_cloud.Sum(b => b.Size) / 1024:N0} KB",
        };
    }

    async Task<object> Import()
    {
        var xsts = _xbox?.Xsts ?? throw new InvalidOperationException(L.T("SignIn"));
        if (_cloud.Count == 0) throw new InvalidOperationException(L.T("NoCloud"));
        EnsureClosed();
        var cloud = new XboxCloud(xsts);
        // Everything is downloaded first; only then is anything on this PC touched.
        var got = new List<CloudContainer>();
        foreach (var b in _cloud)
        {
            Push("xbox.progress", new { container = b.Container });
            got.Add(await cloud.DownloadAsync(_scid, _pfn, b, _life.Token));
        }
        var backup = SaveStore.Backup(_s, "before-xbox");
        foreach (var c in got)
            SaveStore.WriteContainer(_s, c.Blob.Container, string.IsNullOrEmpty(c.Blob.DisplayName) ? c.Blob.Container : c.Blob.DisplayName, c.Atoms);
        return new { backup = backup ?? "" };
    }

    // ================= Saves do Xbox (the Xbox app's sign-in) =================

    void XboxStep(string text) => Dispatcher.Invoke(() => Push("xbox.step", new { text }));

    static object? Side(string? title, DateTime? when) => when == null && title == null ? null : new
    {
        title = title ?? "",
        when = when?.ToString("dd/MM/yy · HH:mm") ?? "",
        ticks = when?.Ticks ?? 0,
    };

    async Task<object> XboxCompare()
    {
        var (tag, slots) = await XboxSaveSync.CompareAsync(_s, _life.Token);
        return new
        {
            gamertag = tag,
            dataDir = Paths.DataDir(_s),
            backups = Paths.BackupDir,
            slots = slots.Select(x => new
            {
                slot = x.Slot,
                pc = Side(x.PcTitle, x.PcWhen),
                xbox = Side(x.XboxTitle, x.XboxWhen),
                // Only a story slot both sides have can be sent: it replaces the Xbox's.
                can = x.PcWhen != null && x.XboxWhen != null,
            }),
        };
    }

    async Task<object> XboxSend(JsonObject a)
    {
        EnsureClosed();
        var slots = (a["slots"] as JsonArray ?? []).Select(n => (string?)n ?? "").Where(XboxSaveSync.IsStory).ToList();
        if (slots.Count == 0) throw new InvalidOperationException(L.T("XboxOnlyStory"));
        var backup = await Task.Run(() => XboxSaveSync.SendAsync(_s, slots, XboxStep, _life.Token));
        Log.Write($"xbox send: {string.Join(",", slots)}; cloud backup {backup}");
        return new { backup };
    }

    async Task<object> XboxPull()
    {
        EnsureClosed();
        var (pc, cloud, count) = await Task.Run(() => XboxSaveSync.PullAsync(_s, XboxStep, _life.Token));
        Log.Write($"xbox pull: {count} story saves; pc backup {pc}; cloud backup {cloud}");
        return new { pcBackup = pc ?? "", cloudBackup = cloud, count };
    }

    // ================= news =================

    async Task<object> News()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SanLauncher");
        var json = JsonNode.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Runtime.ForExe(_s.VictoryExe, _s.Runtime).Repo}/commits?per_page=24", _life.Token))?.AsArray();
        var items = new List<object>();
        foreach (var c in json ?? new JsonArray())
        {
            var msg = ((string?)c?["commit"]?["message"] ?? "").Split('\n')[0];
            var who = (string?)c?["commit"]?["author"]?["name"] ?? "";
            var when = DateTime.TryParse((string?)c?["commit"]?["author"]?["date"], out var d) ? d.ToLocalTime().ToString("dd/MM/yy · HH:mm") : "";
            items.Add(new { title = msg, when, who, url = (string?)c?["html_url"] ?? Runtime.ForExe(_s.VictoryExe, _s.Runtime).Url });
        }
        return items;
    }

    // ================= settings =================

    object SaveSettings(JsonObject a)
    {
        var game = ((string?)a["game"] ?? "").Trim();
        var victory = ((string?)a["victory"] ?? "").Trim();
        if (game.Length > 0 && !Paths.GameDirOk(game)) throw new InvalidOperationException(L.T("InvalidGame"));
        if (victory.Length > 0 && !Paths.VictoryOk(victory)) throw new InvalidOperationException(L.T("InvalidVictory"));
        // Another runtime: the one left keeps its paths, the fields hold the new one's (the page fills them).
        var runtime = Runtime.Kind((string?)a["runtime"] ?? _s.Runtime).Id;
        if (runtime != _s.Runtime) _s.UseRuntime(runtime);
        _s.GameDir = game;
        _s.VictoryExe = victory;
        _s.DataDir = ((string?)a["data"] ?? "").Trim();
        _s.LarpCacheDir = ((string?)a["larpCache"] ?? _s.LarpCacheDir).Trim();
        _s.Remember();
        _s.BackgroundDir = ((string?)a["bg"] ?? "").Trim();
        _s.OfficialArt = (bool?)a["officialArt"] ?? true;
        _s.Language = (string?)a["lang"] ?? "auto";
        _s.MinimizeOnPlay = (bool?)a["minimize"] ?? true;
        _s.Glass = (bool?)a["glass"] ?? _s.Glass;
        _s.Save();
        Glass.Apply(this, _s.Glass);
        L.I.Lang = _s.Language;
        MapFolders();
        return Init();
    }

    string? Browse(string kind)
    {
        if (kind == "game")
        {
            // The game's own executable: easier to recognise than its folder; the folder is what is kept.
            var g = new OpenFileDialog { Filter = "GTA VI (" + Paths.GameExe + ")|" + Paths.GameExe, Title = L.T("GameFind") };
            return g.ShowDialog(this) == true ? Path.GetDirectoryName(g.FileName) : null;
        }
        if (kind == "victory")
        {
            var d = new OpenFileDialog { Filter = "victory.exe / larp.exe / vodka.exe|victory.exe;larp.exe;vodka.exe" };
            return d.ShowDialog(this) == true ? d.FileName : null;
        }
        var f = new OpenFolderDialog();
        return f.ShowDialog(this) == true ? f.FolderName : null;
    }

    async Task<object?> BuildVictory(string runtime)
    {
        var missing = VictoryBuilder.MissingTools();
        if (missing.Count > 0) throw new InvalidOperationException(L.F("NeedTools", string.Join(", ", missing)));
        var kind = Runtime.Kind(runtime);
        var p = VictoryBuilder.Start(kind);
        await p.WaitForExitAsync();
        return File.Exists(kind.BuiltExe) ? kind.BuiltExe : null;
    }

    object RuntimeInfo()
    {
        var gpus = Runtime.Gpus();
        var vendor = Runtime.Vendor(gpus);
        // No default build: with an executable set, its repository says which runtime it is; else the person picks one.
        if (string.IsNullOrEmpty(_s.Runtime) && Paths.VictoryOk(_s.VictoryExe))
        {
            var found = Runtime.ForExe(_s.VictoryExe, "");
            if (found.Id is not ("" or "custom")) { _s.Runtime = found.Id; _s.Save(); }
        }
        return new
        {
            selected = _s.Runtime,
            kinds = Runtime.Kinds.Where(k => !k.Beta || _s.Beta || _s.RuntimeExes.ContainsKey(k.Id))
                .Select(k => new { k.Id, k.Name, k.Gpu, k.Repo, url = k.Url, k.Exe, k.Beta, larp = k.IsLarp, added = k.Added,
                    built = k.Added && File.Exists(k.BuiltExe), opts = k.OptionsId }),
            streamBudget = GameRunner.StreamBudget(new Profile()),
            current = Runtime.Describe(_s.VictoryExe),
            gpus,
            vendor,
            vram = Runtime.VramMb(),
            xess = Xess.Ready,
        };
    }

    /// <summary>Downloads official art after the page is up; each new image is pushed to the carousel.</summary>
    public async Task FetchArtAsync()
    {
        if (!_s.OfficialArt) return;
        try
        {
            await ArtService.FetchOfficialAsync(art => Dispatcher.Invoke(() => Push("art.added", ArtEntry(art))), _life.Token);
        }
        catch (Exception ex) { Log.Write("art fetch: " + ex.Message); /* offline: cached and local art is enough */ }
    }

    protected override void OnClosed(EventArgs e)
    {
        _life.Cancel();
        _signInCts?.Cancel();
        _xbox?.Dispose();
        base.OnClosed(e);
    }
}
