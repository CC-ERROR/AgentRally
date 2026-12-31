using Microsoft.Data.Sqlite;

namespace AgentRally.Core;

public record Turn(string Key, string Target, string Session, string Folder, long Started,
                   string Question, string Answer, string State, string Model = "", string Alias = "", bool Favorite = false, bool Write = false,
    string Source = "", string Reviewer = "", string ReviewState = "", string ActualModel = "",
                   string SourceSessionId = "", string SourceSessionTitle = "", bool SandboxShell = false, bool FullAccess = false, bool Ephemeral = false, string Effort = "")
{
    public string SessionLink => Link(Target, Session);
    public string SourceLink => Link(Source, SourceSessionId);
    static string Link(string provider, string id) =>
        id.Length == 0 || !AgentRegistry.TryGet(provider, out var adapter) ? "" : adapter!.SessionLink(id);
    public string Access => !Write ? "read-only" : FullAccess ? "full-access" : SandboxShell ? "sandbox-shell" :
        AgentRegistry.TryGet(Target, out var adapter) ? adapter!.EditMode : "workspace-write";
    public string Route => (Source == "" ? "" : Assistants.Display(Source) + " ") + "→ " + Assistants.Display(Target);
    public string Time => DateTimeOffset.FromUnixTimeMilliseconds(Started).LocalDateTime.ToString("MM/dd  HH:mm");
    public string DisplayTitle => (Favorite ? "★  " : "") + Title;
    public string Title => Alias.Length > 0 ? Alias : Question.TrimStart().Split('\n', 2)[0].Trim();
    public string Group => Target + ":" + (Session == "" ? Key : Session);
}

