using AgentRally.Core;
using System.Text.Json;

internal static class OpenCodeSmoke
{
    const string Id = "ses_d34d3d0d2ffelAzwbjPi28FkOH";
    const string Mode = "AGENT_RALLY_TEST_OC";
    const string Version = "AGENT_RALLY_TEST_VERSION";
    const string Saved = "AGENT_RALLY_TEST_OC_SAVED";

    public static int Provider(string[] args, string task)
    {
        var mode = Environment.GetEnvironmentVariable(Mode);
        if (args is ["session", "delete", "--standalone", var deleted])
        {
            File.AppendAllText(Environment.GetEnvironmentVariable("AGENT_RALLY_CLEAN_LOG")!, deleted + "\n");
            if (mode is "gone" or "cleanup-fail" or "quota-cleanup-fail")
            {
                Console.Error.WriteLine(mode == "gone" ? $"Session not found: {deleted}" : "Error: database not found");
                return 1;
            }
            return 0;
        }
        if (args is ["session", "list", "--standalone", "--format", "json", "--max-count", "5000"])
        {
            var item = new { id = Environment.GetEnvironmentVariable(Saved),
                directory = mode == "other-folder" ? Path.GetTempPath() : Environment.CurrentDirectory };
            Console.WriteLine(mode switch
            {
                "missing" => "[]", "invalid-list" => "{", "duplicate" => JsonSerializer.Serialize(new[] { item, item }),
                _ => JsonSerializer.Serialize(new[] { item })
            });
            return 0;
        }
        if (args is not ["run", "--standalone", "--format", "json", "--agent", "rally", "--title",
                "AgentRally", "--model", "probe/mock", "--session", var session] ||
            !Assistants.Get("opencode").ValidSession(session)) return 10;
        var prompt = Console.In.ReadToEnd();
        if (!prompt.StartsWith("Read-only") || !prompt.EndsWith(task) ||
            Environment.GetEnvironmentVariable("OPENAI_API_KEY") != null) return 11;
        using var policy = JsonDocument.Parse(Environment.GetEnvironmentVariable("OPENCODE_CONFIG_CONTENT")!);
        var rules = policy.RootElement.GetProperty("agents").GetProperty("rally").GetProperty("permissions");
        if (!rules.EnumerateArray().Select(r => r.GetProperty("effect").GetString() + ":" +
            r.GetProperty("action").GetString()).SequenceEqual(["deny:*", "allow:read", "allow:glob", "allow:grep"])) return 12;

        if (mode is "silent" or "pending")
        {
            var key = prompt.Split("AGENT_RALLY_TURN=")[1].Split('\n')[0].Trim();
            File.WriteAllText("oc.tmp", key + " " + session);
            File.Move("oc.tmp", "oc.ready", true);
            if (!SpinWait.SpinUntil(() => File.Exists("oc.release"), 20000)) return 13;
        }
        var responseId = mode == "foreign" ? Id : session;
        void Emit(string type, object part) =>
            Console.WriteLine(JsonSerializer.Serialize(new { type, sessionID = responseId, part }));
        Emit("step_start", new { });
        if (mode is "quota" or "quota-cleanup-fail")
        {
            Console.WriteLine(JsonSerializer.Serialize(new { type = "error", sessionID = session,
                error = new { message = "429 quota Bearer never-leak-token" } }));
            return 1;
        }
        Emit("tool_use", new { tool = "read", state = new { status = mode == "denied" ? "error" : "completed",
            error = mode == "denied" ? "Permission denied" : "", output = "never-leak" } });
        Emit("step_finish", new { reason = "tool-calls" });
        Emit("step_start", new { });
        Emit("reasoning", new { text = "never-leak" });
        Emit("text", new { text = mode == "foreign" ? "never-leak" : "reviewed" });
        if (mode == "mismatch") Emit("text", new { sessionID = "ses_wrong", text = "never-leak" });
        if (mode != "truncated") Emit("step_finish", new { reason = "stop" });
        return 0;
    }

