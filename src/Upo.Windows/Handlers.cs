using System.Runtime.InteropServices;
using Microsoft.Win32;
using Upo.Core;

namespace Upo.Windows;

/// <summary>Registro de Windows restringido a una lista cerrada de valores. Dirección: HKCU\ruta|nombre.</summary>
public sealed class RegistryHandler : ISettingHandler
{
    public const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    private static readonly string[] Exact =
    [
        @"HKCU\Software\Microsoft\GameBar|AutoGameModeEnabled",
        @"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize|EnableTransparency",
        @"HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers|HwSchMode",
    ];
    // Claves donde el nombre del valor identifica un elemento concreto de este equipo.
    private static readonly string[] AnyName =
    [
        @"HKCU\" + ApprovedRoot + "Run", @"HKCU\" + ApprovedRoot + "Run32", @"HKCU\" + ApprovedRoot + "StartupFolder",
        @"HKLM\" + ApprovedRoot + "Run", @"HKLM\" + ApprovedRoot + "Run32", @"HKLM\" + ApprovedRoot + "StartupFolder",
    ];
    public string Kind => "registry";

    public bool IsAllowed(string address)
    {
        if (Exact.Contains(address, StringComparer.OrdinalIgnoreCase) || ConfigChecks.All.Any(c => c.Default is not null && c.Address.Equals(address, StringComparison.OrdinalIgnoreCase)) || LeanSettings.All.Concat(OptionalSettings.All).Any(l => l.Address.Equals(address, StringComparison.OrdinalIgnoreCase)) || Images.StoreStartup().IsMatch(address)) return true;
        var i = address.IndexOf('|');
        return i > 0 && i < address.Length - 1 && AnyName.Contains(address[..i], StringComparer.OrdinalIgnoreCase);
    }

    private static (RegistryKey Root, string Path, string Name) Split(string address)
    {
        var i = address.IndexOf('|');
        var j = address.IndexOf('\\');
        var hive = address[..j] switch { "HKCU" => RegistryHive.CurrentUser, "HKLM" => RegistryHive.LocalMachine, var h => throw new ArgumentException("Subárbol no admitido: " + h) };
        return (RegistryKey.OpenBaseKey(hive, RegistryView.Registry64), address[(j + 1)..i], address[(i + 1)..]);
    }

    public SettingValue Read(string address)
    {
        var (root, path, name) = Split(address);
        using (root)
        {
            using var k = root.OpenSubKey(path);
            var v = k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (v is null) return SettingValue.Missing;
            return k!.GetValueKind(name) switch
            {
                RegistryValueKind.DWord => SettingValue.DWord((int)v),
                RegistryValueKind.QWord => new(ValueKind.QWord, ((long)v).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                RegistryValueKind.String => SettingValue.Text((string)v),
                RegistryValueKind.ExpandString => new(ValueKind.ExpandString, (string)v),
                RegistryValueKind.Binary => SettingValue.Binary((byte[])v),
                var t => throw new NotSupportedException($"Tipo de registro no admitido: {t}")
            };
        }
    }

    public void Write(string address, SettingValue value)
    {
        if (!IsAllowed(address)) throw new InvalidOperationException("Destino no permitido.");
        var (root, path, name) = Split(address);
        using (root)
        {
            if (value.Kind == ValueKind.Missing)
            {
                using var e = root.OpenSubKey(path, true);
                e?.DeleteValue(name, false);
                return;
            }
            using var k = root.CreateSubKey(path, true);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            switch (value.Kind)
            {
                case ValueKind.DWord: k.SetValue(name, int.Parse(value.Data!, inv), RegistryValueKind.DWord); break;
                case ValueKind.QWord: k.SetValue(name, long.Parse(value.Data!, inv), RegistryValueKind.QWord); break;
                case ValueKind.String: k.SetValue(name, value.Data!, RegistryValueKind.String); break;
                case ValueKind.ExpandString: k.SetValue(name, value.Data!, RegistryValueKind.ExpandString); break;
                case ValueKind.Binary: k.SetValue(name, Convert.FromHexString(value.Data!), RegistryValueKind.Binary); break;
                default: throw new NotSupportedException(value.Kind.ToString());
            }
        }
    }
}

/// <summary>Efectos visuales mediante la API documentada SystemParametersInfo.</summary>
public sealed partial class VisualEffectHandler : ISettingHandler
{
    private const string AnimateWindows = "MinimizeAnimation", DragFull = "DragFullWindows";
    private static readonly Dictionary<string, uint> Get = new()
    {
        ["MenuAnimation"] = 0x1002, ["ComboBoxAnimation"] = 0x1004, ["ListBoxSmoothScrolling"] = 0x1006, ["SelectionFade"] = 0x1014,
        ["ToolTipAnimation"] = 0x1016, ["CursorShadow"] = 0x101A, ["DropShadow"] = 0x1024, ["ClientAreaAnimation"] = 0x1042,
        [DragFull] = 0x0026, [AnimateWindows] = 0x0048
    };
    [StructLayout(LayoutKind.Sequential)] private struct AnimationInfo { public uint Size; public int MinAnimate; }
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool Spi(uint action, uint param, void* pv, uint flags);

    public string Kind => "visual";
    public bool IsAllowed(string address) => Get.ContainsKey(address);

    public unsafe SettingValue Read(string address)
    {
        if (address == AnimateWindows)
        {
            var a = new AnimationInfo { Size = 8 };
            return Spi(0x48, 8, &a, 0) ? SettingValue.Bool(a.MinAnimate != 0) : throw new System.ComponentModel.Win32Exception();
        }
        int v = 0;
        return Spi(Get[address], 0, &v, 0) ? SettingValue.Bool(v != 0) : throw new System.ComponentModel.Win32Exception();
    }

    public unsafe void Write(string address, SettingValue value)
    {
        var on = value.AsBool ?? throw new ArgumentException("Se esperaba un valor lógico.");
        const uint persist = 3; // SPIF_UPDATEINIFILE | SPIF_SENDCHANGE
        bool ok;
        if (address == AnimateWindows) { var a = new AnimationInfo { Size = 8, MinAnimate = on ? 1 : 0 }; ok = Spi(0x49, 8, &a, persist); }
        else if (address == DragFull) ok = Spi(0x25, on ? 1u : 0u, null, persist);
        else ok = Spi(Get[address] + 1, 0, (void*)(on ? 1 : 0), persist);
        if (!ok) throw new System.ComponentModel.Win32Exception();
    }
}

public sealed class PowerSchemeHandler : ISettingHandler
{
    public string Kind => "power-scheme";
    public bool IsAllowed(string address) => address == "active";
    public SettingValue Read(string address) => SettingValue.Guid(Native.ActiveScheme());
    public void Write(string address, SettingValue value)
    {
        var g = Guid.Parse(value.Data!);
        if (!Native.Schemes().Contains(g)) throw new InvalidOperationException("El plan de energía ya no existe.");
        Native.SetActiveScheme(g);
    }
}

public static class WindowsHandlers
{
    public static SettingHandlers Create() => new([new RegistryHandler(), new VisualEffectHandler(), new PowerSchemeHandler(), new DirectXTokenHandler(), new TaskHandler(), new ServiceStartHandler(), new CpuMaxHandler(), new PowerTuningHandler(), new PowerModeHandler(), new DisplayHzHandler()]);
}