public record SessionSummary(Turn Latest, int TurnCount, bool HasRunning);
public record FilterFacets(string[] Senders, string[] Recipients, string[] Models);
public record TurnPage(List<Turn> Turns, bool HasMore, int TotalCount, long? CursorStarted, string? CursorKey);
public record RecentSession(string SessionId, string Target, string Source, string SourceSessionId, string Folder, string Access, long Started, string Title, int Turns, string State);
public record NativeSessionRef(string Target, string Session);
public record NativeSessionDeleteFailure(string Target, string Session, string Reason);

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
            CREATE INDEX IF NOT EXISTS by_session_time ON turns(target,session,started DESC,id DESC);
            CREATE INDEX IF NOT EXISTS by_started ON turns(started DESC,id DESC);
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

    public static List<NativeSessionRef> Clear(string directory)
    {
        var path = Path.Combine(directory, "AgentRally.db");
        if (!File.Exists(path)) return [];
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"Cannot clear a linked database: {path}");
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var removed = new List<NativeSessionRef>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT DISTINCT target, session FROM turns WHERE target<>'' AND session<>''";
            using var reader = read.ExecuteReader();
            while (reader.Read())
                removed.Add(new(reader.GetString(0), reader.GetString(1)));
        }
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
        return removed;
    }

    public List<NativeSessionRef> DeleteSession(Turn item) => DeleteSessions([item]);

    public List<NativeSessionRef> DeleteSessions(IEnumerable<Turn> items, string? previous = null, string? layout = null, int? expectedTurns = null)
    {
        using var transaction = db.BeginTransaction();
        if (layout != null) SaveLayout(previous!, layout, transaction);
        int deleted = 0;
        var removed = new HashSet<NativeSessionRef>();
        foreach (var item in items.DistinctBy(t => t.Group))
            deleted += DeleteGroup(item, transaction, removed);
        if (expectedTurns.HasValue && expectedTurns != deleted)
            throw new IOException("Conversation changed. Refresh and confirm again.");
        transaction.Commit();
        return removed.ToList();
    }

    int DeleteGroup(Turn item, SqliteTransaction transaction, HashSet<NativeSessionRef> removed)
    {
        using (var read = db.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = """
                SELECT DISTINCT target, session FROM turns WHERE target=$target AND
                  (id=$id OR (session<>'' AND session=$session)) AND target<>'' AND session<>''
                """;
            read.Parameters.AddWithValue("$target", item.Target);
            read.Parameters.AddWithValue("$id", item.Key);
            read.Parameters.AddWithValue("$session", item.Session);
            using var reader = read.ExecuteReader();
            while (reader.Read())
                removed.Add(new(reader.GetString(0), reader.GetString(1)));
        }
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

    public static List<SessionSummary> ReadExistingSummaries(string directory, out string layout, out FilterFacets facets)
    {
        layout = "";
        facets = new([], [], []);
        if (!File.Exists(Path.Combine(directory, "AgentRally.db"))) return [];
        using var db = new History(directory, readOnly: true);
        layout = db.Layout();
        facets = db.ReadFilterFacets();
        return db.ReadSessionSummaries();
    }

    public static TurnPage ReadExistingSessionPage(string directory, string target, string session, string key, int pageSize = 30, long? beforeStarted = null, string? beforeKey = null)
    {
        if (!File.Exists(Path.Combine(directory, "AgentRally.db"))) return new([], false, 0, null, null);
        using var db = new History(directory, readOnly: true);
        return db.ReadSessionPage(target, session, key, pageSize, beforeStarted, beforeKey);
    }

    public static TurnPage ReadExistingSessionToTurn(string directory, string target, string session, string key, string targetTurnKey, int pageSize = 30)
    {
        if (!File.Exists(Path.Combine(directory, "AgentRally.db"))) return new([], false, 0, null, null);
        using var db = new History(directory, readOnly: true);
        return db.ReadSessionToTurn(target, session, key, targetTurnKey, pageSize);
    }

    public static List<Turn> ReadExistingSession(string directory, Turn item)
    {
        if (!File.Exists(Path.Combine(directory, "AgentRally.db"))) return [];
        using var db = new History(directory, readOnly: true);
        return db.ReadSession(item);
    }

    public static Dictionary<string, string> SearchExistingGroups(string directory, string query, string sender, string recipient, string model, string access, CancellationToken token = default)
    {
        if (!File.Exists(Path.Combine(directory, "AgentRally.db"))) return new();
        using var db = new History(directory, readOnly: true);
        return db.SearchGroups(query, sender, recipient, model, access, token);
    }

    static Turn ReadTurnRow(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
        reader.GetInt64(4), reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8),
        reader.GetString(9), reader.GetBoolean(10), reader.GetBoolean(11),
        reader.GetString(12), reader.GetString(13), reader.GetString(14), reader.GetString(15),
        reader.GetString(16), reader.GetString(17), reader.GetBoolean(18), reader.GetBoolean(19));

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
        while (reader.Read()) list.Add(ReadTurnRow(reader));
        return list;
    }

    public FilterFacets ReadFilterFacets()
    {
        var senders = new HashSet<string>(StringComparer.Ordinal);
        var recipients = new HashSet<string>(StringComparer.Ordinal);
        var models = new HashSet<string>(StringComparer.Ordinal);
        using var c = db.CreateCommand();
        c.CommandText = """
            SELECT DISTINCT target FROM turns WHERE target <> '';
            SELECT DISTINCT model FROM turns WHERE model <> '';
            SELECT DISTINCT source FROM turn_routes WHERE source <> '';
            SELECT DISTINCT actual_model FROM turn_routes WHERE actual_model <> '';
            """;
        using var reader = c.ExecuteReader();
        while (reader.Read()) recipients.Add(reader.GetString(0));
        if (reader.NextResult()) while (reader.Read()) models.Add(reader.GetString(0));
        if (reader.NextResult()) while (reader.Read()) senders.Add(reader.GetString(0));
        if (reader.NextResult()) while (reader.Read()) models.Add(reader.GetString(0));
        return new(senders.OrderBy(x => x).ToArray(), recipients.OrderBy(x => x).ToArray(), models.OrderBy(x => x).ToArray());
    }

    public List<SessionSummary> ReadSessionSummaries()
    {
        using var c = db.CreateCommand();
        c.CommandText = $"""
            WITH ranked AS (
                SELECT t.id, t.target, t.session, t.folder, t.started,
                       substr(ltrim(t.question, char(9)||char(10)||char(13)||' '), 1, 256) AS q_head,
                       t.state, t.model,
                       t.target||':'||coalesce(nullif(t.session,''),t.id) AS grp,
                       coalesce(r.source,'') AS source,
                       coalesce(r.reviewer,'') AS reviewer,
                       coalesce(r.review_state,'') AS review_state,
                       coalesce(r.actual_model,'') AS actual_model,
                       coalesce(o.session,'') AS origin_session,
                       coalesce(o.title,'') AS origin_title,
                       ROW_NUMBER() OVER (PARTITION BY t.target||':'||coalesce(nullif(t.session,''),t.id) ORDER BY t.started DESC, t.rowid DESC) AS rn_desc,
                       ROW_NUMBER() OVER (PARTITION BY t.target||':'||coalesce(nullif(t.session,''),t.id) ORDER BY t.started ASC, t.rowid ASC) AS rn_asc,
                       ROW_NUMBER() OVER (PARTITION BY t.target||':'||coalesce(nullif(t.session,''),t.id) ORDER BY CASE WHEN coalesce(o.session,'') <> '' THEN 0 ELSE 1 END, t.started ASC, t.rowid ASC) AS rn_origin,
                       ROW_NUMBER() OVER (PARTITION BY t.target||':'||coalesce(nullif(t.session,''),t.id) ORDER BY CASE WHEN coalesce(o.title,'') <> '' THEN 0 ELSE 1 END, t.started DESC, t.rowid DESC) AS rn_title,
                       COUNT(*) OVER (PARTITION BY t.target||':'||coalesce(nullif(t.session,''),t.id)) AS turn_count,
                       MAX(CASE WHEN t.state='进行中' THEN 1 ELSE 0 END) OVER (PARTITION BY t.target||':'||coalesce(nullif(t.session,''),t.id)) AS has_running
                FROM turns t
                LEFT JOIN turn_routes r ON r.id=t.id
                LEFT JOIN turn_origins o ON o.id=t.id
            )
            SELECT latest.id, latest.target, latest.session, latest.folder, latest.started,
                   first_t.q_head, latest.state, latest.model,
                   coalesce(s.alias,''), coalesce(s.favorite,0), w.id IS NOT NULL,
                   origin_t.source, latest.reviewer, latest.review_state, latest.actual_model,
                   origin_t.origin_session,
                   CASE WHEN title_t.origin_session = origin_t.origin_session THEN title_t.origin_title ELSE '' END,
                   {AccessFlags.Replace("t.id", "latest.id")},
                   latest.turn_count, latest.has_running
            FROM ranked latest
            JOIN ranked first_t ON first_t.grp = latest.grp AND first_t.rn_asc = 1
            JOIN ranked origin_t ON origin_t.grp = latest.grp AND origin_t.rn_origin = 1
            JOIN ranked title_t ON title_t.grp = latest.grp AND title_t.rn_title = 1
            LEFT JOIN write_turns w ON w.id = latest.id
            LEFT JOIN sessions s ON s.key = latest.grp
            WHERE latest.rn_desc = 1
            ORDER BY coalesce(s.favorite,0) DESC, latest.started DESC
            """;
        using var reader = c.ExecuteReader();
        var list = new List<SessionSummary>();
        while (reader.Read())
        {
            var turn = new Turn(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetInt64(4), reader.GetString(5), "", reader.GetString(6), reader.GetString(7),
                reader.GetString(8), reader.GetBoolean(9), reader.GetBoolean(10),
                reader.GetString(11), reader.GetString(12), reader.GetString(13), reader.GetString(14),
                reader.GetString(15), reader.GetString(16), reader.GetBoolean(17), reader.GetBoolean(18));
            list.Add(new(turn, reader.GetInt32(19), reader.GetInt32(20) != 0));
        }
        return list;
    }

    int CountSessionTurns(string target, string session, string key)
    {
        using var c = db.CreateCommand();
        c.CommandText = session.Length > 0
            ? "SELECT COUNT(*) FROM turns WHERE target=$target AND session=$session"
            : "SELECT COUNT(*) FROM turns WHERE target=$target AND id=$id";
        c.Parameters.AddWithValue("$target", target);
        if (session.Length > 0) c.Parameters.AddWithValue("$session", session);
        else c.Parameters.AddWithValue("$id", key);
        return Convert.ToInt32(c.ExecuteScalar());
    }

    public TurnPage ReadSessionPage(string target, string session, string key, int pageSize = 30, long? beforeStarted = null, string? beforeKey = null)
    {
        if (pageSize <= 0) throw new ArgumentOutOfRangeException(nameof(pageSize));
        int total = CountSessionTurns(target, session, key);
        if (total == 0) return new([], false, 0, null, null);
        using var c = db.CreateCommand();
        var matchClause = session.Length > 0 ? "t.target=$target AND t.session=$session" : "t.target=$target AND t.id=$id";
        var cursorClause = beforeStarted.HasValue && beforeKey != null
            ? " AND (t.started < $beforeStarted OR (t.started = $beforeStarted AND t.id < $beforeKey))"
            : "";
        c.CommandText = $"""
            SELECT t.*, coalesce(s.alias,''), coalesce(s.favorite,0), w.id IS NOT NULL,
                   coalesce(r.source,''), coalesce(r.reviewer,''), coalesce(r.review_state,''), coalesce(r.actual_model,''),
                   coalesce(o.session,''), coalesce(o.title,''), {AccessFlags}
            FROM turns t
            LEFT JOIN turn_routes r ON r.id=t.id
            LEFT JOIN turn_origins o ON o.id=t.id
            LEFT JOIN write_turns w ON w.id=t.id
            LEFT JOIN sessions s ON s.key=t.target||':'||coalesce(nullif(t.session,''),t.id)
            WHERE {matchClause}{cursorClause}
            ORDER BY t.started DESC, t.id DESC
            LIMIT $limit
            """;
        c.Parameters.AddWithValue("$target", target);
        if (session.Length > 0) c.Parameters.AddWithValue("$session", session);
        else c.Parameters.AddWithValue("$id", key);
        if (beforeStarted.HasValue && beforeKey != null)
        {
            c.Parameters.AddWithValue("$beforeStarted", beforeStarted.Value);
            c.Parameters.AddWithValue("$beforeKey", beforeKey);
        }
        c.Parameters.AddWithValue("$limit", pageSize + 1);
        using var reader = c.ExecuteReader();
        var rows = new List<Turn>(pageSize + 1);
        while (reader.Read()) rows.Add(ReadTurnRow(reader));
        bool hasMore = rows.Count > pageSize;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        rows.Reverse();
        var oldest = rows.Count > 0 ? rows[0] : null;
        return new(rows, hasMore, total, oldest?.Started, oldest?.Key);
    }

    public TurnPage ReadSessionToTurn(string target, string session, string key, string targetTurnKey, int pageSize = 30)
    {
        if (pageSize <= 0) throw new ArgumentOutOfRangeException(nameof(pageSize));
        int total = CountSessionTurns(target, session, key);
        if (total == 0) return new([], false, 0, null, null);
        long? hitStarted = null;
        using (var probe = db.CreateCommand())
        {
            var matchClause = session.Length > 0 ? "target=$target AND session=$session" : "target=$target AND id=$id";
            probe.CommandText = $"SELECT started FROM turns WHERE {matchClause} AND id=$hit LIMIT 1";
            probe.Parameters.AddWithValue("$target", target);
            if (session.Length > 0) probe.Parameters.AddWithValue("$session", session);
            else probe.Parameters.AddWithValue("$id", key);
            probe.Parameters.AddWithValue("$hit", targetTurnKey);
            var scalar = probe.ExecuteScalar();
            if (scalar != null && scalar != DBNull.Value) hitStarted = Convert.ToInt64(scalar);
        }
        if (!hitStarted.HasValue) return ReadSessionPage(target, session, key, pageSize);

        // Count how many turns are at or newer than the hit turn so we load at least down to the hit turn.
        int needed;
        using (var countCmd = db.CreateCommand())
        {
            var matchClause = session.Length > 0 ? "target=$target AND session=$session" : "target=$target AND id=$id";
            countCmd.CommandText = $"SELECT COUNT(*) FROM turns WHERE {matchClause} AND (started > $hitStarted OR (started = $hitStarted AND id >= $hitKey))";
            countCmd.Parameters.AddWithValue("$target", target);
            if (session.Length > 0) countCmd.Parameters.AddWithValue("$session", session);
            else countCmd.Parameters.AddWithValue("$id", key);
            countCmd.Parameters.AddWithValue("$hitStarted", hitStarted.Value);
            countCmd.Parameters.AddWithValue("$hitKey", targetTurnKey);
            needed = Convert.ToInt32(countCmd.ExecuteScalar());
        }
        int loadCount = Math.Max(pageSize, needed + 2);
        return ReadSessionPage(target, session, key, loadCount);
    }

    public List<Turn> ReadSession(Turn item)
    {
        using var c = db.CreateCommand();
        var matchClause = item.Session.Length > 0 ? "t.target=$target AND t.session=$session" : "t.target=$target AND t.id=$id";
        c.CommandText = $"""
            SELECT t.*, coalesce(s.alias,''), coalesce(s.favorite,0), w.id IS NOT NULL,
                   coalesce(r.source,''), coalesce(r.reviewer,''), coalesce(r.review_state,''), coalesce(r.actual_model,''),
                   coalesce(o.session,''), coalesce(o.title,''), {AccessFlags}
            FROM turns t
            LEFT JOIN turn_routes r ON r.id=t.id
            LEFT JOIN turn_origins o ON o.id=t.id
            LEFT JOIN write_turns w ON w.id=t.id
            LEFT JOIN sessions s ON s.key=t.target||':'||coalesce(nullif(t.session,''),t.id)
            WHERE {matchClause}
            ORDER BY t.started ASC, t.id ASC
            """;
        c.Parameters.AddWithValue("$target", item.Target);
        if (item.Session.Length > 0) c.Parameters.AddWithValue("$session", item.Session);
        else c.Parameters.AddWithValue("$id", item.Key);
        using var reader = c.ExecuteReader();
        var list = new List<Turn>();
        while (reader.Read()) list.Add(ReadTurnRow(reader));
        return list;
    }

    public Dictionary<string, string> SearchGroups(string query, string sender, string recipient, string model, string access, CancellationToken token = default)
    {
        using var c = db.CreateCommand();
        var flags = AccessFlags.Split(", ");
        var shellExpr = flags[0];
        var fullExpr = flags[1];
        var fileEditTargets = Assistants.All.Where(a => a.EditMode == "file-edit").Select(a => $"'{a.Id}'").ToArray();
        var fileEditCond = fileEditTargets.Length > 0 ? $"t.target IN ({string.Join(",", fileEditTargets)})" : "0";
        var filters = new List<string>();
        if (sender.Length > 0)
        {
            filters.Add("coalesce(r.source,'') = $sender");
            c.Parameters.AddWithValue("$sender", sender);
        }
        if (recipient.Length > 0)
        {
            filters.Add("t.target = $recipient");
            c.Parameters.AddWithValue("$recipient", recipient);
        }
        if (model.Length > 0)
        {
            filters.Add("(t.model = $model OR coalesce(r.actual_model,'') = $model)");
            c.Parameters.AddWithValue("$model", model);
        }
        if (access.Length > 0)
        {
            filters.Add(access switch
            {
                "read-only" => "w.id IS NULL",
                "full-access" => $"w.id IS NOT NULL AND {fullExpr}",
                "sandbox-shell" => $"w.id IS NOT NULL AND NOT ({fullExpr}) AND {shellExpr}",
                "file-edit" => $"w.id IS NOT NULL AND NOT ({fullExpr}) AND NOT ({shellExpr}) AND {fileEditCond}",
                "workspace-write" => $"w.id IS NOT NULL AND NOT ({fullExpr}) AND NOT ({shellExpr}) AND NOT ({fileEditCond})",
                _ => "0"
            });
        }
        if (query.Length > 0)
        {
            var qLower = query.ToLowerInvariant();
            c.Parameters.AddWithValue("$q", qLower);
            filters.Add("""
                (instr(lower(coalesce(s.alias,'')), $q) > 0
                 OR instr(lower(t.question), $q) > 0
                 OR instr(lower(t.answer), $q) > 0
                 OR instr(lower(t.model), $q) > 0
                 OR instr(lower(coalesce(r.actual_model,'')), $q) > 0
                 OR instr(lower(coalesce(r.reviewer,'')), $q) > 0
                 OR instr(lower(coalesce(r.source,'')), $q) > 0
                 OR instr(lower(t.target), $q) > 0
                 OR instr(lower(coalesce(o.session,'')), $q) > 0
                 OR instr(lower(coalesce(o.title,'')), $q) > 0
                 OR instr(lower(t.session), $q) > 0)
                """);
        }
        var where = filters.Count > 0 ? "WHERE " + string.Join(" AND ", filters) : "";
        c.CommandText = $"""
            SELECT t.target||':'||coalesce(nullif(t.session,''),t.id) AS grp, t.id
            FROM turns t
            LEFT JOIN turn_routes r ON r.id=t.id
            LEFT JOIN turn_origins o ON o.id=t.id
            LEFT JOIN write_turns w ON w.id=t.id
            LEFT JOIN sessions s ON s.key=t.target||':'||coalesce(nullif(t.session,''),t.id)
            {where}
            ORDER BY t.started DESC, t.id DESC
            """;
        // The search owns its connection. Interrupt SQLite even during a scan with no hits.
        using var interrupt = token.Register(() => SQLitePCL.raw.sqlite3_interrupt(db.Handle));
        token.ThrowIfCancellationRequested();
        using var reader = c.ExecuteReader();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            var grp = reader.GetString(0);
            result.TryAdd(grp, reader.GetString(1));
        }
        return result;
    }

    public string? FindResumableSession(string target, string folder, bool write, string source, string sourceSessionId,
        bool sandboxShell, bool fullAccess, Func<string, bool> validSession)
    {
        if (source.Length == 0 || sourceSessionId.Length == 0) return null;
        using var c = db.CreateCommand();
        c.CommandText = """
            SELECT t.session, MAX(t.started) AS latest_started
            FROM turns t
            WHERE t.target = $target AND t.session <> '' AND t.state = '已完成'
              AND t.session IN (
                  SELECT t2.session
                  FROM turns t2
                  JOIN turn_origins o2 ON o2.id = t2.id
                  JOIN turn_routes r2 ON r2.id = t2.id
                  WHERE t2.target = $target AND t2.session <> '' AND o2.session = $origin AND r2.source = $source
              )
            GROUP BY t.session
            ORDER BY latest_started DESC
            """;
        c.Parameters.AddWithValue("$target", target);
        c.Parameters.AddWithValue("$origin", sourceSessionId);
        c.Parameters.AddWithValue("$source", source);
        var candidates = new List<string>();
        using (var reader = c.ExecuteReader())
        {
            while (reader.Read()) candidates.Add(reader.GetString(0));
        }
        foreach (var candidate in candidates)
        {
            if (validSession(candidate) && CanResume(target, candidate, folder, write, source, sandboxShell, fullAccess))
                return candidate;
        }
        return null;
    }

    public List<RecentSession> ReadRecentSessions(int limit = 10, string? source = null, string? sourceSessionId = null,
        string? target = null, string? folder = null)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var normalizedFolder = string.IsNullOrWhiteSpace(folder) ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var summaries = ReadSessionSummaries();
        var list = new List<RecentSession>();
        foreach (var item in summaries.OrderByDescending(s => s.Latest.Started))
        {
            var t = item.Latest;
            if (t.Session.Length == 0 || t.State != "已完成") continue;
            if (!string.IsNullOrEmpty(source) && t.Source != source) continue;
            if (!string.IsNullOrEmpty(sourceSessionId))
            {
                var comparer = AgentRegistry.TryGet(t.Source, out var agent) ? agent!.SessionComparer : StringComparer.Ordinal;
                if (!comparer.Equals(t.SourceSessionId, sourceSessionId)) continue;
            }
            if (!string.IsNullOrEmpty(target) && t.Target != target) continue;
            if (normalizedFolder != null && !normalizedFolder.Equals(Path.TrimEndingDirectorySeparator(t.Folder), comparison)) continue;
            list.Add(new(t.Session, t.Target, t.Source, t.SourceSessionId, t.Folder, t.Access, t.Started, t.Title, item.TurnCount, t.State));
            if (list.Count >= limit) break;
        }
        return list;
    }
    public void Dispose() => db.Dispose();
}
