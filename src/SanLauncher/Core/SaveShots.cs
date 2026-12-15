using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SanLauncher.Core;

/// <summary>
/// A picture for each story save. The game keeps none in its saves (its own save menu draws one from
/// its packed files), so while the game runs from the launcher, every story save it writes is
/// followed by a capture of the game's window only, kept small in Settings.Home\saveshots\SARCxxxx.jpg.
/// </summary>
static class SaveShots
{
    const int Width = 480, Quality = 72;
    static FileSystemWatcher? _watch;
    static Process? _game;
    static readonly object Gate = new();
    static readonly Dictionary<string, DateTime> Due = new();
    static Timer? _timer;

    /// <summary>Called on the UI thread after a picture is kept: the save's name.</summary>
    public static Action<string>? Taken;

    public static string Dir
    {
        get
        {
            var d = Path.Combine(Settings.Home, "saveshots");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>The picture of a save when it was taken for this version of it (not before the save was written).</summary>
    public static string? For(string name, DateTime saved)
    {
        if (!name.StartsWith("SARC", StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var f = Path.Combine(Dir, name + ".jpg");
        return File.Exists(f) && File.GetLastWriteTime(f) >= saved.AddMinutes(-1) ? f : null;
    }

    public static void Start(Settings s, Process game) => StartAt(Paths.ProviderDir(s), game);

    public static void StartAt(string provider, Process game)
    {
        Stop();
        try { Directory.CreateDirectory(provider); } catch { return; }
        _game = game;
        _watch = new FileSystemWatcher(provider)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName,
        };
        _watch.Created += OnChange;
        _watch.Changed += OnChange;
        _watch.Renamed += (o, e) => OnChange(o, e);
        _watch.EnableRaisingEvents = true;
        _timer = new Timer(_ => Tick(), null, 500, 500);
    }

    public static void Stop()
    {
        _watch?.Dispose();
        _watch = null;
        _timer?.Dispose();
        _timer = null;
        _game = null;
        lock (Gate) Due.Clear();
    }

    // provider\SARC0000~hash\v12\manifest → "SARC0000". Story slots only; the picture waits until the
    // writes have settled (a version is several files).
    static void OnChange(object sender, FileSystemEventArgs e)
    {
        var rel = Path.GetRelativePath(((FileSystemWatcher)sender).Path, e.FullPath);
        var top = rel.Split(Path.DirectorySeparatorChar)[0];
        var name = top.Split('~')[0];
        if (!name.StartsWith("SARC", StringComparison.OrdinalIgnoreCase)) return;
        lock (Gate) Due[name] = DateTime.UtcNow.AddMilliseconds(1200);
    }

    static void Tick()
    {
        string[] ready;
        lock (Gate)
        {
            ready = Due.Where(d => d.Value <= DateTime.UtcNow).Select(d => d.Key).ToArray();
            foreach (var r in ready) Due.Remove(r);
        }
        if (ready.Length == 0) return;
        // One capture serves every slot written together (a manual save and its autosave).
        Application.Current?.Dispatcher.Invoke(() =>
        {
            try
            {
                var shot = Capture();
                if (shot == null) { Log.Write("saveshot: no picture of the game window"); return; }
                foreach (var name in ready)
                {
                    var file = Path.Combine(Dir, name + ".jpg");
                    using (var fs = File.Create(file))
                    {
                        var enc = new JpegBitmapEncoder { QualityLevel = Quality };
                        enc.Frames.Add(BitmapFrame.Create(shot));
                        enc.Save(fs);
                    }
                    Taken?.Invoke(name);
                }
            }
            catch (Exception ex) { Log.Write("saveshot: " + ex.Message); }
        });
    }

    /// <summary>The game window's picture, 480 px wide: drawn by the window itself, else read off the screen when the game is in front.</summary>
    static BitmapSource? Capture()
    {
        var hwnd = GameWindow();
        if (hwnd == IntPtr.Zero || IsIconic(hwnd) || !GetClientRect(hwnd, out var rc)) return null;
        int w = rc.Right - rc.Left, h = rc.Bottom - rc.Top;
        if (w < 64 || h < 64) return null;
        var pic = Grab(hwnd, w, h, fromScreen: false);
        if ((pic == null || Dark(pic)) && GetForegroundWindow() == hwnd) pic = Grab(hwnd, w, h, fromScreen: true);
        if (pic == null || Dark(pic)) return null;
        double k = (double)Width / w;
        var small = new TransformedBitmap(pic, new ScaleTransform(k, k));
        small.Freeze();
        return small;
    }

    static IntPtr GameWindow()
    {
        var procs = new List<Process>();
        if (_game != null) procs.Add(_game);
        foreach (var n in new[] { "victory", "vodka", "larp" }) procs.AddRange(Process.GetProcessesByName(n));
        foreach (var p in procs)
        {
            try
            {
                p.Refresh();
                if (!p.HasExited && p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
            }
            catch { }
        }
        return IntPtr.Zero;
    }

    static BitmapSource? Grab(IntPtr hwnd, int w, int h, bool fromScreen)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        var old = SelectObject(mem, bmp);
        try
        {
            bool ok;
            if (fromScreen)
            {
                var pt = new Point32();
                ClientToScreen(hwnd, ref pt);
                ok = BitBlt(mem, 0, 0, w, h, screen, pt.X, pt.Y, 0x00CC0020 /* SRCCOPY */);
            }
            else ok = PrintWindow(hwnd, mem, 1 | 2 /* PW_CLIENTONLY | PW_RENDERFULLCONTENT */);
            if (!ok) return null;
            SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(bmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Nearly all black: what a window that cannot be drawn this way gives.</summary>
    static bool Dark(BitmapSource b)
    {
        var small = new TransformedBitmap(b, new ScaleTransform(32.0 / b.PixelWidth, 18.0 / b.PixelHeight));
        var conv = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        int stride = conv.PixelWidth * 4;
        var px = new byte[stride * conv.PixelHeight];
        conv.CopyPixels(px, stride, 0);
        long sum = 0;
        for (int i = 0; i < px.Length; i += 4) sum += px[i] + px[i + 1] + px[i + 2];
        return sum / Math.Max(1, px.Length / 4 * 3) < 6;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect32 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Point32 { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Rect32 r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Point32 p);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
}
