using System.Management;

namespace Upo.Windows;

public enum RestorePointState { Created, NeedsAdmin, Unavailable, Skipped, Failed }
public sealed record RestorePointResult(RestorePointState State, string Message);

/// <summary>Protección adicional. La reversión de cada cambio no depende de esto.</summary>
public static class RestorePoints
{
    private static readonly ManagementScope Scope = new(@"root\default");
    private static long? Last()
    {
        using var s = new ManagementObjectSearcher(Scope, new ObjectQuery("SELECT SequenceNumber FROM SystemRestore")); using var all = s.Get();
        long? max = null; foreach (var o in all) using (o) { var n = Convert.ToInt64(o["SequenceNumber"], System.Globalization.CultureInfo.InvariantCulture); if (max is null || n > max) max = n; }
        return max;
    }
    public static RestorePointResult Create(string description)
    {
        if (!Native.IsElevated()) return new(RestorePointState.NeedsAdmin, "Crear un punto de restauración requiere administrador.");
        try
        {
            var before = Last();
            using var c = new ManagementClass(Scope, new ManagementPath("SystemRestore"), null); using var p = c.GetMethodParameters("CreateRestorePoint");
            p["Description"] = description; p["RestorePointType"] = 12u; p["EventType"] = 100u; // MODIFY_SETTINGS, BEGIN_SYSTEM_CHANGE
            using var r = c.InvokeMethod("CreateRestorePoint", p, new InvokeMethodOptions { Timeout = TimeSpan.FromMinutes(3) });
            var code = Convert.ToUInt32(r["ReturnValue"], System.Globalization.CultureInfo.InvariantCulture);
            if (code == 1058) return new(RestorePointState.Unavailable, "La protección del sistema está desactivada en Windows.");
            if (code != 0) return new(RestorePointState.Failed, new System.ComponentModel.Win32Exception((int)code).Message);
            // Windows devuelve éxito aunque omita el punto por haber creado otro en las últimas 24 horas: se comprueba.
            var after = Last();
            return after is not null && after != before ? new(RestorePointState.Created, "Punto de restauración creado y comprobado.") : new(RestorePointState.Skipped, "Windows no creó un punto nuevo: ya hay uno de las últimas 24 horas.");
        }
        catch (ManagementException e) when (e.ErrorCode is ManagementStatus.InvalidClass or ManagementStatus.InvalidNamespace or ManagementStatus.NotFound) { return new(RestorePointState.Unavailable, "Esta edición de Windows no ofrece puntos de restauración."); }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { return new(RestorePointState.Failed, e.Message.Trim()); }
    }
}
