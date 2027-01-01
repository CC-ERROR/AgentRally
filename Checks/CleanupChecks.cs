using AgentRally.Core;
using Desktop;
using System.Diagnostics;
using System.IO;

static class CleanupChecks
{
    public static void Run(string temp)
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }
        var home = Directory.CreateDirectory(Path.Combine(temp, "cleanup")).FullName;
        var previous = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", home);
        try
        {
            var vm = new WorkspaceViewModel { Home = home, CliPath = Environment.ProcessPath!, Find = (_, _) => null };
            vm.Load();
            var storage = Path.Combine(home, "custom");
            vm.Draft = vm.Saved.Update("opencode", new() { HostEnabled = true, TargetEnabled = true }) with { Storage = storage };
            vm.Save();
            var skills = vm.Skills();
            foreach (var skill in skills) skill.Install();
            File.AppendAllText(skills[0].FileName, "custom");
            var foreign = skills[1] with { Executable = Path.Combine(home, "another", "agent-rally.exe") };
            ManagedSkill.Install(foreign.Root, foreign.Name, foreign.Render(), true);
            vm.Draft = vm.Saved.Update("claude", new()).Update("opencode", new());
            vm.Save();
            Check(vm.DisabledSkills().Count(s => s.Source == "opencode" || s.Target == "opencode") == 6,
                "all six OpenCode skills remain removable after opt-out");
            using (var db = new History(storage))
            {
                db.Save(new Turn("a", "codex", "s", home, 1, "q", "a", "已完成", Write: true, SourceSessionTitle: "title"));
                db.SaveLayout("", "{}");
            }
            var keep = Path.Combine(storage, "keep.txt");
            File.WriteAllText(keep, "keep");
            using (ActivityGuard.Enter(false))
            using (ActivityGuard.Enter(false))
            using (ActivityGuard.EnterStorage(false, storage))
            {
                try
                {
                    Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", Path.Combine(temp, "other"));
                    using var independent = ActivityGuard.Enter(true);
                    try { using var shared = ActivityGuard.EnterStorage(true, storage); throw new Exception("shared database unprotected"); }
                    catch (IOException) { }
                    var alias = Path.Combine(home, ".");
                    Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", OperatingSystem.IsWindows() ? alias.ToUpperInvariant() : alias);
                    try { using var same = ActivityGuard.Enter(true); throw new Exception("profile alias bypassed guard"); }
                    catch (IOException) { }
                }
                finally { Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", home); }
                Console.WriteLine("PASS independent profiles, shared storage and normalized profile aliases");
                try { vm.CleanUp(true, true, true); throw new Exception("busy cleanup"); }
                catch (IOException) { }
                Check(File.Exists(Preferences.FilePath) && File.Exists(skills[1].FileName), "busy task protected");
            }
            var skipped = vm.CleanUp(true, false, false);
            Check(skipped.Count == 2 && File.Exists(skills[0].FileName) && File.Exists(foreign.FileName) &&
                skills.Skip(2).All(s => !File.Exists(s.FileName)),
                "remove managed and disabled skills only");
            Check(File.Exists(Preferences.FilePath) && History.ReadExisting(storage).Count == 1, "retain personal data");
            vm.CleanUp(false, false, true);
            Check(History.ReadExisting(storage, out var layout).Count == 0 && layout == "" &&
                File.Exists(keep) && File.Exists(Preferences.FilePath), "clear only active history");
            vm.CleanUp(false, true, false);
            Check(!File.Exists(Preferences.FilePath) && File.Exists(keep), "explicit settings removal");
            using (ActivityGuard.Enter(true))
            {
                try { using var ask = ActivityGuard.Enter(false); throw new Exception("ask allowed during cleanup"); }
                catch (IOException) { }
            }
            Console.WriteLine("PASS cleanup, active tasks, custom files, disabled skills and history");
            VerifyNativeSessionCleanup(temp);
        }
        finally { Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", previous); }
    }

    static void VerifyNativeSessionCleanup(string temp)
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }
        var root = Directory.CreateDirectory(Path.Combine(temp, "native-cleanup")).FullName;
        var claudeConfig = Directory.CreateDirectory(Path.Combine(root, "claude-config")).FullName;
        var prevClaudeDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var prevCleanLog = Environment.GetEnvironmentVariable("AGENT_RALLY_CLEAN_LOG");
        var prevCleanMode = Environment.GetEnvironmentVariable("AGENT_RALLY_CLEAN_MODE");
        var prevHome = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        try
        {
            // 1. Claude Code exact-UUID filesystem cleanup and safety guards
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", claudeConfig);
            var claudeId = Guid.NewGuid().ToString();
            var keepId = Guid.NewGuid().ToString();
            var hostOriginId = Guid.NewGuid().ToString();

            var projDir = Directory.CreateDirectory(Path.Combine(claudeConfig, "projects", "demo-proj")).FullName;
            var memoryFile = Path.Combine(Directory.CreateDirectory(Path.Combine(projDir, "memory")).FullName, "MEMORY.md");
            File.WriteAllText(memoryFile, "keep memory");
            var settingsFile = Path.Combine(claudeConfig, "settings.json");
            var historyFile = Path.Combine(claudeConfig, "history.jsonl");
            File.WriteAllText(settingsFile, "{}");
            File.WriteAllText(historyFile, "{\"sessionId\":\"" + claudeId + "\"}\n");

            void SeedClaudeSession(string id)
            {
                File.WriteAllText(Path.Combine(projDir, id + ".jsonl"), "{}");
                var sub = Directory.CreateDirectory(Path.Combine(projDir, id, "subagents")).FullName;
                File.WriteAllText(Path.Combine(sub, "a.jsonl"), "{}");
                var envDir = Directory.CreateDirectory(Path.Combine(claudeConfig, "session-env", id)).FullName;
                File.WriteAllText(Path.Combine(envDir, "env.sh"), "");
                var fhDir = Directory.CreateDirectory(Path.Combine(claudeConfig, "file-history", id)).FullName;
                File.WriteAllText(Path.Combine(fhDir, "v1"), "");
                var taskDir = Directory.CreateDirectory(Path.Combine(claudeConfig, "tasks", id)).FullName;
                File.WriteAllText(Path.Combine(taskDir, "t1.json"), "{}");
                var todosDir = Directory.CreateDirectory(Path.Combine(claudeConfig, "todos")).FullName;
                File.WriteAllText(Path.Combine(todosDir, id + "-agent-1.json"), "[]");
                var debugDir = Directory.CreateDirectory(Path.Combine(claudeConfig, "debug")).FullName;
                File.WriteAllText(Path.Combine(debugDir, id + ".txt"), "log");
            }
            SeedClaudeSession(claudeId);
            SeedClaudeSession(keepId);
            SeedClaudeSession(hostOriginId);

            var claude = Assistants.Get("claude");
            Check(claude.DeleteNativeSessionAsync(null, claudeId, default).GetAwaiter().GetResult() == null,
                "Claude native cleanup succeeds without CLI exe");
            Check(!File.Exists(Path.Combine(projDir, claudeId + ".jsonl")) &&
                !Directory.Exists(Path.Combine(projDir, claudeId)) &&
                !Directory.Exists(Path.Combine(claudeConfig, "session-env", claudeId)) &&
                !Directory.Exists(Path.Combine(claudeConfig, "file-history", claudeId)) &&
                !Directory.Exists(Path.Combine(claudeConfig, "tasks", claudeId)) &&
                !File.Exists(Path.Combine(claudeConfig, "todos", claudeId + "-agent-1.json")) &&
                !File.Exists(Path.Combine(claudeConfig, "debug", claudeId + ".txt")),
                "Claude native cleanup removes all target UUID files and folders");
            Check(File.Exists(Path.Combine(projDir, keepId + ".jsonl")) &&
                Directory.Exists(Path.Combine(claudeConfig, "session-env", keepId)) &&
                File.Exists(memoryFile) && File.Exists(settingsFile) && File.Exists(historyFile),
                "Claude native cleanup preserves sibling sessions, memory, settings and history.jsonl");
            Check(claude.DeleteNativeSessionAsync(null, claudeId, default).GetAwaiter().GetResult() == null,
                "Claude native cleanup is idempotent when already gone");
            Check(claude.DeleteNativeSessionAsync(null, "../" + keepId, default).GetAwaiter().GetResult() == null &&
                File.Exists(Path.Combine(projDir, keepId + ".jsonl")),
                "Claude native cleanup ignores invalid non-UUID IDs");

            // Junction/reparse-point safety check on Windows
            if (OperatingSystem.IsWindows())
            {
                var linkedId = Guid.NewGuid().ToString();
                var external = Directory.CreateDirectory(Path.Combine(root, "external-target")).FullName;
                var canary = Path.Combine(external, "canary.txt");
                File.WriteAllText(canary, "intact");
                var junction = Path.Combine(claudeConfig, "session-env", linkedId);
                using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{external}\"")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
                mklink.WaitForExit(5000);
                if (mklink.ExitCode == 0 && Directory.Exists(junction))
                {
                    Check(!AgentRally.Markdown.SafeLocalFileLink.TryResolve(
                        new Uri(Path.Combine(junction, "canary.txt")).AbsoluteUri, claudeConfig, out _),
                        "project file links reject a junction to an external folder");
                    var linkedErr = claude.DeleteNativeSessionAsync(null, linkedId, default).GetAwaiter().GetResult();
                    Check(linkedErr != null && File.Exists(canary) && File.ReadAllText(canary) == "intact",
                        "Claude native cleanup skips linked directory without touching target");
                    Directory.Delete(junction, false);
                }
            }

            if (!OperatingSystem.IsWindows())
            {
                var link = Path.Combine(claudeConfig, "linked-project");
                Directory.CreateSymbolicLink(link, root);
                try
                {
                    Check(!AgentRally.Markdown.SafeLocalFileLink.IsWithinRoot(Path.Combine(link, "missing"), claudeConfig),
                        "project file links reject an intermediate symlink");
                }
                finally { Directory.Delete(link); }
            }

            // Invalid relative CLAUDE_CONFIG_DIR rejected safely
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", "relative-claude-dir");
            Check(claude.DeleteNativeSessionAsync(null, keepId, default).GetAwaiter().GetResult() != null,
                "Claude native cleanup rejects relative CLAUDE_CONFIG_DIR");
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", claudeConfig);

            // 1b. Antigravity CLI brain/<uuid> cleanup and safety guards
            var agyDataDir = Directory.CreateDirectory(Path.Combine(root, "agy-cli")).FullName;
            var agyBrainTarget = Guid.NewGuid().ToString();
            var agyBrainKeep = Guid.NewGuid().ToString();
            var targetLogs = Directory.CreateDirectory(Path.Combine(agyDataDir, "brain", agyBrainTarget, ".system_generated", "logs")).FullName;
            File.WriteAllText(Path.Combine(targetLogs, "transcript.jsonl"), "{\"content\":\"secret\"}");
            var keepLogs = Directory.CreateDirectory(Path.Combine(agyDataDir, "brain", agyBrainKeep)).FullName;
            File.WriteAllText(Path.Combine(keepLogs, "keep.txt"), "keep");
            var sharedMedia = Directory.CreateDirectory(Path.Combine(agyDataDir, "brain", "tempmediaStorage")).FullName;
            File.WriteAllText(Path.Combine(sharedMedia, "img.png"), "png");

            Check(Antigravity.CleanBrainDirectory(agyDataDir, agyBrainTarget) == null &&
                !Directory.Exists(Path.Combine(agyDataDir, "brain", agyBrainTarget)) &&
                File.Exists(Path.Combine(keepLogs, "keep.txt")) &&
                File.Exists(Path.Combine(sharedMedia, "img.png")),
                "Antigravity brain cleanup deletes target UUID folder while preserving siblings and shared dirs");
            Check(Antigravity.CleanBrainDirectory(agyDataDir, agyBrainTarget) == null,
                "Antigravity brain cleanup is idempotent");
            Check(Antigravity.CleanBrainDirectory(agyDataDir, "../" + agyBrainKeep) == null &&
                File.Exists(Path.Combine(keepLogs, "keep.txt")),
                "Antigravity brain cleanup ignores invalid non-UUID IDs");

            if (OperatingSystem.IsWindows())
            {
                var linkedAgyId = Guid.NewGuid().ToString();
                var external = Directory.CreateDirectory(Path.Combine(root, "agy-external-target")).FullName;
                var canary = Path.Combine(external, "canary.txt");
                File.WriteAllText(canary, "intact");
                var junction = Path.Combine(agyDataDir, "brain", linkedAgyId);
                using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{external}\"")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
                mklink.WaitForExit(5000);
                if (mklink.ExitCode == 0 && Directory.Exists(junction))
                {
                    var linkedErr = Antigravity.CleanBrainDirectory(agyDataDir, linkedAgyId);
                    Check(linkedErr != null && File.Exists(canary) && File.ReadAllText(canary) == "intact",
                        "Antigravity brain cleanup skips linked directory without touching target");
                    Directory.Delete(junction, false);
                }
            }

            // 2. Codex & Antigravity CLI native cleanup + error/not-found handling
            var fakeExe = Environment.ProcessPath!;
            var isChecksHost = Path.GetFileNameWithoutExtension(fakeExe).Equals("Checks", StringComparison.OrdinalIgnoreCase);
            if (isChecksHost)
            {
                var cleanLog = Path.Combine(root, "clean.log");
                Environment.SetEnvironmentVariable("AGENT_RALLY_CLEAN_LOG", cleanLog);
                Environment.SetEnvironmentVariable("AGENT_RALLY_CLEAN_MODE", null);

                var codexId = Guid.NewGuid().ToString();
                var agyId = Guid.NewGuid().ToString();
                var codex = Assistants.Get("codex");
                var agy = Assistants.Get("antigravity");

                Check(codex.DeleteNativeSessionAsync(fakeExe, codexId, default).GetAwaiter().GetResult() == null,
                    "Codex native cleanup invokes delete --force <uuid>");
                Check(agy.DeleteNativeSessionAsync(fakeExe, agyId, default).GetAwaiter().GetResult() == null,
                    "Antigravity native cleanup invokes conversations clean --yes <uuid>");
                var logged = File.ReadAllText(cleanLog);
                Check(logged.Contains($"delete --force {codexId}") && logged.Contains($"conversations clean --yes {agyId}"),
                    "Codex and Antigravity received exact cleanup arguments");

                Environment.SetEnvironmentVariable("AGENT_RALLY_CLEAN_MODE", "not-found");
                Check(agy.DeleteNativeSessionAsync(fakeExe, agyId, default).GetAwaiter().GetResult() == null,
                    "Antigravity treats not-found native conversation as already clean");
                Environment.SetEnvironmentVariable("AGENT_RALLY_CLEAN_MODE", "fail");
                Check(codex.DeleteNativeSessionAsync(fakeExe, codexId, default).GetAwaiter().GetResult() != null &&
                    agy.DeleteNativeSessionAsync(fakeExe, agyId, default).GetAwaiter().GetResult() != null,
                    "Codex and Antigravity surface real CLI deletion errors");
                Environment.SetEnvironmentVariable("AGENT_RALLY_CLEAN_MODE", null);
                Check(codex.DeleteNativeSessionAsync(null, codexId, default).GetAwaiter().GetResult() == "CLI not found" &&
                    agy.DeleteNativeSessionAsync(null, agyId, default).GetAwaiter().GetResult() == "CLI not found",
                    "Missing CLI reports non-blocking failure");

                // 3. End-to-end StoreLayout + DeleteNativeSessionsAsync & CleanUpAsync
                var homeDir = Directory.CreateDirectory(Path.Combine(root, "home")).FullName;
                Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", homeDir);
                File.WriteAllText(cleanLog, "");

                var claudeTurnId = Guid.NewGuid().ToString();
                SeedClaudeSession(claudeTurnId);
                var codexTurn = new Turn(Guid.NewGuid().ToString(), "codex", codexId, root, 10, "q1", "a1", "已完成",
                    Source: "claude", SourceSessionId: hostOriginId);
                var agyTurn = new Turn(Guid.NewGuid().ToString(), "antigravity", agyId, root, 20, "q2", "a2", "已完成",
                    Source: "codex", SourceSessionId: hostOriginId);
                var claudeTurn = new Turn(Guid.NewGuid().ToString(), "claude", claudeTurnId, root, 30, "q3", "a3", "已完成",
                    Source: "codex", SourceSessionId: hostOriginId);
                var oc = new Turn(Guid.NewGuid().ToString(), "opencode", "ses_Case01", root, 40, "q4", "a4", "已完成",
                    Source: "codex", SourceSessionId: hostOriginId);
                var ocSource = codexTurn with { Key = Guid.NewGuid().ToString(), Session = Guid.NewGuid().ToString(),
                    Source = "opencode", SourceSessionId = "ses_HostOnly" };

                using (var db = new History(homeDir))
                {
                    db.Save(codexTurn);
                    db.Save(agyTurn);
                    db.Save(claudeTurn);
                    db.Save(oc);
                    db.Save(oc with { Key = Guid.NewGuid().ToString(), Started = 41 });
                    db.Save(oc with { Key = Guid.NewGuid().ToString(), Session = "ses_case01", Started = 42 });
                    db.Save(ocSource);
                }

                var vm = new WorkspaceViewModel
                {
                    Home = homeDir,
                    CliPath = fakeExe,
                    Find = (id, _) => id == "antigravity" ? null : fakeExe
                };
                vm.Load();
                vm.Refresh();

                // Single conversation deletion removes DB row + Codex native session, leaving host origin untouched
                vm.Tree.Forget([codexTurn]);
                var removedOne = vm.StoreLayout([codexTurn], 1);
                Check(removedOne.Count == 1 && removedOne[0] == new NativeSessionRef("codex", codexId),
                    "StoreLayout returns deleted recipient session ref only");
                var oneFailures = vm.DeleteNativeSessionsAsync(removedOne).GetAwaiter().GetResult();
                Check(oneFailures.Count == 0 && File.ReadAllText(cleanLog).Contains($"delete --force {codexId}") &&
                    File.Exists(Path.Combine(projDir, hostOriginId + ".jsonl")),
                    "Deleting conversation cleans recipient native session without touching host conversation");

                // Clear history removes remaining DB rows, cleans Claude files, and reports missing Antigravity CLI cleanly
                var outcome = vm.CleanUpAsync(false, false, true).GetAwaiter().GetResult();
                var ocDeletes = File.ReadAllLines(cleanLog + ".opencode").Order(StringComparer.Ordinal);
                Check(ocDeletes.SequenceEqual(["session delete --standalone ses_Case01", "session delete --standalone ses_case01"]) &&
                    !File.ReadAllText(cleanLog).Contains(ocSource.SourceSessionId),
                    "OpenCode cleanup deduplicates exact IDs only and preserves source conversations");
                Check(History.ReadExisting(homeDir).Count == 0 &&
                    !File.Exists(Path.Combine(projDir, claudeTurnId + ".jsonl")) &&
                    File.Exists(Path.Combine(projDir, hostOriginId + ".jsonl")) &&
                    outcome.NativeFailures.Count == 1 &&
                    outcome.NativeFailures[0].Target == "antigravity" &&
                    outcome.NativeFailures[0].Session == agyId,
                    "CleanUpAsync clears DB, removes Claude native files, preserves host chat, and reports missing CLI: " +
                    string.Join(", ", outcome.NativeFailures));
            }
            Console.WriteLine("PASS native session cleanup across all four assistants");
        }
        finally
        {
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", prevClaudeDir);
            Environment.SetEnvironmentVariable("AGENT_RALLY_CLEAN_LOG", prevCleanLog);
            Environment.SetEnvironmentVariable("AGENT_RALLY_CLEAN_MODE", prevCleanMode);
            Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", prevHome);
        }
    }
}
