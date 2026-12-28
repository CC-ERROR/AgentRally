using AgentRally.Core;
using Desktop;
using System.IO;
using System.Text.Json;

static class LibraryChecks
{
    static void Check(bool ok, string test)
    {
        if (!ok) throw new Exception(test);
        Console.WriteLine("PASS " + test);
    }

    public static void Run(string home)
    {
        var incomplete = Directory.CreateDirectory(Path.Combine(home, "incomplete")).FullName;
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(incomplete, "AgentRally.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE turns (target TEXT, session TEXT)";
            command.ExecuteNonQuery();
            using var existing = new History(incomplete);
            command.CommandText = "SELECT count(*) FROM sqlite_schema WHERE type='table'";
            Check((long)command.ExecuteScalar()! == 1, "opening an existing database never adds missing tables");
        }
        var directory = Path.Combine(home, "library-test");
        string Id() => Guid.NewGuid().ToString();
        var origin = Id();
        var a = new Turn(Id(), "antigravity", Id(), Path.Combine(home, "AgentRally"), 1,
            "Review UI", "OK", "已完成", Source: "codex", SourceSessionId: origin, SourceSessionTitle: "Release");
        var b = a with { Key = Id(), Target = "claude", Session = Id(), Started = 2, Question = "Check docs" };
        var follow = a with { Key = Id(), Started = 3, SourceSessionId = "", SourceSessionTitle = "", Question = "Follow up" };
        var old = a with { Key = Id(), Session = Id(), SourceSessionId = "", SourceSessionTitle = "", Started = 4 };
        using var db = new History(directory);
        foreach (var turn in new[] { a, b, follow, old }) db.Save(turn);
        var unnamed = new ConversationTree([follow, b with { SourceSessionTitle = "" }, a with { SourceSessionTitle = "" }], new(), true);
        Check(unnamed.OriginTitle(a) == a.Question && unnamed.All[0].Started == follow.Started,
            "follow-up changes sort order without changing fallback group title");
        Check(db.Read().Contains(a) && a.SourceLink == "codex://threads/" + origin &&
            a.SessionLink == "antigravity://conversations/" + a.Session && b.SessionLink == "claude://sessions/" + b.Session,
            "original and target links round-trip");
        var layout = new LibraryLayout();
        var tree = new ConversationTree(db.Read(), layout, true);
        var rows = tree.Rows(tree.All, false);
        var group = rows.Single(r => r.Kind == RowType.Origin);
        Check(group.Title == "Release" && group.Count == 2 && tree.All.Length == 3 && tree.Members(group).Length == 2 &&
            rows.Single(r => r.Item?.Group == old.Group).Depth == 1, "project, source and session hierarchy preserves ungrouped sessions and follow-ups");
        var project = tree.Location(a);
        var split = new ConversationTree(db.Read(), new LibraryLayout(), true);
        split.PutFolder("split", new("Separate"));
        split.Layout.Collapsed.Add(split.Branch(a));
        split.Move(rows.Single(r => r.Item?.Group == b.Group), "split");
        split = new ConversationTree(db.Read(), split.Layout, true);
        var splitRows = split.Rows(split.All, false);
        Check(splitRows.Any(r => r.Item?.Group == b.Group) && !splitRows.Any(r => r.Item?.Group == a.Group) &&
            splitRows.Where(r => r.Kind == RowType.Origin).All(r => split.Members(r).Length == 1),
            "same source in different folders has independent collapse and deletion scope");
        split.Forget([a]);
        Check(!split.Layout.Collapsed.Contains(split.Branch(a)), "deleting a branch clears its local expansion state");
        layout.Collapsed.Add(project);
        Check(tree.Rows(tree.All, false).All(r => r.Item == null) && tree.Rows(tree.All, true).Count(r => r.Item != null) == 3,
            "search expands collapsed parents without changing saved state");
        tree.PutFolder("one", new("My folder"));
        tree.PutFolder("two", new("Design", "one"));
        var cycleBlocked = false;
        try { tree.PutFolder("one", new("My folder", "two")); }
        catch (InvalidOperationException) { cycleBlocked = true; }
        Check(cycleBlocked, "folders cannot move into descendants");
        tree.Move(group, "two");
        layout.Titles[group.Key] = "Final checks";
        layout.Selected = a.Group;
        layout.Width = 336;
        db.SaveLayout("", JsonSerializer.Serialize(layout));
        var data = History.ReadExisting(directory, out var json);
        layout = JsonSerializer.Deserialize<LibraryLayout>(json)!;
        tree = new ConversationTree(data, layout, true);
        Check(tree.Location(a) == "two" && tree.Location(b) == "two" && tree.Location(old) == project &&
            tree.OriginTitle(a) == "Final checks" && tree.Matches(b, "My folder") && layout.Width == 336 && layout.Selected == a.Group,
            "move group, rename, search ancestors and restore sidebar");
        tree.RemoveFolder("two");
        tree = new ConversationTree(data, layout, true);
        Check(tree.Location(a) == ConversationTree.Inbox && db.Read().Count == 4, "deleting a folder keeps every conversation");
        group = tree.Rows(tree.All, false).Single(r => r.Kind == RowType.Origin);
        var members = tree.Members(group);
        tree.Forget(members);
        var next = JsonSerializer.Serialize(layout);
        bool aborted = false;
        try { db.DeleteSessions(members, json, next, 2); }
        catch (IOException) { aborted = true; }
        Check(aborted && History.ReadExisting(directory, out var previous).Count == 4 && previous == json,
            "turn-count mismatch rolls back group deletion and layout");
        db.DeleteSessions(members, json, next, 3);
        Check(History.ReadExisting(directory, out var final).Single() == old && final == next &&
            !final.Contains(origin) && !db.Save(follow, true), "atomic group deletion keeps unrelated history and blocks late saves");
        var vm = new WorkspaceViewModel();
        vm.Draft = new Preferences { Storage = directory };
        vm.Save();
        vm.Refresh();
        var firstRead = vm.Tree;
        bool Poll() => vm.PollAsync().GetAwaiter().GetResult();
        Check(!Poll() && ReferenceEquals(vm.Tree, firstRead), "unchanged database skips automatic reload");
        var file = Path.Combine(directory, "AgentRally.db");
        var modified = File.GetLastWriteTimeUtc(file);
        db.Save(old with { Answer = "updated" });
        File.SetLastWriteTimeUtc(file, modified);
        Check(Poll() && vm.LoadFullSession(vm.Sessions.Single()).Single().Answer == "updated", "background refresh detects external changes despite restored timestamp");
        db.DeleteSession(old);
        Check(Poll() && vm.Sessions.Count == 0 && !Poll(), "background refresh observes deletion exactly once");
        using (var writer = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"))
        {
            writer.Open();
            using var cmd = writer.CreateCommand();
            cmd.CommandText = """
                WITH RECURSIVE seq(x) AS (VALUES(1) UNION ALL SELECT x+1 FROM seq WHERE x<5000)
                INSERT INTO turns SELECT 't'||x,'codex','s'||x,'demo',x,'question',hex(zeroblob(2048)),'已完成','' FROM seq
                """;
            cmd.ExecuteNonQuery();
        }
        Check(Poll() && vm.TotalTurns == 5000 && vm.Sessions.Count == 5000, "refresh loads changed 5000-turn library");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var allocated = GC.GetTotalAllocatedBytes(true);
        for (int i = 0; i < 10; i++)
            if (Poll()) throw new Exception("Unexpected refresh of unchanged library");
        var bytes = GC.GetTotalAllocatedBytes(true) - allocated;
        Check(bytes < 8 * 1024 * 1024, $"10 unchanged polls of 5000 turns took {timer.ElapsedMilliseconds} ms and allocated {bytes:N0} bytes");
        File.Delete(Preferences.FilePath);
    }
}
