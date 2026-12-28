using AgentRally.Core;
using Desktop;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

static class AdapterContractChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Adapter contract check failed: " + name);
        Console.WriteLine("PASS " + name);
    }

    sealed class DemoStreamParser : IAgentStreamParser
    {
        readonly StringBuilder partial = new();
        string output = "";
        public string Output => output;
        public string PartialText => partial.ToString();
        public bool Complete => output.Length > 0;
        public bool Failed { get; private set; }
        public bool RequiresCompletionSignal => false;

        public bool Feed(JsonElement root, string rawLine)
        {
            if (!root.TryGetProperty("type", out var t) || t.ValueKind != JsonValueKind.String) return false;
            switch (t.GetString())
            {
                case "delta":
                    var text = root.TryGetProperty("text", out var d) ? d.GetString() ?? "" : "";
                    partial.Append(text);
                    return text.Length > 0;
                case "done":
                    output = rawLine;
                    return true;
                case "error":
                    Failed = true;
                    return false;
                default:
                    return false;
            }
        }
    }

    sealed class DemoAgentAdapter() : Assistant(
        "demo-agent", "Demo Agent", "demo-agent", ".demo-agent/skills", "https://example.com/demo-agent")
    {
        public override string DeepLinkTemplate => "demo://threads/{id}";
        public override string SourceSessionEnvVar => "DEMO_AGENT_SESSION_ID";
        public override bool FileEditsOnly => true;
        public override bool SupportsSandboxShell => true;
        public override IAgentStreamParser CreateStreamParser() => new DemoStreamParser();
        public override void Configure(ProcessStartInfo info, Turn turn, string prompt, Preferences settings, bool review)
        {
            Add(info, "--mode", turn.Write ? "edit" : "read-only");
            Model(info, turn);
            if (turn.Session.Length > 0) Add(info, "--resume", turn.Session);
        }
        public override (string Id, string Answer) Parse(string output)
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            return (root.GetProperty("session_id").GetString()!, root.GetProperty("answer").GetString()!);
        }
    }

    static void VerifyContract(Assistant adapter, string sandbox)
    {
        var desc = adapter.Descriptor;
        Check(!string.IsNullOrWhiteSpace(desc.Id) && !string.IsNullOrWhiteSpace(desc.Name) &&
            !string.IsNullOrWhiteSpace(desc.Command) && !string.IsNullOrWhiteSpace(desc.InstallUrl),
            $"contract({adapter.Id}): descriptor metadata complete");
        Check(adapter.DefaultRoot(sandbox).StartsWith(sandbox, StringComparison.OrdinalIgnoreCase),
            $"contract({adapter.Id}): default skill root resolves under home");

        // Stream parser ignores unknown/heartbeat JSON without reporting false progress
        var parser = adapter.CreateStreamParser();
        using (var hb = JsonDocument.Parse("""{"type":"ping","event":"heartbeat"}"""))
            Check(!parser.Feed(hb.RootElement, """{"type":"ping","event":"heartbeat"}"""),
                $"contract({adapter.Id}): stream parser ignores heartbeat noise");

        // Error sanitization & classification
        var quotaErr = adapter.CreateError(1, "", "\x1b[31m429 Rate limit exceeded Bearer super-secret-token-12345\x1b[0m");
        Check(quotaErr.Code == "quota" && !quotaErr.Message.Contains("super-secret-token") && !quotaErr.Message.Contains("\x1b"),
            $"contract({adapter.Id}): error redacts secrets, strips ANSI and classifies quota");
        var authErr = adapter.CreateError(1, "", "401 Unauthorized sk-secretkey1234567890123");
        Check(authErr.Code == "auth" && !authErr.Message.Contains("sk-secretkey"),
            $"contract({adapter.Id}): error classifies auth and redacts API key");

        // Session ID validation & deep link
        var validId = Guid.NewGuid().ToString();
        Check(adapter.ValidSession(validId) && !adapter.ValidSession("not-a-uuid"),
            $"contract({adapter.Id}): session UUID validation");
        if (adapter.DeepLinkTemplate.Length > 0)
            Check(adapter.SessionLink(validId).Contains(validId) && adapter.SessionLink("") == "",
                $"contract({adapter.Id}): deep link generation");

        // Permission ceiling contract
        var readOnly = new Preferences { DelegationPermission = "read-only" }
            .Update(adapter.Id, new ProviderSettings { HostEnabled = true, TargetEnabled = true, AccessLimit = adapter.EditAccessLimit, SandboxShell = true });
        Check(!readOnly.AllowsEdits(adapter) && !readOnly.FullAccess(adapter) && !readOnly.UseShell(adapter) && readOnly.Access(adapter) == "read-only",
            $"contract({adapter.Id}): global read-only blocks edits, full-access and sandbox shell");

        var full = new Preferences { DelegationPermission = "full-access" }
            .Update(adapter.Id, new ProviderSettings { HostEnabled = true, TargetEnabled = true, AccessLimit = adapter.EditAccessLimit });
        Check(full.FullAccess(adapter) && full.AllowsEdits(adapter) && full.WriteMode(adapter) == "full-access",
            $"contract({adapter.Id}): full-access capability mapping");

        var capped = full.Update(adapter.Id, full.For(adapter.Id) with { AccessLimit = "read-only" });
        Check(!capped.FullAccess(adapter) && !capped.AllowsEdits(adapter),
            $"contract({adapter.Id}): per-assistant read-only cap overrides global full-access");
    }

    public static void RunPure(string home)
    {
        var sandbox = Directory.CreateDirectory(Path.Combine(home, "contract-tests")).FullName;

        // 1. Verify contract across every built-in adapter
        foreach (var adapter in AgentRegistry.All)
            VerifyContract(adapter, sandbox);

        // 2. Verify legacy ClaudeSandboxShell migration into ProviderSettings.SandboxShell
        var originalHome = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        var migDir = Directory.CreateDirectory(Path.Combine(sandbox, "legacy-mig")).FullName;
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", migDir);
        try
        {
            File.WriteAllText(Preferences.FilePath, """{"Version":2,"ClaudeSandboxShell":true}""");
            var loaded = Preferences.Load(out var warn);
            Check(warn == null && loaded.For("claude").SandboxShell && loaded.ClaudeSandboxShell,
                "legacy ClaudeSandboxShell migrates automatically to ProviderSettings.SandboxShell");
        }
        finally { Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", originalHome); }

        // 3. Verify PlatformDirectoryOpener rejects unsafe / out-of-root paths
        var projRoot = Directory.CreateDirectory(Path.Combine(sandbox, "ProjA")).FullName;
        var outside = Path.Combine(sandbox, "ProjA2", "secret.txt");
        Check(!PlatformDirectoryOpener.Default.RevealInDirectory(outside, projRoot, false, out _),
            "PlatformDirectoryOpener rejects sibling prefix-collision path");
        Check(!PlatformDirectoryOpener.Default.OpenDirectory("relative\\dir", false, out _),
            "PlatformDirectoryOpener rejects relative directory");
        Check(!PlatformDirectoryOpener.Default.OpenDirectory(projRoot + "\" /c calc", false, out _),
            "PlatformDirectoryOpener rejects quotes in path");

        // 4. Virtual / example adapter proof (pure Core layer)
        var demo = new DemoAgentAdapter();
        using (AgentRegistry.UseScoped(demo))
        {
            VerifyContract(demo, sandbox);

            // Stream parser progress + partial text
            var parser = demo.CreateStreamParser();
            using (var delta = JsonDocument.Parse("""{"type":"delta","text":"hello "}"""))
                Check(parser.Feed(delta.RootElement, """{"type":"delta","text":"hello "}""") && parser.PartialText == "hello ",
                    "virtual adapter stream parser tracks progress and partial text");
            var sid = Guid.NewGuid().ToString();
            var doneLine = JsonSerializer.Serialize(new { type = "done", session_id = sid, answer = "ok" });
            using (var done = JsonDocument.Parse(doneLine))
                Check(parser.Feed(done.RootElement, doneLine) && parser.Complete && demo.Parse(parser.Output) == (sid, "ok"),
                    "virtual adapter parses final result");

            // History deep link & resume roundtrip without changing History.cs
            var dbDir = Directory.CreateDirectory(Path.Combine(sandbox, "demo-db")).FullName;
            var turn = new Turn(Guid.NewGuid().ToString(), demo.Id, sid, projRoot, 1000, "hello", "ok", "已完成",
                Source: demo.Id, SourceSessionId: sid, Write: true, SandboxShell: true);
            Check(turn.SessionLink == "demo://threads/" + sid && turn.SourceLink == "demo://threads/" + sid && turn.Access == "sandbox-shell",
                "History Turn deep link and Access work for dynamically registered adapter");
            using (var db = new History(dbDir))
            {
                db.Save(turn);
                Check(db.CanResume(demo.Id, sid, projRoot, write: true, source: demo.Id, sandboxShell: true),
                    "History CanResume works for dynamically registered adapter");
            }

            // SkillSetup generates routes to/from virtual adapter
            var pref = new Preferences().Update(demo.Id, new ProviderSettings { HostEnabled = true, TargetEnabled = true });
            var skills = SkillSetup.For(pref, sandbox, Path.Combine(sandbox, "agent-rally-cli.exe"));
            Check(skills.Any(s => s.Target == demo.Id) && skills.Any(s => s.Source == demo.Id) && skills.All(s => !s.Conflict),
                "SkillSetup dynamically routes to/from new adapter without root conflicts");
        }
        Check(!AgentRegistry.TryGet(demo.Id, out _), "scoped virtual adapter cleanly unregistered");
    }

    public static void RunWpf(string home, bool english)
    {
        var originalHome = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        var originalLang = Environment.GetEnvironmentVariable("AGENT_RALLY_LANG");
        var sandbox = Directory.CreateDirectory(Path.Combine(home, "contract-wpf-" + (english ? "en" : "zh"))).FullName;
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", sandbox);
        Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", english ? "en" : "zh");

        var demo = new DemoAgentAdapter();
        try
        {
            using (AgentRegistry.UseScoped(demo))
            {
                var pref = new Preferences
                {
                    SetupCompleted = true,
                    SetupVersion = Preferences.CurrentSetupVersion,
                    RefreshSeconds = 0
                }.Update(demo.Id, new ProviderSettings { HostEnabled = true, TargetEnabled = true, AccessLimit = "file-edit", SandboxShell = true });
                pref.Save();

                var vm = new WorkspaceViewModel
                {
                    Home = sandbox,
                    Find = (_, _) => null,
                    Detect = (_, _, _) => Task.FromResult(new ToolReport("1.0.0", true, [new("demo-1", "Demo 1")]))
                };
                var win = new MainWindow(vm)
                {
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -16000,
                    Top = -16000,
                    Width = 1040,
                    Height = 680
                };
                void Flush()
                {
                    win.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    win.UpdateLayout();
                }

                win.Show();
                try
                {
                    Flush();
                    // Open Settings -> Connections (index 2) and verify Demo Agent is rendered dynamically
                    ((Button)win.FindName("PreferencesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Flush();
                    var sections = (StackPanel)win.FindName("Sections");
                    var form = (StackPanel)win.FindName("Form");

                    ((Button)sections.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Flush();
                    var checks = FindVisualChildren<CheckBox>(form).ToArray();
                    Check(checks.Any(c => c.Name == "Host_demo_agent") && checks.Any(c => c.Name == "Target_demo_agent"),
                        "Connections panel dynamically renders role checkboxes for new adapter");

                    // Open Settings -> Collaboration (index 4) and verify Access & SandboxShell controls for Demo Agent
                    ((Button)sections.Children[4]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Flush();
                    var combos = FindVisualChildren<ComboBox>(form).ToArray();
                    var collabChecks = FindVisualChildren<CheckBox>(form).ToArray();
                    Check(combos.Any(c => c.Name == "Access_demo_agent") &&
                        collabChecks.Any(c => c.Name == "SandboxShell_demo_agent"),
                        "Collaboration panel dynamically renders Access and SandboxShell controls for new adapter");

                    // Open Guide -> Step 1 and verify AssistantPicker renders all 4 assistants dynamically
                    ((Button)sections.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Flush();
                    var openGuide = FindVisualChildren<Button>(form).Single(b => b.Name == "OpenGuide");
                    openGuide.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Flush();
                    var guideChecks = FindVisualChildren<CheckBox>(form).ToArray();
                    Check(guideChecks.Count(c => c.Name.StartsWith("Choose_")) == 4 &&
                        guideChecks.Any(c => c.Name == "Choose_demo_agent"),
                        "Setup Guide dynamically renders 4 assistants including new adapter");
                }
                finally { win.Close(); }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", originalHome);
            Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", originalLang);
        }
    }

    static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T self) yield return self;
        var count = VisualTreeHelper.GetChildrenCount(root);
        if (count > 0)
        {
            for (int i = 0; i < count; i++)
                foreach (var child in FindVisualChildren<T>(VisualTreeHelper.GetChild(root, i)))
                    yield return child;
            yield break;
        }
        foreach (var logical in LogicalTreeHelper.GetChildren(root))
            if (logical is DependencyObject dep)
                foreach (var child in FindVisualChildren<T>(dep))
                    yield return child;
    }
}
