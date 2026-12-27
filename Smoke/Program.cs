using System.Diagnostics;
using System.Text;
using System.Text.Json;

// The same app host runs as a deterministic stand-in for all provider executables.
const string id = "42b83b1c-f69c-4a48-90e5-dc10f3926509";
const string task = "Review '文件' & $HOME\nsecond line";
Console.OutputEncoding = Console.InputEncoding = new UTF8Encoding(false);
if (args is ["--version"])
{
    Console.WriteLine(Environment.GetEnvironmentVariable("AGENT_RALLY_TEST_VERSION") ?? "2.1.358 (Claude Code)");
    return 0;
}
if (args.FirstOrDefault() is "exec" or "--output-format" or "-p")
{
    bool codex = args[0] == "exec";
    bool claude = args[0] == "-p";
    if (Environment.GetEnvironmentVariable("GITHUB_TOKEN") != null ||
        Environment.GetEnvironmentVariable("NPM_TOKEN") != null ||
        Environment.GetEnvironmentVariable("OPENAI_API_KEY") != null ||
        (!claude && Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") != null) ||
        ((claude || codex) && Environment.GetEnvironmentVariable("GOOGLE_API_KEY") != null)) return 16;
    if (Environment.GetEnvironmentVariable("AGENT_RALLY_CHECK_SCRATCH") == "yes")
    {
        if (!Path.GetFileName(Environment.CurrentDirectory).StartsWith("AgentRally-chat-") ||
            Directory.EnumerateFileSystemEntries(Environment.CurrentDirectory).Any()) return 15;
    }
    var prompt = codex || claude ? Console.In.ReadToEnd() : args[^1];
    bool editing = args.Contains(codex ? "workspace-write" : claude ? "acceptEdits" : "accept-edits");
    if (claude)
    {
        string Value(string key) => args[Array.IndexOf(args, key) + 1];
        if (Value("--tools") != (editing ? "Read,Glob,Grep,Edit,Write" : "Read,Glob,Grep") ||
            !args.Contains("--safe-mode") || !args.Contains("mcp__*") || !args.Contains("--disable-slash-commands") ||
            !args.Contains("--strict-mcp-config") || args.Contains("bypassPermissions") || args.Contains("--add-dir")) return 9;
        if (editing)
        {
            using var limits = JsonDocument.Parse(Value("--settings"));
            var permissions = limits.RootElement.GetProperty("permissions");
            if (!args.Contains("--restricted") || Value("--permission-prompts") != "none" ||
                !limits.RootElement.GetProperty("disableAllHooks").GetBoolean() ||
                !permissions.GetProperty("blockWritesOutsideWorkingDirectories").GetBoolean() ||
                !permissions.GetProperty("blockReadsOutsideWorkingDirectories").GetBoolean() ||
                !prompt.Contains("No shell commands")) return 9;
        }
    }
    bool reviewing = Environment.GetEnvironmentVariable("AGENT_RALLY_DEPTH") == "2";
    if ((!editing && !args.Contains(codex ? "read-only" : "plan")) ||
        (!codex && !claude && (!args.Contains("--sandbox") || !args.Contains("--no-server") ||
            args.Contains("--dangerously-skip-permissions") || prompt.Contains("Do not run shell commands") == editing)) ||
        (reviewing && (editing || !prompt.Contains("Review the current workspace") || !prompt.Contains("example.txt"))) ||
        (!reviewing && Environment.GetEnvironmentVariable("AGENT_RALLY_DEPTH") != "1") ||
        !prompt.EndsWith(task, StringComparison.Ordinal)) return 2;
    var expected = Environment.GetEnvironmentVariable("AGENT_RALLY_EXPECT_MODEL");
    if (expected != null && (!args.Contains("--model") || !args.Contains(expected))) return 3;
    var language = Environment.GetEnvironmentVariable("AGENT_RALLY_EXPECT_LANGUAGE");
    if (language != null && (!prompt.Contains(language, StringComparison.Ordinal) || args.Contains("--language"))) return 4;
    var preserve = Environment.GetEnvironmentVariable("AGENT_RALLY_EXPECT_PRESERVE");
    if (preserve != null && prompt.Contains("Keep code, commands") != (preserve == "yes")) return 5;
    var resume = Array.IndexOf(args, codex ? "resume" : claude ? "--resume" : "--conversation");
    var answer = resume < 0 ? "收到" : args[resume + 1] == id ? "resumed" : "wrong ID";
    if (editing)
    {
        if (!prompt.Contains("Workspace edit request") || !File.Exists("smoke-workspace")) return 6;
        File.AppendAllText("example.txt", "edit");
        answer = "edited";
        var mode = Environment.GetEnvironmentVariable("AGENT_RALLY_TEST_EDIT");
        if (mode == "request") answer += "\nAGENT_RALLY_REQUEST_REVIEW";
        if (mode == "fail") return 7;
        if (mode == "hold")
        {
            File.WriteAllText("busy", "");
            for (int i = 0; i < 120 && !File.Exists("release"); i++) Thread.Sleep(100);
        }
    }
    if (reviewing)
    {
        if (Environment.GetEnvironmentVariable("AGENT_RALLY_TEST_EDIT") == "fail-review") return 8;
        answer = codex ? "codex reviewed" : claude ? "claude reviewed" : "agy reviewed";
    }
    string sessionId = editing ? "767ff1a2-6af4-45b5-8acd-403966172765" : id;
    if (claude)
        Console.WriteLine(JsonSerializer.Serialize(new { type = "result", subtype = "success", is_error = false, result = answer, session_id = sessionId }));
    else if (codex)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { type = "thread.started", thread_id = sessionId }));
        Console.WriteLine(JsonSerializer.Serialize(new { type = "item.completed", item = new { type = "agent_message", text = answer } }));
    }
    else Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", conversation_id = sessionId, response = answer }));
    return 0;
}

