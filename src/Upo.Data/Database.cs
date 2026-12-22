using System.Globalization;
using Microsoft.Data.Sqlite;
using Upo.Core;

namespace Upo.Data;

public sealed class Database : IJournal
{
    private readonly string _cs;
    public string Path { get; }

    public Database(string path)
    {
        Path = path;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        _cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        using var c = Open();
        Exec(c, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS sessions(id TEXT PRIMARY KEY, at TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS operations(
              id INTEGER PRIMARY KEY AUTOINCREMENT, session TEXT NOT NULL REFERENCES sessions(id),
              optimization TEXT NOT NULL, name TEXT NOT NULL, handler TEXT NOT NULL, address TEXT NOT NULL,
              original TEXT NOT NULL, applied TEXT NOT NULL, status TEXT NOT NULL, at TEXT NOT NULL, message TEXT);
            CREATE INDEX IF NOT EXISTS ix_operations_session ON operations(session);
            CREATE TABLE IF NOT EXISTS audits(id INTEGER PRIMARY KEY AUTOINCREMENT, at TEXT NOT NULL, seconds REAL NOT NULL,
              problems INTEGER NOT NULL, actionable INTEGER NOT NULL, gaps INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS measurements(id INTEGER PRIMARY KEY AUTOINCREMENT, at TEXT NOT NULL, label TEXT NOT NULL, kind TEXT NOT NULL, seconds REAL NOT NULL, metrics TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS preferences(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            PRAGMA user_version=1;
            """);
    }

    public static string DefaultPath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltimatePcOptimizer", "upo.db");

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        Exec(c, "PRAGMA synchronous=FULL; PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;");
        return c;
    }
    private static SqliteCommand Cmd(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }
    private static void Exec(SqliteConnection c, string sql, params (string, object?)[] args) { using var cmd = Cmd(c, sql, args); cmd.ExecuteNonQuery(); }
    private static string Now => DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset Date(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture);

    public string BeginSession()
    {
        var id = Guid.NewGuid().ToString("N");
        using var c = Open();
        Exec(c, "INSERT INTO sessions VALUES($i,$a)", ("$i", id), ("$a", Now));
        return id;
    }

    public long Record(string session, Optimization o, SettingChange change, SettingValue original)
    {
        using var c = Open();
        using var cmd = Cmd(c, """
            INSERT INTO operations(session,optimization,name,handler,address,original,applied,status,at)
            VALUES($s,$o,$n,$h,$d,$v,$p,'Pending',$t) RETURNING id
            """, ("$s", session), ("$o", o.Id), ("$n", o.Definition.Name), ("$h", change.Handler), ("$d", change.Address),
            ("$v", original.ToJson()), ("$p", change.Desired.ToJson()), ("$t", Now));
        return (long)cmd.ExecuteScalar()!;
    }

    public void Update(long id, OperationStatus status, string? message = null)
    {
        using var c = Open();
        Exec(c, "UPDATE operations SET status=$s, message=$m WHERE id=$i", ("$s", status.ToString()), ("$m", message), ("$i", id));
    }

    private const string Active = "status IN ('Applied','Pending','RevertSkipped','RevertFailed','FailedNotRolledBack')";
    public bool HasNewerActive(JournalEntry e)
    {
        using var c = Open();
        using var cmd = Cmd(c, $"SELECT EXISTS(SELECT 1 FROM operations WHERE id>$i AND handler=$h AND address=$a COLLATE NOCASE AND {Active})", ("$i", e.Id), ("$h", e.Handler), ("$a", e.Address));
        return (long)cmd.ExecuteScalar()! != 0;
    }
    public void Supersede(long newId, string handler, string address, SettingValue original)
    {
        using var c = Open();
        Exec(c, $"UPDATE operations SET status='Superseded', message='Otro cambio lo reemplazó antes de una nueva aplicación.' WHERE id<$i AND handler=$h AND address=$a COLLATE NOCASE AND applied<>$o AND {Active}", ("$i", newId), ("$h", handler), ("$a", address), ("$o", original.ToJson()));
    }

    public IReadOnlyList<SessionInfo> Sessions()
    {
        using var c = Open();
        using var cmd = Cmd(c, """
            SELECT s.id, s.at,
              SUM(o.status IN ('Applied','RevertSkipped','RevertFailed','Pending')), SUM(o.status='Reverted'), SUM(o.status LIKE 'Failed%')
            FROM sessions s JOIN operations o ON o.session=s.id GROUP BY s.id ORDER BY s.at DESC
            """);
        using var r = cmd.ExecuteReader();
        var list = new List<SessionInfo>();
        while (r.Read()) list.Add(new(r.GetString(0), Date(r.GetString(1)), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4)));
        return list;
    }

    public IReadOnlyList<JournalEntry> Entries(string sessionId)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT id,session,optimization,name,handler,address,original,applied,status,at,message FROM operations WHERE session=$s ORDER BY id", ("$s", sessionId));
        using var r = cmd.ExecuteReader();
        var list = new List<JournalEntry>();
        while (r.Read())
            list.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
                SettingValue.FromJson(r.GetString(6)), SettingValue.FromJson(r.GetString(7)), Enum.Parse<OperationStatus>(r.GetString(8)), Date(r.GetString(9)), r.IsDBNull(10) ? null : r.GetString(10)));
        return list;
    }

    public void SaveAudit(AuditReport a, int problems, int actionable)
    {
        using var c = Open();
        Exec(c, "INSERT INTO audits(at,seconds,problems,actionable,gaps) VALUES($a,$s,$p,$o,$g)", ("$a", a.StartedAt.ToString("O", CultureInfo.InvariantCulture)),
            ("$s", a.Duration.TotalSeconds), ("$p", problems), ("$o", actionable), ("$g", a.Modules.Sum(m => m.Gaps.Count)));
    }

    public long SaveMeasurement(string label, string kind, double seconds, IReadOnlyList<Metric> metrics)
    {
        using var c = Open();
        using var cmd = Cmd(c, "INSERT INTO measurements(at,label,kind,seconds,metrics) VALUES($a,$l,$k,$s,$m) RETURNING id", ("$a", Now), ("$l", label), ("$k", kind), ("$s", seconds), ("$m", System.Text.Json.JsonSerializer.Serialize(metrics)));
        return (long)cmd.ExecuteScalar()!;
    }
    public IReadOnlyList<Measurement> MeasurementList()
    {
        using var c = Open(); using var cmd = Cmd(c, "SELECT id,at,label,kind,seconds,metrics FROM measurements ORDER BY id DESC"); using var r = cmd.ExecuteReader();
        var l = new List<Measurement>(); while (r.Read()) l.Add(new(r.GetInt64(0), Date(r.GetString(1)), r.GetString(2), r.GetString(3), r.GetDouble(4), System.Text.Json.JsonSerializer.Deserialize<List<Metric>>(r.GetString(5))!)); return l;
    }
    public void DeleteMeasurement(long id) { using var c = Open(); Exec(c, "DELETE FROM measurements WHERE id=$i", ("$i", id)); }

    public string? GetPreference(string key)
    {
        using var c = Open();
        using var cmd = Cmd(c, "SELECT value FROM preferences WHERE key=$k", ("$k", key));
        return cmd.ExecuteScalar() as string;
    }
    public void SetPreference(string key, string value)
    {
        using var c = Open();
        Exec(c, "INSERT INTO preferences VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));
    }
}

/// <summary>Registro local de errores. Nunca se envía a ningún sitio.</summary>
public static class ErrorLog
{
    private static readonly Lock Gate = new();
    public static string Path => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Database.DefaultPath)!, "errores.log");
    public static void Write(string where, Exception ex)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                if (File.Exists(Path) && new FileInfo(Path).Length > 1_000_000) File.Move(Path, Path + ".old", true);
                File.AppendAllText(Path, $"{DateTimeOffset.Now:O} [{where}] {ex}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
