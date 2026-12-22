namespace Upo.Core;

/// <summary>Parámetro de energía con corriente. La tabla es también la lista cerrada de lo que se puede escribir.</summary>
public sealed record PowerTuning(string Alias, Guid Sub, Guid Setting, int Max);

public static class PowerTunings
{
    private static readonly Guid Cpu = new("54533251-82be-4824-96c1-47b60b740d00");
    public static readonly PowerTuning
        Preference = new("PERFEPP", Cpu, new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863"), 100),
        Unparked = new("CPMINCORES", Cpu, new("0cc5b647-c1df-4637-891a-dec35c318583"), 100),
        Boost = new("PERFBOOSTMODE", Cpu, new("be337238-0d82-4146-a960-4f3749d470c7"), 6),
        Cooling = new("SYSCOOLPOL", Cpu, new("94d3a615-a899-4ac5-ae2b-e4d8f634367f"), 1),
        PciLink = new("ASPM", new("501a4d13-42af-4429-9fd1-a8218c268e20"), new("ee12f906-d277-404b-b6da-e5fa1a576df5"), 2),
        Usb = new("USBSUSPEND", new("2a737441-1930-4402-8d77-b2bebba308a3"), new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226"), 1),
        Disk = new("DISKIDLE", new("0012ee47-9041-4b5d-9b77-535fba8b1442"), new("6738e2c4-e8a5-4a42-b16a-e040e769756e"), int.MaxValue),
        Wifi = new("WIFIPOWER", new("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1"), new("12bbebe6-58d6-4636-95bb-3217ef867c1a"), 3);
    public static readonly IReadOnlyList<PowerTuning> All = [Preference, Unparked, Boost, Cooling, PciLink, Usb, Disk, Wifi];
    public static string Fact(PowerTuning t) => "power.tune." + t.Alias.ToLowerInvariant();
}

/// <summary>Pantalla activa. MaxHz es la mayor frecuencia progresiva que ofrece a la resolución actual.</summary>
public sealed record DisplayInfo(string Device, int Width, int Height, int Hz, int MaxHz);
