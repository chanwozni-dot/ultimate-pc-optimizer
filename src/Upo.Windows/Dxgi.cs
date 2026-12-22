using System.Runtime.InteropServices;

namespace Upo.Windows;

/// <summary>Enumeración DXGI: a diferencia de WMI, informa la VRAM real por encima de 4 GB.</summary>
public static unsafe partial class Dxgi
{
    public sealed record Adapter(string Name, uint VendorId, uint DeviceId, long Dedicated, long Shared, bool Software, string? FeatureLevel);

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
                    list.Add(new(new string(d.Description), d.VendorId, d.DeviceId, (long)d.DedicatedVideo, (long)d.SharedSystem, soft, soft ? null : Level(a)));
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
}
