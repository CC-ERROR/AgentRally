using AgentRally.Core;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Media;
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
        if (args is ["delete", "--force", var codexId] || args is ["conversations", "clean", "--yes", var agyId])
        {
            var sid = args[^1];
            var mode = Environment.GetEnvironmentVariable("AGENT_RALLY_CLEAN_MODE");
            if (mode == "not-found") { Console.Error.WriteLine($"Error: conversation \"{sid}\" not found"); Environment.ExitCode = 1; return; }
            if (mode == "fail") { Console.Error.WriteLine("Error: failed to delete session"); Environment.ExitCode = 1; return; }
            var log = Environment.GetEnvironmentVariable("AGENT_RALLY_CLEAN_LOG");
            if (!string.IsNullOrEmpty(log)) File.AppendAllText(log, string.Join(" ", args) + "\n");
            return;
        }
        var english = args.Contains("--en");
        Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", english ? "en" : "zh");
        var root = Directory.CreateTempSubdirectory("agentrally-check-");
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", root.FullName);
        try
        {
            bool live = args.Contains("--live-models");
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
            if (args.Contains("--markdown"))
            {
                MarkdownChecks.RunPure();
                var mdApp = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                System.Threading.SynchronizationContext.SetSynchronizationContext(
                    new System.Windows.Threading.DispatcherSynchronizationContext(mdApp.Dispatcher));
                mdApp.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
                mdApp.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
                MarkdownChecks.RunWpf(root.FullName, english);
            V086Checks.RunWpf(root.FullName, english);
            AdapterContractChecks.RunWpf(root.FullName, english);
                return;
            }
            ManagedSkillChecks.Run(root.FullName);
            LibraryChecks.Run(root.FullName);
            CleanupChecks.Run(root.FullName);
            MarkdownChecks.RunPure();
            V086Checks.RunPure(root.FullName);
            AdapterContractChecks.RunPure(root.FullName);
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
                Check(probe.CheckSetup().GetAwaiter().GetResult() is >= 0 and <= 3, "offline CLI self-test");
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
            Check(routes.Length == 6 && routes.All(r => r.Source != r.Target && r.Render().Contains("ask " + r.Target + " --from " + r.Source)
                && !r.Render().Contains("{{")), "six explicit skill routes");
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
                var enabledClaude = pref.Update("claude", new ProviderSettings { TargetEnabled = true, AccessLimit = "file-edit" });
                Assistants.Get("claude").Configure(start, t with { Target = "claude", Write = write }, "test",
                    enabledClaude with { ClaudeSandboxShell = shell }, false);
                return start;
            }
            Check(ClaudeEdit().Environment.Count == 1, "native Claude login needs no gateway credentials");
            var shellArgs = ClaudeEdit(shell: true).ArgumentList;
            Check(shellArgs.Contains("--mcp-config") == WindowsShell.Available &&
                shellArgs.Contains("mcp__agentrally__shell") == WindowsShell.Available &&
                shellArgs.Contains("--restricted") && shellArgs.Contains("--strict-mcp-config") &&
                shellArgs.Contains("Read,Glob,Grep,Edit,Write"), "only dedicated sandbox tool is enabled");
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
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // This test drives the window without Application.Run().
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
            app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary());
            app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
            MarkdownChecks.RunWpf(root.FullName, english);
            V086Checks.RunWpf(root.FullName, english);
            AdapterContractChecks.RunWpf(root.FullName, english);
            var fakeCli = Path.Combine(root.FullName, "含 空格's", "agent-rally-cli.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(fakeCli)!);
            File.WriteAllText(fakeCli, "placeholder");
            int probes = 0;
            bool failProbe = false;
            var mock = new Desktop.WorkspaceViewModel { Home = root.FullName, CliPath = fakeCli,
                Detect = (_, provider, _) =>
                {
                    bool codex = provider == "codex";
                    probes++;
                    if (failProbe) throw new IOException("Offline");
                    return Task.FromResult(new Desktop.ToolReport(codex ? "0.180.0" : provider == "claude" ? "2.1.358" : "1.6.4", true,
                        codex ? [new("model-a", "Model A", true), new("model-c", "Model C")] : [new("model-b", "Model B")]));
                },
                Find = (provider, _) => provider == "claude" ? @"C:\Users\Alex\.local\bin\claude.exe" : provider == "codex" ? @"C:\Tools\Codex\codex.exe" : @"C:\Users\Alex\AppData\Local\agy\bin\agy.exe" };
            if (live)
            {
                pref = acknowledged with { Theme = pref.Theme, RefreshSeconds = 0 };
                pref.Save();
                mock = new Desktop.WorkspaceViewModel { Home = root.FullName, CliPath = fakeCli };
            }
            var win = new Desktop.MainWindow(mock) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000, Width = 1060, Height = 680 };
            win.Show();
            void Flush() => win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Flush();
            Check(win.ExtendsContentIntoTitleBar && win.FindName("Chrome") is Wpf.Ui.Controls.TitleBar, "Fluent title bar");
            Check(win.Title == "AgentRally" && win.Icon is BitmapFrame { PixelWidth: 256 } && ((Image)win.FindName("BrandIcon")).Source == win.Icon,
                "window and title bar share the AgentRally icon");
            var list = (ListBox)win.FindName("Threads");
            var search = (TextBox)win.FindName("Search");
            Check(list.Items.OfType<Desktop.LibraryRow>().Count(r => r.Item != null) == 1 && ((TextBlock)win.FindName("Sub")).Text.Contains(english ? "2 turn" : "2 轮"), "desktop grouping");
            var copyButton = (Button)win.FindName("Copy");
            Check(win.FindName("Actions") == null && copyButton.IsVisible &&
                ((StackPanel)copyButton.Parent).Children.OfType<Button>().SequenceEqual([copyButton, (Button)win.FindName("RefreshButton")]),
                "conversation header only has copy and refresh");
            var projectRow = list.Items.OfType<Desktop.LibraryRow>().First(r => r.Kind == Desktop.RowType.Folder);
            var folderActions = win.BuildActions(projectRow).Items.OfType<MenuItem>().ToArray();
            folderActions.Single(m => m.Header.ToString() == (english ? "Collapse all" : "全部折叠")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(list.Items.OfType<Desktop.LibraryRow>().All(r => r.Item == null), "folder menu collapses all descendants");
            search.Text = t.SourceSessionTitle;
            Check(list.Items.OfType<Desktop.LibraryRow>().Any(r => r.Item?.Group == t.Group), "search opens parent folders");
            search.Clear();
            folderActions.Single(m => m.Header.ToString() == (english ? "Expand all" : "全部展开")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(list.Items.OfType<Desktop.LibraryRow>().Any(r => r.Item?.Group == t.Group), "folder menu expands descendants");
            Flush();
            var leaf = list.Items.OfType<Desktop.LibraryRow>().Single(r => r.Item != null);
            var leafContainer = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(leaf);
            var presenter = (ContentPresenter)((Border)leafContainer.Template.FindName("row", leafContainer)).Child;
            var more = (Button)list.ItemTemplate.FindName("more", presenter);
            Check(more.Visibility == Visibility.Collapsed, "row actions are hidden until hover");
            more.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);
            more.FontSize = 10; // Simulate a compact trigger. Menu typography must remain unchanged.
            Flush();
            Click(more);
            Flush();
            var sessionMenu = win.RowMenu;
            void CloseRowMenu()
            {
                sessionMenu.IsOpen = false;
                var until = DateTime.UtcNow.AddSeconds(2);
                while (sessionMenu.PlacementTarget != null && DateTime.UtcNow < until)
                {
                    System.Threading.Thread.Sleep(10);
                    Flush();
                }
                Check(sessionMenu.Items.Count == 0 && more.IsHitTestVisible, "closing releases row actions and restores trigger");
            }
            var fromButton = sessionMenu.Items.OfType<MenuItem>().Select(m =>
                (m.Header, m.FontFamily, m.FontSize, m.FontWeight, m.Padding, m.ActualHeight)).ToArray();
            Check(sessionMenu.IsVisible && sessionMenu.PlacementTarget == more && fromButton.Length == 7 &&
                fromButton.All(m => m.FontSize == win.FontSize && m.FontFamily.Equals(win.FontFamily) && m.ActualHeight > 0),
                "hover button opens the full-size session menu");
            Capture("row-menu", sessionMenu);
            CloseRowMenu();
            leafContainer.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                Environment.TickCount, System.Windows.Input.MouseButton.Right) { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseUpEvent });
            Flush();
            var menuEntries = sessionMenu.Items.OfType<MenuItem>().ToArray();
            Check(sessionMenu.IsVisible && sessionMenu.PlacementTarget == list &&
                fromButton.SequenceEqual(menuEntries.Select(m => (m.Header, m.FontFamily, m.FontSize, m.FontWeight, m.Padding, m.ActualHeight))),
                "right click reuses the same menu with identical labels, size and spacing");
            Capture("right-menu", sessionMenu);
            Check(menuEntries.SelectMany(m => m.Items.OfType<MenuItem>()).All(m => m.FontSize == win.FontSize &&
                m.FontFamily.Equals(win.FontFamily) && m.Padding == menuEntries[0].Padding), "submenu typography and spacing match");
            Check(menuEntries.Single(m => m.Items.Count == 6).Items.OfType<MenuItem>().All(m => m.IsEnabled) &&
                menuEntries.Last().InputGestureText == "Del", "copy submenu, source link and delete action");
            CloseRowMenu();
            Check(list.Items.OfType<Desktop.LibraryRow>().All(r => r.Kind != Desktop.RowType.Origin) &&
                leaf.Depth == 1 && leaf.Meta.Contains(english ? "2 turns" : "2 轮") &&
                ((TextBlock)win.FindName("Sub")).Text.Contains(t.SourceSessionTitle),
                "two-level project tree with turn count and source header");
            var viewToggle = (Button)win.FindName("SwitchView");
            viewToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(list.Items.Count == 1 && mock.Tree.Layout.Flat, "flat list toggle");
            viewToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!mock.Tree.Layout.Flat && list.Items.Count > 1, "return to project tree");
            Flush();
            var bubble = (TextBox)((StackPanel)win.FindName("Body")).Children.OfType<Border>().First().Child;
            Check(bubble.Text == t.Question.TrimEnd() && bubble.LineCount == 1, "terminal newline adds no blank bubble line");
            search.Text = "不存在"; Check(list.Items.Count == 0, "desktop filter");
            search.Text = english ? "resume" : "第二轮"; Check(list.Items.OfType<Desktop.LibraryRow>().Count(r => r.Item != null) == 1, "desktop follow-up search");
            search.Text = "";
            void Capture(string page, FrameworkElement? dialogContent = null)
            {
                if (!args.Contains("--preview")) return;
                Flush();
                var panel = dialogContent ?? (FrameworkElement)win.Content;
                if (dialogContent == null)
                {
                    panel.Measure(new Size(1060, 680)); panel.Arrange(new Rect(0, 0, 1060, 680)); panel.UpdateLayout();
                }
                var size = panel.RenderSize;
                var scale = panel is ContextMenu ? 1.5 : 1;
                var bmp = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale),
                    96 * scale, 96 * scale, PixelFormats.Pbgra32);
                if (panel is ContextMenu)
                {
                    // A popup's visual offset depends on its placement and opening animation.
                    var visual = new DrawingVisual();
                    using (var drawing = visual.RenderOpen())
                        drawing.DrawRectangle(new VisualBrush(panel), null, new Rect(size));
                    bmp.Render(visual);
                }
                else bmp.Render(panel);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bmp));
                Directory.CreateDirectory(".local");
                using var stream = File.Create(".local/" + page + (english ? "-en" : "") + ".png");
                png.Save(stream);
            }
            void CheckNameDialog(bool rename)
            {
                var inspect = win.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = win.OwnedWindows.OfType<Window>().Single();
                    try
                    {
                        var content = (StackPanel)dialog.Content;
                        var bar = (Wpf.Ui.Controls.TitleBar)((Border)content.Children[0]).Child;
                        var form = (StackPanel)content.Children[1];
                        var input = (TextBox)form.Children[0];
                        var save = ((StackPanel)form.Children[1]).Children.OfType<Button>().Single(b => b.IsDefault);
                        Check(dialog is Wpf.Ui.Controls.FluentWindow { ExtendsContentIntoTitleBar: true } &&
                            bar.Title == dialog.Title && bar.Background == win.Resources["Side"] &&
                            bar.ButtonsForeground == win.Resources["Ink"] && !bar.ShowMinimize && !bar.ShowMaximize &&
                            dialog.ActualHeight < 220, "compact themed title bar for " + dialog.Title);
                        Check(save.IsEnabled == rename && (rename || save.Foreground == win.Resources["Muted"]),
                            "name validation and disabled text color for " + dialog.Title);
                        if (!rename) Capture("folder-empty", content);
                        input.Text = english ? "Release checklist" : "发布前检查";
                        Check(save.IsEnabled, "save enabled for valid name");
                        if (!rename) Capture("folder", content);
                    }
                    finally { dialog.Close(); }
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                if (rename)
                    folderActions.Single(m => m.InputGestureText == "F2").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                else Press("AddFolder");
                inspect.Task.GetAwaiter().GetResult();
            }
            CheckNameDialog(false);
            CheckNameDialog(true);
            mock.Limit(recipient: "claude");
            Check(mock.Sessions.Count == 0, "history target filter");
            mock.Limit(recipient: "antigravity", access: "read-only");
            Check(mock.Sessions.Count == 1, "combined history filters");
            void CheckFilterMarks(int groupIndex, string expectedHeader)
            {
                Press("Filters");
                Flush();
                var fmenu = ((Button)win.FindName("Filters")).ContextMenu!;
                var sub = (MenuItem)fmenu.Items[groupIndex];
                var items = sub.Items.OfType<MenuItem>().ToArray();
                var marked = items.Where(i => i.Icon is Wpf.Ui.Controls.SymbolIcon { Symbol: Wpf.Ui.Controls.SymbolRegular.Checkmark16, Visibility: Visibility.Visible }).ToArray();
                var hidden = items.Where(i => i.Icon is Wpf.Ui.Controls.SymbolIcon { Symbol: Wpf.Ui.Controls.SymbolRegular.Checkmark16, Visibility: Visibility.Hidden }).ToArray();
                Check(marked.Length == 1 && marked[0].IsChecked && marked[0].Header.ToString() == expectedHeader && hidden.Length == items.Length - 1,
                    "filter checkmark marks " + expectedHeader);
                fmenu.IsOpen = false;
                Flush();
            }
            CheckFilterMarks(1, "Antigravity");
            CheckFilterMarks(3, english ? "Read only" : "只读复核");
            mock.Limit();
            CheckFilterMarks(1, english ? "All" : "全部");
            {
                using var preview = new History();
                var otherTask = t with { Key = Guid.NewGuid().ToString(), Target = "claude", Session = Guid.NewGuid().ToString(),
                    Started = t.Started - 600000, Question = english ? "Review the test cases" : "复核测试用例" };
                var otherTopic = t with { Key = Guid.NewGuid().ToString(), Session = Guid.NewGuid().ToString(),
                    SourceSessionId = Guid.NewGuid().ToString(), SourceSessionTitle = english ? "Release checklist" : "发布前检查",
                    Started = t.Started - 3600000, Question = english ? "Check package contents" : "检查便携包内容" };
                preview.Save(otherTask);
                preview.Save(otherTopic);
                Press("RefreshButton");
                var unselected = list.Items.OfType<Desktop.LibraryRow>().Single(r => r.Item?.Group == otherTask.Group);
                void PinOther() => ((MenuItem)win.BuildActions(unselected).Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                PinOther();
                Check(mock.Sessions.Single(s => s.Favorite).Group == otherTask.Group &&
                    ((Desktop.LibraryRow)list.SelectedItem).Item?.Group == t.Group, "row menu targets the clicked conversation without switching sessions");
                unselected = list.Items.OfType<Desktop.LibraryRow>().First(r => r.Item?.Group == otherTask.Group);
                PinOther();
                Capture("preview");
                preview.DeleteSessions([otherTask, otherTopic]);
                Press("RefreshButton");
            }
            void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Press(string name) => Click((Button)win.FindName(name));
            Press("PreferencesButton");
            var options = (Grid)win.FindName("Options");
            Check(options.Visibility == Visibility.Visible && ((Button)win.FindName("BackButton")).Visibility == Visibility.Collapsed, "open settings");
            Capture("settings");
            var form = (StackPanel)win.FindName("Form");
            ComboBox LanguageBox() => form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                .SelectMany(p => p.Children.OfType<ComboBox>()).Single(c => c.Name == "CommunicationLanguage");
            ComboBox Policy(string name) => form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                .SelectMany(p => p.Children.OfType<ComboBox>()).Single(c => c.Name == name);
            var colors = (StackPanel)((DockPanel)((Border)form.Children[2]).Child).Children[0];
            Click((Button)colors.Children[english ? 2 : 1]);
            Press("CancelButton");
            Check(Same(Preferences.Load(out _), pref) && options.Visibility == Visibility.Collapsed, "discard theme preview");
            Press("PreferencesButton");
            var sections = (StackPanel)win.FindName("Sections");
            foreach (var n in new[] { 1, 2, 3, 4, 5, 6, 0 })
            {
                Click((Button)sections.Children[n]);
                if (n == 5)
                {
                    var panel = (StackPanel)form.Children[form.Children.Count - 1];
                    var buttons = form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                        .SelectMany(p => p.Children.OfType<Button>());
                    Click(buttons.Single(b => Equals(b.Content, english ? "Options" : "选择清理项")));
                    var flags = panel.Children.OfType<CheckBox>().ToList();
                    Check(panel.Visibility == Visibility.Visible && flags.Count == 2 && flags.All(b => b.IsChecked == false),
                        "uninstall defaults keep settings and history");
                }
                if (n == 6)
                {
                    Check(form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                        .SelectMany(p => p.Children.OfType<Button>()).Count() == 3, "about links");
                }
                if (n == 1)
                {
                    Check(form.Children.OfType<Wpf.Ui.Controls.Card>().Count() == 2, "skill cards grouped by caller");
                    var tabs = form.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>()).Where(b => b.Name.StartsWith("Tab_")).ToArray();
                    Check(tabs.All(b => b.Margin.Right == 8 && b.Margin.Bottom > 0), "sender tab spacing");
                    Click(tabs.Single(b => b.Name == "Tab_antigravity"));
                    Check(form.Children.OfType<Wpf.Ui.Controls.Card>().Count() == 2, "switch caller tab");
                }
                if (n == 4)
                {
                    Check(LanguageBox().SelectedIndex == 0 && mock.Draft.ResolveLanguage() == (english ? "en" : "zh-CN"), "default communication follows UI");
                    Capture("communication");
                    Check(Policy("DelegationPermission").SelectedIndex == 1 && Policy("NestedDelegation").SelectedIndex == 0, "default policy");
                    Policy("DelegationPermission").SelectedIndex = 0;
                    Check(!Policy("NestedDelegation").IsEnabled, "read only disables review");
                    Policy("DelegationPermission").SelectedIndex = 1;
                    var idle = Policy("IdleTimeoutMinutes");
                    Check(idle.SelectedIndex == 1 && idle.Items.Cast<string>().SequenceEqual(
                        new[] { 3, 5, 10, 20, 30 }.Select(m => m + (english ? " min" : " 分钟"))), "five idle timeout choices");
                    idle.SelectedIndex = 3;
                    Check(mock.Draft.IdleTimeoutMinutes == 20, "select 20 minute idle timeout");
                    LanguageBox().SelectedIndex = 7;
                    Press("SaveButton");
                    Check(options.Visibility == Visibility.Visible && ((TextBlock)win.FindName("ErrorText")).Text.Length > 0, "invalid custom code blocked");
                    var code = form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                        .SelectMany(p => p.Children.OfType<Wpf.Ui.Controls.TextBox>()).Single();
                    code.Text = "fr";
                    Press("SaveButton");
                    Check(Preferences.Load(out _).IdleTimeoutMinutes == 20, "collaboration saves 20 minute idle timeout");
                    Check(Preferences.Load(out _).CommunicationLanguage == "fr", "custom language saved");
                    Press("PreferencesButton");
                }
                if (n == 2)
                {
                    IEnumerable<T> All<T>(DependencyObject rootNode) where T : DependencyObject
                    {
                        if (rootNode is T hit) yield return hit;
                        int nChildren = System.Windows.Media.VisualTreeHelper.GetChildrenCount(rootNode);
                        if (nChildren > 0)
                        {
                            for (int k = 0; k < nChildren; k++)
                                foreach (var c in All<T>(System.Windows.Media.VisualTreeHelper.GetChild(rootNode, k))) yield return c;
                            yield break;
                        }
                        foreach (var obj in LogicalTreeHelper.GetChildren(rootNode))
                            if (obj is DependencyObject d)
                                foreach (var c in All<T>(d)) yield return c;
                    }
                    if (live)
                    {
                        var buttons = All<Button>(form).Where(b => b.Name.StartsWith("RefreshTool_")).ToArray();
                        var until = DateTime.UtcNow.AddSeconds(35);
                        while (buttons.Any(b => !b.IsEnabled) && DateTime.UtcNow < until)
                        {
                            System.Threading.Thread.Sleep(50);
                            Flush();
                        }
                        Capture("connections-live");
                        var menus = All<Button>(form).Where(b => b.Name.StartsWith("ChooseModel_")).Select(b => b.ContextMenu)
                            .Where(m => m != null).ToArray();
                        Check(menus.Length == 3 && menus.Take(2).All(m => m.Items.Count > 3),
                            "live model menus: " + string.Join(", ", menus.Select(m => m.Items.Count - 3)));
                        win.Close();
                        return;
                    }
                    Check(probes == 3, "automatic discovery for three providers");
                    Click((Button)sections.Children[2]);
                    Check(probes == 3, "reuse cached model lists");
                    Capture("connections");
                    var agyToggle = All<Button>(form).Single(b => b.Name == "Accordion_antigravity");
                    var agyExe = All<TextBox>(form).Single(b => b.Name == "Exe_antigravity");
                    Check(!agyExe.IsVisible, "accordion collapses secondary rows by default");
                    Click(agyToggle);
                    Flush();
                    Check(agyExe.IsVisible, "clicking accordion header expands assistant details");
                    var fields = new[]
                    {
                        All<TextBox>(form).Single(b => b.Name == "Exe_codex"),
                        All<TextBox>(form).Single(b => b.Name == "Model_codex"),
                        agyExe,
                        All<TextBox>(form).Single(b => b.Name == "Model_antigravity"),
                        All<TextBox>(form).Single(b => b.Name == "Exe_claude"),
                        All<TextBox>(form).Single(b => b.Name == "Model_claude")
                    };
                    Check(fields.Length == 6 && All<TextBlock>(form).Any(x => x.Text.Contains("agy.exe")), "CLI labels");
                    ContextMenu Menu(string id) => All<Button>(form).Single(b => b.Name == "ChooseModel_" + id).ContextMenu;
                    var menu = Menu("codex");
                    Check(menu.Items.Count == 5 && Menu("antigravity").Items.Count == 4, "separate model menus");
                    var trigger = (Button)menu.PlacementTarget;
                    Click(trigger);
                    Flush();
                    Check(menu.IsOpen && !trigger.IsHitTestVisible, "open model menu absorbs repeat pointer press");
                    Click(trigger);
                    // ContextMenu.Closed follows the system popup fade animation.
                    var deadline = DateTime.UtcNow.AddSeconds(2);
                    while (!trigger.IsHitTestVisible && DateTime.UtcNow < deadline)
                    {
                        System.Threading.Thread.Sleep(10);
                        Flush();
                    }
                    Check(!menu.IsOpen && trigger.IsHitTestVisible, "second activation closes model menu and restores trigger");
                    void Pick(int index) => ((MenuItem)menu.Items[index]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Pick(2);
                    Check(fields[1].Text == "model-c" && fields[3].Text == "model-b", "friendly name selects exact CLI ID");
                    Pick(0);
                    Check(fields[1].Text == "", "follow default clears override");
                    Pick(1);
                    var refreshCodex = All<Button>(form).Single(b => b.Name == "RefreshTool_codex");
                    Click(refreshCodex);
                    Check(probes == 4 && fields[1].Text == "model-a", "refresh one provider preserves selection");
                    var effortCodex = All<ComboBox>(form).Single(b => b.Name == "Effort_codex");
                    effortCodex.SelectedIndex = 3; // high
                    Check(mock.Draft.Effort("codex") == "high", "reasoning effort selector updates draft");
                    fields[0].Text = fakeCli;
                    Press("SaveButton");
                    Check(options.Visibility == Visibility.Visible && ((TextBlock)win.FindName("ErrorText")).Text.Contains("codex.exe"), "reject wrong executable");
                    fields[0].Clear();
                    var modelBox = fields[1];
                    Check(modelBox.Text == pref.Model("codex"), "default model loaded in editor");
                    failProbe = true;
                    Click(refreshCodex);
                    Check(menu.Items.Count == 3 && modelBox.Text == pref.Model("codex"), "failed query retains manual model");
                    var save = (Button)win.FindName("SaveButton");
                    var cancel = (Button)win.FindName("CancelButton");
                    Check(save.RenderSize == cancel.RenderSize && save.ActualHeight == 36, "matching settings buttons");
                    modelBox.Text = "new-default";
                    Press("SaveButton");
                    Flush();
                    Check(!options.IsVisible && Preferences.Load(out _).Model("codex") == "new-default" && Preferences.Load(out _).Effort("codex") == "high",
                        "save returns to chat and persists model and effort");
                    Press("PreferencesButton");
                    Click((Button)sections.Children[2]);
                    All<TextBox>(form).Single(b => b.Name == "Model_codex").Text = "discard-me";
                    Press("CancelButton");
                    Check(!options.IsVisible && mock.Draft.Model("codex") == "new-default" && mock.Draft.Effort("codex") == "high", "cancel restores latest save");
                    Press("PreferencesButton");
                }
            }
            Press("ResetButton");
            Press("SaveButton");
            Check(Same(Preferences.Load(out _), acknowledged) && !options.IsVisible, "reset preserves guide acknowledgement and returns to chat");
            using (var db = new History())
            {
                var running = t with { Answer = "", State = "进行中" };
                using var stop = new CancellationTokenSource();
                using var done = new CancellationTokenSource();
                var listener = TaskStop.Listen(t.Key, stop, done.Token);
                db.Save(running);
                Press("RefreshButton");
                Flush();
                var stopButton = ((StackPanel)win.FindName("Body")).Children.OfType<Button>()
                    .Single(b => Equals(b.Content, english ? "Stop task" : "停止任务"));
                Click(stopButton);
                Check(!stopButton.IsEnabled && stop.Token.WaitHandle.WaitOne(3000), "desktop stops active turn only");
                done.Cancel();
                listener.GetAwaiter().GetResult();
                db.Save(t);
                db.UpdateSession(t, "My notes", true);
                Check(db.Read().All(x => x.Favorite && x.Title == "My notes"), "rename and favorite");
                Check(History.Markdown(db.Read().First(), db.Read()).Contains(t.Answer), "Markdown export");
                db.DeleteSession(t);
                Check(db.Read().Count == 0, "delete local session");
            }
            acknowledged.Save();
            failProbe = false;
            Press("RefreshButton");
            Flush();
            var panelHome = (StackPanel)win.FindName("Body");
            Click(panelHome.Children.OfType<WrapPanel>().SelectMany(x => x.Children.OfType<Button>()).Single(b => b.Name == "Tab_codex"));
            Flush();
            Capture("setup");
            var cardGrid = panelHome.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single();
            var agyCard = (StackPanel)((Wpf.Ui.Controls.Card)cardGrid.Children[0]).Content;
            var cardPair = agyCard.Children.OfType<Grid>().Single();
            var choices = cardPair.Children.OfType<StackPanel>().First().Children.OfType<Button>().Single().ContextMenu;
            ((MenuItem)choices.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var effortChoices = cardPair.Children.OfType<StackPanel>().Last().Children.OfType<Button>().Single().ContextMenu;
            ((MenuItem)effortChoices.Items[4]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); // high
            Check(Same(Preferences.Load(out _), acknowledged.Update("antigravity", acknowledged.For("antigravity") with { Model = "model-b", Effort = "high" })), "home model and effort selection saved to target");
            win.Width = 860;
            Flush();
            Check(cardGrid.Columns == 1, "narrow home stacks skill cards");
            win.Width = 1060;
            Flush();
            Check(cardGrid.Columns == 2, "wide home pairs skill cards");
            Click(panelHome.Children.OfType<Button>().Single(b => b.Name == "InstallBoth"));
            Check(mock.Skills().All(skill => skill.Inspect() == InstallState.Current && File.ReadAllText(skill.FileName).Contains("空格''s")), "one-click installation for all assistants");
            Press("SkillsButton");
            Button ManageCommand(string key) => form.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
                .Concat(form.Children.OfType<Wpf.Ui.Controls.Card>().Select(b => (StackPanel)b.Content)
                    .SelectMany(c => c.Children.OfType<StackPanel>()).SelectMany(x => x.Children.OfType<Button>())).Single(b => b.Name == key);
            var sampleSkill = mock.Skills().Single(s => s.Source == "codex" && s.Target == "antigravity");
            File.SetLastWriteTimeUtc(sampleSkill.FileName, DateTime.UnixEpoch);
            int beforeScan = probes;
            Click(ManageCommand("RescanSkills"));
            Check(probes == beforeScan && File.GetLastWriteTimeUtc(sampleSkill.FileName) == DateTime.UnixEpoch, "rescan is offline and leaves skills alone");
            Check(ManageCommand("Remove_codex_antigravity").IsEnabled, "uninstall available");
            Click(ManageCommand("Reinstall_codex_antigravity"));
            Check(File.GetLastWriteTimeUtc(sampleSkill.FileName) > DateTime.UnixEpoch && sampleSkill.Inspect() == InstallState.Current, "reinstall from settings");
            Capture("skills");
            var originalSettings = mock.Saved;
            originalSettings.Update("claude", originalSettings.For("claude") with { HostEnabled = false, TargetEnabled = false }).Save();
            Click(ManageCommand("RescanSkills"));
            Check(mock.Skills().Length == 2 && mock.DisabledSkills().Count() == 4, "rescan reloads external roles and finds disabled skills");
            originalSettings.Save();
            Click(ManageCommand("RescanSkills"));
            Check(mock.Skills().Length == 6 && !mock.DisabledSkills().Any(), "restore enabled routes");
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
            Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", Path.Combine(root.FullName, "fresh"));
            bool hideAgy = false;
            Desktop.MainWindow OpenFresh()
            {
                var fresh = new Desktop.MainWindow(new Desktop.WorkspaceViewModel
                {
                    Home = Path.Combine(root.FullName, "fresh"), CliPath = fakeCli, Detect = mock.Detect,
                    Find = (target, p) => hideAgy && target == "antigravity" ? null : mock.Find(target, p)
                }) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000, Width = 1060, Height = 680 };
                fresh.Show();
                return fresh;
            }
            win = OpenFresh();
            form = (StackPanel)win.FindName("Form");
            options = (Grid)win.FindName("Options");
            Check(options.Visibility == Visibility.Visible && ((StackPanel)win.FindName("Sections")).Children.Count == 3, "first run guide");
            CheckBox[] Choices() => form.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Single()
                .Children.OfType<Border>().Select(b => (CheckBox)b.Child).ToArray();
            void Toggle(CheckBox box)
            {
                if (!box.IsEnabled) throw new Exception("Disabled " + box.Name);
                box.IsChecked = box.IsChecked != true;
                box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            void Choose(string id) => Toggle(Choices().Single(c => c.Name == "Choose_" + id));
            bool CanAdvance() => ((Button)win.FindName("SaveButton")).IsEnabled;
            var freshVm = (Desktop.WorkspaceViewModel)win.DataContext;
            freshVm.Refresh();
            Check(!File.Exists(Path.Combine(History.Root, "AgentRally.db")), "opening empty history creates no database");
            Check(Choices().Length == 3 && Choices().All(c => c.IsChecked == true) && freshVm.Skills().Length == 6, "new profiles start with all three");
            Capture("guide");
            Choose("claude");
            Choose("codex");
            Press("SaveButton");
            Check(!CanAdvance() && Choices().Length == 3 && !File.Exists(Preferences.FilePath), "one assistant cannot advance");
            Choose("codex");
            Choose("claude");
            foreach (var omitted in Assistants.All)
            {
                Choose(omitted.Id);
                Check(CanAdvance() && SkillSetup.Directions(freshVm.Draft).Count() == 2, "two directions without " + omitted.Id);
                if (omitted.Id == "codex") Capture("guide-pair");
                Press("SaveButton");
                var envRows = form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>().Where(p => p.Name.StartsWith("Env_")).ToArray();
                Check(envRows.Length == 2 && envRows.All(p => p.Name != "Env_" + omitted.Id), "environment check omits " + omitted.Id);
                Check(Policy("DelegationPermission").SelectedIndex == 1, "global permission on step 2");
                Press("CancelButton");
                Choose(omitted.Id);
            }
            Press("SaveButton");
            Check(form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>().Count(p => p.Name.StartsWith("Env_")) == 3, "all selected assistants checked in step 2");
            Capture("guide-models");
            hideAgy = true;
            Press("CancelButton");
            Press("SaveButton");
            Button? FindGuideButton(string name) => form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                .SelectMany(p => p.Children.OfType<Button>().Concat(p.Children.OfType<StackPanel>().SelectMany(s => s.Children.OfType<Button>())))
                .FirstOrDefault(b => b.Name == name);
            var installAgy = FindGuideButton("InstallCli_antigravity");
            var sendOnlyAgy = FindGuideButton("SendOnly_antigravity");
            Check(installAgy is { Visibility: Visibility.Visible } && sendOnlyAgy is { Visibility: Visibility.Visible },
                "missing Antigravity CLI offers one-click install and send-only");
            Click(sendOnlyAgy!);
            Check(!freshVm.Draft.For("antigravity").TargetEnabled && FindGuideButton("RestoreTarget_antigravity") != null,
                "send-only disables receiving and offers restore");
            Click(FindGuideButton("RestoreTarget_antigravity")!);
            Check(freshVm.Draft.For("antigravity").TargetEnabled, "restore re-enables Antigravity receiving");
            hideAgy = false;
            Press("CancelButton");
            Check(!File.Exists(Preferences.FilePath), "back before saving keeps disk unchanged");
            Press("CancelButton");
            Check(options.Visibility == Visibility.Collapsed && !File.Exists(Preferences.FilePath), "defer does not complete setup");
            win.Close();
            win = OpenFresh();
            options = (Grid)win.FindName("Options");
            Check(options.Visibility == Visibility.Visible, "remind on next launch");
            Press("BackButton");
            Check(Same(Preferences.Load(out _), acknowledged) && options.Visibility == Visibility.Collapsed, "explicit skip acknowledges version");
            win.Close();
            win = OpenFresh();
            Check(((Grid)win.FindName("Options")).Visibility == Visibility.Collapsed, "no repeated guide");
            Press("SkillsButton");
            form = (StackPanel)win.FindName("Form");
            Click(form.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>()).Single(b => b.Name == "OpenGuide"));
            var privacy = form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                .SelectMany(p => p.Children.OfType<Wpf.Ui.Controls.ToggleSwitch>()).Single();
            privacy.IsChecked = false;
            privacy.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Press("SaveButton");
            Capture("guide-permissions");
            Policy("DelegationPermission").SelectedIndex = 2;
            Press("SaveButton");
            Check(Preferences.Load(out _) is { DelegationPermission: "workspace-write" }, "guide saves global permission");
            Check(!Preferences.Load(out _).AutoSave, "guide respects privacy choice");
            Capture("guide-install");
            var skills = ((Desktop.WorkspaceViewModel)win.DataContext).Skills();
            Check(skills.All(skill => skill.Inspect() == InstallState.Missing), "no install on save");
            Click(form.Children.OfType<Button>().Single(b => b.Name == "InstallBoth"));
            Check(skills.Length == 6 && skills.All(skill => skill.Inspect() == InstallState.Current), "guide installs six on request");
            foreach (var skill in skills)
            {
                var template = File.ReadAllText(skill.FileName);
                var cmd = "& '" + fakeCli.Replace("'", "''") + "' ";
                Check(template.Contains(cmd + "language --json") && template.Contains(cmd + "ask " + skill.Target)
                    && !template.Contains("\nagent-rally-cli "), skill.Name + " reads language via installed CLI path");
                Check(template.Contains("--no-project") && template.Contains("Windows 267") &&
                    template.Contains(Path.GetDirectoryName(fakeCli)!) && template.Contains("--cwd"), "separate workdirs for chat and projects");
                if (skill.Target == "claude") Check(template.Contains("--read-only") && !template.Contains("Never use --write"), "restrict Claude skill");
                Check(template.Contains("--read-only") && template.Contains("--write") && template.Contains("delegationPermission"), "skill reads permission policy");
            }
            Capture("guide-ready");
            Press("SaveButton");
            Check(((Grid)win.FindName("Options")).Visibility == Visibility.Collapsed, "finish guide");
            Press("PreferencesButton");
            Click((Button)((StackPanel)win.FindName("Sections")).Children[4]);
            Check(Policy("DelegationPermission").SelectedIndex == 2, "settings reflect wizard permission");
            Check(Policy("Access_claude").SelectedIndex == 0, "Claude defaults to read only");
            string[] accessChoices = english ? ["Read only", "Use global"] : ["只读复核", "跟随全局"];
            Check(Assistants.All.Select(a => Policy("Access_" + a.Id)).All(box =>
                box.Items.Cast<string>().SequenceEqual(accessChoices) && box.Width == Policy("DelegationPermission").Width),
                "consistent assistant permission choices and width");
            Policy("Access_claude").SelectedIndex = 1;
            CheckBox ShellChoice() => form.Children.OfType<CheckBox>().Single(b => b.Name == "ClaudeSandboxShell");
            Check(ShellChoice().IsChecked == false && ShellChoice().IsEnabled == WindowsShell.Available, "Claude shell is opt-in");
            if (WindowsShell.Available) Toggle(ShellChoice());
            LanguageBox().SelectedIndex = 5;
            Policy("NestedDelegation").SelectedIndex = 1;
            Press("SaveButton");
            Check(Preferences.Load(out _) is { DelegationPermission: "workspace-write", NestedDelegation: "review-once", CommunicationLanguage: "ja" }, "collaboration saves permissions and language");
            Check(Preferences.Load(out _).For("claude").AccessLimit == "file-edit", "collaboration saves Claude opt-in");
            Check(Preferences.Load(out _).ClaudeSandboxShell == WindowsShell.Available, "collaboration saves shell choice");
            Press("PreferencesButton");
            Click((Button)((StackPanel)win.FindName("Sections")).Children[4]);
            Capture("collaboration-access");
            Policy("DelegationPermission").SelectedIndex = 3;
            Check(Assistants.All.Select(a => Policy("Access_" + a.Id)).All(box => box.Items.Count == 3) &&
                !form.Children.OfType<CheckBox>().Any(b => b.Name == "ClaudeSandboxShell"), "full access assistant limits");
            Capture("full-access");
            Policy("Access_claude").SelectedIndex = 2;
            Check(ShellChoice().IsEnabled == WindowsShell.Available, "workspace cap restores sandbox controls");
            Policy("Access_claude").SelectedIndex = 1;
            Policy("DelegationPermission").SelectedIndex = 0;
            Check(!ShellChoice().IsEnabled, "global read-only disables sandbox");
            Check(Assistants.All.Select(a => Policy("Access_" + a.Id)).All(box => !box.IsEnabled && box.SelectedIndex == 0),
                "global read-only locks every assistant");
            Policy("DelegationPermission").SelectedIndex = 1;
            Check(Policy("Access_claude").SelectedIndex == 1, "restore Claude global choice after unlocking");
            Policy("DelegationPermission").SelectedIndex = 0;
            LanguageBox().SelectedIndex = 2;
            Press("SaveButton");
            Check(Preferences.Load(out _).CommunicationLanguage == "zh-CN" && skills.All(s => s.Inspect() == InstallState.Current),
                "switch language without reinstalling skills");
            win.Close();
            (new Preferences { AutoSave = false }).Update("codex", pref.For("codex"))
                .Update("claude", new ProviderSettings()).Save();
            using (var history = new History()) history.Save(t);
            win = OpenFresh();
            Check(((Grid)win.FindName("Options")).Visibility == Visibility.Visible, "saved settings and history do not imply completion");
            form = (StackPanel)win.FindName("Form");
            Check(Choices().Length == 3 && Choices().Single(c => c.Name == "Choose_claude").IsChecked == false, "selected pair retained with third choice visible");
            Capture("guide-update");
            Press("SaveButton");
            Press("SaveButton");
            Check(Preferences.Load(out _) is { SetupCompleted: false, AutoSave: false } early && early.Model("codex") == "model-a", "intermediate save does not acknowledge");
            win.Close();
            win = OpenFresh();
            Check(((Grid)win.FindName("Options")).Visibility == Visibility.Visible, "closing on final page resumes guide next time");
            for (int i = 0; i < 3; i++) Press("SaveButton");
            var completed = Preferences.Load(out _);
            Check(completed.SetupCompleted && completed.SetupVersion == Preferences.CurrentSetupVersion && completed.Model("codex") == "model-a" && !completed.AutoSave, "finish acknowledges and preserves settings");
            win.Close();
            (completed with { SetupVersion = Preferences.CurrentSetupVersion - 1 }).Save();
            win = OpenFresh();
            Check(((Grid)win.FindName("Options")).Visibility == Visibility.Visible, "important update prompts existing users");
            Press("CancelButton");
            Check(Preferences.Load(out _).SetupVersion < Preferences.CurrentSetupVersion, "defer preserves prior version");
            win.Close();
            win = OpenFresh();
            Press("BackButton");
            Check(Same(Preferences.Load(out _), completed), "skip update only acknowledges new version");
            win.Close();
            win = OpenFresh();
            Check(((Grid)win.FindName("Options")).Visibility == Visibility.Collapsed, "no prompt for acknowledged version");
            win.Close();
            Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", Path.Combine(root.FullName, "pair"));
            win = OpenFresh();
            form = (StackPanel)win.FindName("Form");
            Choose("antigravity");
            for (int i = 0; i < 2; i++) Press("SaveButton");
            var pair = ((Desktop.WorkspaceViewModel)win.DataContext).Skills();
            Check(pair.Length == 2 && pair.All(s => s.Source != "antigravity" && s.Target != "antigravity") &&
                !Preferences.Load(out _).Selected("antigravity"), "save only the chosen pair and offer its two skills");
            Press("SaveButton");
            win.EnableTray();
            win.WindowState = WindowState.Minimized;
            Flush();
            Check(win.IsVisible && win.WindowState == WindowState.Minimized, "minimize keeps window in taskbar by default");
            win.RestoreWindow();
            Flush();
            Check(win.IsVisible && win.WindowState == WindowState.Normal, "restore from minimized");
            win.Close();
            Flush();
            Check(!win.IsVisible && win.IsLoaded, "close keeps window alive in tray");
            win.RestoreWindow();
            Flush();
            Check(win.IsVisible && win.WindowState == WindowState.Normal, "restore from tray");
            Press("PreferencesButton");
            Click((Button)((StackPanel)win.FindName("Sections")).Children[3]);
            var trayOptions = form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                .SelectMany(p => p.Children.OfType<Wpf.Ui.Controls.ToggleSwitch>()).ToArray();
            Check(trayOptions.Length == 2 && trayOptions[0].IsChecked == false && trayOptions[1].IsChecked == true, "close-to-tray enabled and minimize-to-tray disabled by default");
            trayOptions[0].IsChecked = true;
            trayOptions[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Press("SaveButton");
            Check(Preferences.Load(out _) is { MinimizeToTray: true, CloseToTray: true }, "minimize-to-tray opt-in saved");
            win.WindowState = WindowState.Minimized;
            Flush();
            Check(!win.IsVisible, "minimize hides window in tray when enabled");
            win.RestoreWindow();
            Flush();
            Check(win.IsVisible && win.WindowState == WindowState.Normal, "restore from minimize-to-tray");
            Press("PreferencesButton");
            Click((Button)((StackPanel)win.FindName("Sections")).Children[3]);
            trayOptions = form.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
                .SelectMany(p => p.Children.OfType<Wpf.Ui.Controls.ToggleSwitch>()).ToArray();
            foreach (var toggle in trayOptions)
            {
                toggle.IsChecked = false;
                toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            Press("SaveButton");
            Check(Preferences.Load(out _) is { CloseToTray: false, MinimizeToTray: false }, "tray preferences saved");
            win.WindowState = WindowState.Minimized;
            Flush();
            Check(win.IsVisible && win.WindowState == WindowState.Minimized, "ordinary minimize when tray setting off");
            bool closed = false;
            win.Closed += (_, _) => closed = true;
            win.Close();
            Check(closed, "close exits when tray setting off");
        }
        finally { root.Delete(true); }
    }
}
