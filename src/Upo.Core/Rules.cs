namespace Upo.Core;

public enum RuleOutcome { Matched, NotMatched, MissingData, NotApplicable, Error }

/// <summary>Contrato declarativo de una regla. Los métodos de aplicación concretos viajan en cada Optimization.</summary>
public sealed record RuleDefinition(string Id, string Name, Category Category, string Sources, string Condition)
{
    public string Compatibility { get; init; } = "Windows 10 y 11";
    public RiskLevel Risk { get; init; } = RiskLevel.NotApplicable;
    public string Benefit { get; init; } = "Diagnóstico";
    public string Apply { get; init; } = "Acción manual del usuario";
    public string Verify { get; init; } = "Repetir la auditoría";
    public string Revert { get; init; } = "No aplica: la regla solo informa";
}
public sealed record RuleResult(RuleDefinition Rule, RuleOutcome Outcome, string Explanation, IReadOnlyList<Finding> Findings, IReadOnlyList<Optimization> Optimizations);

/// <summary>Lanzada por una regla que necesita un dato no recopilado: no equivale a «todo correcto».</summary>
public sealed class MissingDataException(string what) : Exception(what);
public sealed class NotApplicableException(string why) : Exception(why);

public static class Vendors
{
    private static readonly string[] Protected = ["securityhealth", "defender", "antivirus", "avast", "avg ", "gen digital", "bitdefender", "kaspersky", "eset", "norton", "mcafee", "malwarebytes", "sophos", "trend micro", "f-secure", "webroot", "crowdstrike", "avira", "panda security", "watchguard", "g data", "emsisoft", "sentinelone", "comodo", "xcitium", "fortinet", "zonealarm", "check point", "bullguard", "totalav", "360 total", "qihoo", "cylance", "carbon black", "vipre", "k7 comput", "quick heal", "dr.web", "doctor web", "ahnlab", "rising", "palo alto", "trellix", "adguard", "glasswire", "simplewall",
        "realtek", "nvidia", "advanced micro devices", "amd ", "intel", "synaptics", "elan micro", "conexant", "dolby", "waves audio", "bitwarden", "1password", "keepass", "anticheat", "anti-cheat", "battleye", "vanguard", "faceit", "vpn", "wireguard", "tailscale", "accessib", "nvda", "jaws", "zoomtext", "freedom scientific"];
    public static bool IsProtected(params string?[] text) { var t = string.Join(" ", text).ToLowerInvariant() + " "; return Protected.Any(t.Contains); }
    /// <summary>Los actualizadores mantienen al día navegadores y programas: frenarlos reduce la seguridad.</summary>
    public static bool IsUpdater(params string?[] text) => text.Any(t => t is not null && (t.Contains("updat", StringComparison.OrdinalIgnoreCase) || t.Contains("actualiz", StringComparison.OrdinalIgnoreCase)));
    public static bool IsMicrosoft(string? company) => company is not null && (company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) || company.Contains("Windows (R)", StringComparison.OrdinalIgnoreCase)); // «Windows (R) … DDK provider» es la firma genérica de componentes de Microsoft
}
