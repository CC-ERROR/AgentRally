using AgentRally.Core;
using System.Threading;
using System.Reflection;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Desktop;

public sealed record CleanupOutcome(List<string> Skipped, List<NativeSessionDeleteFailure> NativeFailures);

public sealed class WorkspaceViewModel : ObservableObject
{
    public IReadOnlyList<SessionSummary> Summaries { get; private set; } = [];
    public FilterFacets Facets { get; private set; } = new([], [], []);
    public IReadOnlyList<Turn> Sessions { get; private set; } = [];
    public IReadOnlyDictionary<string, string> SearchHits { get; private set; } = new Dictionary<string, string>();
    public int TotalTurns { get; private set; }
    public int PageSize { get; set; } = 30;
    public Preferences Saved { get; private set; } = new();
    private Preferences draft = new();
    public Preferences Draft { get => draft; set => SetProperty(ref draft, value); }
    private string query = "";
    public string Query
    {
        get => query;
        set { if (SetProperty(ref query, value)) Filter(debounce: true); }
    }

    public string Home { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public string CliPath { get; init; } = System.IO.Path.Combine(AppContext.BaseDirectory, SkillLauncher.CliFileName);
    public Func<string, Preferences, string?> Find { get; init; } = Runner.Find;
    public Func<string, string, CancellationToken, Task<ToolReport>> Detect { get; init; } = ModelDiscovery.Query;
    // Development apphosts depend on adjacent DLLs and cannot be copied standalone.
    public string? PublishedCliHash { get; init; } = (Assembly.GetEntryAssembly() ?? typeof(WorkspaceViewModel).Assembly)
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "PublishedCliHash")?.Value;
    public string SkillEntry => PublishedCliHash == null ? CliPath : SkillLauncher.Entry;
    public string? LauncherProblem { get; private set; }
    public SkillSetup[] Skills() => SkillSetup.For(Saved, Home, SkillEntry);

    public void EnsureLauncher()
    {
        if (PublishedCliHash == null) return;
        try
        {
            SkillLauncher.Register(CliPath, PublishedCliHash);
            LauncherProblem = null;
        }
        catch (Exception ex) { LauncherProblem = ex.Message; throw; }
    }

    public bool RescanSettings()
    {
        if (Draft != Saved) throw new InvalidOperationException("Save or discard changes before scanning.");
        var fresh = Preferences.Load(out var problem);
        if (problem != null) throw new InvalidDataException(problem);
        var changed = JsonSerializer.Serialize(Saved) != JsonSerializer.Serialize(fresh);
        Saved = Draft = fresh;
        return changed;
    }

    SkillSetup[] AllSkills()
    {
        // Previously installed skills remain removable even for opt-in assistants.
        var all = Saved;
        foreach (var a in Assistants.All)
            all = all.Update(a.Id, Saved.For(a.Id) with { HostEnabled = a.CanHost, TargetEnabled = a.Callable });
        return SkillSetup.For(all, Home, SkillEntry);
    }

    internal List<string> CleanUp(bool components, bool settings, bool history) =>
        CleanUpAsync(components, settings, history).GetAwaiter().GetResult().Skipped;

