namespace Upo.Core;

/// <summary>Lo que los archivos del juego demuestran. Una lista vacía significa «no encontrado», no «no compatible».</summary>
public sealed record GameDetails(GameInfo Game, string? Engine, IReadOnlyList<string> Technologies, IReadOnlyList<string> AntiCheat, IReadOnlyList<GameSetting> Settings, string? SettingsFile, string? Disk, bool Partial);
public sealed record GameSetting(string Key, string Label, string Value);
/// <summary>Requisitos publicados por la tienda, sin interpretar.</summary>
public sealed record GameRequirements(string Title, IReadOnlyList<(string Label, string Value)> Minimum, IReadOnlyList<(string Label, string Value)> Recommended, string Source);
public enum AdviceKind { Limit, Reduce, Keep, Technology, Info }
public sealed record GameAdvice(AdviceKind Kind, string Title, string Detail);
