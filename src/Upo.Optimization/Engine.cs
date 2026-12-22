using Upo.Core;

namespace Upo.Optimization;

public sealed record PlanItem(Core.Optimization Optimization, string? BlockReason)
{
    public bool Ready => BlockReason is null;
}
public sealed record ExecutionPlan(IReadOnlyList<PlanItem> Items)
{
    public int ReadyCount => Items.Count(i => i.Ready);
    public bool NeedsHighRiskConfirmation => Items.Any(i => i.Ready && i.Optimization.Definition.Risk == RiskLevel.High);
}
public sealed record ItemResult(string Id, string Name, OperationStatus Status, string Message);
public sealed record ExecutionResult(string? SessionId, IReadOnlyList<ItemResult> Items);
public sealed record RevertResult(long EntryId, string Name, OperationStatus Status, string Message);

/// <summary>Reglas que la selección del usuario no puede anular.</summary>
public sealed class SafetyPolicy(SettingHandlers handlers)
{
    public string? Check(Core.Optimization o, bool elevated)
    {
        if (!o.IsActionable) return "No es aplicable en este equipo.";
        if (o.Definition.Risk == RiskLevel.NotApplicable) return "Clasificada como no aplicable.";
        foreach (var c in o.Changes)
            if (!handlers.IsAllowed(c.Handler, c.Address)) return "Bloqueada: modifica un destino fuera de la lista segura.";
        if (o.Definition.RequiresAdmin && !elevated) return "Requiere ejecutar la aplicación como administrador.";
        return null;
    }
}

public sealed class ExecutionEngine(SettingHandlers handlers, IJournal journal, Func<bool> isElevated)
{
    private readonly SafetyPolicy _policy = new(handlers);
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Comprobación previa: seguridad, permisos, estado actual, conflictos y dependencias. No modifica nada.</summary>
    public ExecutionPlan Prepare(IEnumerable<Core.Optimization> selected)
    {
        var items = selected.DistinctBy(o => o.Id).ToList();
        var blocked = new Dictionary<string, string>();
        var targets = new Dictionary<(string, string), string>();
        var elevated = isElevated();
        foreach (var o in items)
        {
            var reason = _policy.Check(o, elevated) ?? CheckCurrent(o);
            var clash = items.FirstOrDefault(x => x.Id != o.Id && !blocked.ContainsKey(x.Id) && (o.Definition.Conflicts.Contains(x.Id) || x.Definition.Conflicts.Contains(o.Id)));
            if (reason is null && clash is not null) reason = $"Conflicto con «{clash.Definition.Name}».";
            if (reason is null)
                foreach (var c in o.Changes)
                    if (!targets.TryAdd((c.Handler, c.Address.ToUpperInvariant()), o.Id) && targets[(c.Handler, c.Address.ToUpperInvariant())] != o.Id)
                        reason = "Otra optimización seleccionada modifica el mismo valor.";
            if (reason is not null) blocked[o.Id] = reason;
        }

        // Orden topológico; una dependencia ausente, bloqueada o circular bloquea a quien la necesita.
        var byId = items.ToDictionary(o => o.Id);
        var ordered = new List<Core.Optimization>();
        var state = new Dictionary<string, int>();
        bool Visit(Core.Optimization o)
        {
            if (state.TryGetValue(o.Id, out var s)) return s == 2 && !blocked.ContainsKey(o.Id);
            state[o.Id] = 1;
            foreach (var d in o.Definition.Dependencies)
                if (!byId.TryGetValue(d, out var dep) || !Visit(dep))
                    blocked.TryAdd(o.Id, $"Falta la dependencia «{d}» o no se puede aplicar.");
            state[o.Id] = 2;
            ordered.Add(o);
            return !blocked.ContainsKey(o.Id);
        }
        foreach (var o in items) Visit(o);
        return new(ordered.Select(o => new PlanItem(o, blocked.GetValueOrDefault(o.Id))).ToList());
    }

    private string? CheckCurrent(Core.Optimization o)
    {
        try
        {
            foreach (var c in o.Changes)
                if (handlers.Get(c.Handler, c.Address).Read(c.Address) != c.Expected)
                    return "La configuración cambió desde el análisis. Vuelve a analizar el equipo.";
            return null;
        }
        catch (Exception ex) { return "No se pudo leer el estado actual: " + ModuleResult.Describe(ex); }
    }