    internal async Task<CleanupOutcome> CleanUpAsync(bool components, bool settings, bool history, CancellationToken token = default)
    {
        List<string> skipped;
        List<NativeSessionRef> removedSessions = [];
        using (ActivityGuard.Enter(true))
        {
            var fresh = Preferences.Load(out var problem);
            if (problem != null) throw new InvalidDataException(problem);
            if (Draft != Saved || JsonSerializer.Serialize(fresh) != JsonSerializer.Serialize(Saved))
                throw new IOException(Saved.InterfaceLanguage() == "zh-CN" ? "设置已更改，请先保存或重新打开设置。" : "Settings changed. Save or reopen settings first.");
            using var storageLease = history ? ActivityGuard.EnterStorage(true, Saved.DataDirectory()) : null;
            skipped = new List<string>();
            if (components)
            {
                SkillLauncher.CheckOwner(CliPath, PublishedCliHash);
                foreach (var skill in AllSkills())
                {
                    var state = skill.Inspect();
                    if (state == InstallState.Missing) continue;
                    // A valid managed file can belong to a different AGENT_RALLY_HOME.
                    if (state == InstallState.Conflict || (state == InstallState.Outdated && !skill.UsesLauncher()))
                        skipped.Add(skill.FileName);
                    else skill.Uninstall();
                }
                SkillLauncher.Unregister(CliPath, PublishedCliHash);
            }
            if (history) removedSessions = History.Clear(Saved.DataDirectory());
            if (settings && File.Exists(Preferences.FilePath))
            {
                if (File.GetAttributes(Preferences.FilePath).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException($"Linked settings file: {Preferences.FilePath}");
                File.Delete(Preferences.FilePath);
            }
        }
        var failures = removedSessions.Count > 0
            ? await DeleteNativeSessionsAsync(removedSessions, token).ConfigureAwait(false)
            : [];
        return new(skipped, failures);
    }

    public Task<List<NativeSessionDeleteFailure>> DeleteNativeSessionsAsync(IEnumerable<NativeSessionRef> sessions, CancellationToken token = default) =>
        Runner.DeleteNativeSessionsAsync(sessions, Saved, Find, token);

    public IEnumerable<SkillSetup> DisabledSkills()
    {
        var seen = Skills().Select(s => s.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var skill in AllSkills())
        {
            if (skill.Conflict || !seen.Add(skill.FileName)) continue;
            InstallState state;
            try { state = skill.Inspect(); }
            catch (Exception) { continue; }
            if (state is InstallState.Current or InstallState.Outdated) yield return skill;
        }
    }

    public async Task<int> CheckSetup()
    {
        if (PublishedCliHash != null) EnsureLauncher();
        var info = new System.Diagnostics.ProcessStartInfo(SkillEntry)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        info.ArgumentList.Add("doctor");
        info.ArgumentList.Add("--json");
        using var process = System.Diagnostics.Process.Start(info) ?? throw new System.IO.IOException("CLI launch failed");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0) throw new System.IO.IOException("Check settings.json and CLI installation.");
            using var doc = System.Text.Json.JsonDocument.Parse(await output);
            var data = doc.RootElement;
            if (data.GetProperty("directory").GetString() != Saved.DataDirectory() ||
                data.GetProperty("autoSave").GetBoolean() != Saved.AutoSave ||
                data.GetProperty("version").GetString() != typeof(Preferences).Assembly.GetName().Version?.ToString())
                throw new System.IO.IOException("Desktop and CLI configuration or version mismatch.");
            History.ReadExisting(Saved.DataDirectory());
            return data.GetProperty("providers").EnumerateArray()
                .Count(a => a.GetProperty("target").GetBoolean() && a.GetProperty("path").GetString() != null);
        }
        finally { if (!process.HasExited) process.Kill(true); }
    }

    public string? Load()
    {
        Saved = Draft = Preferences.Load(out var warning);
        if (PublishedCliHash != null && (File.Exists(SkillLauncher.Registration) || File.Exists(SkillLauncher.Entry)))
        {
            try { EnsureLauncher(); }
            catch (Exception) { /* Keep settings and uninstall available. Show LauncherProblem in skill management. */ }
        }
        return warning;
    }

    public void Save()
    {
        if (SkillSetup.For(Draft, Home, SkillEntry).Any(s => s.Conflict))
            throw new InvalidDataException(Draft.InterfaceLanguage() == "zh-CN"
                ? "请在技能管理中为每个助手设置独立的技能目录，不能共用或嵌套。"
                : "Choose separate skill folders in Skills. Shared and nested folders are unsupported.");
        Draft.Save();
        Saved = Draft;
    }

    string savedLayout = "";
    int revision;
    bool polling;
    record struct DatabaseStamp(string Directory, long Size, long Modified, long Created, uint Counter);
    DatabaseStamp? lastRead;

    // Check SQLite's file change counter as well as timestamps. A WAL may contain
    // committed changes outside the main file, so never skip a read in WAL mode.
    static DatabaseStamp? Stamp(string directory)
    {
        var file = new FileInfo(Path.Combine(directory, "AgentRally.db"));
        if (!file.Exists) return new(directory, -1, 0, 0, 0);
        if (file.Length < 100 || File.Exists(file.FullName + "-wal")) return null;
        using var stream = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> header = stackalloc byte[28];
        stream.ReadExactly(header);
        if (header[18] == 2) return null;
        return new(directory, file.Length, file.LastWriteTimeUtc.Ticks, file.CreationTimeUtc.Ticks,
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header[24..]));
    }

    internal ConversationTree Tree { get; private set; } = new(Array.Empty<SessionSummary>(), new(), true);

    internal List<NativeSessionRef> StoreLayout(IReadOnlyList<Turn>? remove = null, int? expected = null)
    {
        var json = JsonSerializer.Serialize(Tree.Layout);
        if (json == savedLayout && remove == null) return [];
        using var db = new History(Saved.DataDirectory());
        List<NativeSessionRef> removed = [];
        if (remove != null) removed = db.DeleteSessions(remove, savedLayout, json, expected);
        else db.SaveLayout(savedLayout, json);
        savedLayout = json;
        revision++;
        return removed;
    }

    record Snapshot(List<SessionSummary> Summaries, FilterFacets Facets, string Layout, ConversationTree Tree, int TotalTurns);
    static Snapshot BuildSnapshot(List<SessionSummary> data, FilterFacets facets, string layout, bool chinese)
    {
        var tree = new ConversationTree(data, layout == "" ? new() : JsonSerializer.Deserialize<LibraryLayout>(layout)!, chinese);
        return new(data, facets, layout, tree, data.Sum(s => s.TurnCount));
    }

    public event Action? DataInvalidated;

    void Apply(Snapshot snapshot, DatabaseStamp? stamp, bool automatic = false)
    {
        revision++;
        lastRead = stamp;
        // The bounded Markdown cache is keyed by raw content and project root.
        // Keep it on append, but release old content on deletion or explicit refresh.
        if (!automatic || snapshot.TotalTurns < TotalTurns) DataInvalidated?.Invoke();
        Tree = snapshot.Tree;
        savedLayout = snapshot.Layout;
        Summaries = snapshot.Summaries;
        Facets = snapshot.Facets;
        TotalTurns = snapshot.TotalTurns;
        Filter();
    }

    public int SessionTurnCount(string group) => Tree.TurnCount(group);
    public bool SessionHasRunning(string group) => Tree.IsRunning(group);

    public TurnPage LoadSessionPage(Turn session, long? beforeStarted = null, string? beforeKey = null) =>
        History.ReadExistingSessionPage(Saved.DataDirectory(), session.Target, session.Session, session.Key, PageSize, beforeStarted, beforeKey);

    public TurnPage LoadSessionToTurn(Turn session, string targetTurnKey) =>
        History.ReadExistingSessionToTurn(Saved.DataDirectory(), session.Target, session.Session, session.Key, targetTurnKey, PageSize);

    public List<Turn> LoadFullSession(Turn session) =>
        History.ReadExistingSession(Saved.DataDirectory(), session);

    public void Refresh()
    {
        var directory = Saved.DataDirectory();
        var stamp = Stamp(directory);
        var data = History.ReadExistingSummaries(directory, out var layout, out var facets);
        Apply(BuildSnapshot(data, facets, layout, Saved.InterfaceLanguage() == "zh-CN"), stamp);
    }

    internal async Task<bool> PollAsync()
    {
        if (polling) return false;
        polling = true;
        try
        {
            var directory = Saved.DataDirectory();
            var chinese = Saved.InterfaceLanguage() == "zh-CN";
            var generation = revision;
            var previous = lastRead;
            var previousSummaries = Summaries;
            var previousTree = Tree;
            var layout = savedLayout;
            var result = await Task.Run(() =>
            {
                var stamp = Stamp(directory);
                Snapshot? next = null;
                if (stamp == null || stamp != previous)
                {
                    var data = History.ReadExistingSummaries(directory, out var json, out var facets);
                    // Answers aren't part of the summary. Reuse the tree, but still validate the visible page.
                    next = layout == json && data.SequenceEqual(previousSummaries)
                        ? new Snapshot(data, facets, json, previousTree, data.Sum(s => s.TurnCount))
                        : BuildSnapshot(data, facets, json, chinese);
                }
                return (stamp, next);
            });
            // An edit, a manual refresh or a directory switch supersedes this read.
            if (generation != revision || directory != Saved.DataDirectory()) return false;
            lastRead = result.stamp;
            if (result.next == null) return false;
            Apply(result.next, result.stamp, automatic: true);
            return true;
        }
        finally { polling = false; }
    }

    public string Sender { get; private set; } = "";
    public string Recipient { get; private set; } = "";
    public string Model { get; private set; } = "";
    public string Access { get; private set; } = "";
    public int FilterCount => (Sender != "" ? 1 : 0) + (Recipient != "" ? 1 : 0) + (Model != "" ? 1 : 0) + (Access != "" ? 1 : 0);
    public void Limit(string sender = "", string recipient = "", string model = "", string access = "")
    {
        Sender = sender;
        Recipient = recipient;
        Model = model;
        Access = access;
        Filter();
    }

    public event Action? Filtered;
    CancellationTokenSource? pendingSearch;
    internal Task FilteringTask { get; private set; } = Task.CompletedTask;
    public event Action<Exception>? SearchFailed;
    public void CancelSearch() => pendingSearch?.Cancel();

    void Filter(bool debounce = false)
    {
        CancelSearch();
        var q = Query.Trim();
        if (q.Length == 0 && FilterCount == 0)
        {
            Publish(Tree.All, new());
            FilteringTask = Task.CompletedTask;
            return;
        }
        FilteringTask = RunFilterAsync(q, debounce);
    }

    async Task RunFilterAsync(string q, bool debounce)
    {
        using var request = new CancellationTokenSource();
        pendingSearch = request;
        var token = request.Token;
        var directory = Saved.DataDirectory();
        var tree = Tree;
        var (sender, recipient, model, access) = (Sender, Recipient, Model, Access);
        bool withFacets = FilterCount != 0;
        try
        {
            if (debounce && q.Length > 0) await Task.Delay(300, token);
            var (hits, allowed) = await Task.Run(() =>
            {
                var matches = History.SearchExistingGroups(directory, q, sender, recipient, model, access, token);
                var facets = q.Length > 0 && withFacets
                    ? History.SearchExistingGroups(directory, "", sender, recipient, model, access, token) : null;
                return (matches, facets);
            }, token);
            if (token.IsCancellationRequested || tree != Tree || directory != Saved.DataDirectory()) return;
            // Layout can change while SQLite runs. Read it only on the UI thread.
            var sessions = tree.All.Where(t => hits.ContainsKey(t.Group) ||
                (q.Length > 0 && (allowed == null || allowed.ContainsKey(t.Group)) &&
                 (tree.Matches(t, q) || t.Route.Contains(q, StringComparison.OrdinalIgnoreCase)))).ToArray();
            Publish(sessions, q.Length > 0 ? hits : new());
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception ex) { SearchFailed?.Invoke(ex); }
        finally
        {
            if (pendingSearch == request) pendingSearch = null;
        }
    }

    void Publish(IReadOnlyList<Turn> sessions, Dictionary<string, string> hits)
    {
        SearchHits = hits;
        Sessions = sessions;
        OnPropertyChanged(nameof(Sessions));
        Filtered?.Invoke();
    }
}
