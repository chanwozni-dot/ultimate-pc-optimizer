using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Upo.Windows;

/// <summary>Carga fija y repetible. Sirve para comparar este equipo consigo mismo, no con otros programas.</summary>
public static unsafe partial class HardwareBench
{
    public sealed record Series(string Name, string Unit, IReadOnlyList<double> Values);

    // ---- Procesador ----
    private const int Ops = 200_000;
    /// <summary>Mezcla de coma flotante vectorial y enteros con dependencias, sin salir de la caché.</summary>
    private static double Work(int seed)
    {
        var a = new Vector<double>(1.0000001 + seed * 1e-9); var x = Vector<double>.One; var y = new Vector<double>(0.5); ulong h = (ulong)seed | 1;
        for (var i = 0; i < Ops; i++) { x = x * a + y; y = y * a - x * 1e-7; h ^= h << 13; h ^= h >> 7; h ^= h << 17; if ((h & 63) == 0) x *= 0.999; }
        return Vector.Sum(x) + h;
    }
    private static double _sink;
    /// <summary>Millones de vueltas por segundo en cada tramo.</summary>
    public static IReadOnlyList<double> Cpu(int threads, TimeSpan time, CancellationToken ct)
    {
        const int slices = 12; var done = new long[slices]; var clock = Stopwatch.StartNew(); var slice = time.TotalMilliseconds / slices;
        // El primer cuarto de segundo se descarta: compilación y subida de frecuencia.
        const double warm = 250; var list = Enumerable.Range(0, threads).Select(t => new Thread(() =>
        {
            var sum = 0.0; while (!ct.IsCancellationRequested) { var at = clock.Elapsed.TotalMilliseconds - warm; if (at >= time.TotalMilliseconds) break; sum += Work(t + 1); if (at >= 0) Interlocked.Increment(ref done[Math.Min(slices - 1, (int)(at / slice))]); }
            Volatile.Write(ref _sink, sum);
        }) { IsBackground = true }).ToList();
        list.ForEach(t => t.Start()); list.ForEach(t => t.Join()); ct.ThrowIfCancellationRequested(); return done.Select(n => n * (double)Ops / 1e6 / (slice / 1000)).ToList();
    }