if (args.Length != 1 || !File.Exists(args[0])) throw new ArgumentException("Pass the CLI executable path.");
var cli = Path.GetFullPath(args[0]);
var root = Directory.CreateTempSubdirectory("agentrally test ");
try
{
    string Run(bool ok, params string[] options)
    {
        var info = new ProcessStartInfo(cli)
        {
            WorkingDirectory = root.FullName,
            UseShellExecute = false,
            RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            RedirectStandardError = true
        };
        foreach (var option in options) info.ArgumentList.Add(option);
        if (options.Contains("--no-project")) info.Environment["AGENT_RALLY_CHECK_SCRATCH"] = "yes";
        info.Environment["AGENT_RALLY_HOME"] = Path.Combine(root.FullName, "history");
        info.Environment["CODEX_THREAD_ID"] = "bd83cd34-21aa-4b81-99b9-cc274710aa03";
        foreach (var key in new[] { "GITHUB_TOKEN", "NPM_TOKEN", "OPENAI_API_KEY", "ANTHROPIC_API_KEY", "GOOGLE_API_KEY" })
            info.Environment[key] = "test-only";
        info.Environment["AGENT_RALLY_CLAUDE"] = info.Environment["AGENT_RALLY_AGY"] = info.Environment["AGENT_RALLY_CODEX"] = Environment.ProcessPath!;
        if (options.Contains("--test-nested")) { info.ArgumentList.Remove("--test-nested"); info.Environment["AGENT_RALLY_DEPTH"] = "1"; }
        else info.Environment.Remove("AGENT_RALLY_DEPTH");
        using var p = Process.Start(info)!;
        if (options.Contains("-")) p.StandardInput.Write(task);
        p.StandardInput.Close();
        var output = p.StandardOutput.ReadToEndAsync();
        var errors = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(30000)) { p.Kill(true); throw new TimeoutException(); }
        if (ok != (p.ExitCode == 0)) throw new Exception($"Unexpected status {p.ExitCode}: {errors.Result}");
        return ok ? output.Result : errors.Result;
    }

    void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", "zh");
    Check(Run(true, "doctor").Contains("Smoke"), "executable overrides");
    using (var initial = JsonDocument.Parse(Run(true, "providers", "--json")))
    {
        var assistants = initial.RootElement.GetProperty("providers").EnumerateArray().ToArray();
        Check(assistants.Length == 3 && assistants.All(a => a.GetProperty("host").GetBoolean() && a.GetProperty("target").GetBoolean()),
            "three active assistants on first launch");
    }
    Check(Run(true, "language").Trim() == "zh-CN", "new profile follows interface");
    Check(Run(true, "ask", "antigravity", "--from", "codex", "--task", task, "--json", "--no-save")
        .Contains("bd83cd34-21aa-4b81-99b9-cc274710aa03"), "automatic caller identity without scanning native history");
    Check(Run(true, "ask", "codex", "--from", "antigravity", "--source-session", id, "--source-title", "Test thread",
        "--task", task, "--json", "--no-save").Contains("\"source_session_id\":\"" + id), "explicit source metadata");
    Check(Run(false, "ask", "codex", "--from", "antigravity", "--source-session", "wrong", "--task", task)
        .Contains("source-session"), "invalid source session rejected");
    Check(Run(true, "ask", "codex", "--task", task, "--no-save").Contains("AGENT_RALLY_SESSION_ID=" + id)
        && !Directory.Exists(Path.Combine(root.FullName, "history")), "no-save creates no files");
    foreach (var target in new[] { "codex", "antigravity", "claude" })
        Check(Run(true, "ask", target, "--no-project", "--task", "-", "--json", "--no-save").Contains("read-only"),
            target + " chat uses an empty temporary directory");
    foreach (var flag in new[] { "--write", "--review", "--cwd", "--resume" })
    {
        string[] extra = flag is "--cwd" or "--resume" ? [flag, id] : [flag];
        Check(Run(false, ["ask", "codex", "--task", task, "--no-project", ..extra]).Contains("--no-project"), "no-project rejects " + flag);
    }
    Check(Run(false, "ask", "codex", "--task", task, "--cwd", Path.Combine(root.FullName, "gone")).Contains("Invalid project directory"), "missing project never falls back");
    Check(Run(false, "ask", "codex", "--task", "--save").Contains("missing value"), "missing option value");
    var database = Path.Combine(root.FullName, "history", "AgentRally.db");
    foreach (var target in new[] { "codex", "antigravity" })
    {
        var start = Run(true, "ask", target, "--task", "-", "--json");
        using var doc = JsonDocument.Parse(start);
        Check(doc.RootElement.GetProperty("session_id").GetString() == id &&
            doc.RootElement.GetProperty("answer").GetString() == "收到", target + " stdin + JSON");
        Check(File.Exists(database) && doc.RootElement.GetProperty("saved").GetBoolean(), target + " saves by default");
        var saved = File.ReadAllBytes(database);
        var privateReply = Run(true, "ask", target, "--task", task, "--resume", id, "--no-save", "--save", "--json");
        Check(privateReply.Contains("resumed") && privateReply.Contains("\"saved\":false") && saved.SequenceEqual(File.ReadAllBytes(database)), target + " private resume leaves DB unchanged");
        var reply = Run(true, "ask", target, "--task", task, "--resume", id);
        Check(reply.Contains("resumed"), target + " resume");
        var sub = root.CreateSubdirectory("different folder");
        Check(Run(false, "ask", target, "--task", task, "--save", "--resume", id, "--cwd", sub.FullName)
            .Contains("original target"), target + " wrong directory");
    }
    var settings = Path.Combine(root.FullName, "history", "settings.json");
    Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", null);
    File.WriteAllText(settings, """{"Version":2,"Language":"en"}""");
    Check(Run(true, "language").Trim() == "en", "default communication language follow interface");
    File.WriteAllText(settings, """{"Version":2,"Language":"en","CommunicationLanguage":"zh-TW"}""");
    using (var language = JsonDocument.Parse(Run(true, "language", "--json")))
        Check(language.RootElement.GetProperty("language").GetString() == "zh-TW" &&
            language.RootElement.GetProperty("preserveTechnicalText").GetBoolean(), "skill language query");
    foreach (var target in new[] { "codex", "antigravity" })
    {
        Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_LANGUAGE", "Traditional Chinese");
        Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_PRESERVE", "yes");
        Check(Run(true, "ask", target, "--task", task, "--no-save").Contains(id), target + " communication language");
        Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_LANGUAGE", "Japanese");
        Check(Run(true, "ask", target, "--task", task, "--resume", id, "--language", "ja", "--no-save").Contains("resumed")
            && Run(true, "language").Trim() == "zh-TW", target + " resume language override is temporary");
    }
    File.WriteAllText(settings, """{"Version":2,"CommunicationLanguage":"auto","PreserveTechnicalText":false}""");
    Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_LANGUAGE", "language of the question");
    Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_PRESERVE", "no");
    Check(Run(true, "ask", "codex", "--task", task).Contains(id), "match question without preservation instruction");
    Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_LANGUAGE", "French");
    Check(Run(true, "ask", "antigravity", "--task", task, "--language", "fr").Contains(id), "custom language");
    Check(Run(false, "ask", "codex", "--task", task, "--language", "en\ncommand").Contains("language"), "reject malformed language");
    Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_LANGUAGE", null);
    Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_PRESERVE", null);
    var redirected = Path.Combine(root.FullName, "new storage");
    File.WriteAllText(settings, JsonSerializer.Serialize(new { Version = 2, AutoSave = false, Storage = redirected }));
    Check(Run(true, "ask", "codex", "--task", task, "--json").Contains("\"saved\":false") && !Directory.Exists(redirected), "global privacy switch");
    Check(Run(true, "ask", "codex", "--task", task, "--save", "--json").Contains("\"saved\":true") && File.Exists(Path.Combine(redirected, "AgentRally.db")), "explicit save to custom folder");
    foreach (var privateDir in new[] { redirected, Path.GetDirectoryName(settings)! })
        Check(Run(false, "ask", "codex", "--task", task, "--cwd", privateDir).Contains("Invalid project directory"), "reject AgentRally storage as project");
    File.WriteAllText(settings, JsonSerializer.Serialize(new { Version = 2, Providers = new {
        codex = new { TargetEnabled = true, HostEnabled = true, Model = "model-c" },
        antigravity = new { TargetEnabled = true, HostEnabled = true, Model = "model-a" },
        claude = new { TargetEnabled = false }
    } }));
    foreach (var (provider, model) in new[] { ("codex", "model-c"), ("antigravity", "model-a") })
    {
        Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_MODEL", model);
        Check(Run(true, "ask", provider, "--task", task).Contains(id), provider + " configured model");
        Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_MODEL", "override");
        Check(Run(true, "ask", provider, "--model", "override", "--task", task).Contains(id), provider + " per-call override");
    }
    Environment.SetEnvironmentVariable("AGENT_RALLY_EXPECT_MODEL", null);
    var project = root.CreateSubdirectory("project");
    File.WriteAllText(Path.Combine(project.FullName, "smoke-workspace"), "");
    var edited = Path.Combine(project.FullName, "example.txt");
    string Ask(bool ok, string target, params string[] flags) =>
        Run(ok, ["ask", target, "--task", task, "--cwd", project.FullName, "--json", "--from", target == "codex" ? "antigravity" : "codex", ..flags]);
    Check(Run(false, "ask", "claude", "--task", task).Contains("disabled"), "explicit two-assistant profile keeps Claude off");
    File.WriteAllText(settings, """{"Version":2,"NestedDelegation":"review-once","Providers":{"claude":{"HostEnabled":true,"TargetEnabled":true}}}""");
    string[] names = ["codex", "antigravity", "claude"];
    foreach (var from in names)
        foreach (var to in names)
            if (from != to) Check(Run(true, "ask", to, "--from", from, "--read-only", "--task", "-", "--no-save", "--json")
                .Contains("session_id"), $"{from} -> {to}");
    Check(Run(false, "ask", "claude", "--from", "claude", "--task", task).Contains("itself"), "no self-call");
    Check(Run(false, "ask", "codex", "--task", task, "--write", "--review", "--reviewer", "codex", "--cwd", project.FullName)
        .Contains("reviewer") && !File.Exists(edited), "review blocked before modifying");
    Check(Ask(false, "claude", "--write").Contains("read-only"), "Claude write rejected");
    const string files = """{"Version":2,"NestedDelegation":"review-once","Providers":{"claude":{"HostEnabled":true,"TargetEnabled":true,"AccessLimit":"file-edit"}}}""";
    File.WriteAllText(settings, files);
    Check(Run(true, "language", "--json").Contains("file-edit") && Ask(true, "claude").Contains("read-only"), "Claude file edits need per-task authorization");
    Check(Ask(false, "claude", "--write", "--resume", id).Contains("Resume"), "deny upgrading Claude session");
    foreach (var version in new[] { "2.1.313 (Claude Code)", "unknown", "2.1.358 (unrelated)" })
    {
        Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_VERSION", version);
        Check(Ask(false, "claude", "--write").Contains("2.1.314") && !File.Exists(edited), "reject unsafe version " + version);
    }
    Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_VERSION", "2.1.314 (Claude Code)");
    var fileResult = Ask(true, "claude", "--write", "--review");
    Check(fileResult.Contains("file-edit") && fileResult.Contains("codex reviewed") && fileResult.Contains("example.txt"), "Codex delegates Claude edits and reviews");
    Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_VERSION", null);
    File.Delete(edited);
    Check(Run(true, "ask", "claude", "--from", "antigravity", "--write", "--task", task, "--cwd", project.FullName, "--no-save", "--json")
        .Contains("file-edit") && File.Exists(edited), "Antigravity delegates Claude edits");
    File.Delete(edited);
    File.WriteAllText(settings, files.Insert(1, "\"DelegationPermission\":\"read-only\","));
    Check(Ask(false, "claude", "--write").Contains("disabled") && !File.Exists(edited), "global ceiling overrides Claude edits");
    File.WriteAllText(settings, files.Insert(1, "\"DelegationPermission\":\"workspace-write\","));
    Check(Ask(true, "claude", "--read-only").Contains("read-only") && !File.Exists(edited), "explicit Claude read only");
    Check(Ask(true, "claude").Contains("file-edit") && File.Exists(edited), "global edits still file only");
    File.Delete(edited);
    File.WriteAllText(settings, files);
    Check(Run(false, "ask", "codex", "--write", "--review", "--task", task).Contains("reviewer"), "no implicit reviewer");
    Check(Run(true, "ask", "claude", "--task", task, "--cwd", project.FullName, "--from", "codex", "--save").Contains(id), "save Claude session");
    Check(Run(true, "ask", "claude", "--task", task, "--cwd", project.FullName, "--from", "codex", "--resume", id).Contains("resumed"), "Claude resume");
    Check(Run(false, "ask", "claude", "--task", task, "--cwd", project.FullName, "--from", "antigravity", "--resume", id).Contains("Resume"), "reject different caller");
    Check(Run(true, "ask", "codex", "--task", task, "--from", "claude", "--write", "--review", "--cwd", project.FullName, "--no-save")
        .Contains("claude reviewed"), "independent caller review");
    Check(Run(true, "ask", "codex", "--task", task, "--from", "antigravity", "--write", "--review", "--reviewer", "claude", "--cwd", project.FullName, "--no-save")
        .Contains("claude reviewed"), "explicit third-party review");
    File.WriteAllText(settings, """{"Version":2,"Providers":{"codex":{"TargetEnabled":true,"AccessLimit":"read-only"},"antigravity":{"HostEnabled":false}}}""");
    Check(Run(false, "ask", "codex", "--task", task, "--from", "antigravity").Contains("Caller disabled"), "disabled caller rejected");
    Check(Run(false, "ask", "codex", "--task", task, "--write").Contains("read-only"), "per-target edit ceiling");
    File.Delete(edited);
    File.WriteAllText(settings, """{"Version":2}""");
    Check(Ask(true, "codex").Contains("read-only") && !File.Exists(edited), "on-request defaults to read only");
    Check(Ask(false, "codex", "--write", "--review").Contains("review-once"), "disabled review blocked before write");
    Check(Ask(false, "antigravity", "--write", "--read-only").Contains("either"), "conflicting flags blocked");
    File.WriteAllText(settings, """{"Version":2,"DelegationPermission":"read-only"}""");
    Check(Ask(false, "codex", "--write").Contains("disabled") && !File.Exists(edited), "read-only ceiling");
    File.WriteAllText(settings, """{"Version":2,"NestedDelegation":"review-once"}""");
    Check(Ask(false, "codex", "--test-nested", "--write").Contains("Nested delegation"), "direct recursion blocked");
    using var platform = JsonDocument.Parse(Run(true, "doctor", "--json"));
    bool agyWrites = platform.RootElement.GetProperty("agyPlatformAllowsEdits").GetBoolean();
    foreach (var target in new[] { "codex", "antigravity" })
    {
        if (!agyWrites && target == "antigravity")
        {
            Check(Ask(false, target, "--write").Contains("sandbox support unavailable"), "Windows without sandbox blocks Antigravity writes");
            continue;
        }
        using var change = JsonDocument.Parse(Ask(true, target, "--write", "--review"));
        var data = change.RootElement;
        Check(data.GetProperty("answer").GetString()!.Contains(target == "codex" ? "agy reviewed" : "codex reviewed") &&
            data.GetProperty("changes").EnumerateArray().Any(c => c.GetString()!.Contains("example.txt")), target + " workspace edit and opposite read-only review");
        var session = data.GetProperty("session_id").GetString()!;
        Check(Ask(false, target, "--resume", session).Contains("access mode"), "resume cannot inherit writes");
        Check(Ask(true, target, "--resume", session, "--write").Contains("edited"), "explicit write resume");
    }
    File.WriteAllText(settings, """{"Version":2,"DelegationPermission":"workspace-write","NestedDelegation":"review-once"}""");
    Check(Ask(true, "codex", "--read-only").Contains("read-only"), "explicit read-only override");
    Check(Run(true, "ask", "codex", "--no-project", "--task", task, "--json", "--no-save").Contains("read-only"), "chat overrides workspace write");
    Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_EDIT", "request");
    Check(Run(true, "ask", "codex", "--cwd", project.FullName, "--task", task, "--no-save").Contains("edited"), "no automatic review without a caller");
    var originalDb = File.ReadAllBytes(database);
    Check(Ask(true, "codex", "--no-save").Contains("agy reviewed") && originalDb.SequenceEqual(File.ReadAllBytes(database)), "worker requested single review without saving");
    Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_EDIT", "fail");
    Check(Ask(false, "codex").Contains("example.txt"), "partial edit reported on failure");
    Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_EDIT", "fail-review");
    Check(Ask(false, "codex", "--review").Contains("review failed"), "review failure kept distinct");
    Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_EDIT", "hold");
    var running = Task.Run(() => Ask(true, "codex"));
    try
    {
        Check(SpinWait.SpinUntil(() => File.Exists(Path.Combine(project.FullName, "busy")), 10000), "writer started");
        Check(Ask(false, agyWrites ? "antigravity" : "codex").Contains("Workspace busy"), "concurrent write blocked");
    }
    finally
    {
        File.WriteAllText(Path.Combine(project.FullName, "release"), "");
        running.GetAwaiter().GetResult();
    }
    return 0;
}
finally { root.Delete(true); }
