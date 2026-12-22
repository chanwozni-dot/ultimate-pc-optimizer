using Microsoft.Win32;
using Upo.Windows;

namespace Upo.Diagnostics;

internal static class Reg
{
    public static object? Value(RegistryHive hive, string path, string name)
    {
        using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var k = root.OpenSubKey(path);
        return k?.GetValue(name);
    }
    public static int? Int(RegistryHive h, string p, string n) => Value(h, p, n) as int?;
}

internal static class Files
{
    public static string? Company(string? path) => Images.Company(path);
    public static string? Executable(string? command) => Images.Executable(command);
    public static double Gb(long b) => Math.Round(b / 1073741824.0, 1);
}
