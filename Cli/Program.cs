using AgentRally.Core;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = new UTF8Encoding(false);
Console.InputEncoding = new UTF8Encoding(false);
if (args is ["sandbox-stdio", var encodedRoot]) return ShellServer.Run(encodedRoot);
if (args.Length == 0 || args[0] == "--help")
{
    Console.WriteLine($"""
        agent-rally-cli doctor [--json]
        agent-rally-cli language [--json]
        agent-rally-cli providers [--json]
        agent-rally-cli sessions --recent [--from ID] [--source-session ID] [--target ID] [--cwd path] [--limit N] [--json]
        Source grouping: --from ID [--source-session ID] [--source-title "original title"]
        agent-rally-cli ask {string.Join("|", Assistants.All.Select(a => a.Id))} [--from ID] --task "prompt or - for stdin" [--cwd path|--no-project] [--resume ID|--resume-last|--new-session] [--model ID] [--effort LEVEL] [--language ui|auto|CODE] [--read-only|--write] [--review [--reviewer ID]] [--no-save|--save] [--json]
        --no-project runs a new read-only conversation in a temporary folder. Never use it for project work.
        By default, only --write requests edits. --review requests one permitted read-only review. AgentRally saves plaintext Q&A locally by default. --no-save skips this turn.
        """);
    return 0;
}
bool json = args.Contains("--json");
try
{
    if (string.Equals(Path.GetFileName(Environment.ProcessPath), SkillLauncher.Name, StringComparison.OrdinalIgnoreCase))
        return SkillLauncher.Forward(args);
    using var activity = args[0] == "ask" ? ActivityGuard.Enter(false) : null;
    var settings = Preferences.Load(out var warning);
    using var storageLease = activity == null ? null : ActivityGuard.EnterStorage(false, settings.DataDirectory());
    if (args is ["doctor" or "providers"] or ["doctor" or "providers", "--json"])
    {
        if (json)
        {
            if (warning != null) throw new InvalidDataException(warning);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                providers = Assistants.All.Select(a => new { id = a.Id, name = a.Name, path = Runner.Find(a.Id, settings),
                    host = a.CanHost && settings.For(a.Id).HostEnabled, target = a.Callable && settings.For(a.Id).TargetEnabled,
                    model = settings.Model(a.Id), effort = settings.Effort(a.Id), resume = a.CanResume,
                    edit = settings.Access(a) != "read-only", writeMode = settings.WriteMode(a) }),
                codex = Runner.Find("codex", settings),
                antigravity = Runner.Find("antigravity", settings),
                directory = settings.DataDirectory(),
                autoSave = settings.AutoSave,
                agyPlatformAllowsEdits = Runner.AgyPlatformAllowsEdits(),
                version = typeof(Preferences).Assembly.GetName().Version?.ToString()
            }));
            return 0;
        }
        foreach (var target in Assistants.All.Select(a => a.Id))
            Console.WriteLine($"{target}: {Runner.Find(target, settings) ?? "not found"}");
        Console.WriteLine($"Data directory: {settings.DataDirectory()}");
        Console.WriteLine($"Settings: {Preferences.FilePath}");
        Console.WriteLine($"Communication language: {settings.ResolveLanguage()}");
        foreach (var name in Assistants.All.Select(a => a.Id))
            Console.WriteLine($"{name} model: {(settings.Model(name).Length == 0 ? "CLI default" : settings.Model(name))}");
        Console.WriteLine($"Delegation: {settings.DelegationPermission}, nested: {settings.NestedDelegation}");
        Console.WriteLine($"Automatic history: {settings.AutoSave}");
        if (warning != null) Console.Error.WriteLine(warning);
        return 0;
    }

    if (warning != null) throw new InvalidDataException(warning);
    if (args is ["language"] or ["language", "--json"])
    {
        var language = settings.ResolveLanguage();
        Console.WriteLine(json ? JsonSerializer.Serialize(new
        {
            language, name = Preferences.LanguageName(language), preserveTechnicalText = settings.PreserveTechnicalText,
            delegationPermission = settings.DelegationPermission, nestedDelegation = settings.NestedDelegation,
            targets = Assistants.All.ToDictionary(a => a.Id, a => new {
                enabled = a.Callable && settings.For(a.Id).TargetEnabled,
                access = settings.Access(a), writeMode = settings.WriteMode(a)
            })
        }) : language);
        return 0;
    }
    if (args[0] == "sessions")
    {
        var sOptions = new Dictionary<string, string>();
        for (int i = 1; i < args.Length; i++)
        {
            var k = args[i];
            if (k is "--recent" or "--json") sOptions.Add(k, "yes");
            else if ((k is "--from" or "--source-session" or "--target" or "--cwd" or "--limit") && i + 1 < args.Length && !args[i + 1].StartsWith("--"))
                sOptions.Add(k, args[++i]);
            else throw new ArgumentException("Unknown option or missing value.");
        }
        if (!sOptions.ContainsKey("--recent")) throw new ArgumentException("Run --help for usage.");
        int limit = 10;
        if (sOptions.TryGetValue("--limit", out var rawLimit) && (!int.TryParse(rawLimit, out limit) || limit < 1 || limit > 50))
            throw new ArgumentException("--limit must be between 1 and 50.");
        var sSource = sOptions.GetValueOrDefault("--from", Environment.GetEnvironmentVariable("AGENT_RALLY_CLIENT") ?? "");
        if (sSource.Length > 0) Assistants.Get(sSource);
        var sTarget = sOptions.GetValueOrDefault("--target", "");
        if (sTarget.Length > 0) Assistants.Get(sTarget);
        var sOrigin = sOptions.GetValueOrDefault("--source-session", "");
        if (sOrigin.Length > 0 && !AgentRegistry.ValidSourceSession(sSource, sOrigin))
            throw new ArgumentException("Invalid --source-session ID.");
        var sFolder = sOptions.GetValueOrDefault("--cwd", "");
        var dbDir = settings.DataDirectory();
        List<RecentSession> recent = [];
        if (File.Exists(Path.Combine(dbDir, "AgentRally.db")))
        {
            using var roDb = new History(dbDir, readOnly: true);
            recent = roDb.ReadRecentSessions(limit,
                source: sSource.Length > 0 ? sSource : null,
                sourceSessionId: sOrigin.Length > 0 ? sOrigin : null,
                target: sTarget.Length > 0 ? sTarget : null,
                folder: sFolder.Length > 0 ? sFolder : null);
        }
        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                sessions = recent.Select(s => new
                {
                    session_id = s.SessionId,
                    target = s.Target,
                    source = s.Source,
                    source_session_id = s.SourceSessionId,
                    folder = s.Folder,
                    access = s.Access,
                    started = s.Started,
                    title = s.Title,
                    turns = s.Turns,
                    state = s.State
                })
            }));
        }
        else
        {
            foreach (var s in recent)
                Console.WriteLine($"{s.SessionId}  {s.Target}  {s.Access}  {s.Title}");
        }
        return 0;
    }
    if (args.Length < 2 || args[0] != "ask")
        throw new ArgumentException("Run --help for usage.");
    var adapter = Assistants.Get(args[1]);
    var options = new Dictionary<string, string>();
    for (int i = 2; i < args.Length; i++)
    {
        var k = args[i];
        if (k is "--no-project" or "--save" or "--no-save" or "--json" or "--write" or "--read-only" or "--review" or "--resume-last" or "--new-session") options.Add(k, "yes");
        else if ((k is "--from" or "--source-session" or "--source-title" or "--reviewer" or "--cwd" or "--resume" or "--task" or "--model" or "--effort" or "--language") && i + 1 < args.Length && !args[i + 1].StartsWith("--"))
            options.Add(k, args[++i]);
        else throw new ArgumentException("Unknown option or missing value.");
    }
    if (options.TryGetValue("--language", out var requestedLanguage))
    {
        settings = settings with { CommunicationLanguage = requestedLanguage };
        settings.ResolveLanguage();
    }
    var review = options.ContainsKey("--review");
    var source = options.GetValueOrDefault("--from", Environment.GetEnvironmentVariable("AGENT_RALLY_CLIENT") ?? "");
    // OpenCode can also load Claude's skills. Never attribute such a call to Claude.
    if (Environment.GetEnvironmentVariable("OPENCODE") == "1" &&
        Environment.GetEnvironmentVariable("OPENCODE_SESSION_ID") is { Length: > 0 } hostSession &&
        AgentRegistry.ValidSourceSession("opencode", hostSession))
    {
        if (source.Length > 0 && source != "opencode")
            throw new ArgumentException("Wrong skill for OpenCode. Use an opencode-ask-* skill with --from opencode.");
        if (options.TryGetValue("--source-session", out var claimed) && claimed != hostSession)
            throw new ArgumentException("The --source-session ID does not match the current OpenCode session.");
        source = "opencode";
    }
    var origin = options.TryGetValue("--source-session", out var explicitOrigin) ? explicitOrigin :
        (source.Length > 0 && AgentRegistry.TryGet(source, out var sourceAdapter) ? sourceAdapter!.ReadSourceSessionFromEnvironment() : null) ?? "";
    var originTitle = options.GetValueOrDefault("--source-title", "").Trim();
    if (origin.Length > 0 && !AgentRegistry.ValidSourceSession(source, origin))
    {
        if (options.ContainsKey("--source-session")) throw new ArgumentException("Invalid --source-session ID.");
        origin = "";
    }
    if ((source == "" && (origin != "" || originTitle != "")) || originTitle.Length > 200 || originTitle.Any(char.IsControl))
        throw new ArgumentException("Source metadata requires --from and a single-line title of at most 200 characters.");
    var reviewer = options.GetValueOrDefault("--reviewer", "");
    var provider = settings.For(adapter.Id);
    if (!adapter.Callable || !provider.TargetEnabled) throw new InvalidOperationException("Target disabled in Connections.");
    if (source == adapter.Id) throw new ArgumentException("An assistant cannot call itself.");
    if (source != "" && (!Assistants.Get(source).CanHost || !settings.For(source).HostEnabled))
        throw new InvalidOperationException("Caller disabled in Connections.");
    if (options.ContainsKey("--reviewer") && (!review || reviewer == "")) throw new ArgumentException("--reviewer requires --review and a valid ID.");
    bool standalone = options.ContainsKey("--no-project");
    bool resumeLast = options.ContainsKey("--resume-last");
    bool newSession = options.ContainsKey("--new-session");
    if (newSession && (options.ContainsKey("--resume") || resumeLast))
        throw new ArgumentException("Cannot combine --new-session with --resume or --resume-last.");
    if (resumeLast && options.ContainsKey("--resume"))
        throw new ArgumentException("Cannot combine --resume and --resume-last.");
    if (standalone && (review || options.ContainsKey("--write") || options.ContainsKey("--resume") || resumeLast || options.ContainsKey("--cwd")))
        throw new ArgumentException("--no-project is for new read-only conversations only. Omit --cwd, --resume, --resume-last, --write and --review.");
    var write = Delegation.ResolveWrite(settings, options.ContainsKey("--write"), standalone || options.ContainsKey("--read-only"), review);
    if (write && !settings.AllowsEdits(adapter))
    {
        if (adapter.Id == "antigravity" && !adapter.CanEdit && (options.ContainsKey("--write") || review))
            throw new InvalidOperationException("Windows sandbox support unavailable. Use --read-only for Antigravity.");
        if (options.ContainsKey("--write") || review) throw new InvalidOperationException(adapter.Name + " is read-only. Check delegation permissions in AgentRally.");
        write = false;
    }
    if (review) reviewer = Delegation.Reviewer(source, adapter.Id, reviewer, settings);
    var q = options.GetValueOrDefault("--task", "");
    if (q == "-") q = await Console.In.ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(q)) throw new ArgumentException("Provide --task.");
    if (q.Contains('\0')) throw new ArgumentException("Task contains a null character.");
    using var scratch = standalone ? new ConversationFolder() : null;
    var folder = scratch?.Path ?? Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.GetValueOrDefault("--cwd", ".")));
    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    if (!Directory.Exists(folder) || new[] { SkillLauncher.Folder, History.Root, settings.DataDirectory() }
        .Any(path => folder.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), comparison)))
        throw new DirectoryNotFoundException("Invalid project directory. Reopen the real project and pass its absolute path with --cwd. Do not guess or retry.");
    var model = options.GetValueOrDefault("--model", settings.Model(args[1]));
    if (model.StartsWith('-') || model.Any(char.IsControl)) throw new ArgumentException("Invalid model.");
    var effort = options.GetValueOrDefault("--effort", settings.Effort(args[1])).Trim().ToLowerInvariant();
    if (effort.Length > 0 && (effort.StartsWith('-') || effort.Any(char.IsWhiteSpace) || effort.Any(char.IsControl) ||
        (adapter.EffortLevels.Count > 0 && !adapter.EffortLevels.Contains(effort, StringComparer.OrdinalIgnoreCase))))
        throw new ArgumentException("Invalid reasoning effort.");
    bool save = !options.ContainsKey("--no-save") && (settings.AutoSave || options.ContainsKey("--save"));
    var dir = settings.DataDirectory();
    using var db = save ? new History(dir) : null;
    var session = "";
    var sandboxShell = write && settings.UseShell(adapter);
    var fullAccess = write && settings.FullAccess(adapter);
    if (fullAccess) Console.Error.WriteLine("AgentRally: FULL ACCESS. Commands may access files outside this project and the network.");
    if (options.TryGetValue("--resume", out var id))
    {
        if (!adapter.CanResume || !adapter.ValidSession(id)) throw new ArgumentException("Invalid session ID.");
        session = id;
        using var previous = !save && File.Exists(Path.Combine(dir, "AgentRally.db")) ? new History(dir, true) : null;
        if ((db ?? previous)?.CanResume(args[1], session, folder, write, source, sandboxShell, fullAccess) != true)
            throw new ArgumentException("Resume requires a previously saved session with the original target, caller, directory and access mode.");
    }
    else if (!standalone && !newSession && adapter.CanResume && source.Length > 0 && origin.Length > 0)
    {
        using var previous = !save && File.Exists(Path.Combine(dir, "AgentRally.db")) ? new History(dir, true) : null;
        var matched = (db ?? previous)?.FindResumableSession(args[1], folder, write, source, origin, sandboxShell, fullAccess, adapter.ValidSession);
        if (!string.IsNullOrEmpty(matched)) session = matched;
    }
    var turn = new Turn(Guid.NewGuid().ToString(), args[1], session, folder,
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), q, "", "进行中", model, Write: write, Source: source, Reviewer: reviewer,
        SourceSessionId: origin, SourceSessionTitle: originTitle, SandboxShell: sandboxShell, FullAccess: fullAccess, Ephemeral: standalone, Effort: effort);
    if (save) Console.Error.WriteLine("AgentRally: saving plaintext history locally. Use --no-save to skip a turn.");
    using var userStop = new CancellationTokenSource();
    using var finished = new CancellationTokenSource();
    void Stop(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        try { userStop.Cancel(); } catch (ObjectDisposedException) { }
    }
    Console.CancelKeyPress += Stop;
    var listener = save ? TaskStop.Listen(turn.Key, userStop, finished.Token) : Task.CompletedTask;
    Delegation result;
    try
    {
        db?.Save(turn);
        if (!json) Console.WriteLine($"AGENT_RALLY_TURN={turn.Key}");
        result = await Delegation.Execute(turn, settings with { AutoSave = save }, review, userStop.Token);
        turn = result.Turn;
        save = db?.Save(turn, requireExisting: true) == true;
        // The desktop may have deleted the pending row before the new native ID was known.
        if (db != null && !save && adapter is OpenCode && session.Length == 0 && turn.Session.Length > 0)
        {
            var failures = await Runner.DeleteNativeSessionsAsync([new(turn.Target, turn.Session)], settings);
            if (failures.Count > 0)
            {
                var detail = $"Could not delete OpenCode session {turn.Session}: {failures[0].Reason}";
                result = result with { Error = (result.Error + " " + detail).Trim(), ErrorCode = result.ErrorCode ?? "cleanup" };
                turn = turn with { Answer = (turn.Answer + "\n" + detail).Trim() };
            }
            else turn = turn with { Session = "" };
        }
    }
    finally
    {
        Console.CancelKeyPress -= Stop;
        finished.Cancel();
        await listener;
    }
    if (result.Error != null)
    {
        Console.Error.WriteLine(json ? JsonSerializer.Serialize(new
        {
            error = result.Error, error_code = result.ErrorCode, status = result.ErrorCode ?? "failed", turn_id = turn.Key, answer = turn.Answer, changes = result.Changes, review = result.Review, reviewer = turn.Reviewer, source = turn.Source, saved = save
        }) : turn.Answer);
        return 1;
    }
    if (json)
    {
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            status = "completed", turn_id = turn.Key, session_id = turn.Session, resumed = session.Length > 0, answer = turn.Answer, saved = save,
            access = turn.Access, changes = result.Changes, review = result.Review,
            source = turn.Source, source_session_id = turn.SourceSessionId, target = turn.Target, reviewer = turn.Reviewer, model = turn.Model, actual_model = turn.ActualModel
        }));
        return 0;
    }
    Console.WriteLine($"AGENT_RALLY_SESSION_ID={turn.Session}");
    Console.WriteLine(turn.Answer);
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine(json ? JsonSerializer.Serialize(new { error = ex.Message }) : ex.Message); return 1; }

sealed class ConversationFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("AgentRally-chat-").FullName;

    public void Dispose()
    {
        // Do not recursively remove anything a provider might have created.
        try { Directory.Delete(Path, false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
