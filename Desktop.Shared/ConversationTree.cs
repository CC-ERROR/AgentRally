using AgentRally.Core;
using System.IO;

namespace Desktop;

internal record LibraryFolder(string Name, string Parent = "", bool Pinned = false);
internal sealed class LibraryLayout
{
    public Dictionary<string, LibraryFolder> Folders { get; set; } = new();
    public Dictionary<string, string> Locations { get; set; } = new();
    public Dictionary<string, string> Titles { get; set; } = new();
    public HashSet<string> Collapsed { get; set; } = new();
    public string Selected { get; set; } = "";
    public bool Flat { get; set; }
    public double Width { get; set; } = 308;
}

internal enum RowType { Folder, Origin, Session, Pinned }
internal enum RowIcon { Folder, Pin, Chat }

internal record LibraryRow(RowType Kind, string Key, string Title, int Depth, string Folder,
    int Count = 0, bool Expanded = false, Turn? Item = null, string Tip = "", bool Shortcut = false, string Meta = "")
{
    public double IndentPixels => Math.Min(Depth, 5) * 14;
    public string Arrow => Expanded ? "▾" : "▸";
    public RowIcon Icon => Kind switch
    {
        RowType.Pinned => RowIcon.Pin,
        RowType.Origin => RowIcon.Chat,
        _ => RowIcon.Folder
    };
}

internal sealed class ConversationTree
{
    public const string Inbox = "unfiled";
    public const string Pins = "pinned";
    public LibraryLayout Layout { get; }
    public Dictionary<string, LibraryFolder> Folders { get; }
    public Turn[] All { get; }
    readonly Dictionary<string, string> locations = new();
    readonly Dictionary<string, string> origins = new();
    readonly Dictionary<string, string> titles = new();
    readonly Dictionary<string, string> paths = new();
    readonly Dictionary<string, SessionSummary> summaries = new();
    readonly string pinnedLabel;
    readonly bool chinese;

    public ConversationTree(IEnumerable<Turn> turns, LibraryLayout layout, bool chinese)
    {
        Layout = layout;
        this.chinese = chinese;
        pinnedLabel = chinese ? "已置顶" : "Pinned";
        Folders = new(layout.Folders) { [Inbox] = new(chinese ? "未分类" : "Unfiled") };
        var firstTurns = new Dictionary<string, Turn>();
        All = turns.GroupBy(t => t.Group).Select(g =>
        {
            var list = g.ToArray();
            firstTurns[g.Key] = list[^1];
            // A resumed session keeps the first known caller, even if a later request omits it.
            var origin = list.LastOrDefault(t => t.SourceSessionId != "") ?? list[^1];
            var title = list.FirstOrDefault(t => t.SourceSessionId == origin.SourceSessionId && t.SourceSessionTitle != "");
            var latest = list[0] with
            {
                Question = list[^1].Question, Source = origin.Source,
                SourceSessionId = origin.SourceSessionId, SourceSessionTitle = title?.SourceSessionTitle ?? ""
            };
            summaries[g.Key] = new(latest, list.Length, list.Any(t => t.State == "进行中"));
            return latest;
        }).OrderByDescending(t => t.Favorite).ThenByDescending(t => t.Started).ToArray();
        BuildIndex(firstTurns);
    }

    public ConversationTree(IReadOnlyList<SessionSummary> items, LibraryLayout layout, bool chinese)
    {
        Layout = layout;
        this.chinese = chinese;
        pinnedLabel = chinese ? "已置顶" : "Pinned";
        Folders = new(layout.Folders) { [Inbox] = new(chinese ? "未分类" : "Unfiled") };
        foreach (var s in items) summaries[s.Latest.Group] = s;
        All = items.Select(s => s.Latest).OrderByDescending(t => t.Favorite).ThenByDescending(t => t.Started).ToArray();
        BuildIndex(null);
    }

