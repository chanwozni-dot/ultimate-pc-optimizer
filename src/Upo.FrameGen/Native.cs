using System.Runtime.InteropServices;
using System.Text;

namespace Upo.FrameGen;

/// <summary>Llamadas nativas de Win32 que usa el proceso: ventana superpuesta, atajo de teclado, geometría de la ventana capturada y enumeración de ventanas para la interfaz.</summary>
internal static class Native
{
    public const int WS_EX_TOPMOST = 0x00000008, WS_EX_TRANSPARENT = 0x00000020, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_POPUP = unchecked((int)0x80000000);
    public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const int SW_HIDE = 0;
    public const uint WM_DESTROY = 0x0002, WM_CLOSE = 0x0010, WM_ERASEBKGND = 0x0014, WM_MOUSEACTIVATE = 0x0021, WM_NCHITTEST = 0x0084, WM_HOTKEY = 0x0312;
    public const int HTTRANSPARENT = -1, MA_NOACTIVATE = 3;
    public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_NOREPEAT = 0x4000;
    public const int VK_F12 = 0x7B;
    public const uint GA_ROOT = 2, GW_OWNER = 4;
    public const int GWL_EXSTYLE = -20, GWL_STYLE = -16;
    public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    public const int WS_DISABLED = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; public int Width => Right - Left; public int Height => Bottom - Top; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName, lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int ptX, ptY; }

    public delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern IntPtr CreateWindowExW(int exStyle, string className, string windowName, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] public static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetMessageW(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] public static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] public static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] public static extern void PostQuitMessage(int exitCode);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLengthW(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern int GetWindowLongW(IntPtr hwnd, int index);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>true si la ventana en primer plano es una aplicación Direct3D en pantalla completa exclusiva (Windows no deja superponer nada encima).</summary>
    public static bool IsExclusiveFullscreen() => SHQueryUserNotificationState(out var state) == 0 && state == 3; // QUNS_RUNNING_D3D_FULL_SCREEN

    /// <summary>Ventana visible más grande del proceso indicado (para reconectar cuando el juego recrea su ventana).</summary>
    public static IntPtr FindWindowForProcess(int pid, IntPtr exclude = default)
    {
        var best = IntPtr.Zero; long bestArea = 0;
        EnumWindows((hwnd, _) =>
        {
            try
            {
                if (hwnd == exclude || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
                GetWindowThreadProcessId(hwnd, out var p);
                if ((int)p != pid) return true;
                var ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
                if ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT)) != 0) return true;
                var b = VisibleBounds(hwnd);
                long area = (long)b.Width * b.Height;
                if (b.Width >= 160 && b.Height >= 120 && area > bestArea) { best = hwnd; bestArea = area; }
                return true;
            }
            catch (Exception) { return true; }
        }, IntPtr.Zero);
        return best;
    }

    /// <summary>Rectángulo visible de la ventana (sin el borde invisible de cambio de tamaño), en píxeles físicos de pantalla.</summary>
    public static RECT VisibleBounds(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>()) == 0 && r.Right > r.Left && r.Bottom > r.Top) return r;
        GetWindowRect(hwnd, out r);
        return r;
    }

    /// <summary>La ventana capturada (o una hija suya) tiene el foco.</summary>
    public static bool IsForeground(IntPtr target)
    {
        var fg = GetForegroundWindow();
        return fg != IntPtr.Zero && (fg == target || GetAncestor(fg, GA_ROOT) == target);
    }
}

/// <summary>Una ventana de primer nivel que se puede capturar: identificador, título, clase y proceso.</summary>
public sealed record WindowEntry(long Hwnd, string Title, string ClassName, string ProcessName, int Width, int Height)
{
    public string Display => string.IsNullOrWhiteSpace(Title) ? $"{ProcessName} (sin título)" : $"{Title} — {ProcessName}";
}

/// <summary>Lista las ventanas visibles con título que se pueden elegir como objetivo en la interfaz.</summary>
public static class WindowList
{
    public static IReadOnlyList<WindowEntry> List(int excludePid = 0)
    {
        var result = new List<WindowEntry>();
        var ownPid = excludePid != 0 ? excludePid : Environment.ProcessId;
        Native.EnumWindows((hwnd, _) =>
        {
            try
            {
                if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) return true;
                if (Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero) return true;
                var ex = Native.GetWindowLongW(hwnd, Native.GWL_EXSTYLE);
                if ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0) return true;
                var len = Native.GetWindowTextLengthW(hwnd);
                if (len <= 0) return true;
                Native.GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == ownPid) return true;
                var cls = new StringBuilder(128);
                Native.GetClassNameW(hwnd, cls, cls.Capacity);
                if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow") return true;
                var title = new StringBuilder(len + 2);
                Native.GetWindowTextW(hwnd, title, title.Capacity);
                var name = title.ToString();
                if (name is "Program Manager" or "Inicio" or "Start") return true;
                var bounds = Native.VisibleBounds(hwnd);
                var w = bounds.Width; var h = bounds.Height;
                if (w < 320 || h < 240) return true;
                string proc = "";
                try { proc = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch (Exception) { }
                result.Add(new WindowEntry(hwnd.ToInt64(), name, cls.ToString(), proc, w, h));
                return true;
            }
            catch (Exception) { return true; }
        }, IntPtr.Zero);
        return result.OrderByDescending(w => w.Width * w.Height).ToList();
    }

    /// <summary>Busca la ventana del juego por nombre de proceso (FortniteShipping.exe, etc.). Devuelve null si no está abierta.</summary>
    public static WindowEntry? FindByProcess(string processName) =>
        List().FirstOrDefault(w => string.Equals(w.ProcessName, processName, StringComparison.OrdinalIgnoreCase));
}
