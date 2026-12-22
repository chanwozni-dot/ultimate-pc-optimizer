using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Upo.Windows;

/// <summary>
/// Mide fotogramas con los eventos «Present» que Windows emite por ETW. No se inyecta en el juego ni lee su memoria.
/// Cubre DirectX 9 a 12. Requiere administrador porque Windows lo exige para abrir una sesión ETW.
/// </summary>
public static unsafe partial class PresentTrace
{
    public sealed record App(int Pid, string Name, IReadOnlyList<double> FrameMs);
    private const string Session = "UltimatePcOptimizer-FPS";
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3d9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private const int PropsSize = 120, LogFileSize = 448;

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int StartTraceW(out ulong handle, string name, byte* props);
    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int ControlTraceW(ulong handle, string? name, byte* props, uint code);
    [LibraryImport("advapi32.dll")] private static partial int EnableTraceEx2(ulong handle, in Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, void* p);
    [LibraryImport("advapi32.dll", SetLastError = true)] private static partial ulong OpenTraceW(byte* logfile);
    [LibraryImport("advapi32.dll")] private static partial int ProcessTrace(ulong* handles, uint count, void* start, void* end);
    [LibraryImport("advapi32.dll")] private static partial int CloseTrace(ulong handle);

    private sealed class Sink { public readonly ConcurrentDictionary<(int Pid, ulong Chain), List<long>> Presents = new(); }

    /// <summary>Bloquea durante la medición. Devuelve los programas que presentaron fotogramas, del más activo al menos.</summary>
    public static IReadOnlyList<App> Capture(TimeSpan duration, CancellationToken ct)
    {
        if (!Native.IsElevated()) throw new UnauthorizedAccessException();
        var props = stackalloc byte[PropsSize + 256]; Fill(props);
        ControlTraceW(0, Session, props, 1); Fill(props); // una sesión nuestra que quedó abierta tras un cierre inesperado
        Check(StartTraceW(out var session, Session, props));
        var sink = new Sink(); var gc = GCHandle.Alloc(sink); ulong trace = ulong.MaxValue; Thread? pump = null;
        try
        {
            foreach (var (g, id) in new[] { (Dxgi, (ushort)42), (D3d9, (ushort)1) }) Enable(session, g, id);
            var name = Marshal.StringToHGlobalUni(Session);
            try
            {
                var log = stackalloc byte[LogFileSize]; new Span<byte>(log, LogFileSize).Clear();
                *(nint*)(log + 8) = name; *(uint*)(log + 28) = 0x100 | 0x10000000 | 0x1000; // tiempo real, EVENT_RECORD, marcas QPC
                *(delegate* unmanaged<byte*, void>*)(log + 424) = &OnEvent; *(nint*)(log + 440) = GCHandle.ToIntPtr(gc);
                trace = OpenTraceW(log); if (trace == ulong.MaxValue) throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
            finally { Marshal.FreeHGlobal(name); }
            var t = trace; pump = new Thread(() => { var h = t; ProcessTrace(&h, 1, null, null); }) { IsBackground = true, Name = "ETW" }; pump.Start();
            ct.WaitHandle.WaitOne(duration);
        }
        finally
        {
            Fill(props); ControlTraceW(session, null, props, 1);
            if (trace != ulong.MaxValue) CloseTrace(trace);
            // La memoria compartida solo se libera cuando Windows ya no puede llamar a OnEvent.
            if (pump is null || pump.Join(10_000)) gc.Free();
        }
        ct.ThrowIfCancellationRequested();
        var ms = 1000.0 / Stopwatch.Frequency;
        return sink.Presents.GroupBy(p => p.Key.Pid).Select(g => (g.Key, Best: g.MaxBy(x => x.Value.Count).Value)).Where(x => x.Best.Count >= 60)
            .Select(x => { var q = x.Best; lock (q) q.Sort(); return new App(x.Key, NameOf(x.Key), q.Zip(q.Skip(1), (a, b) => (b - a) * ms).Where(d => d > 0).ToList()); }).OrderByDescending(a => a.FrameMs.Count).ToList();
    }

    private static string NameOf(int pid) { try { using var p = Process.GetProcessById(pid); return p.ProcessName; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return "Proceso " + pid; } }
    private static void Fill(byte* p)
    {
        new Span<byte>(p, PropsSize + 256).Clear();
        *(uint*)p = PropsSize + 256; *(uint*)(p + 40) = 1; *(uint*)(p + 44) = 0x20000; // reloj QPC, WNODE_FLAG_TRACED_GUID
        *(uint*)(p + 48) = 64; *(uint*)(p + 52) = 16; *(uint*)(p + 56) = 64; *(uint*)(p + 64) = 0x100; *(uint*)(p + 68) = 1; *(uint*)(p + 116) = PropsSize;
    }
    /// <summary>Solo se pide el evento de presentación: así la medición apenas altera lo que mide.</summary>
    private static void Enable(ulong session, Guid provider, ushort id)
    {
        var ids = stackalloc byte[6]; ids[0] = 1; ids[1] = 0; *(ushort*)(ids + 2) = 1; *(ushort*)(ids + 4) = id;
        var filter = stackalloc byte[16]; *(ulong*)filter = (ulong)ids; *(uint*)(filter + 8) = 6; *(uint*)(filter + 12) = 0x80000200;
        var p = stackalloc byte[48]; new Span<byte>(p, 48).Clear(); *(uint*)p = 2; *(nint*)(p + 32) = (nint)filter; *(uint*)(p + 40) = 1;
        Check(EnableTraceEx2(session, provider, 1, 5, 0, 0, 0, p));
    }
    private static void Check(int code) { if (code != 0) throw new Win32Exception(code); }

    [UnmanagedCallersOnly]
    private static void OnEvent(byte* r)
    {
        // EVENT_RECORD: proceso en 12, marca de tiempo en 16, proveedor en 24, identificador en 40, longitud en 86, datos en 96, contexto en 104.
        try
        {
            if (GCHandle.FromIntPtr(*(nint*)(r + 104)).Target is not Sink s) return;
            var provider = *(Guid*)(r + 24); var id = *(ushort*)(r + 40); var data = *(byte**)(r + 96); var len = *(ushort*)(r + 86);
            if (!(provider == Dxgi && id == 42 || provider == D3d9 && id == 1) || len < 8) return;
            if (provider == Dxgi && len >= 12 && (*(uint*)(data + 8) & 1) != 0) return; // DXGI_PRESENT_TEST: no muestra nada
            var l = s.Presents.GetOrAdd((*(int*)(r + 12), *(ulong*)data), _ => []); lock (l) l.Add(*(long*)(r + 16));
        }
        catch { /* una excepción no puede cruzar a código nativo */ }
    }
}
