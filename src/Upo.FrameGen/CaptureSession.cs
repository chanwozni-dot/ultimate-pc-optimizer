using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Upo.FrameGen;

/// <summary>Un fotograma capturado de la ventana. Se debe liberar después de copiarlo a una textura propia.</summary>
public sealed class CaptureFrame : IDisposable
{
    private readonly Direct3D11CaptureFrame _frame;
    public ID3D11Texture2D Texture { get; }
    public int Width { get; }
    public int Height { get; }
    public TimeSpan Time { get; }

    internal CaptureFrame(Direct3D11CaptureFrame frame, ID3D11Texture2D texture, SizeInt32 size)
    {
        _frame = frame; Texture = texture; Width = size.Width; Height = size.Height; Time = frame.SystemRelativeTime;
    }

    public void Dispose() { Texture.Dispose(); _frame.Dispose(); }
}

/// <summary>
/// Captura una ventana con Windows Graphics Capture: es el mismo mecanismo externo que usa OBS o la barra de juegos de
/// Windows. No inyecta código, no abre el proceso del juego y no necesita permisos especiales. Entrega copias en una
/// textura de Direct3D 11 del dispositivo que se le pasa.
/// </summary>
public sealed class CaptureSession : IDisposable
{
    private const string ItemClass = "Windows.Graphics.Capture.GraphicsCaptureItem";
    private static readonly Guid IidItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid IidGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid IidDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    [DllImport("d3d11.dll", ExactSpelling = true)] private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr inspectable);
    [DllImport("combase.dll", PreserveSig = true, CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll", PreserveSig = true)] private static extern int WindowsDeleteString(IntPtr h);
    [DllImport("combase.dll", PreserveSig = true)] private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, ref Guid iid, out IntPtr item);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        [PreserveSig] int GetInterface(ref Guid iid, out IntPtr p);
    }

    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly IDirect3DDevice _winrtDevice;
    private readonly GraphicsCaptureItem _item;
    private bool _disposed;

    public int ItemWidth => _item.Size.Width;
    public int ItemHeight => _item.Size.Height;
    public bool BorderHidden { get; }

    public CaptureSession(ID3D11Device device, IntPtr hwnd)
    {
        using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out var inspectable));
        try { _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
        finally { Marshal.Release(inspectable); }

        _item = CreateItem(hwnd);
        _pool = Direct3D11CaptureFramePool.Create(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _item.Size);
        _session = _pool.CreateCaptureSession(_item);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) _session.IsCursorCaptureEnabled = false;
        // Quitar el borde amarillo de captura solo existe desde Windows 10 2004 (20348); en versiones anteriores se queda.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
        {
            try { _session.IsBorderRequired = false; BorderHidden = true; } catch (Exception) { BorderHidden = false; }
        }
        _session.StartCapture();
    }

    private static GraphicsCaptureItem CreateItem(IntPtr hwnd)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(ItemClass, ItemClass.Length, out var h));
        try
        {
            var iid = IidItemInterop;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(h, ref iid, out var factory));
            try
            {
                var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory);
                var itemIid = IidGraphicsCaptureItem;
                Marshal.ThrowExceptionForHR(interop.CreateForWindow(hwnd, ref itemIid, out var itemPtr));
                try { return MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPtr); }
                finally { Marshal.Release(itemPtr); }
            }
            finally { Marshal.Release(factory); }
        }
        finally { WindowsDeleteString(h); }
    }

    private static unsafe ID3D11Texture2D Unwrap(IDirect3DSurface surface)
    {
        var native = ((IWinRTObject)surface).NativeObject.ThisPtr;
        var accessIid = IidDxgiInterfaceAccess;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(native, in accessIid, out var accessPtr));
        try
        {
            var access = (IDirect3DDxgiInterfaceAccess)Marshal.GetObjectForIUnknown(accessPtr);
            var texIid = IidTexture2D;
            Marshal.ThrowExceptionForHR(access.GetInterface(ref texIid, out var texPtr));
            try { return new ID3D11Texture2D(texPtr); }
            finally { Marshal.Release(texPtr); }
        }
        finally { Marshal.Release(accessPtr); }
    }

    /// <summary>Devuelve el fotograma más reciente disponible o null si el juego no ha entregado uno nuevo. Descarta los intermedios.</summary>
    public CaptureFrame? TryGetLatest()
    {
        Direct3D11CaptureFrame? newest = null;
        while (true)
        {
            Direct3D11CaptureFrame? f;
            try { f = _pool.TryGetNextFrame(); }
            catch (Exception) { break; }
            if (f is null) break;
            newest?.Dispose();
            newest = f;
        }
        if (newest is null) return null;
        try
        {
            var size = newest.ContentSize;
            var tex = Unwrap(newest.Surface);
            return new CaptureFrame(newest, tex, size);
        }
        catch
        {
            newest.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _session.Dispose(); } catch (Exception) { }
        try { _pool.Dispose(); } catch (Exception) { }
    }
}