    void BuildIndex(Dictionary<string, Turn>? firstTurns)
    {
        foreach (var item in All)
        {
            var folder = Layout.Locations.GetValueOrDefault(item.Group);
            if (folder == null || !Folders.ContainsKey(folder))
            {
                var path = Path.TrimEndingDirectorySeparator(item.Folder);
                var name = Path.GetFileName(path);
                folder = Inbox;
                if (path.Length > 0 && !name.StartsWith("AgentRally-chat-", StringComparison.OrdinalIgnoreCase))
                {
                    var normalized = OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
                    folder = "project:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized)));
                    Folders.TryAdd(folder, new(name.Length == 0 ? path : name));
                    paths[folder] = path;
                }
            }
            locations[item.Group] = folder;
            var id = item.SourceLink;
            if (id == "" && item.Source != "" && AgentRegistry.ValidSourceSession(item.Source, item.SourceSessionId))
                id = "source:" + item.Source + ":" + item.SourceSessionId;
            if (id == "" && item.SourceSessionTitle != "") id = "single:" + item.Group;
            origins[item.Group] = id;
        }
        foreach (var g in All.Where(t => Origin(t) != "").GroupBy(Origin))
            titles[g.Key] = Layout.Titles.GetValueOrDefault(g.Key) ??
                g.FirstOrDefault(t => t.SourceSessionTitle != "")?.SourceSessionTitle ??
                ((firstTurns != null ? g.Select(t => firstTurns[t.Group]).MinBy(t => t.Started)! : g.MinBy(t => t.Started)!) with { Alias = "" }).Title;
    }

    public int TurnCount(string group) => summaries.TryGetValue(group, out var s) ? s.TurnCount : 0;
    public bool IsRunning(string group) => summaries.TryGetValue(group, out var s) && s.HasRunning;

    public string Location(Turn t) => locations[t.Group];
    public string Origin(Turn t) => origins[t.Group];
    public static string Branch(string folder, string origin) => folder + "|" + origin;
    public string Branch(Turn t) => Branch(Location(t), Origin(t));
    public string OriginTitle(Turn t) => titles.GetValueOrDefault(Origin(t), "");
    public IEnumerable<string> Ancestors(string id)
    {
        var seen = new HashSet<string>();
        while (Folders.TryGetValue(id, out var folder) && seen.Add(id))
        {
            yield return id;
            id = folder.Parent;
        }
    }
    public string Breadcrumb(string id) => string.Join("  /  ", Ancestors(id).Reverse().Select(k => Folders[k].Name));
    public bool Matches(Turn t, string query) =>
        OriginTitle(t).Contains(query, StringComparison.OrdinalIgnoreCase) ||
        Breadcrumb(Location(t)).Contains(query, StringComparison.OrdinalIgnoreCase);

    public Turn[] Members(LibraryRow row) => row.Item != null ? [row.Item] :
        All.Where(t => Location(t) == row.Folder && Origin(t) == row.Key).ToArray();

    public void ExpandPath(string id)
    {
        foreach (var key in Ancestors(id)) Layout.Collapsed.Remove(key);
    }

    public void PutFolder(string id, LibraryFolder folder)
    {
        if (id == Inbox || (folder.Parent != "" && (!Folders.ContainsKey(folder.Parent) ||
            folder.Parent == Inbox || Ancestors(folder.Parent).Contains(id))))
            throw new InvalidOperationException("Invalid folder destination.");
        if (folder.Parent != "") Layout.Folders[folder.Parent] = Folders[folder.Parent];
        Layout.Folders[id] = Folders[id] = folder;
        ExpandPath(folder.Parent);
    }

    public void Move(LibraryRow row, string destination)
    {
        if (row.Kind == RowType.Folder)
        {
            PutFolder(row.Key, Folders[row.Key] with { Parent = destination });
            return;
        }
        if (!Folders.ContainsKey(destination)) throw new InvalidOperationException("Unknown folder.");
        if (destination != Inbox) Layout.Folders[destination] = Folders[destination];
        var moving = Members(row);
        var groups = moving.Select(t => t.Group).ToHashSet();
        foreach (var key in moving.Select(Branch).Except(All.Where(t => !groups.Contains(t.Group)).Select(Branch)))
            Layout.Collapsed.Remove(key);
        foreach (var t in moving)
        {
            Layout.Locations[t.Group] = destination;
            Layout.Collapsed.Remove(Branch(destination, Origin(t)));
        }
        ExpandPath(destination);
    }

    public void RemoveFolder(string id)
    {
        if (id == Inbox) throw new InvalidOperationException();
        foreach (var t in All.Where(t => Location(t) == id))
        {
            Layout.Locations[t.Group] = Inbox;
            Layout.Collapsed.Remove(Branch(t));
            Layout.Collapsed.Remove(Branch(Inbox, Origin(t)));
        }
        foreach (var (key, value) in Folders.Where(p => p.Value.Parent == id))
            Layout.Folders[key] = value with { Parent = Folders[id].Parent };
        Layout.Folders.Remove(id);
        Layout.Collapsed.Remove(id);
        ExpandPath(Inbox);
    }

