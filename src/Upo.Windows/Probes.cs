using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Upo.Windows;

public static partial class Probes
{
    public enum Health { Good, NotMonitored, Poor, Snoozed }
    [LibraryImport("wscapi.dll")] private static partial int WscGetSecurityProviderHealth(uint providers, out int health);
    /// <summary>Estado oficial del antivirus según el Centro de seguridad. null = servicio no disponible.</summary>
    public static Health? Antivirus() => WscGetSecurityProviderHealth(4, out var h) == 0 ? (Health)h : null;

    [StructLayout(LayoutKind.Sequential)] private struct Query { public int Property, Type; public int Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct SeekPenalty { public uint Version, Size; public byte Incurs; }
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint sec, uint mode, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(SafeFileHandle h, uint code, void* input, int inSize, void* output, int outSize, out int returned, nint overlapped);
    /// <summary>true = disco mecánico. null = el disco no lo informa.</summary>
    public static bool? HasSeekPenalty(int disk) => Flag(disk, 7);
    public static bool? SupportsTrim(int disk) => Flag(disk, 8);
    /// <summary>Abre el dispositivo sin permisos de lectura ni escritura y consulta un indicador lógico.</summary>
    private static unsafe bool? Flag(int disk, int property)
    {
        using var h = CreateFile($@"\\.\PhysicalDrive{disk}", 0, 3, 0, 3, 0, 0);
        if (h.IsInvalid) return null;
        var q = new Query { Property = property }; SeekPenalty p;
        return DeviceIoControl(h, 0x2D1400, &q, sizeof(Query), &p, sizeof(SeekPenalty), out _, 0) ? p.Incurs != 0 : null;
    }
}
