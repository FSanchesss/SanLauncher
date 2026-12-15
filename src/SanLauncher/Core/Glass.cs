using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SanLauncher.Core;

/// <summary>
/// Frosted glass behind the window: the desktop shows through the page, blurred. Windows 11 (22H2+) gets
/// DWM's acrylic backdrop; Windows 10 gets the blur-behind accent (acrylic there lags behind the window
/// while it is dragged). The page paints its own dark tint over it, so the blur stays light.
/// </summary>
static class Glass
{
    /// <summary>Whether the blur is on right now; the page tints itself translucent only then.</summary>
    public static bool Active { get; private set; }

    public static bool Apply(Window w, bool on)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return Active = false;
        var src = HwndSource.FromHwnd(hwnd);
        int build = Environment.OSVersion.Version.Build;
        bool ok = false;
        try
        {
            int dark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            if (build >= 22621)
            {
                int backdrop = on ? DWMSBT_TRANSIENTWINDOW : DWMSBT_NONE;
                ok = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) == 0 && on;
            }
            else if (build >= 17134)
            {
                var accent = new AccentPolicy { AccentState = on ? ACCENT_ENABLE_BLURBEHIND : ACCENT_DISABLED };
                int size = Marshal.SizeOf(accent);
                var ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, ptr, false);
                    var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
                    ok = SetWindowCompositionAttribute(hwnd, ref data) != 0 && on;
                }
                finally { Marshal.FreeHGlobal(ptr); }
            }
            // Windows 11: the whole client area becomes "frame", so the transparent pixels WPF and WebView2
            // leave show the backdrop. Windows 10 does not need it: the blur-behind accent alone shows
            // through the transparent pixels.
            var m = ok && build >= 22621 ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 } : new Margins();
            DwmExtendFrameIntoClientArea(hwnd, ref m);
        }
        catch (Exception) { ok = false; }

        // The page covers the whole window (no frame around it), so this only shows before it loads.
        var solid = Color.FromRgb(0x0F, 0x14, 0x19);
        w.Background = new SolidColorBrush(ok ? Color.FromArgb(0xA3, 0x0D, 0x11, 0x16) : solid);
        if (src?.CompositionTarget != null) src.CompositionTarget.BackgroundColor = ok ? Colors.Transparent : solid;
        return Active = ok;
    }

    /// <summary>
    /// Window corners. Windows 11 rounds them itself (smooth, with its shadow); square when maximized.
    /// Windows 10 stays square: a rounded window region there clips the page but not the blur behind it,
    /// which kept leaking into the corners, so square corners look cleaner. Call again when the state changes.
    /// </summary>
    public static void Round(Window w)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero || Environment.OSVersion.Version.Build < 22000) return;
        int corner = w.WindowState == WindowState.Maximized ? DWMWCP_DONOTROUND : DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
    }

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMSBT_NONE = 1, DWMSBT_TRANSIENTWINDOW = 3, DWMWCP_DONOTROUND = 1, DWMWCP_ROUND = 2;
    const int WCA_ACCENT_POLICY = 19, ACCENT_DISABLED = 0, ACCENT_ENABLE_BLURBEHIND = 3;

    [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct AccentPolicy { public int AccentState, AccentFlags, GradientColor, AnimationId; }
    [StructLayout(LayoutKind.Sequential)] struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins m);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
}
