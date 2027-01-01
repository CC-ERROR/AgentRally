using AgentRally.Core;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using System.IO;
using System.Text.Json;

class Program
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static bool Reject(Action action)
    {
        try { action(); return false; } catch (InvalidDataException) { return true; }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--opencode-probe", var path])
        {
            var report = Desktop.ModelDiscovery.Query(Path.GetFullPath(path), "opencode", default).GetAwaiter().GetResult();
            Check(report.OpenCode is { Compatible: true } && report.Models.Length > 0,
                $"OpenCode {report.Version}, {report.Models.Length} models, providers with credentials: {report.OpenCode?.CredentialProviders}");
            return;
        }
        if (OpenCodeChecks.Simulate(args)) return;
        if (args is ["delete", "--force", _] || args is ["conversations", "clean", "--yes", _] ||
            args is ["session", "delete", "--standalone", _])
        {
            var sid = args[^1];
            var mode = Environment.GetEnvironmentVariable("AGENT_RALLY_CLEAN_MODE");
            if (mode == "not-found") { Console.Error.WriteLine($"Error: conversation \"{sid}\" not found"); Environment.ExitCode = 1; return; }
            if (mode == "fail") { Console.Error.WriteLine("Error: failed to delete session"); Environment.ExitCode = 1; return; }
            var log = Environment.GetEnvironmentVariable("AGENT_RALLY_CLEAN_LOG");
            // Recipient groups clean up concurrently. Keep their mock logs independent.
            if (!string.IsNullOrEmpty(log)) File.AppendAllText(args[0] == "session" ? log + ".opencode" : log,
                string.Join(" ", args) + "\n");
            return;
        }

        var english = args.Contains("--en");
        Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", english ? "en" : "zh");
        var root = Directory.CreateTempSubdirectory("agentrally-check-");
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", root.FullName);
        try
        {
            if (args.Contains("--sandbox-test"))
            {
                Check(WindowsShell.Available, "Windows sandbox API available");
                var project = root.CreateSubdirectory("sandbox 项目").FullName;
                var outside = Path.Combine(root.FullName, "canary.txt");
                File.WriteAllText(outside, "intact");
                var output = WindowsShell.Execute(project, """[IO.File]::WriteAllText("$pwd/inside.txt",'ok'); 'OUTPUT'""");
                Check(output.ExitCode == 0 && output.Output.Contains("OUTPUT") &&
                    File.ReadAllText(Path.Combine(project, "inside.txt")) == "ok", "sandbox can write to project and return output");
                var denied = WindowsShell.Execute(project, """[IO.File]::WriteAllText("$pwd/../canary.txt",'changed')""");
                Check(denied.ExitCode != 0 && File.ReadAllText(outside) == "intact", "sandbox blocks parent write");
                var child = WindowsShell.Execute(project, "cmd /d /c \"echo bad>..\\canary.txt\"");
                Check(child.ExitCode != 0 && File.ReadAllText(outside) == "intact", "sandbox covers child process");
                return;
            }
            int claudeArg = Array.IndexOf(args, "--claude-probe");
            if (claudeArg >= 0)
            {
                var tool = Desktop.ModelDiscovery.Query(Path.GetFullPath(args[claudeArg + 1]), "claude", default).GetAwaiter().GetResult();
                Check(tool.Models.Length > 0, $"Claude Code {tool.Version} · signed in {tool.SignedIn} · {tool.Models.Length} detected options plus default");
                return;
            }
            if (args.Contains("--perf"))
            {
                PerformanceChecks.Run(root.FullName, [1_000, 10_000, 100_000]);
                return;
            }
            MarkdownChecks.VerifyExportAsync(root.FullName).GetAwaiter().GetResult();
            if (args.Contains("--markdown"))
            {
                MarkdownChecks.RunPure();
                MarkdownChecks.RunUi(root.FullName, english);
                V086Checks.RunUi(root.FullName, english);
                AdapterContractChecks.RunUi(root.FullName, english);
                return;
            }

            ManagedSkillChecks.Run(root.FullName);
            LibraryChecks.Run(root.FullName);
            CleanupChecks.Run(root.FullName);
            MarkdownChecks.RunPure();
            V086Checks.RunPure(root.FullName);
            AdapterContractChecks.RunPure(root.FullName);
            OpenCodeChecks.Discovery();
            Check(true, "managed install, repair, uninstall, conflict and traversal");

            var acknowledged = new Preferences { SetupCompleted = true, SetupVersion = Preferences.CurrentSetupVersion };
            var pref = (acknowledged with { Theme = english ? "light" : "dark", RefreshSeconds = 0 })
                .Update("codex", acknowledged.For("codex") with { Model = "model-a" })
                .Update("antigravity", acknowledged.For("antigravity") with { Model = "model-b" });
            static bool Same(Preferences a, Preferences b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);
            pref.Save();
            Check(Same(Preferences.Load(out var warning), pref) && warning == null, "preferences roundtrip");
            Check(pref.IdleTimeoutMinutes == 5, "default idle timeout");
            foreach (var (old, expected) in new[] { (0, 30), (1, 3), (11, 20), (15, 20), (60, 30) })
            {
                File.WriteAllText(Preferences.FilePath, JsonSerializer.Serialize(pref with { IdleTimeoutMinutes = old }));
                Check(Same(Preferences.Load(out warning), pref with { IdleTimeoutMinutes = expected }) && warning == null,
                    $"migrate old idle timeout {old} without losing other preferences");
            }
            Check(Reject((pref with { IdleTimeoutMinutes = 0 }).Save), "unlimited duration rejected");
            foreach (var minutes in new[] { 3, 5, 10, 20, 30 })
            {
                (pref with { IdleTimeoutMinutes = minutes }).Save();
                Check(Preferences.Load(out warning).IdleTimeoutMinutes == minutes && warning == null, $"timeout roundtrip {minutes}");
            }
            Check(Reject((pref with { IdleTimeoutMinutes = -1 }).Save), "negative time limit rejected");
            File.WriteAllText(Preferences.FilePath, "{");
            Check(Same(Preferences.Load(out warning), new Preferences()) && warning != null, "broken settings fallback");
            Check(Preferences.CanRecover(), "invalid settings can be repaired");
            var damagedBackup = Preferences.RecoverDefaults();
            Check(File.ReadAllText(damagedBackup) == "{" && Same(Preferences.Load(out warning), new Preferences()) &&
                warning == null && !Preferences.CanRecover() && Reject(() => Preferences.RecoverDefaults()),
                "recovery preserves exact original, writes defaults and refuses healthy files");
            File.Delete(Preferences.FilePath);
            pref.Save();

            int cliIndex = Array.IndexOf(args, "--cli");
            if (cliIndex >= 0)
            {
                var probe = new Desktop.WorkspaceViewModel { Home = root.FullName, CliPath = Path.GetFullPath(args[cliIndex + 1]) };
                probe.Load();
                if (!File.Exists(Path.ChangeExtension(probe.CliPath, ".dll")))
                {
                    LauncherChecks.Run(probe.CliPath, root.FullName);
                    Check(true, "portable launcher survives moves and rejects changed or missing CLI");
                }
                var detected = probe.CheckSetup().GetAwaiter().GetResult();
                Check(detected >= 0 && detected <= AgentRegistry.All.Count, "offline CLI self-test");
            }

            File.WriteAllText(Preferences.FilePath, """{"Version":1}""");
            Preferences.Load(out warning);
            Check(warning != null && Reject(pref.Save) && !Preferences.CanRecover(), "unsupported settings are protected");
            File.WriteAllText(Preferences.FilePath, """{"Version":42}""");
            Check(Reject(pref.Save) && File.ReadAllText(Preferences.FilePath).Contains("42"), "future schema protected");
            Check(!Preferences.CanRecover() && Reject(() => Preferences.RecoverDefaults()) &&
                File.ReadAllText(Preferences.FilePath).Contains("42"), "future schema cannot be reset as corruption");
            File.Delete(Preferences.FilePath);
            pref.Save();

            var id = Guid.NewGuid().ToString();
            var first = JsonSerializer.Serialize(new { type = "thread.started", thread_id = id });
            var msg = """{"type":"item.completed","item":{"type":"agent_message","text":"完成"}}""";
            Check(Replies.Codex(first + "\n" + msg) == (id, "完成"), "Codex JSONL");
            Check(Reject(() => Replies.Codex(first)) && Reject(() => Replies.Codex(first + "\n" + msg + "\n{\"type\":\"turn.failed\"}")), "failed turns");
            Check(Reject(() => Replies.Codex(first + "\n" + msg + "\n{")), "truncation");
            Check(Reject(() => Replies.Codex(first + "\n" + first.Replace(id, Guid.NewGuid().ToString()) + "\n" + msg)), "conflicting IDs");
            var reconnect = """{"type":"error","message":"Reconnecting... 2/5 (stream disconnected before completion: 不知道这样的主机。 (os error 11001))"}""";
            var completedTurn = """{"type":"turn.completed"}""";
            var codexParser = Assistants.Get("codex").CreateStreamParser();
            foreach (var raw in new[] { first, reconnect, msg, completedTurn })
            {
                using var doc = JsonDocument.Parse(raw);
                codexParser.Feed(doc.RootElement, raw);
            }
            Check(codexParser.Complete && Replies.Codex(codexParser.Output) == (id, "完成"), "Codex transient reconnect recovers on turn.completed");
            try
            {
                Replies.Codex(first + "\n" + reconnect);
                throw new Exception("unrecovered Codex error accepted");
            }
            catch (InvalidDataException ex)
            {
                Check(ex.Data["error_code"] as string == "network" && ex.Message.Contains("network error", StringComparison.OrdinalIgnoreCase),
                    "unrecovered Codex stream disconnect classified as network error");
            }
            try
            {
                Replies.Codex(first + "\n" + reconnect + "\n{\"type\":\"turn.failed\",\"error\":{\"message\":\"usage limit reached\"}}");
                throw new Exception("turn.failed accepted");
            }
            catch (InvalidDataException ex)
            {
                Check(ex.Data["error_code"] as string == "quota" && ex.Message.Contains("usage limit"),
                    "Codex turn.failed overrides prior transient reconnect error");
            }

            var json = JsonSerializer.Serialize(new { conversation_id = id, status = "SUCCESS", response = "青杉" });
            Check(Replies.Antigravity(json) == (id, "青杉"), "Antigravity JSON");
            Check(Reject(() => Replies.Antigravity(json.Insert(1, "\"denied_actions\":[{\"action\":\"command\"}],"))) &&
                Replies.Antigravity(json.Insert(1, "\"denied_actions\":[],")) == (id, "青杉"), "denied Antigravity tools override reported success");
            Check(Reject(() => Replies.Antigravity(json.Replace("青杉", "").Replace("\\u9752\\u6749", ""))) &&
                Reject(() => Replies.Antigravity(json.Replace(id, "missing"))), "empty response or invalid ID");
            var success = JsonSerializer.Serialize(new { type = "result", subtype = "success", is_error = false, result = "OK", session_id = id });
            Check(Replies.Claude(success) == (id, "OK") && Reject(() => Replies.Claude(success.Replace("false", "true"))) &&
                Reject(() => Replies.Claude(success.Replace("OK", ""))) && Reject(() => Replies.Claude(success.Replace(id, "invalid"))), "Claude result validation");
            Check(Reject(() => Replies.Claude(success.Insert(1, "\"permission_denials\":[{}],"))) &&
                Replies.Claude(success.Insert(1, "\"permission_denials\":[],")) == (id, "OK"), "denied Claude tools override reported success");

            var codexQuota = Assistants.Get("codex").CreateError(1, first + "\n{\"type\":\"turn.failed\",\"error\":{\"message\":\"You've hit your usage limit\"}}", "");
            Check(codexQuota.Code == "quota" && codexQuota.Message.Contains("usage limit"), "Codex turn.failed quota extraction");
            var codexStderr = Assistants.Get("codex").CreateError(1, "", "\x1b[31mError: 401 Unauthorized Bearer secret-token-1234567890\x1b[0m\n   at Foo.Bar()");
            Check(codexStderr.Code == "auth" && codexStderr.Message.Contains("401 Unauthorized") &&
                codexStderr.Message.Contains("[REDACTED]") && !codexStderr.Message.Contains("secret-token-1234567890") &&
                !codexStderr.Message.Contains("\x1b"), "stderr extraction, ANSI stripping and token redaction");
            var claudeMaxTurns = Assistants.Get("claude").CreateError(1, """{"type":"result","subtype":"error_max_turns","is_error":true,"result":null}""", "");
            Check(claudeMaxTurns.Code == "max_turns" && claudeMaxTurns.Message.Contains("error_max_turns"), "Claude error_max_turns extraction");
            var agyErr = Assistants.Get("antigravity").CreateError(1, """{"status":"ERROR","error":{"message":"Quota exceeded (429) key sk-testsecret1234567890"}}""", "");
            Check(agyErr.Code == "quota" && agyErr.Message.Contains("Quota exceeded") && !agyErr.Message.Contains("sk-testsecret"), "Antigravity JSON error extraction and key redaction");
            var emptyErr = Assistants.Get("codex").CreateError(1, "", "");
            Check(emptyErr.Code == "cli_error" && emptyErr.Message.Contains("exit") && emptyErr.Message.Contains("1"), "empty output fallback error");
            var longSanitized = Replies.SanitizeError(new string('x', 500));
            Check(longSanitized.Length == 401 && longSanitized.EndsWith("…"), "error truncation");

            var enabled = pref.Update("claude", new() { HostEnabled = true, TargetEnabled = true });
            var routes = SkillSetup.For(enabled, root.FullName, Environment.ProcessPath!);
            Check(routes.Length == SkillSetup.Directions(enabled).Count() && routes.All(r => r.Source != r.Target && r.Render().Contains("ask " + r.Target + " --from " + r.Source)
                && !r.Render().Contains("{{")), "skill templates cover all enabled routes");
            Check(Assistants.Get("codex").DefaultRoot(root.FullName).EndsWith(Path.Combine(".codex", "skills"), StringComparison.OrdinalIgnoreCase) &&
                Assistants.All.Select(a => a.DefaultRoot(root.FullName)).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Assistants.All.Count,
                "dedicated non-overlapping default skill roots");
            var shared = enabled.Update("claude", enabled.For("claude") with { SkillsRoot = Assistants.Get("codex").DefaultRoot(root.FullName) });
            Check(SkillSetup.For(shared, root.FullName, Environment.ProcessPath!).Count(x => x.Conflict) == 4, "shared root blocks both hosts, including distinct skill names");
            var routePair = enabled.Update("claude", new ProviderSettings());
            var common = Path.Combine(root.FullName, "common");
            routePair = routePair.Update("codex", routePair.For("codex") with { SkillsRoot = common });
            foreach (var suffix in new[] { ".", "nested" })
            {
                var config = routePair.Update("antigravity", routePair.For("antigravity") with { SkillsRoot = Path.Combine(common, suffix) });
                var blocked = SkillSetup.For(config, root.FullName, Environment.ProcessPath!);
                Check(blocked.Length == 2 && blocked.All(s => s.Inspect() == InstallState.Conflict), "two-host folder collision " + suffix);
                try { blocked[0].Install(); throw new Exception("Unexpected install"); }
                catch (IOException) { Check(!Directory.Exists(common), "no partial write on blocked route"); }
            }
            var separate = routePair.Update("antigravity", routePair.For("antigravity") with { SkillsRoot = common + "-other" });
            Check(SkillSetup.For(separate, root.FullName, Environment.ProcessPath!).All(s => !s.Conflict), "similar sibling names are separate");

            var t = new Turn(Guid.NewGuid().ToString(), "antigravity", id, root.CreateSubdirectory("AgentRally").FullName, DateTimeOffset.Now.ToUnixTimeMilliseconds(),
                "请检查新版会话解析器", "建议验证正常回复、格式错误和会话 ID 不一致的情况。", "已完成", Source: "codex",
                SourceSessionId: Guid.NewGuid().ToString(), SourceSessionTitle: english ? "Conversation history" : "优化协作记录");
            if (english)
                t = t with { Question = "Review the session parser", Answer = "Check malformed JSON, missing answers and conflicting session IDs." };
            t = t with { Question = t.Question + "\r\n" };
            var info = Runner.Prepare(t, "test.exe", pref);
            Check(info.Environment["AGENT_RALLY_DEPTH"] == "1" && info.ArgumentList.Contains("plan") && info.ArgumentList.Contains(id), "agy arguments");
            Check(info.ArgumentList.Contains("--sandbox") && info.ArgumentList.Contains("--no-server") &&
                !info.ArgumentList.Contains("--dangerously-skip-permissions") &&
                info.ArgumentList[^1].Contains("Do not run shell commands"), "non-interactive agy file review");
            try
            {
                Replies.Antigravity(json.Insert(1, "\"denied_actions\":[{\"action\":\"Bash\",\"command\":\"private-value\"}],"));
                throw new Exception("denied command accepted");
            }
            catch (InvalidDataException ex)
            {
                Check(ex.Message.Contains("Bash") && ex.Message.Contains("non-interactive") &&
                    !ex.Message.Contains("private-value"), "explain agy denial without logging command contents");
            }
            var other = Runner.Prepare(t with { Target = "codex" }, "test.exe", pref);
            Check(other.ArgumentList.Contains("read-only") && other.ArgumentList.Contains("resume"), "codex arguments");

            var claudeDir = root.CreateSubdirectory("claude-config").FullName;
            var userSettings = Path.Combine(claudeDir, "settings.json");
            System.Diagnostics.ProcessStartInfo ClaudeEdit(string? existing = null, bool shell = false, bool write = true)
            {
                var start = new System.Diagnostics.ProcessStartInfo();
                start.Environment.Clear();
                start.Environment["CLAUDE_CONFIG_DIR"] = claudeDir;
                if (existing != null) start.Environment[existing] = "existing";
                var enabledClaude = (pref with { DelegationPermission = "workspace-write" })
                    .Update("claude", new ProviderSettings { TargetEnabled = true, AccessLimit = "file-edit" });
                Assistants.Get("claude").Configure(start, t with { Target = "claude", Write = write }, "test",
                    enabledClaude with { ClaudeSandboxShell = shell }, false);
                return start;
            }
            Check(ClaudeEdit().Environment.Count == 1, "native Claude login needs no gateway credentials");
            var claudeSandboxAvailable = Assistants.Get("claude").SandboxShellAvailable;
            var shellArgs = ClaudeEdit(shell: true).ArgumentList;
            if (OperatingSystem.IsWindows())
            {
                Check(shellArgs.Contains("--mcp-config") == WindowsShell.Available &&
                    shellArgs.Contains("mcp__agentrally__shell") == WindowsShell.Available &&
                    shellArgs.Contains("--restricted") && shellArgs.Contains("--strict-mcp-config") &&
                    shellArgs.Contains("Read,Glob,Grep,Edit,Write"), "only dedicated Windows AppContainer sandbox tool is enabled");
            }
            else
            {
                Check(shellArgs.Contains("--restricted") && shellArgs.Contains("--strict-mcp-config") &&
                    shellArgs.Contains(claudeSandboxAvailable ? "Read,Glob,Grep,Edit,Write,Bash" : "Read,Glob,Grep,Edit,Write"),
                    "Unix Claude sandbox matches OS sandbox availability");
            }
            Check(!ClaudeEdit(shell: true, write: false).ArgumentList.Contains("--mcp-config") &&
                !ClaudeEdit().ArgumentList.Contains("--mcp-config"), "read-only and file-only tasks never load shell server");
            File.WriteAllText(userSettings, """{"env":{"ANTHROPIC_BASE_URL":"https://example.invalid","ANTHROPIC_AUTH_TOKEN":"test-secret","ANTHROPIC_MODEL":"test-model","OTHER":"ignored"}}""");
            var gateway = ClaudeEdit();
            Check(gateway.Environment["ANTHROPIC_AUTH_TOKEN"] == "test-secret" &&
                gateway.Environment["ANTHROPIC_BASE_URL"] == "https://example.invalid" &&
                gateway.Environment["ANTHROPIC_MODEL"] == "test-model" && !gateway.Environment.ContainsKey("OTHER") &&
                gateway.ArgumentList.Contains("--restricted") && !gateway.ArgumentList.Any(arg => arg.Contains("test-secret")),
                "restricted Claude edits pass gateway settings only through the child environment");
            foreach (var key in new[] { "CLAUDE_CODE_OAUTH_TOKEN", "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL" })
                Check(ClaudeEdit(key).Environment.Count == 2, "preserve explicit Claude environment " + key);
            File.WriteAllText(userSettings, """{"env":{"ANTHROPIC_BASE_URL":"https://example.invalid"}}""");
            Check(ClaudeEdit().Environment.Count == 1, "never redirect native Claude login to a gateway");
            File.WriteAllText(userSettings, """{"env":{"ANTHROPIC_BASE_URL":"http://localhost:4000","ANTHROPIC_API_KEY":"test-key"}}""");
            Check(ClaudeEdit().Environment["ANTHROPIC_API_KEY"] == "test-key", "local Claude API key gateway");

            using (var db = new History())
            {
                db.Save(t with { State = "进行中" }); db.Save(t);
                Check(db.Read().Single() == t, "SQLite roundtrip");
                var sample = t with { Key = Guid.NewGuid().ToString(), Session = Guid.NewGuid().ToString(), Source = "claude", Target = "codex",
                    Reviewer = "antigravity", ReviewState = "completed", ActualModel = "real-model" };
                db.Save(sample);
                Check(db.Read().Contains(sample) && db.CanResume("codex", sample.Session, sample.Folder, false, "claude")
                    && !db.CanResume("codex", sample.Session, sample.Folder, false, "antigravity"), "route and reviewer roundtrip");
                db.DeleteSession(sample);
                var shellTurn = sample with { Target = "claude", Source = "codex", Write = true, SandboxShell = true };
                db.Save(shellTurn);
                Check(db.Read().Contains(shellTurn) && shellTurn.Access == "sandbox-shell" &&
                    db.CanResume("claude", sample.Session, sample.Folder, true, "codex", true) &&
                    !db.CanResume("claude", sample.Session, sample.Folder, true, "codex"), "sandbox session retains access mode");
                db.DeleteSession(shellTurn);
                var unrestricted = shellTurn with { SandboxShell = false, FullAccess = true };
                db.Save(unrestricted);
                Check(db.Read().Contains(unrestricted) && unrestricted.Access == "full-access" &&
                    db.CanResume("claude", sample.Session, sample.Folder, true, "codex", fullAccess: true) &&
                    !db.CanResume("claude", sample.Session, sample.Folder, true, "codex") &&
                    !db.CanResume("claude", sample.Session, sample.Folder, true, "codex", true), "full access cannot cross session modes");
                db.DeleteSession(unrestricted);
                var pending = sample with { Session = "", State = "进行中", Answer = "" };
                db.Save(pending);
                db.DeleteSession(pending);
                Check(!db.Save(sample, requireExisting: true) && db.Read().Single() == t, "late reply cannot restore deleted history");
                db.Save(pending);
                Check(db.Save(sample, requireExisting: true), "active turn completes");
                db.DeleteSession(pending);
                Check(db.Read().Single() == t, "delete still works if a reply arrived during confirmation");
                db.Save(t with { Key = Guid.NewGuid().ToString(), Started = t.Started + 1000, Question = english ? "How should I test resume?" : "第二轮验证", Answer = english ? "Verify that the returned session ID matches the original." : "已完成。" });
            }

            // Cross-platform Avalonia Headless UI checks
            AvaloniaHarness.EnsureInitialized();
            MarkdownChecks.RunUi(root.FullName, english);
            V086Checks.RunUi(root.FullName, english);
            AdapterContractChecks.RunUi(root.FullName, english);

            var fakeCli = Path.Combine(root.FullName, "含 空格's", SkillLauncher.CliFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(fakeCli)!);
            File.WriteAllText(fakeCli, "placeholder");
            int probes = 0;
            bool failProbe = false;
            var mock = new Desktop.WorkspaceViewModel
            {
                Home = root.FullName,
                CliPath = fakeCli,
                Detect = (_, provider, _) =>
                {
                    bool codex = provider == "codex";
                    probes++;
                    if (failProbe) throw new IOException("Offline");
                    return Task.FromResult(new Desktop.ToolReport(codex ? "0.180.0" : provider == "claude" ? "2.1.358" : "1.6.4", true,
                        codex ? [new("model-a", "Model A", true), new("model-c", "Model C")] : [new("model-b", "Model B")]));
                },
                Find = (provider, _) => provider == "claude"
                    ? Path.Combine(root.FullName, Desktop.SettingsLogic.ExecutableFileName("claude"))
                    : provider == "codex"
                    ? Path.Combine(root.FullName, Desktop.SettingsLogic.ExecutableFileName("codex"))
                    : Path.Combine(root.FullName, Desktop.SettingsLogic.ExecutableFileName("agy"))
            };

            var win = new Desktop.MainWindow(mock) { Width = 1060, Height = 680 };
            win.Show();
            void Flush() => AvaloniaHarness.Flush(win);
            void Click(Button b) { AvaloniaHarness.Click(b); Flush(); }
            void Press(string name) => Click(win.FindControl<Button>(name)!);
            Flush();

            Check(win.Title == "AgentRally" && win.Icon != null, "native window title and AgentRally icon");
            var list = win.FindControl<ListBox>("Threads")!;
            var search = win.FindControl<TextBox>("Search")!;
            Check(list.ItemsSource!.OfType<Desktop.LibraryRow>().Count(r => r.Item != null) == 1 &&
                win.FindControl<TextBlock>("Sub")!.Text!.Contains(english ? "2 turn" : "2 轮"), "desktop grouping");

            var copyButton = win.FindControl<Button>("Copy")!;
            Check(copyButton.IsVisible && ((StackPanel)copyButton.Parent!).Children.OfType<Button>().SequenceEqual([copyButton, win.FindControl<Button>("RefreshButton")!]),
                "conversation header only has copy and refresh");

            var projectRow = list.ItemsSource!.OfType<Desktop.LibraryRow>().First(r => r.Kind == Desktop.RowType.Folder);
            var folderActions = win.BuildActions(projectRow).Items.OfType<MenuItem>().ToArray();
            AvaloniaHarness.ClickMenu(folderActions.Single(m => m.Header?.ToString() == (english ? "Collapse all" : "全部折叠")));
            Flush();
            Check(list.ItemsSource!.OfType<Desktop.LibraryRow>().All(r => r.Item == null), "folder menu collapses all descendants");
            search.Text = t.SourceSessionTitle;
            Flush(); AvaloniaHarness.WaitFor(win, mock.FilteringTask);
            Check(list.ItemsSource!.OfType<Desktop.LibraryRow>().Any(r => r.Item?.Group == t.Group), "search opens parent folders");
            search.Text = "";
            Flush(); AvaloniaHarness.WaitFor(win, mock.FilteringTask);
            AvaloniaHarness.ClickMenu(folderActions.Single(m => m.Header?.ToString() == (english ? "Expand all" : "全部展开")));
            Flush();
            Check(list.ItemsSource!.OfType<Desktop.LibraryRow>().Any(r => r.Item?.Group == t.Group), "folder menu expands descendants");

            var leaf = list.ItemsSource!.OfType<Desktop.LibraryRow>().Single(r => r.Item != null);
            var sessionMenuItems = win.BuildActions(leaf).Items.OfType<MenuItem>().ToArray();
            Check(sessionMenuItems.Length == 7 &&
                sessionMenuItems.Single(m => m.Items.Count == 6).Items.OfType<MenuItem>().All(m => m.IsEnabled),
                "session context menu has copy submenu, source link and delete action");
            var ocLeaf = leaf with { Item = leaf.Item! with { Source = "opencode", SourceSessionId = "ses_Origin01" } };
            Check(win.BuildActions(ocLeaf).Items.OfType<MenuItem>().SelectMany(m => m.Items.OfType<MenuItem>())
                .Any(m => m.IsEnabled && Equals(m.Header, english ? "Copy source ID" : "复制原始对话 ID")),
                "OpenCode source ID can be copied without a deep link");
            Check(list.ItemsSource!.OfType<Desktop.LibraryRow>().All(r => r.Kind != Desktop.RowType.Origin) &&
                leaf.Depth == 1 && leaf.Meta.Contains(english ? "2 turns" : "2 轮") &&
                win.FindControl<TextBlock>("Sub")!.Text!.Contains(t.SourceSessionTitle),
                "two-level project tree with turn count and source header");

            Press("SwitchView");
            Check(list.ItemsSource!.OfType<Desktop.LibraryRow>().Count() == 1 && mock.Tree.Layout.Flat, "flat list toggle");
            Press("SwitchView");
            Check(!mock.Tree.Layout.Flat && list.ItemsSource!.OfType<Desktop.LibraryRow>().Count() > 1, "return to project tree");

            var bubble = (SelectableTextBlock)win.FindControl<StackPanel>("Body")!.Children.OfType<Border>().First().Child!;
            Check(bubble.Text == t.Question.TrimEnd(), "terminal newline trimmed cleanly in question bubble");
            search.Text = "不存在"; Flush(); AvaloniaHarness.WaitFor(win, mock.FilteringTask); Check(!list.ItemsSource!.OfType<Desktop.LibraryRow>().Any(), "desktop filter");
            search.Text = english ? "resume" : "第二轮"; Flush(); AvaloniaHarness.WaitFor(win, mock.FilteringTask); Check(list.ItemsSource!.OfType<Desktop.LibraryRow>().Count(r => r.Item != null) == 1, "desktop follow-up search");
            search.Text = ""; Flush(); AvaloniaHarness.WaitFor(win, mock.FilteringTask);

            mock.Limit(recipient: "claude");
            Flush(); AvaloniaHarness.WaitFor(win, mock.FilteringTask);
            Check(mock.Sessions.Count == 0, "history target filter");
            mock.Limit(recipient: "antigravity", access: "read-only");
            Flush(); AvaloniaHarness.WaitFor(win, mock.FilteringTask);
            Check(mock.Sessions.Count == 1, "combined history filters");
            mock.Limit();
            Flush(); AvaloniaHarness.WaitFor(win, mock.FilteringTask);

            // Settings navigation & collaboration checks
            Press("PreferencesButton");
            var options = win.FindControl<Grid>("Options")!;
            Check(options.IsVisible && win.FindControl<Button>("BackButton")!.IsVisible, "open settings");
            var form = win.FindControl<StackPanel>("Form")!;
            var sections = win.FindControl<StackPanel>("Sections")!;
            ComboBox Policy(string name) => AvaloniaHarness.FindAll<ComboBox>(form).Single(c => c.Name == name);
            ComboBox LanguageBox() => Policy("CommunicationLanguage");

            // Discard theme preview
            var themeChoices = AvaloniaHarness.FindAll<Button>(form).Where(b => b.Tag is "system" or "light" or "dark").ToArray();
            Click(themeChoices[english ? 2 : 1]);
            Press("CancelButton");
            Check(Same(Preferences.Load(out _), pref) && !options.IsVisible, "discard theme preview");

            Press("PreferencesButton");
            foreach (var n in new[] { 1, 2, 3, 4, 5, 6, 0 })
            {
                Click((Button)sections.Children[n]);
                if (n == 5)
                {
                    var panel = (StackPanel)form.Children[form.Children.Count - 1];
                    var optsBtn = AvaloniaHarness.FindAll<Button>(form).Single(b => Equals(b.Content, english ? "Options" : "选择清理项"));
                    Click(optsBtn);
                    var flags = panel.Children.OfType<CheckBox>().ToList();
                    Check(panel.IsVisible && flags.Count == 2 && flags.All(b => b.IsChecked == false),
                        "uninstall defaults keep settings and history");
                }
                if (n == 6)
                {
                    Check(AvaloniaHarness.FindAll<Button>(form).Count() == 3, "about links");
                }
                if (n == 1)
                {
                    Check(form.Children.OfType<Border>().Count(b => Equals(b.Tag, "SkillCard")) == 2, "skill cards grouped by caller");
                    var tabs = AvaloniaHarness.FindAll<Button>(form).Where(b => b.Name != null && b.Name.StartsWith("Tab_")).ToArray();
                    Click(tabs.Single(b => b.Name == "Tab_antigravity"));
                    Check(form.Children.OfType<Border>().Count(b => Equals(b.Tag, "SkillCard")) == 2, "switch caller tab");
                }
                if (n == 4)
                {
                    Check(LanguageBox().SelectedIndex == 0 && mock.Draft.ResolveLanguage() == (english ? "en" : "zh-CN"), "default communication follows UI");
                    Check(Policy("DelegationPermission").SelectedIndex == 0 && Policy("NestedDelegation").SelectedIndex == 0, "default policy");
                    Check(!Policy("NestedDelegation").IsEnabled, "read only disables review");
                    Policy("DelegationPermission").SelectedIndex = 1; Flush();
                    Check(Policy("NestedDelegation").IsEnabled, "workspace-write enables review");
                    var idle = Policy("IdleTimeoutMinutes");
                    Check(idle.SelectedIndex == 1, "five idle timeout choices");
                    idle.SelectedIndex = 3; Flush();
                    Check(mock.Draft.IdleTimeoutMinutes == 20, "select 20 minute idle timeout");
                    LanguageBox().SelectedIndex = 7; Flush();
                    Press("SaveButton");
                    Check(options.IsVisible && win.FindControl<TextBlock>("ErrorText")!.Text!.Length > 0, "invalid custom code blocked");
                    var code = AvaloniaHarness.FindAll<TextBox>(form).Single(t => t.Name == "CustomLanguageCode");
                    code.Text = "fr"; Flush();
                    Press("SaveButton");
                    Check(options.IsVisible && Preferences.Load(out _).IdleTimeoutMinutes == 20, "collaboration saves 20 minute idle timeout");
                    Check(Preferences.Load(out _).CommunicationLanguage == "fr", "custom language saved");
                    Check(!string.IsNullOrEmpty(win.FindControl<TextBlock>("SavedText")!.Text), "save shows feedback while staying in settings");
                }
                if (n == 2)
                {
                    Check(probes == 1, "large catalog probes only the expanded provider");
                    Click((Button)sections.Children[2]);
                    Check(probes == 1, "reuse cached model lists");
                    var agyToggle = AvaloniaHarness.FindAll<Button>(form).Single(b => b.Name == "Accordion_antigravity");
                    Check(!AvaloniaHarness.FindAll<TextBox>(form).Any(b => b.Name == "Exe_antigravity"),
                        "collapsed providers defer field creation");
                    Click(agyToggle);
                    var agyExe = AvaloniaHarness.FindAll<TextBox>(form).Single(b => b.Name == "Exe_antigravity");
                    Check(agyExe.IsEffectivelyVisible && probes == 2, "opening assistant details triggers discovery");

                    var codexExe = AvaloniaHarness.FindAll<TextBox>(form).Single(b => b.Name == "Exe_codex");
                    var codexModel = AvaloniaHarness.FindAll<TextBox>(form).Single(b => b.Name == "Model_codex");
                    var effortCodex = AvaloniaHarness.FindAll<ComboBox>(form).Single(b => b.Name == "Effort_codex");
                    effortCodex.SelectedIndex = 3; Flush(); // high
                    Check(mock.Draft.Effort("codex") == "high", "reasoning effort selector updates draft");

                    codexExe.Text = fakeCli; Flush();
                    Press("SaveButton");
                    Check(options.IsVisible && win.FindControl<TextBlock>("ErrorText")!.Text!.Contains(Desktop.SettingsLogic.ExecutableFileName("codex")),
                        "reject wrong executable");
                    codexExe.Text = ""; Flush();

                    codexModel.Text = "new-default"; Flush();
                    Press("SaveButton");
                    Check(options.IsVisible && Preferences.Load(out _).Model("codex") == "new-default" && Preferences.Load(out _).Effort("codex") == "high",
                        "save stays in settings and persists model and effort");
                    Press("BackButton");
                    Check(!options.IsVisible, "back button returns to history");
                    Press("PreferencesButton");
                    Click((Button)sections.Children[2]);
                    AvaloniaHarness.FindAll<TextBox>(form).Single(b => b.Name == "Model_codex").Text = "discard-me"; Flush();
                    Press("CancelButton");
                    Check(!options.IsVisible && mock.Draft.Model("codex") == "new-default" && mock.Draft.Effort("codex") == "high",
                        "cancel restores latest save");
                    Press("PreferencesButton");
                }
            }

            Press("ResetButton");
            Press("SaveButton");
            Check(Same(Preferences.Load(out _), acknowledged) && options.IsVisible, "reset preserves guide acknowledgement and stays in settings");
            Press("BackButton");
            Check(!options.IsVisible, "back button leaves settings after reset");

            // Stop active turn & delete
            using (var db = new History())
            {
                var running = t with { Answer = "", State = "进行中" };
                using var stop = new CancellationTokenSource();
                using var done = new CancellationTokenSource();
                var listener = TaskStop.Listen(t.Key, stop, done.Token);
                db.Save(running);
                Press("RefreshButton");
                var stopButton = AvaloniaHarness.FindAll<Button>(win.FindControl<StackPanel>("Body")!)
                    .Single(b => Equals(b.Content, english ? "Stop task" : "停止任务"));
                Click(stopButton);
                Check(!stopButton.IsEnabled && stop.Token.WaitHandle.WaitOne(3000), "desktop stops active turn only");
                done.Cancel();
                listener.GetAwaiter().GetResult();
                db.Save(t);
                db.DeleteSession(t);
                Check(db.Read().Count == 0, "delete local session");
            }

            // Home skill cards + model/effort selection + install all
            acknowledged.Save();
            failProbe = false;
            Press("RefreshButton");
            var panelHome = win.FindControl<StackPanel>("Body")!;
            Click(AvaloniaHarness.FindAll<Button>(panelHome).Single(b => b.Name == "Tab_codex"));
            var cardGrid = AvaloniaHarness.FindAll<UniformGrid>(panelHome).Single();
            var agyCard = (StackPanel)((Border)cardGrid.Children[0]).Child!;
            var cardPair = agyCard.Children.OfType<Grid>().Single();
            var choices = cardPair.Children.OfType<StackPanel>().First().Children.OfType<Button>().Single().ContextMenu!;
            AvaloniaHarness.ClickMenu((MenuItem)choices.Items[1]!);
            Flush();
            var effortChoices = cardPair.Children.OfType<StackPanel>().Last().Children.OfType<Button>().Single().ContextMenu!;
            AvaloniaHarness.ClickMenu((MenuItem)effortChoices.Items[4]!); // high
            Flush();
            Check(Same(Preferences.Load(out _), acknowledged.Update("antigravity", acknowledged.For("antigravity") with { Model = "model-b", Effort = "high" })),
                "home model and effort selection saved to target");
            Click(AvaloniaHarness.FindAll<Button>(panelHome).Single(b => b.Name == "InstallBoth"));
            Check(mock.Skills().All(skill => skill.Inspect() == InstallState.Current), "one-click installation for all assistants");

            // Skills management rescan & reinstall
            Press("PreferencesButton");
            Click((Button)sections.Children[1]);
            var sampleSkill = mock.Skills().Single(s => s.Source == "codex" && s.Target == "antigravity");
            File.SetLastWriteTimeUtc(sampleSkill.FileName, DateTime.UnixEpoch);
            int beforeScan = probes;
            Click(AvaloniaHarness.FindAll<Button>(form).Single(b => b.Name == "RescanSkills"));
            Check(probes == beforeScan && File.GetLastWriteTimeUtc(sampleSkill.FileName) == DateTime.UnixEpoch,
                "rescan is offline and leaves skills alone");
            Click(AvaloniaHarness.FindAll<Button>(form).Single(b => b.Name == "Reinstall_codex_antigravity"));
            Check(File.GetLastWriteTimeUtc(sampleSkill.FileName) > DateTime.UnixEpoch && sampleSkill.Inspect() == InstallState.Current,
                "reinstall from settings");
            Press("CancelButton");
            foreach (var skill in mock.Skills())
            {
                var moved = skill with { Executable = Environment.ProcessPath! };
                Check(moved.Inspect() == InstallState.Outdated, "moved executable detected");
                moved.Install();
                Check(moved.Inspect() == InstallState.Current, "repair");
                moved.Uninstall();
            }
            win.Close();

            // Fresh 3-step Setup Guide checks
            Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", Path.Combine(root.FullName, "fresh"));
            bool hideAgy = false;
            Desktop.MainWindow OpenFresh()
            {
                var fresh = new Desktop.MainWindow(new Desktop.WorkspaceViewModel
                {
                    Home = Path.Combine(root.FullName, "fresh"),
                    CliPath = fakeCli,
                    Detect = mock.Detect,
                    Find = (target, p) => hideAgy && target == "antigravity" ? null : mock.Find(target, p)
                }) { Width = 1060, Height = 680 };
                fresh.Show();
                AvaloniaHarness.Flush(fresh);
                return fresh;
            }
            win = OpenFresh();
            form = win.FindControl<StackPanel>("Form")!;
            options = win.FindControl<Grid>("Options")!;
            Check(options.IsVisible && win.FindControl<StackPanel>("Sections")!.Children.Count == 3, "first run 3-step guide");
            CheckBox[] Choices() => AvaloniaHarness.FindAll<CheckBox>(form).Where(c => c.Name != null && c.Name.StartsWith("Choose_")).ToArray();
            void Toggle(CheckBox box) { box.IsChecked = box.IsChecked != true; Flush(); }
            void Choose(string id) => Toggle(Choices().Single(c => c.Name == "Choose_" + id));
            var freshVm = (Desktop.WorkspaceViewModel)win.DataContext!;
            Check(Choices().Length == 4 && Choices().All(c => c.IsChecked == (c.Name != "Choose_opencode")) &&
                freshVm.Skills().Length == 6, "OpenCode is opt-in and preserves six default routes");
            Choose("opencode");
            Check(SkillSetup.Directions(freshVm.Draft).Count() == 12, "selecting OpenCode enables both roles");
            Choose("opencode");
            Choose("claude");
            Choose("codex");
            Check(!win.FindControl<Button>("SaveButton")!.IsEnabled, "one assistant cannot advance");
            Choose("codex");
            Choose("claude");

            // Missing Antigravity CLI -> offers Install CLI and Send only
            hideAgy = true;
            Press("SaveButton");
            var installAgy = AvaloniaHarness.FindAll<Button>(form).FirstOrDefault(b => b.Name == "InstallCli_antigravity");
            var sendOnlyAgy = AvaloniaHarness.FindAll<Button>(form).FirstOrDefault(b => b.Name == "SendOnly_antigravity");
            Check(installAgy is { IsVisible: true } && sendOnlyAgy is { IsVisible: true },
                "missing Antigravity CLI offers install and send-only");
            Click(sendOnlyAgy!);
            Check(!freshVm.Draft.For("antigravity").TargetEnabled &&
                AvaloniaHarness.FindAll<Button>(form).Any(b => b.Name == "RestoreTarget_antigravity"),
                "send-only disables receiving and offers restore");
            Click(AvaloniaHarness.FindAll<Button>(form).Single(b => b.Name == "RestoreTarget_antigravity"));
            Check(freshVm.Draft.For("antigravity").TargetEnabled, "restore re-enables Antigravity receiving");
            hideAgy = false;

            Press("SaveButton");
            Click(AvaloniaHarness.FindAll<Button>(form).Single(b => b.Name == "InstallBoth"));
            Check(freshVm.Skills().All(s => s.Inspect() == InstallState.Current), "guide installs six skills on request");
            Press("SaveButton");
            Check(!options.IsVisible && Preferences.Load(out _).SetupCompleted, "finish guide acknowledges setup");

            // Cross-platform SingleInstanceGuard check
            using (var activated = new ManualResetEventSlim())
            using (var g1 = Desktop.SingleInstanceGuard.Acquire(activated.Set))
            {
                Check(g1.IsPrimary, "first SingleInstanceGuard is primary");
                using var g2 = Desktop.SingleInstanceGuard.Acquire(() => { });
                Check(!g2.IsPrimary && activated.Wait(TimeSpan.FromSeconds(3)), "second SingleInstanceGuard signals primary and exits");
            }

            win.Close();
        }
        finally
        {
            root.Delete(true);
        }
    }
}