    public async Task<ExecutionResult> ExecuteAsync(ExecutionPlan plan, bool highRiskConfirmed, IProgress<ItemResult>? progress = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await Task.Run(() => Execute(plan, highRiskConfirmed, progress, ct), CancellationToken.None); }
        finally { _gate.Release(); }
    }

    private ExecutionResult Execute(ExecutionPlan plan, bool highRiskConfirmed, IProgress<ItemResult>? progress, CancellationToken ct)
    {
        var results = new List<ItemResult>();
        var applied = new HashSet<string>();
        string? session = null;
        void Done(Core.Optimization o, OperationStatus s, string m) { var r = new ItemResult(o.Id, o.Definition.Name, s, m); results.Add(r); progress?.Report(r); }

        foreach (var item in plan.Items)
        {
            var o = item.Optimization;
            var reason = item.BlockReason
                ?? (ct.IsCancellationRequested ? "Cancelada antes de empezar." : null)
                ?? (o.Definition.Risk == RiskLevel.High && !highRiskConfirmed ? "Riesgo alto sin confirmación adicional." : null)
                ?? (o.Definition.Dependencies.Any(d => !applied.Contains(d)) ? "Una dependencia no se aplicó." : null)
                ?? _policy.Check(o, isElevated()) ?? CheckCurrent(o);
            if (reason is not null) { Done(o, OperationStatus.Blocked, reason); continue; }

            var done = new List<(long Id, SettingChange Change, SettingValue Original)>();
            try
            {
                session ??= journal.BeginSession();
                foreach (var c in o.Changes)
                {
                    var h = handlers.Get(c.Handler, c.Address);
                    var original = h.Read(c.Address);
                    var id = journal.Record(session, o, c, original);
                    done.Add((id, c, original));
                    h.Write(c.Address, c.Desired);
                    if (h.Read(c.Address) != c.Desired) throw new InvalidOperationException("Windows no conservó el valor propuesto.");
                }
                foreach (var d in done) { journal.Update(d.Id, OperationStatus.Applied); journal.Supersede(d.Id, d.Change.Handler, d.Change.Address, d.Original); }
                applied.Add(o.Id);
                Done(o, OperationStatus.Applied, "Aplicada y verificada.");
            }
            catch (Exception ex)
            {
                var ok = true;
                foreach (var d in Enumerable.Reverse(done))
                {
                    var restored = TryRestore(d.Change.Handler, d.Change.Address, d.Original, out var why);
                    ok &= restored;
                    try { journal.Update(d.Id, restored ? OperationStatus.FailedRolledBack : OperationStatus.FailedNotRolledBack, ex.Message + (why is null ? "" : " | " + why)); }
                    catch (Exception) { ok = false; }
                }
                Done(o, ok ? OperationStatus.FailedRolledBack : OperationStatus.FailedNotRolledBack,
                    ModuleResult.Describe(ex) + (ok ? " Se restauró el valor original." : " No se pudo confirmar la restauración completa; revisa el historial."));
            }
        }
        return new(session, results);
    }

    private bool TryRestore(string handler, string address, SettingValue original, out string? error)
    {
        try
        {
            var h = handlers.Get(handler, address);
            if (h.Read(address) != original) h.Write(address, original);
            error = h.Read(address) == original ? null : "El valor leído no coincide con el original.";
        }
        catch (Exception ex) { error = ModuleResult.Describe(ex); }
        return error is null;
    }

    /// <summary>Revierte en orden inverso. No pisa un valor que alguien cambió después de aplicarlo.</summary>
    public async Task<IReadOnlyList<RevertResult>> RevertAsync(IEnumerable<JournalEntry> entries, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await Task.Run(() => entries.OrderByDescending(e => e.Id).Select(Revert).ToList(), CancellationToken.None); }
        finally { _gate.Release(); }
    }

    public static bool CanRevert(JournalEntry e) => e.Status is OperationStatus.Applied or OperationStatus.RevertSkipped or OperationStatus.RevertFailed or OperationStatus.Pending or OperationStatus.FailedNotRolledBack;

    private RevertResult Revert(JournalEntry e)
    {
        OperationStatus status; string msg;
        if (!CanRevert(e)) return new(e.Id, e.Name, e.Status, "No hay nada que revertir.");
        try
        {
            if (journal.HasNewerActive(e)) return new(e.Id, e.Name, e.Status, "Hay un cambio posterior sobre el mismo ajuste. Revierte primero ese.");
            var current = handlers.Get(e.Handler, e.Address).Read(e.Address);
            if (current == e.Original) (status, msg) = (OperationStatus.Reverted, "Ya tenía el valor original.");
            else if (current != e.Applied) (status, msg) = (OperationStatus.RevertSkipped, "El valor cambió después de aplicarlo; no se sobrescribe.");
            else if (TryRestore(e.Handler, e.Address, e.Original, out var why)) (status, msg) = (OperationStatus.Reverted, "Valor original restaurado y verificado.");
            else (status, msg) = (OperationStatus.RevertFailed, why!);
        }
        catch (Exception ex) { (status, msg) = (OperationStatus.RevertFailed, ModuleResult.Describe(ex)); }
        try { journal.Update(e.Id, status, msg); }
        catch (Exception ex) { msg += " No se pudo anotar en el historial: " + ModuleResult.Describe(ex); }
        return new(e.Id, e.Name, status, msg);
    }
}
