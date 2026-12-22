namespace Upo.Core;

public enum RiskLevel { Low, Medium, High, NotApplicable }
public enum BenefitLevel { Minor, Moderate, Significant }
public enum RestartNeed { None, AppRestart, SignOut, Reboot }
public enum Evidence { Official, Community }

/// <summary>Ficha de catálogo. Contiene todos los campos exigidos por la especificación.</summary>
public sealed record OptimizationDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Category Category { get; init; }
    public required string Description { get; init; }
    public required string Reason { get; init; }
    public required string Benefit { get; init; }
    public BenefitLevel BenefitLevel { get; init; } = BenefitLevel.Minor;
    public required string Risks { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Low;
    public required string Compatibility { get; init; }
    public string Requirements { get; init; } = "Ninguno";
    public IReadOnlyList<string> Dependencies { get; init; } = [];
    public IReadOnlyList<string> Conflicts { get; init; } = [];
    public bool RequiresAdmin { get; init; }
    public RestartNeed Restart { get; init; }
    public required string ApplyMethod { get; init; }
    public string VerifyMethod { get; init; } = "Se vuelve a leer la configuración desde Windows y se compara con el valor propuesto.";
    public string RevertMethod { get; init; } = "Se restaura el valor original exacto guardado antes del cambio (o se elimina si no existía) y se verifica.";
    public required string Documentation { get; init; }
    public Evidence Evidence { get; init; } = Evidence.Official;
    public string Hardware { get; init; } = "Todos";
}

/// <summary>Aplicación de una ficha a este equipo concreto.</summary>
/// <summary>SelectedByDefault es lo que pide la ficha; lo que de verdad se marca lo decide Recommended.</summary>
public sealed record Optimization(OptimizationDefinition Definition, FindingState State, string Current, string Proposed, string Assessment, IReadOnlyList<SettingChange> Changes, bool SelectedByDefault = true)
{
    public string Id => Definition.Id;
    public bool IsActionable => State is FindingState.Problem or FindingState.Opportunity or FindingState.Improvable && Changes.Count > 0;
}

public interface IOptimizationProvider
{
    string Name { get; }
    IEnumerable<Optimization> Evaluate(AuditReport report, SettingHandlers handlers);
}

public enum OperationStatus { Pending, Applied, FailedRolledBack, FailedNotRolledBack, Blocked, Reverted, RevertSkipped, RevertFailed, Superseded }

public sealed record JournalEntry(long Id, string SessionId, string OptimizationId, string Name, string Handler, string Address,
    SettingValue Original, SettingValue Applied, OperationStatus Status, DateTimeOffset At, string? Message);
public sealed record SessionInfo(string Id, DateTimeOffset At, int Applied, int Reverted, int Failed);

public interface IJournal
{
    string BeginSession();
    /// <summary>Se confirma en disco ANTES de modificar Windows.</summary>
    long Record(string session, Optimization optimization, SettingChange change, SettingValue original);
    void Update(long id, OperationStatus status, string? message = null);
    /// <summary>Cambios posteriores sobre el mismo destino que siguen vigentes.</summary>
    bool HasNewerActive(JournalEntry entry);
    /// <summary>Marca como sustituidos los cambios anteriores cuyo valor ya había sido reemplazado por otra vía.</summary>
    void Supersede(long newId, string handler, string address, SettingValue original);
    IReadOnlyList<SessionInfo> Sessions();
    IReadOnlyList<JournalEntry> Entries(string sessionId);
}
