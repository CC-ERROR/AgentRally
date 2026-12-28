using Microsoft.Data.Sqlite;

namespace AgentRally.Core;

public record Turn(string Key, string Target, string Session, string Folder, long Started,
                   string Question, string Answer, string State, string Model = "", string Alias = "", bool Favorite = false, bool Write = false,
    string Source = "", string Reviewer = "", string ReviewState = "", string ActualModel = "",
                   string SourceSessionId = "", string SourceSessionTitle = "", bool SandboxShell = false, bool FullAccess = false)
{
    public string SessionLink => Link(Target, Session);
    public string SourceLink => Link(Source, SourceSessionId);
    static string Link(string provider, string id) => id.Length == 0 ? "" : provider switch
    {
        "codex" => "codex://threads/" + Uri.EscapeDataString(id),
        "antigravity" => "antigravity://conversations/" + Uri.EscapeDataString(id),
        "claude" => "claude://sessions/" + Uri.EscapeDataString(id),
        _ => ""
    };
    public string Access => !Write ? "read-only" : FullAccess ? "full-access" : SandboxShell ? "sandbox-shell" :
        Assistants.All.FirstOrDefault(a => a.Id == Target)?.EditMode ?? "workspace-write";
    public string Route => (Source == "" ? "" : Assistants.Display(Source) + " ") + "→ " + Assistants.Display(Target);
    public string Time => DateTimeOffset.FromUnixTimeMilliseconds(Started).LocalDateTime.ToString("MM/dd  HH:mm");
    public string DisplayTitle => (Favorite ? "★  " : "") + Title;
    public string Title => Alias.Length > 0 ? Alias : Question.TrimStart().Split('\n', 2)[0].Trim();
    public string Group => Target + ":" + (Session == "" ? Key : Session);
}