    public static void Verify(string settings, string log, string task, Func<bool, string[], string> run, Action<bool, string> check)
    {
        string[] ask = ["ask", "opencode", "--from", "codex", "--task", "-", "--json"];
        check(run(false, ask).Contains("disabled"), "OpenCode requires explicit opt-in");
        File.WriteAllText(settings, """{"Version":2,"DelegationPermission":"full-access","Providers":{"opencode":{"TargetEnabled":true,"Model":"probe/mock"}}}""");
        try
        {
            Environment.SetEnvironmentVariable(Version, "opencode v1.19.6");
            check(run(false, ask).Contains("2.6.7"), "OpenCode rejects unverified permissions protocol");
            Environment.SetEnvironmentVariable(Version, "opencode v2.6.7");
            check(run(false, [..ask, "--write"]).Contains("OpenCode is read-only"), "OpenCode rejects writes");
            var saved = "";
            foreach (var source in new[] { "codex", "antigravity", "claude" })
            {
                ask[3] = source;
                var reply = run(true, source == "claude" ? ask : [..ask, "--no-save"]);
                using var doc = JsonDocument.Parse(reply);
                saved = doc.RootElement.GetProperty("session_id").GetString()!;
                check(Assistants.Get("opencode").ValidSession(saved) && reply.Contains("reviewed") && reply.Contains("read-only") &&
                    !reply.Contains("never-leak"), source + " to OpenCode read-only");
            }
            Environment.SetEnvironmentVariable(Saved, saved);
            check(run(true, [..ask, "--resume", saved]).Contains("\"resumed\":true"), "OpenCode resume");
            File.WriteAllText(log, "");
            run(true, [..ask, "--no-save", "--resume", saved]);
            foreach (var mode in new[] { "missing", "other-folder", "duplicate", "invalid-list", "quota" })
            {
                Environment.SetEnvironmentVariable(Mode, mode);
                var error = run(false, [..ask, "--resume", saved, "--no-save"]);
                check(error.Contains(mode switch { "quota" => "quota", "invalid-list" => "session list", _ => "--new-session" }),
                    "OpenCode resume " + mode);
            }
            check(File.ReadAllText(log) == "", "OpenCode never deletes resumed sessions");
            foreach (var mode in new[] { "quota", "denied", "truncated", "mismatch", "foreign" })
            {
                Environment.SetEnvironmentVariable(Mode, mode);
                var error = run(false, [..ask, "--no-save"]);
                check(!error.Contains("never-leak") && error.Contains(mode switch
                {
                    "quota" => "quota", "denied" => "denied", "truncated" => "before completion",
                    "foreign" => "Unexpected session", _ => "inconsistent"
                }), "OpenCode " + mode);
            }
            Environment.SetEnvironmentVariable(Mode, "gone");
            run(true, [..ask, "--no-save"]);
            var deleted = File.ReadAllLines(log);
            check(deleted.Length == 6 && deleted.Distinct().Count() == 6 && !deleted.Contains(Id) && !deleted.Contains(saved),
                "OpenCode cleans only unique allocated IDs, even for foreign or incomplete streams");
            Environment.SetEnvironmentVariable(Mode, "cleanup-fail");
            check(run(false, [..ask, "--no-save"]).Contains("Could not delete OpenCode session"),
                "OpenCode reports unrelated not-found errors");
            Environment.SetEnvironmentVariable(Mode, "quota-cleanup-fail");
            var both = run(false, ask);
            check(both.Contains("quota") && both.Contains("Could not delete OpenCode session") &&
                History.ReadExisting(Path.GetDirectoryName(settings)!).Any(t => t.Session == File.ReadAllLines(log).Last() && t.State == "失败"),
                "OpenCode failed cleanup preserves error and retryable reference");
            Environment.SetEnvironmentVariable(Mode, null);
            check(run(true, [..ask, "--no-project"]).Contains("\"session_id\":\"\""), "OpenCode temporary chat cannot resume");
            VerifyInterruptions(settings, log, ask, task, run, check);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Mode, null);
            Environment.SetEnvironmentVariable(Version, null);
            Environment.SetEnvironmentVariable(Saved, null);
        }
        VerifyHost(settings, run, check);
    }

    static void VerifyInterruptions(string settings, string log, string[] ask, string task,
        Func<bool, string[], string> run, Action<bool, string> check)
    {
        var home = Path.GetDirectoryName(settings)!;
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(home)!, "oc-interrupt")).FullName;
        string[] WaitForProvider()
        {
            var marker = Path.Combine(folder, "oc.ready");
            if (!SpinWait.SpinUntil(() => File.Exists(marker), 15000)) throw new TimeoutException("Missing OpenCode marker");
            var fields = File.ReadAllText(marker).Split(' ');
            File.Delete(marker);
            return fields;
        }
        File.WriteAllText(log, "");
        Environment.SetEnvironmentVariable(Mode, "silent");
        var stopped = Task.Run(() => run(false, [..ask, "--cwd", folder]));
        var first = WaitForProvider();
        check(TaskStop.Request(first[0]).GetAwaiter().GetResult() &&
            stopped.GetAwaiter().GetResult().Contains("cancelled") && File.ReadAllLines(log).SequenceEqual([first[1]]),
            "OpenCode desktop stop cleans up before first event");

        var clock = new ProgressClock();
        var prefs = new Preferences { AutoSave = false }.Update("opencode",
            new() { TargetEnabled = true, Exe = Environment.ProcessPath! });
        var turn = new Turn(Guid.NewGuid().ToString(), "opencode", "", folder, 0, task, "", "进行中", "probe/mock");
        var timed = Delegation.Execute(turn, prefs, false, default, clock);
        var second = WaitForProvider();
        clock.Tick(6);
        check(timed.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult().ErrorCode == "timeout" &&
            File.ReadAllLines(log).SequenceEqual([first[1], second[1]]), "OpenCode silent timeout cleans temporary session");

        Environment.SetEnvironmentVariable(Mode, "pending");
        var pending = Task.Run(() => run(true, [..ask, "--cwd", folder]));
        var late = WaitForProvider();
        using (var db = new History(home))
            db.DeleteSession(db.Read().Single(t => t.Key == late[0]));
        File.WriteAllText(Path.Combine(folder, "oc.release"), "");
        check(pending.GetAwaiter().GetResult().Contains("\"saved\":false") &&
            !History.ReadExisting(home).Any(t => t.Key == late[0]) &&
            File.ReadAllLines(log).SequenceEqual([first[1], second[1], late[1]]),
            "OpenCode late reply cleans native session without restoring deleted row");
    }

    static void VerifyHost(string settings, Func<bool, string[], string> run, Action<bool, string> check)
    {
        string[] ask = ["ask", "codex", "--from", "opencode", "--task", "-", "--read-only", "--json"];
        check(run(false, ask).Contains("Caller disabled"), "OpenCode receiving does not enable sending");
        File.WriteAllText(settings, """{"Version":2,"Providers":{"opencode":{"HostEnabled":true}}}""");
        try
        {
            Environment.SetEnvironmentVariable("OPENCODE", "1");
            Environment.SetEnvironmentVariable("OPENCODE_SESSION_ID", Id);
            check(run(false, ["ask", "codex", "--from", "claude", "--task", "-"]).Contains("Wrong skill"),
                "OpenCode rejects Claude compatibility skill");
            check(run(false, [..ask, "--source-session", "ses_other"]).Contains("--source-session"),
                "OpenCode rejects substituted source ID");
            check(run(false, [..ask, "--test-nested"]).Contains("Nested delegation"), "OpenCode blocks nested calls");
            foreach (var target in new[] { "codex", "antigravity", "claude" })
            {
                ask[1] = target;
                Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_SESSION", Guid.NewGuid().ToString());
                var reply = run(true, ask);
                check(reply.Contains("\"source_session_id\":\"" + Id + "\"") && reply.Contains("\"resumed\":false") &&
                    run(true, ask).Contains("\"answer\":\"resumed\""), "OpenCode to " + target + " auto-resume");
            }
            Environment.SetEnvironmentVariable("OPENCODE_SESSION_ID", Id.ToUpperInvariant().Replace("SES_", "ses_"));
            check(run(true, [..ask, "--no-save"]).Contains("\"resumed\":false"), "OpenCode session IDs preserve case");
            Environment.SetEnvironmentVariable("OPENCODE_SESSION_ID", "not-a-session");
            check(run(true, [..ask, "--no-save"]).Contains("\"source_session_id\":\"\""),
                "OpenCode ignores malformed environment IDs");
        }
        finally
        {
            Environment.SetEnvironmentVariable("OPENCODE", null);
            Environment.SetEnvironmentVariable("OPENCODE_SESSION_ID", null);
            Environment.SetEnvironmentVariable("AGENT_RALLY_TEST_SESSION", null);
        }
    }
}