    public void Forget(IEnumerable<Turn> deleted)
    {
        var keys = deleted.Select(t => t.Group).ToHashSet();
        foreach (var key in keys) Layout.Locations.Remove(key);
        if (keys.Contains(Layout.Selected)) Layout.Selected = "";
        var remaining = All.Where(t => !keys.Contains(t.Group)).ToArray();
        foreach (var key in deleted.Select(Origin).Except(remaining.Select(Origin)))
            Layout.Titles.Remove(key);
        foreach (var key in deleted.Select(Branch).Except(remaining.Select(Branch)))
            Layout.Collapsed.Remove(key);
        foreach (var id in deleted.Select(Location).Except(remaining.Select(Location)))
            if (!Layout.Folders.ContainsKey(id)) Layout.Collapsed.Remove(id);
    }

    public List<LibraryRow> Rows(IReadOnlyList<Turn> sessions, bool filtering)
    {
        var result = new List<LibraryRow>();
        bool Open(string key) => filtering || !Layout.Collapsed.Contains(key);
        void Leaf(Turn t, int depth, bool shortcut = false)
        {
            var turns = TurnCount(t.Group);
            var stateTag = IsRunning(t.Group)
                ? (chinese ? "进行中" : "Running")
                : t.State is "" or "已完成" ? "" : (chinese ? t.State : t.State switch
                {
                    "失败" => "Failed",
                    "已取消" => "Cancelled",
                    "已超时" => "Timed out",
                    "网络错误" => "Network error",
                    _ => t.State
                });
            var parts = new List<string>(3) { t.Route };
            if (turns > 1) parts.Add(chinese ? $"{turns} 轮" : $"{turns} turns");
            if (stateTag.Length > 0) parts.Add(stateTag);
            var meta = string.Join(" · ", parts);
            var originTitle = OriginTitle(t);
            var tip = t.Title + "\n" + meta + (originTitle.Length > 0 && originTitle != t.Title ? $"\n{(chinese ? "来源：" : "From: ")}{originTitle}" : "") + "\n" + t.Folder;
            result.Add(new(RowType.Session, t.Group, t.DisplayTitle, depth,
                Location(t), Item: t, Tip: tip, Shortcut: shortcut, Meta: meta));
        }
        if (Layout.Flat)
        {
            foreach (var t in sessions) Leaf(t, 0);
            return result;
        }
        var pinned = sessions.Where(t => t.Favorite).ToArray();
        if (pinned.Length > 0)
        {
            result.Add(new(RowType.Pinned, Pins, pinnedLabel, 0, "", pinned.Length, Open(Pins)));
            if (Open(Pins)) foreach (var t in pinned) Leaf(t, 1, true);
        }
        var children = Folders.Keys.ToLookup(k => Folders[k].Parent);
        var members = sessions.ToLookup(Location);
        var counts = new Dictionary<string, int>();
        var latest = new Dictionary<string, long>();
        foreach (var t in sessions)
            foreach (var key in Ancestors(Location(t)))
            {
                counts[key] = counts.GetValueOrDefault(key) + 1;
                latest[key] = Math.Max(latest.GetValueOrDefault(key), t.Started);
            }
        void Visit(string parent, int depth)
        {
            foreach (var id in children[parent].OrderBy(k => k == Inbox).ThenByDescending(k => Folders[k].Pinned)
                .ThenByDescending(k => latest.GetValueOrDefault(k)).ThenBy(k => Folders[k].Name))
            {
                var count = counts.GetValueOrDefault(id);
                if (count == 0 && (filtering || id == Inbox && sessions.Count == 0)) continue;
                var folder = Folders[id];
                result.Add(new(RowType.Folder, id, (folder.Pinned ? "★  " : "") + folder.Name, depth, id, count, Open(id),
                    Tip: paths.GetValueOrDefault(id, Breadcrumb(id))));
                if (!Open(id)) continue;
                Visit(id, depth + 1);
                foreach (var t in members[id]) Leaf(t, depth + 1);
            }
        }
        Visit("", 0);
        return result;
    }
}
