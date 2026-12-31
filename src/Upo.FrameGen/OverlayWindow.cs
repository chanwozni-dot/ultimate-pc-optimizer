using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Upo.FrameGen;

/// <summary>
/// Ventana transparente a los clics y siempre encima que muestra los fotogramas interpolados justo sobre la ventana
/// del juego. No roba el foco (WS_EX_NOACTIVATE), no sale en la barra de tareas (WS_EX_TOOLWINDOW) y no recibe clics
/// (WM_NCHITTEST responde HTTRANSPARENT), así que el ratón y el teclado siguen yendo al juego.
/// </summary>
internal sealed class OverlayWindow
{
    private const string ClassName = "UpoFrameGenOverlay";
    private static readonly Native.WndProcDelegate ProcPtr = StaticWndProc;
    private static OverlayWindow? _current;
    private static bool _classRegistered;

    private readonly Action _onClosed;

    public IntPtr Handle { get; private set; }
    /// <summary>Se invoca en el hilo del bucle de mensajes cuando se pulsa Ctrl+Alt+F12.</summary>
    public Action? HotkeyPressed { get; set; }
    public bool HotkeyRegistered { get; private set; }

    public OverlayWindow(Action onClosed)
    {
        _onClosed = onClosed;
        EnsureClass();
        _current = this;
        Handle = Native.CreateWindowExW(
            Native.WS_EX_TOPMOST | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
            ClassName, "UpoFrameGen", Native.WS_POPUP, 0, 0, 16, 16, IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandleW(null), IntPtr.Zero);
        if (Handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo crear la ventana superpuesta.");
    }

    private static void EnsureClass()
    {
        if (_classRegistered) return;
        var wc = new Native.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(ProcPtr),
            hInstance = Native.GetModuleHandleW(null),
            lpszClassName = ClassName,
        };
        if (Native.RegisterClassExW(ref wc) == 0) throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo registrar la ventana superpuesta.");
        _classRegistered = true;
    }

    private static IntPtr StaticWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case Native.WM_NCHITTEST: return new IntPtr(Native.HTTRANSPARENT);
            case Native.WM_MOUSEACTIVATE: return new IntPtr(Native.MA_NOACTIVATE);
            case Native.WM_ERASEBKGND: return new IntPtr(1);
            case Native.WM_HOTKEY: _current?.HotkeyPressed?.Invoke(); return IntPtr.Zero;
            case Native.WM_CLOSE: Native.DestroyWindow(hwnd); return IntPtr.Zero;
            case Native.WM_DESTROY:
                _current?.UnregisterHotkey();
                _current?._onClosed();
                Native.PostQuitMessage(0);
                return IntPtr.Zero;
            default: return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    public bool RegisterStopHotkey()
    {
        HotkeyRegistered = Native.RegisterHotKey(Handle, 1, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, Native.VK_F12);
        return HotkeyRegistered;
    }

    private void UnregisterHotkey()
    {
        if (HotkeyRegistered) { Native.UnregisterHotKey(Handle, 1); HotkeyRegistered = false; }
    }

    public void ShowAt(int x, int y, int width, int height) =>
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, x, y, width, height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

    public void MoveTo(int x, int y, int width, int height) =>
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, x, y, width, height, Native.SWP_NOACTIVATE);

    public void Hide() => Native.ShowWindow(Handle, Native.SW_HIDE);

    public void RequestClose() => Native.PostMessageW(Handle, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Bucle de mensajes del hilo principal. Termina cuando la ventana se destruye.</summary>
    public static int PumpMessages()
    {
        while (true)
        {
            var r = Native.GetMessageW(out var msg, IntPtr.Zero, 0, 0);
            if (r == 0) return (int)msg.wParam;
            if (r == -1) return 1;
            Native.TranslateMessage(ref msg);
            Native.DispatchMessageW(ref msg);
        }
    }
}
