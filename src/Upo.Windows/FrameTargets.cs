using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Upo.Windows;

/// <summary>Una ventana visible de primer nivel que se puede capturar y duplicar en FPS.</summary>
public sealed record FrameTarget(long Hwnd, int Pid, string Title, string ProcessName, int Width, int Height)
{
    public string Display => string.IsNullOrWhiteSpace(Title) ? $"{ProcessName} (sin título)" : $"{Title} — {ProcessName}";
    public bool IsFortnite => ProcessName.Equals("FortniteShipping", StringComparison.OrdinalIgnoreCase) || Title.Contains("Fortnite", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Lista las ventanas abiertas para elegir cuál se duplica en FPS: vale cualquier juego o ventana visible.</summary>
public static class FrameTargets
{
    private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const uint GW_OWNER = 4;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    // Procesos del propio Windows que nunca son un juego (menú Inicio, búsqueda, widgets, pantalla de bloqueo).
    private static readonly HashSet<string> ShellProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellExperienceHost", "TextInputHost", "LockApp", "Widgets", "WidgetService",
    };

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLengthW(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);

    private static RECT Bounds(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>()) == 0 && r.Right > r.Left && r.Bottom > r.Top) return r;
        GetWindowRect(hwnd, out r);
        return r;
    }

    public static bool Exists(long hwnd) => hwnd != 0 && IsWindow(new IntPtr(hwnd));

    public static IReadOnlyList<FrameTarget> List(int excludePid = 0)
    {
        var result = new List<FrameTarget>();
        var ownPid = excludePid != 0 ? excludePid : Environment.ProcessId;
        EnumWindows((hwnd, _) =>
        {
            try
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
                var ex = GetWindowLongW(hwnd, GWL_EXSTYLE);
                if ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0) return true;
                var len = GetWindowTextLengthW(hwnd);
                if (len <= 0) return true;
                GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == ownPid) return true;
                var proc = "";
                try { proc = Process.GetProcessById((int)pid).ProcessName; } catch (Exception) { }
                if (ShellProcesses.Contains(proc)) return true;
                var cls = new StringBuilder(128);
                GetClassNameW(hwnd, cls, cls.Capacity);
                if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return true;
                var title = new StringBuilder(len + 2);
                GetWindowTextW(hwnd, title, title.Capacity);
                var name = title.ToString();
                if (name is "Program Manager" or "Inicio" or "Start") return true;
                var b = Bounds(hwnd);
                var w = b.Right - b.Left; var h = b.Bottom - b.Top;
                if (w < 320 || h < 240) return true;
                result.Add(new FrameTarget(hwnd.ToInt64(), (int)pid, name, proc, w, h));
                return true;
            }
            catch (Exception) { return true; }
        }, IntPtr.Zero);
        return result.OrderByDescending(t => t.IsFortnite).ThenByDescending(t => t.Width * t.Height).ToList();
    }

    /// <summary>Fortnite abierto (FortniteShipping.exe), si lo hay.</summary>
    public static FrameTarget? FindFortnite(int excludePid = 0) => List(excludePid).FirstOrDefault(t => t.IsFortnite);
}
