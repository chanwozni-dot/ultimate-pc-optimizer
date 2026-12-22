using System.Text.Json;
using System.Text.Json.Serialization;

namespace Upo.Core;

public enum ValueKind { Missing, DWord, QWord, String, ExpandString, Binary, Bool, Guid }

/// <summary>Valor serializable de una configuración. Missing representa «el valor no existía» y permite revertir borrándolo.</summary>
public sealed record SettingValue(ValueKind Kind, string? Data)
{
    public static readonly SettingValue Missing = new(ValueKind.Missing, null);
    public static SettingValue DWord(int v) => new(ValueKind.DWord, v.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public static SettingValue Text(string v) => new(ValueKind.String, v);
    public static SettingValue Bool(bool v) => new(ValueKind.Bool, v ? "1" : "0");
    public static SettingValue Guid(Guid v) => new(ValueKind.Guid, v.ToString("D"));
    public static SettingValue Binary(byte[] v) => new(ValueKind.Binary, Convert.ToHexString(v));
    [JsonIgnore] public int? AsInt => Kind == ValueKind.DWord && int.TryParse(Data, out var i) ? i : null;
    [JsonIgnore] public bool? AsBool => Kind == ValueKind.Bool ? Data == "1" : null;
    public string ToJson() => JsonSerializer.Serialize(this);
    public static SettingValue FromJson(string json) => JsonSerializer.Deserialize<SettingValue>(json) ?? throw new InvalidDataException("Valor guardado ilegible.");
}

/// <summary>Acceso a un tipo de configuración. Son las únicas vías por las que la aplicación modifica Windows.</summary>
public interface ISettingHandler
{
    string Kind { get; }
    /// <summary>Lista cerrada de destinos permitidos. Se comprueba al aplicar y también al revertir.</summary>
    bool IsAllowed(string address);
    SettingValue Read(string address);
    void Write(string address, SettingValue value);
}

public sealed record SettingChange(string Handler, string Address, SettingValue Expected, SettingValue Desired);

public sealed class SettingHandlers(IEnumerable<ISettingHandler> handlers)
{
    private readonly Dictionary<string, ISettingHandler> _map = handlers.ToDictionary(h => h.Kind);
    public ISettingHandler Get(string kind, string address)
    {
        if (!_map.TryGetValue(kind, out var h)) throw new InvalidOperationException($"Tipo de cambio desconocido: {kind}");
        if (!h.IsAllowed(address)) throw new InvalidOperationException($"Destino fuera de la lista permitida: {address}");
        return h;
    }
    public bool IsAllowed(string kind, string address) => _map.TryGetValue(kind, out var h) && h.IsAllowed(address);
}