public sealed class History : IDisposable
{
    public static string Root
    {
        get
        {
            var root = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgentRally", "v1");
            if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("AGENT_RALLY_HOME must be an absolute path.");
            return root;
        }
    }
    readonly SqliteConnection db;
    public History(string? directory = null, bool readOnly = false)
    {
        var folder = directory ?? Root;
        if (!readOnly)
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
            else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        db = new(new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "AgentRally.db"), Pooling = false, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate }.ToString());
        db.Open();
        if (readOnly) return;
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA secure_delete=ON";
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT 1 FROM sqlite_schema LIMIT 1";
        if (cmd.ExecuteScalar() != null) return;
        using var transaction = db.BeginTransaction();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS turns (
                id TEXT PRIMARY KEY, target TEXT, session TEXT, folder TEXT, started INTEGER,
                question TEXT, answer TEXT, state TEXT, model TEXT
            );
            CREATE TABLE IF NOT EXISTS turn_routes (
                id TEXT PRIMARY KEY, source TEXT NOT NULL, reviewer TEXT NOT NULL, review_state TEXT NOT NULL, actual_model TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS write_turns (id TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS shell_turns (id TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS full_access_turns (id TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS turn_origins (id TEXT PRIMARY KEY, session TEXT NOT NULL, title TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS library (id INTEGER PRIMARY KEY, layout TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS sessions (key TEXT PRIMARY KEY, alias TEXT NOT NULL, favorite INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS by_session ON turns(target,session);
            """;
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    public static List<Turn> ReadExisting(string directory) => ReadExisting(directory, out _);

    public static List<Turn> ReadExisting(string directory, out string layout)
    {
        layout = "";
        if (!File.Exists(Path.Combine(directory, "AgentRally.db"))) return [];
        using var db = new History(directory, readOnly: true);
        layout = db.Layout();
        return db.Read();
    }

    string Layout()
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT layout FROM library WHERE id=1";
        return command.ExecuteScalar() as string ?? "";
    }

    public void SaveLayout(string previous, string layout) => SaveLayout(previous, layout, null);

    void SaveLayout(string previous, string layout, SqliteTransaction? transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO library(id,layout) VALUES(1,$layout)
            ON CONFLICT(id) DO UPDATE SET layout=excluded.layout WHERE library.layout=$previous
            """;
        command.Parameters.AddWithValue("$previous", previous);
        command.Parameters.AddWithValue("$layout", layout);
        if (command.ExecuteNonQuery() != 1) throw new IOException("Library changed. Refresh and try again.");
    }

    public bool Save(Turn t, bool requireExisting = false)
    {
        using var c = db.CreateCommand();
        using var transaction = db.BeginTransaction();
        c.Transaction = transaction;
        c.Parameters.AddWithValue("$id", t.Key);
        // A user can delete a stalled turn while the provider is still running.
        if (requireExisting)
        {
            c.CommandText = "SELECT 1 FROM turns WHERE id=$id";
            if (c.ExecuteScalar() == null) return false;
        }
        c.CommandText = "INSERT OR REPLACE INTO turns (id,target,session,folder,started,question,answer,state,model) VALUES ($id,$target,$session,$folder,$time,$q,$a,$state,$model);" +
            "INSERT OR REPLACE INTO turn_routes VALUES ($id,$source,$reviewer,$review_state,$actual);" +
            (t.Write ? "INSERT OR IGNORE INTO write_turns VALUES ($id);" : "") +
            (t.SandboxShell ? "CREATE TABLE IF NOT EXISTS shell_turns (id TEXT PRIMARY KEY); INSERT OR IGNORE INTO shell_turns VALUES ($id);" : "") +
            (t.FullAccess ? "CREATE TABLE IF NOT EXISTS full_access_turns (id TEXT PRIMARY KEY); INSERT OR IGNORE INTO full_access_turns VALUES ($id);" : "");
        c.Parameters.AddWithValue("$target", t.Target);
        c.Parameters.AddWithValue("$source", t.Source);
        c.Parameters.AddWithValue("$reviewer", t.Reviewer);
        c.Parameters.AddWithValue("$review_state", t.ReviewState);
        c.Parameters.AddWithValue("$actual", t.ActualModel);
        c.Parameters.AddWithValue("$session", t.Session);
        c.Parameters.AddWithValue("$folder", t.Folder);
        c.Parameters.AddWithValue("$time", t.Started);
        c.Parameters.AddWithValue("$q", t.Question);
        c.Parameters.AddWithValue("$a", t.Answer);
        c.Parameters.AddWithValue("$state", t.State);
        c.Parameters.AddWithValue("$model", t.Model);
        c.ExecuteNonQuery();
        if (t.SourceSessionId.Length > 0 || t.SourceSessionTitle.Length > 0)
        {
            c.CommandText = "INSERT OR REPLACE INTO turn_origins VALUES($id,$origin,$title)";
            c.Parameters.AddWithValue("$origin", t.SourceSessionId);
            c.Parameters.AddWithValue("$title", t.SourceSessionTitle);
            c.ExecuteNonQuery();
        }
        transaction.Commit();
        return true;
    }

    string AccessFlags
    {
        get
        {
            using var check = db.CreateCommand();
            check.CommandText = "SELECT name FROM sqlite_schema WHERE type='table' AND name IN ('shell_turns','full_access_turns')";
            using var rows = check.ExecuteReader();
            var tables = new HashSet<string>();
            while (rows.Read()) tables.Add(rows.GetString(0));
            string Flag(string table) => tables.Contains(table) ? $"EXISTS(SELECT 1 FROM {table} WHERE id=t.id)" : "0";
            return Flag("shell_turns") + ", " + Flag("full_access_turns");
        }
    }

    public bool CanResume(string target, string session, string folder, bool write = false, string source = "", bool sandboxShell = false, bool fullAccess = false)
    {
        using var c = db.CreateCommand();
        c.CommandText = $"""
            SELECT t.folder, w.id IS NOT NULL, r.source, {AccessFlags}
            FROM turns t
            LEFT JOIN turn_routes r ON r.id=t.id
            LEFT JOIN write_turns w ON w.id=t.id
            WHERE t.target=$target AND t.session=$session AND t.state='已完成'
            """;
        c.Parameters.AddWithValue("$target", target);
        c.Parameters.AddWithValue("$session", session);
        using var rows = c.ExecuteReader();
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool found = false;
        while (rows.Read())
        {
            if (!folder.Equals(rows.GetString(0), comparison) || rows.GetBoolean(1) != write) return false;
            if (rows.GetBoolean(3) != sandboxShell || rows.GetBoolean(4) != fullAccess) return false;
            if (rows.IsDBNull(2) || rows.GetString(2) != source) return false;
            found = true;
        }
        return found;
    }

    public void UpdateSession(Turn item, string title, bool favorite)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO sessions VALUES ($key,$alias,$favorite)";
        cmd.Parameters.AddWithValue("$key", item.Group);
        cmd.Parameters.AddWithValue("$alias", title.Trim());
        cmd.Parameters.AddWithValue("$favorite", favorite);
        cmd.ExecuteNonQuery();
    }

    public static void Clear(string directory)
    {
        var path = Path.Combine(directory, "AgentRally.db");
        if (!File.Exists(path)) return;
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"Cannot clear a linked database: {path}");
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            PRAGMA secure_delete=ON;
            DELETE FROM turn_origins;
            DELETE FROM turn_routes;
            DELETE FROM write_turns;
            CREATE TABLE IF NOT EXISTS shell_turns (id TEXT PRIMARY KEY);
            DELETE FROM shell_turns;
            CREATE TABLE IF NOT EXISTS full_access_turns (id TEXT PRIMARY KEY);
            DELETE FROM full_access_turns;
            DELETE FROM sessions;
            DELETE FROM library;
            DELETE FROM turns;
            """;
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public void DeleteSession(Turn item) => DeleteSessions([item]);

    public void DeleteSessions(IEnumerable<Turn> items, string? previous = null, string? layout = null, int? expectedTurns = null)
    {
        using var transaction = db.BeginTransaction();
        if (layout != null) SaveLayout(previous!, layout, transaction);
        int deleted = 0;
        foreach (var item in items.DistinctBy(t => t.Group))
            deleted += DeleteGroup(item, transaction);
        if (expectedTurns.HasValue && expectedTurns != deleted)
            throw new IOException("Conversation changed. Refresh and confirm again.");
        transaction.Commit();
    }

    int DeleteGroup(Turn item, SqliteTransaction transaction)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            DELETE FROM turn_origins WHERE id IN (SELECT id FROM turns WHERE target=$target AND
              (id=$id OR (session<>'' AND session=$session)));
            DELETE FROM turn_routes WHERE id IN (SELECT id FROM turns WHERE target=$target AND
              (id=$id OR (session<>'' AND session=$session)));
            DELETE FROM write_turns WHERE id IN (SELECT id FROM turns WHERE target=$target AND
              (id=$id OR (session<>'' AND session=$session)));
            CREATE TABLE IF NOT EXISTS shell_turns (id TEXT PRIMARY KEY);
            DELETE FROM shell_turns WHERE id IN (SELECT id FROM turns WHERE target=$target AND
              (id=$id OR (session<>'' AND session=$session)));
            CREATE TABLE IF NOT EXISTS full_access_turns (id TEXT PRIMARY KEY);
            DELETE FROM full_access_turns WHERE id IN (SELECT id FROM turns WHERE target=$target AND
              (id=$id OR (session<>'' AND session=$session)));
            DELETE FROM sessions WHERE key=$key;
            DELETE FROM turns WHERE target=$target AND
              (id=$id OR (session<>'' AND session=$session));
            SELECT changes();
            """;
        cmd.Parameters.AddWithValue("$target", item.Target);
        cmd.Parameters.AddWithValue("$id", item.Key);
        cmd.Parameters.AddWithValue("$session", item.Session);
        cmd.Parameters.AddWithValue("$key", item.Group);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public static string Markdown(Turn item, IEnumerable<Turn> rows)
    {
        var output = new System.Text.StringBuilder().AppendLine("# " + item.Title);
        foreach (var row in rows)
        {
            output.AppendLine().AppendLine("## " + row.Time + " · " + row.Route + (row.Reviewer.Length > 0 ? $" · {row.Reviewer} ({row.ReviewState})" : "") + " · " + row.Access)
                .AppendLine().AppendLine(row.Question).AppendLine().AppendLine("---")
                .AppendLine().AppendLine(row.Answer);
        }
        return output.ToString();
    }

    public List<Turn> Read()
    {
        using var c = db.CreateCommand();
        c.CommandText = $"""
            SELECT t.*, coalesce(s.alias,''), coalesce(s.favorite,0), w.id IS NOT NULL,
                   coalesce(r.source,''), coalesce(r.reviewer,''), coalesce(r.review_state,''), coalesce(r.actual_model,''),
                   coalesce(o.session,''), coalesce(o.title,''), {AccessFlags}
            FROM turns t
            LEFT JOIN turn_routes r ON r.id=t.id
            LEFT JOIN turn_origins o ON o.id=t.id
            LEFT JOIN write_turns w ON w.id=t.id
            LEFT JOIN sessions s ON s.key=t.target||':'||coalesce(nullif(t.session,''),t.id)
            ORDER BY t.started DESC,t.rowid DESC
            """;
        using var reader = c.ExecuteReader();
        var list = new List<Turn>();
        while (reader.Read())
            list.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetInt64(4), reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8), reader.GetString(9), reader.GetBoolean(10), reader.GetBoolean(11),
                reader.GetString(12), reader.GetString(13), reader.GetString(14), reader.GetString(15),
                reader.GetString(16), reader.GetString(17), reader.GetBoolean(18), reader.GetBoolean(19)));
        return list;
    }
    public void Dispose() => db.Dispose();
}