    // ---- Gráfica: Direct3D 11 ----
    [LibraryImport("d3d11.dll")] private static partial int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, int* levels, uint count, uint sdk, nint* device, int* level, nint* context);
    [LibraryImport("d3dcompiler_47.dll")] private static partial int D3DCompile(byte* source, nuint size, nint name, nint defines, nint include, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint f1, uint f2, nint* code, nint* errors);
    [LibraryImport("dxgi.dll")] private static partial int CreateDXGIFactory1(in Guid iid, nint* factory);
    [StructLayout(LayoutKind.Sequential)] private struct BufferDesc { public uint Bytes, Usage, Bind, Cpu, Misc, Stride; }
    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public void* Data; public uint Row, Depth; }
    private const uint Groups = 256, Lanes = 64, Loops = 512, Elements = Groups * Lanes; private const uint Block = 128u << 20;
    /// <summary>Cada elemento hace Loops vueltas de 2 multiplicaciones y sumas de 4 componentes: 16 operaciones por vuelta.</summary>
    private static readonly byte[] Shader = System.Text.Encoding.ASCII.GetBytes($$"""
        RWStructuredBuffer<float4> o : register(u0);
        [numthreads({{Lanes}},1,1)] void main(uint3 id : SV_DispatchThreadID)
        { float4 a = o[id.x] + id.x * 1e-6, b = a.wzyx + 0.5; [loop] for (uint i = 0; i < {{Loops}}; i++) { a = mad(a, 0.9999, b); b = mad(b, 0.9998, -a * 0.0001); } o[id.x] = frac(a + b); }
        """);
    private static void** V(nint o) => *(void***)o;
    private static void Ok(int hr) => Marshal.ThrowExceptionForHR(hr);

    /// <summary>Cálculo (miles de millones de operaciones por segundo) y copia de memoria de vídeo (GB/s).</summary>
    public static IReadOnlyList<Series> Gpu(long luid, TimeSpan time, bool software, CancellationToken ct)
    {
        nint device = 0, ctx = 0, adapter = 0, code = 0, errors = 0, shader = 0, data = 0, stage = 0, view = 0, from = 0, to = 0; int level; var want = 0xb000;
        try
        {
            if (!software) adapter = Find(luid);
            Ok(D3D11CreateDevice(adapter, software ? 5 : 0, 0, 0, &want, 1, 7, &device, &level, &ctx));
            fixed (byte* p = Shader) if (D3DCompile(p, (nuint)Shader.Length, 0, 0, 0, "main", "cs_5_0", 1u << 15, 0, &code, &errors) < 0) throw new InvalidOperationException("No se pudo compilar la prueba gráfica: " + (errors == 0 ? "" : Marshal.PtrToStringAnsi(((delegate* unmanaged[Stdcall]<nint, nint>)V(errors)[3])(errors))));
            Ok(((delegate* unmanaged[Stdcall]<nint, nint, nuint, nint, nint*, int>)V(device)[18])(device, ((delegate* unmanaged[Stdcall]<nint, nint>)V(code)[3])(code), ((delegate* unmanaged[Stdcall]<nint, nuint>)V(code)[4])(code), 0, &shader));
            // Copias: C# no deja usar dentro de una lambda variables cuya dirección se ha tomado.
            nint dev = device, cx = ctx;
            nint Buffer(BufferDesc d) { nint b; Ok(((delegate* unmanaged[Stdcall]<nint, BufferDesc*, nint, nint*, int>)V(dev)[3])(dev, &d, 0, &b)); return b; }
            data = Buffer(new() { Bytes = Elements * 16, Bind = 0x80, Misc = 0x40, Stride = 16 }); stage = Buffer(new() { Bytes = 16, Usage = 3, Cpu = 0x20000 }); nint st = stage, source = data;
            Ok(((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)V(dev)[8])(dev, data, 0, &view));
            ((delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)V(cx)[69])(cx, shader, null, 0); ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, uint*, void>)V(cx)[68])(cx, 0, 1, &view, null);
            // Leer el resultado obliga a esperar a que la gráfica termine de verdad.
            void Copy(nint dst, nint src, uint bytes) { var box = stackalloc uint[6] { 0, 0, 0, bytes, 1, 1 }; ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, uint, nint, uint, uint*, void>)V(cx)[46])(cx, dst, 0, 0, 0, 0, src, 0, box); }
            void Wait(nint src) { Copy(st, src, 16); Mapped m; Ok(((delegate* unmanaged[Stdcall]<nint, nint, uint, int, uint, Mapped*, int>)V(cx)[14])(cx, st, 0, 1, 0, &m)); ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)V(cx)[15])(cx, st, 0); }
            var math = Run(n => { for (var i = 0; i < n; i++) ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void>)V(cx)[41])(cx, Groups, 1, 1); Wait(source); }, (double)Elements * Loops * 16 / 1e9, time, ct);
            var size = software ? Block / 16 : Block; from = Buffer(new() { Bytes = size, Bind = 0x80, Misc = 0x40, Stride = 16 }); to = Buffer(new() { Bytes = size, Bind = 0x80, Misc = 0x40, Stride = 16 });
            nint first = from, second = to; var copy = Run(n => { for (var i = 0; i < n; i++) if ((i & 1) == 0) Copy(second, first, size); else Copy(first, second, size); Wait(second); }, size / 1073741824.0, time, ct);
            return [new("Gráfica: cálculo", "Gop/s", math), new("Gráfica: copia de memoria", "GB/s", copy)];
        }
        finally { foreach (var o in new[] { to, from, view, stage, data, shader, errors, code, ctx, device, adapter }) if (o != 0) Marshal.Release(o); }
    }
    /// <summary>Tandas de unos 60 ms: bastante largas para medir y muy por debajo de los 2 s que Windows tolera a una gráfica.</summary>
    private static List<double> Run(Action<int> batch, double unit, TimeSpan time, CancellationToken ct)
    {
        var n = 1; var w = Stopwatch.StartNew(); batch(1);
        for (var k = 0; k < 12; k++) { ct.ThrowIfCancellationRequested(); w.Restart(); batch(n); var ms = w.Elapsed.TotalMilliseconds; if (ms is > 45 and < 90) break; n = Math.Clamp((int)Math.Ceiling(n * Math.Clamp(60 / Math.Max(ms, 0.05), 0.2, 4)), 1, 20_000); }
        var l = new List<double>(); var all = Stopwatch.StartNew(); while (all.Elapsed < time || l.Count < 6) { ct.ThrowIfCancellationRequested(); w.Restart(); batch(n); l.Add(n * unit / w.Elapsed.TotalSeconds); }
        return l;
    }
    private static nint Find(long luid)
    {
        nint f; Ok(CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), &f));
        var d = stackalloc byte[312];
        try
        {
            for (uint i = 0; ; i++)
            {
                nint a; Ok(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)V(f)[12])(f, i, &a));
                // DXGI_ADAPTER_DESC1: el LUID está tras el nombre (256), cuatro enteros (16) y tres tamaños (24).
                if (((delegate* unmanaged[Stdcall]<nint, byte*, int>)V(a)[10])(a, d) >= 0 && *(long*)(d + 296) == luid) return a; Marshal.Release(a);
            }
        }
        finally { Marshal.Release(f); }
    }
}
