using System.Runtime.InteropServices;

namespace Upo.Windows;

/// <summary>Enumeración DXGI: a diferencia de WMI, informa la VRAM real por encima de 4 GB.</summary>
public static unsafe partial class Dxgi
{
    public sealed record Adapter(string Name, uint VendorId, uint DeviceId, long Dedicated, long Shared, bool Software, string? FeatureLevel, long Luid = 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct Desc1
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideo, DedicatedSystem, SharedSystem;
        public long Luid;
        public uint Flags;
    }
    [LibraryImport("dxgi.dll")] private static partial int CreateDXGIFactory1(in Guid iid, out nint factory);
    [LibraryImport("d3d12.dll")] private static partial int D3D12CreateDevice(nint adapter, int level, in Guid iid, nint device);
    private static readonly Guid Factory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid Device12 = new("189819f1-1db6-4b57-be54-1821339b85f7");

    public static IReadOnlyList<Adapter> Enumerate()
    {
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(Factory1, out var factory));
        var list = new List<Adapter>();
        try
        {
            for (uint i = 0; ; i++)
            {
                nint a = 0;
                // IDXGIFactory1::EnumAdapters1 = índice 12 de la vtable
                var hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)factory)[12])(factory, i, &a);
                if (hr == unchecked((int)0x887A0002)) return list;
                Marshal.ThrowExceptionForHR(hr);
                try
                {
                    Desc1 d;
                    // IDXGIAdapter1::GetDesc1 = índice 10
                    Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, Desc1*, int>)(*(void***)a)[10])(a, &d));
                    var soft = (d.Flags & 2) != 0;
                    list.Add(new(new string(d.Description), d.VendorId, d.DeviceId, (long)d.DedicatedVideo, (long)d.SharedSystem, soft, soft ? null : Level(a), d.Luid));
                }
                finally { Marshal.Release(a); }
            }
        }
        finally { Marshal.Release(factory); }
    }

    private static string? Level(nint adapter)
    {
        try
        {
            foreach (var (level, name) in new[] { (0xc200, "12_2"), (0xc100, "12_1"), (0xc000, "12_0"), (0xb100, "11_1"), (0xb000, "11_0") })
                if (D3D12CreateDevice(adapter, level, Device12, 0) >= 0) return name; // dispositivo nulo: solo comprueba compatibilidad
            return "inferior a 11_0 o sin controlador D3D12";
        }
        catch (DllNotFoundException) { return null; }
    }

    [LibraryImport("dxgi.dll", EntryPoint = "CreateDXGIFactory1")] private static partial int Factory(in Guid iid, nint* factory);
    /// <summary>Monitores con su profundidad de color y si Windows tiene HDR activo en ellos.</summary>
    public sealed record Screen(string Device, uint Bits, bool Hdr);
    public static IReadOnlyList<Screen> Screens()
    {
        var list = new List<Screen>(); nint f; Marshal.ThrowExceptionForHR(Factory(Factory1, &f)); var d = stackalloc byte[256];
        try
        {
            for (uint i = 0; ; i++)
            {
                nint a = 0; if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)f)[12])(f, i, &a) < 0) return list;
                try
                {
                    for (uint j = 0; ; j++)
                    {
                        nint o = 0; if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)a)[7])(a, j, &o) < 0) break;
                        try
                        {
                            // IDXGIOutput6::GetDesc1 = índice 27. Nombre (64 bytes), rectángulo, conectado, rotación, monitor (8), bits (96) y espacio de color (100); 12 = HDR10.
                            if (Marshal.QueryInterface(o, new Guid("068346e8-aaec-4b84-add7-137f513f77a1"), out var o6) < 0) continue;
                            try { if (((delegate* unmanaged[Stdcall]<nint, byte*, int>)(*(void***)o6)[27])(o6, d) >= 0) list.Add(new(new string((char*)d), *(uint*)(d + 96), *(uint*)(d + 100) == 12)); } finally { Marshal.Release(o6); }
                        }
                        finally { Marshal.Release(o); }
                    }
                }
                finally { Marshal.Release(a); }
            }
        }
        finally { Marshal.Release(f); }
    }
}
