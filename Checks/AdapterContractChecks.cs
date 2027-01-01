using AgentRally.Core;
using Avalonia.Controls;
using Desktop;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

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

    sealed class DemoAgentAdapter(string key = "demo-agent", AgentCapabilities? capabilities = null,
        bool host = true, bool target = true) : Assistant(
        key, "Demo Agent", key, $".{key}/skills", "https://example.com/demo-agent")
    {
        public override string DeepLinkTemplate => "demo://threads/{id}";
        public override string SourceSessionEnvVar => "DEMO_AGENT_SESSION_ID";
        public override IReadOnlyList<string> KeptEnvironmentPrefixes => ["DEMO_AGENT_"];
        public override bool ValidSourceSession(string id) => id.StartsWith("thread-") || base.ValidSourceSession(id);
        public override bool CanHost => host;
        public override bool Callable => target;
        public override AgentCapabilities Capabilities => capabilities ??
            (AgentCapabilities.ReadOnly | AgentCapabilities.FileEdit | AgentCapabilities.SandboxShell | AgentCapabilities.FullAccess);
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

        var parser = adapter.CreateStreamParser();
        using (var hb = JsonDocument.Parse("""{"type":"ping","event":"heartbeat"}"""))
            Check(!parser.Feed(hb.RootElement, """{"type":"ping","event":"heartbeat"}"""),
                $"contract({adapter.Id}): stream parser ignores heartbeat noise");

        var quotaErr = adapter.CreateError(1, "", "\x1b[31m429 Rate limit exceeded Bearer super-secret-token-12345\x1b[0m");
        Check(quotaErr.Code == "quota" && !quotaErr.Message.Contains("super-secret-token") && !quotaErr.Message.Contains("\x1b"),
            $"contract({adapter.Id}): error redacts secrets, strips ANSI and classifies quota");
        var authErr = adapter.CreateError(1, "", "401 Unauthorized sk-secretkey1234567890123");
        Check(authErr.Code == "auth" && !authErr.Message.Contains("sk-secretkey"),
            $"contract({adapter.Id}): error classifies auth and redacts API key");

        var validId = adapter.Id == "opencode" ? "ses_d34d3d0d2ffelAzwbjPi28FkOH" : Guid.NewGuid().ToString();
        Check(adapter.ValidSession(validId) && !adapter.ValidSession("not-a-uuid"),
            $"contract({adapter.Id}): session ID validation");
        if (adapter.DeepLinkTemplate.Length > 0)
            Check(adapter.SessionLink(validId).Contains(validId) && adapter.SessionLink("") == "",
                $"contract({adapter.Id}): deep link generation");

        var readOnly = new Preferences { DelegationPermission = "read-only" }
            .Update(adapter.Id, new ProviderSettings { HostEnabled = true, TargetEnabled = true, AccessLimit = adapter.EditAccessLimit, SandboxShell = true });
        Check(!readOnly.AllowsEdits(adapter) && !readOnly.FullAccess(adapter) && !readOnly.UseShell(adapter) && readOnly.Access(adapter) == "read-only",
            $"contract({adapter.Id}): global read-only blocks edits, full-access and sandbox shell");

        var full = new Preferences { DelegationPermission = "full-access" }
            .Update(adapter.Id, new ProviderSettings { HostEnabled = true, TargetEnabled = true, AccessLimit = adapter.EditAccessLimit });
        Check(full.FullAccess(adapter) == adapter.SupportsFullAccess &&
            full.AllowsEdits(adapter) == (adapter.CanEdit || adapter.SupportsFullAccess) &&
            full.WriteMode(adapter) == (adapter.SupportsFullAccess ? "full-access" : adapter.CanEdit ? adapter.EditMode : "read-only"),
            $"contract({adapter.Id}): full-access capability mapping");

        var capped = full.Update(adapter.Id, full.For(adapter.Id) with { AccessLimit = "read-only" });
        Check(!capped.FullAccess(adapter) && !capped.AllowsEdits(adapter),
            $"contract({adapter.Id}): per-assistant read-only cap overrides global full-access");
    }

    static void VerifyLargeRegistry(string home)
    {
        var original = AgentRegistry.All;
        var scopes = new Stack<IDisposable>();
        try
        {
            var agents = Enumerable.Range(0, 24).Select(i => new DemoAgentAdapter($"test-{i}",
                AgentCapabilities.ReadOnly, host: i != 0, target: i != 1)).ToArray();
            foreach (var agent in agents) scopes.Push(AgentRegistry.UseScoped(agent));
            var settings = new Preferences { DelegationPermission = "full-access" };
            var skills = SkillSetup.For(settings, home, Path.Combine(home, SkillLauncher.CliFileName));
            var hosts = AgentRegistry.All.Where(a => a.Defaults.HostEnabled).ToArray();
            var targets = AgentRegistry.All.Where(a => a.Defaults.TargetEnabled).ToArray();
            Check(skills.Length == hosts.Length * targets.Length - hosts.Intersect(targets).Count() &&
                skills.Select(s => (s.Source, s.Target)).Distinct().Count() == skills.Length &&
                skills.All(s => !s.Conflict && s.Source != s.Target && s.Source != "test-0" && s.Target != "test-1"),
                "many registered adapters honor receive-only and send-only roles without duplicate routes");
            Check(agents.All(a => !settings.FullAccess(a) && !settings.AllowsEdits(a) &&
                !SettingsLogic.EvaluatePermission(a, settings, null).CanSelect),
                "read-only adapters stay read-only even under global full access");
            var newer = new DemoAgentAdapter("test-23");
            AgentRegistry.Unregister(newer.Id);
            using var replacement = AgentRegistry.UseScoped(newer);
            scopes.Pop().Dispose();
            Check(AgentRegistry.Get(newer.Id) == newer, "disposing an older scope preserves the replacement adapter");
            bool rejected = false;
            try { using var invalid = AgentRegistry.UseScoped(new DemoAgentAdapter("../invalid")); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "registry rejects IDs unsuitable for skill paths");
        }
        finally { while (scopes.TryPop(out var scope)) scope.Dispose(); }
        Check(AgentRegistry.All.SequenceEqual(original), "adapter scopes preserve the built-in catalog");
    }

    public static void RunPure(string home)
    {
        VerifyLargeRegistry(home);
        var sandbox = Directory.CreateDirectory(Path.Combine(home, "contract-tests")).FullName;

        // 1. Verify contract across every built-in adapter
        foreach (var adapter in AgentRegistry.All)
            VerifyContract(adapter, sandbox);

        // 1b. Verify Claude Code macOS/Linux native OS sandbox arguments & fail-closed JSON (v0.9.0)
        var unixStart = new ProcessStartInfo();
        ClaudeCode.ConfigureUnixNativeSandboxArgs(unixStart);
        Check(unixStart.ArgumentList.Contains("--restricted") &&
            unixStart.ArgumentList.Contains("--safe-mode") &&
            unixStart.ArgumentList.Contains("Read,Glob,Grep,Edit,Write,Bash") &&
            unixStart.ArgumentList.Contains("--strict-mcp-config"),
            "ClaudeCode Unix native sandbox configures --restricted with Bash and --safe-mode");
        using (var doc = JsonDocument.Parse(ClaudeCode.UnixNativeSandboxSettingsJson))
        {
            var sb = doc.RootElement.GetProperty("sandbox");
            Check(sb.GetProperty("enabled").GetBoolean() &&
                sb.GetProperty("failIfUnavailable").GetBoolean() &&
                !sb.GetProperty("allowUnsandboxedCommands").GetBoolean() &&
                sb.GetProperty("autoAllowBashIfSandboxed").GetBoolean() &&
                sb.GetProperty("network").GetProperty("allowedDomains").GetArrayLength() == 0 &&
                sb.GetProperty("filesystem").GetProperty("denyRead").GetArrayLength() >= 2,
                "ClaudeCode Unix native sandbox JSON enforces fail-closed isolation and empty network allowlist");
        }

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
        Check(!PlatformDirectoryOpener.Default.OpenDirectory("relative/dir", false, out _),
            "PlatformDirectoryOpener rejects relative directory");
        Check(!PlatformDirectoryOpener.Default.OpenDirectory(projRoot + "\" /c calc", false, out _),
            "PlatformDirectoryOpener rejects quotes in path");

        // 4. Virtual / example adapter proof (pure Core layer)
        var demo = new DemoAgentAdapter();
        using (AgentRegistry.UseScoped(demo))
        {
            VerifyContract(demo, sandbox);
            Check(AgentRegistry.ValidSourceSession(demo.Id, "thread-42") &&
                !AgentRegistry.ValidSourceSession("codex", "thread-42") &&
                !AgentRegistry.ValidSourceSession(demo.Id, "thread-42\n"),
                "source session validation follows each adapter's format");
            Check(!demo.ShouldStripEnvironmentVariable("DEMO_AGENT_TOKEN") &&
                demo.ShouldStripEnvironmentVariable(demo.SourceSessionEnvVar) &&
                AgentRegistry.Get("codex").ShouldStripEnvironmentVariable("DEMO_AGENT_TOKEN"),
                "registered provider environment stays isolated and session IDs are never inherited");

            var parser = demo.CreateStreamParser();
            using (var delta = JsonDocument.Parse("""{"type":"delta","text":"hello "}"""))
                Check(parser.Feed(delta.RootElement, """{"type":"delta","text":"hello "}""") && parser.PartialText == "hello ",
                    "virtual adapter stream parser tracks progress and partial text");
            var sid = Guid.NewGuid().ToString();
            var doneLine = JsonSerializer.Serialize(new { type = "done", session_id = sid, answer = "ok" });
            using (var done = JsonDocument.Parse(doneLine))
                Check(parser.Feed(done.RootElement, doneLine) && parser.Complete && demo.Parse(parser.Output) == (sid, "ok"),
                    "virtual adapter parses final result");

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

            var pref = new Preferences().Update(demo.Id, new ProviderSettings { HostEnabled = true, TargetEnabled = true });
            var skills = SkillSetup.For(pref, sandbox, Path.Combine(sandbox, SkillLauncher.CliFileName));
            Check(skills.Any(s => s.Target == demo.Id) && skills.Any(s => s.Source == demo.Id) && skills.All(s => !s.Conflict),
                "SkillSetup dynamically routes to/from new adapter without root conflicts");
        }
        Check(!AgentRegistry.TryGet(demo.Id, out _), "scoped virtual adapter cleanly unregistered");
    }

    public static void RunUi(string home, bool english)
    {
        AvaloniaHarness.EnsureInitialized();
        Check(AgentRegistry.Display("codex") == "Chat GPT" && AgentRegistry.Get("codex").Command == "codex",
            "Chat GPT display name retains codex command");
        foreach (var id in new[] { "codex", "antigravity", "claude", "opencode" })
        {
            var icon = UiIcons.AssistantIcon(id, 18, _ => Avalonia.Media.Brushes.White);
            Check(icon is Image { Source: not null }, $"bundled assistant icon for {id}");
        }
        Check(UiIcons.AssistantIcon("missing-icon", 18, _ => Avalonia.Media.Brushes.White) is Viewbox,
            "missing assistant icon uses vector fallback");
        var originalHome = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        var originalLang = Environment.GetEnvironmentVariable("AGENT_RALLY_LANG");
        var sandbox = Directory.CreateDirectory(Path.Combine(home, "contract-ui-" + (english ? "en" : "zh"))).FullName;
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
                pref = pref.Update("opencode", new ProviderSettings { TargetEnabled = true });
                pref.Save();

                var vm = new WorkspaceViewModel
                {
                    Home = sandbox,
                    Find = (id, _) => id == "opencode" ? Environment.ProcessPath : null,
                    Detect = (_, _, _) => Task.FromResult(OpenCodeChecks.Catalog)
                };
                var win = new MainWindow(vm) { Width = 1040, Height = 680 };
                win.Show();
                try
                {
                    AvaloniaHarness.Flush(win);
                    AvaloniaHarness.Click(win.FindControl<Button>("PreferencesButton")!);
                    AvaloniaHarness.Flush(win);
                    var sections = win.FindControl<StackPanel>("Sections")!;
                    var form = win.FindControl<StackPanel>("Form")!;

                    // Connections (index 2)
                    AvaloniaHarness.Click((Button)sections.Children[2]);
                    AvaloniaHarness.Flush(win);
                    var checks = AvaloniaHarness.FindAll<CheckBox>(form).ToArray();
                    Check(checks.Any(c => c.Name == "Host_demo_agent") && checks.Any(c => c.Name == "Target_demo_agent"),
                        "Connections panel dynamically renders role checkboxes for new adapter");
                    OpenCodeChecks.Picker(win, vm, form, english);

                    // Collaboration (index 4)
                    AvaloniaHarness.Click((Button)sections.Children[4]);
                    AvaloniaHarness.Flush(win);
                    var combos = AvaloniaHarness.FindAll<ComboBox>(form).ToArray();
                    var collabChecks = AvaloniaHarness.FindAll<CheckBox>(form).ToArray();
                    Check(combos.Any(c => c.Name == "Access_demo_agent") &&
                        collabChecks.Any(c => c.Name == "SandboxShell_demo_agent"),
                        "Collaboration panel dynamically renders Access and SandboxShell controls for new adapter");

                    // Guide -> Step 1
                    AvaloniaHarness.Click((Button)sections.Children[1]);
                    AvaloniaHarness.Flush(win);
                    var openGuide = AvaloniaHarness.FindAll<Button>(form).Single(b => b.Name == "OpenGuide");
                    AvaloniaHarness.Click(openGuide);
                    AvaloniaHarness.Flush(win);
                    var guideChecks = AvaloniaHarness.FindAll<CheckBox>(form).ToArray();
                    Check(guideChecks.Count(c => c.Name != null && c.Name.StartsWith("Choose_")) == AgentRegistry.All.Count &&
                        guideChecks.Any(c => c.Name == "Choose_demo_agent"),
                        "Setup Guide dynamically renders all registered assistants");
                    var filter = AvaloniaHarness.FindAll<TextBox>(form).Single(t => t.Name == "AssistantSearch");
                    var choices = guideChecks.Where(c => c.Name?.StartsWith("Choose_") == true).ToArray();
                    var selected = choices.Select(c => c.IsChecked).ToArray();
                    filter.Text = "DEMO-AGE";
                    AvaloniaHarness.Flush(win);
                    Check(choices.Single(c => c.IsEffectivelyVisible).Name == "Choose_demo_agent",
                        "catalog search matches commands independent of case");
                    filter.Text = "";
                    AvaloniaHarness.Flush(win);
                    Check(choices.All(c => c.IsEffectivelyVisible) && choices.Select(c => c.IsChecked).SequenceEqual(selected),
                        "clearing catalog search restores all choices and preserves selection");
                    OpenCodeChecks.Guide(win, form, english);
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
}
