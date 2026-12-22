using Microsoft.Data.Sqlite;
using Upo.Core;

namespace Upo.Data;

/// <summary>Datos de la última auditoría profunda. Se sustituyen en cada análisis y se escriben por lotes.</summary>
public sealed class ObservationStore : IObservationSink, IObservationQuery
{
    private readonly string _cs;
    private readonly Lock _gate = new();
    private int _batches;
    public string Path { get; }
    public ObservationStore(string path)
    {
        Path = path; Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        _cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        using var c = Open(); Run(c, "PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS observations(source TEXT NOT NULL, instance TEXT NOT NULL, property TEXT NOT NULL, value TEXT NOT NULL); CREATE INDEX IF NOT EXISTS ix_source ON observations(source);");
    }
    public static string DefaultPath => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Database.DefaultPath)!, "observaciones.db");
    // Son datos regenerables: se prioriza velocidad frente a durabilidad, al contrario que en el diario de cambios.
    private SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); Run(c, "PRAGMA synchronous=OFF; PRAGMA busy_timeout=5000;"); return c; }
    private static void Run(SqliteConnection c, string sql) { using var x = c.CreateCommand(); x.CommandText = sql; x.ExecuteNonQuery(); }
    public void Clear() { lock (_gate) { using var c = Open(); Run(c, "DELETE FROM observations; VACUUM;"); } }
    public void Write(IReadOnlyList<Observation> batch)
    {
        lock (_gate)
        {
            // Comprobación periódica: la auditoría nunca debe llenar el disco.
            if (_batches++ % 25 == 0 && new DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(Path))!).AvailableFreeSpace < 1L << 30) throw new IOException("Queda menos de 1 GB libre: se dejan de guardar datos para no llenar el disco.");
            using var c = Open(); using var t = c.BeginTransaction(); using var x = c.CreateCommand();
            x.Transaction = t; x.CommandText = "INSERT INTO observations VALUES($s,$i,$p,$v)";
            var (s, i, p, v) = (x.Parameters.Add("$s", SqliteType.Text), x.Parameters.Add("$i", SqliteType.Text), x.Parameters.Add("$p", SqliteType.Text), x.Parameters.Add("$v", SqliteType.Text));
            foreach (var o in batch) { (s.Value, i.Value, p.Value, v.Value) = (o.Source, o.Instance, o.Property, o.Value); x.ExecuteNonQuery(); }
            t.Commit();
        }
    }
    private List<Observation> Query(string where, string arg, int limit)
    {
        using var c = Open(); using var x = c.CreateCommand(); x.CommandText = $"SELECT source,instance,property,value FROM observations WHERE {where} LIMIT $n"; x.Parameters.AddWithValue("$a", arg); x.Parameters.AddWithValue("$n", limit);
        using var r = x.ExecuteReader(); var l = new List<Observation>(); while (r.Read()) l.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3))); return l;
    }
    public IReadOnlyList<Observation> OfSource(string source, int limit = 500) => Query("source=$a", source, limit);
    public IReadOnlyList<Observation> Search(string text, int limit = 500) => Query("instr(lower(instance||' '||property||' '||value),lower($a))>0", text, limit);
    public long Count() { using var c = Open(); using var x = c.CreateCommand(); x.CommandText = "SELECT COUNT(*) FROM observations"; return (long)x.ExecuteScalar()!; }
}
