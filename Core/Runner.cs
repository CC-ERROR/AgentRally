using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AgentRally.Core;

public static class Runner
{
    [DllImport("processmodel.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int QueryProcessSecurityEnvironmentSupport(out uint flags);

    // agy may ignore --sandbox on Windows without process security environments.
    public static bool AgyPlatformAllowsEdits()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try { return QueryProcessSecurityEnvironmentSupport(out var flags) == 0 && flags != 0; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    public static string? Find(string target, Preferences? settings = null)
    {
        var assistant = Assistants.Get(target);
        var name = assistant.Command;
        var custom = Environment.GetEnvironmentVariable(assistant.EnvKey);
        if (string.IsNullOrEmpty(custom) && settings != null) custom = settings.For(target).Exe;
        if (!string.IsNullOrEmpty(custom))
            return Path.IsPathFullyQualified(custom) && IsExecutable(custom) ? custom : null;

        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator).Select(p => p.Trim('"'));
        if (OperatingSystem.IsWindows()) name += ".exe";
        paths = paths.Concat(assistant.ExtraFolders());
        return paths.Where(Path.IsPathFullyQualified)
            .Select(x => Path.Combine(x, name)).Concat(assistant.ExtraExecutables()).FirstOrDefault(IsExecutable);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static string[] StoreCodexFolders()
    {
        // Explorer may not inherit the PATH additions made by the Codex app.
        try
        {
            using var packages = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            return (packages?.GetSubKeyNames() ?? [])
                .Where(p => p.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) &&
                            p.EndsWith("__2p2nqsd0c76g0", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => Version.TryParse(p.Split('_')[1], out var version) ? version : null)
                .Select(p => Path.Combine(root, p, "app", "resources")).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    public static bool IsConsoleProgram(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (!File.Exists(path) || Directory.Exists(path)) return false;
            const UnixFileMode mask = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            try { return (File.GetUnixFileMode(path) & mask) != 0; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new System.Reflection.PortableExecutable.PEReader(stream);
            return reader.PEHeaders.PEHeader?.Subsystem == System.Reflection.PortableExecutable.Subsystem.WindowsCui;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    private static bool IsExecutable(string file)
    {
        if (!File.Exists(file)) return false;
        if (OperatingSystem.IsWindows()) return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && IsConsoleProgram(file);
        const UnixFileMode mask = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(file) & mask) != 0;
    }

    // These credentials are unrelated to provider login, including during model detection.
    static readonly HashSet<string> PrivateVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "GH_TOKEN", "GITHUB_TOKEN", "GH_ENTERPRISE_TOKEN", "GITHUB_ENTERPRISE_TOKEN",
        "GITLAB_TOKEN", "GL_TOKEN", "NPM_TOKEN", "NODE_AUTH_TOKEN", "NUGET_API_KEY",
        "PYPI_TOKEN", "TWINE_PASSWORD", "DOCKER_AUTH_CONFIG", "CI_JOB_TOKEN"
    };

    public static ProcessStartInfo CliStartInfo(string exe, string target = "")
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        var adapter = target.Length > 0 && AgentRegistry.TryGet(target, out var a) ? a : null;
        var environment = new AgentEnvironment(adapter);
        foreach (var key in info.Environment.Keys.ToArray())
            if (PrivateVariables.Contains(key) ||
                key.Equals("ANTIGRAVITY_CONVERSATION_ID", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("CLAUDE_CODE_SESSION_ID", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("CLAUDECODE", StringComparison.OrdinalIgnoreCase) || key.Equals("AGENT_RALLY_CLIENT", StringComparison.OrdinalIgnoreCase) ||
                environment.ShouldStrip(key))
                info.Environment.Remove(key);
        info.Environment["AGENT_RALLY_DEPTH"] = "1";
        return info;
    }

    public static ProcessStartInfo Prepare(Turn t, string exe, Preferences settings, bool review = false)
    {
        var assistant = Assistants.Get(t.Target);
        var config = settings.For(t.Target);
        if (!config.TargetEnabled || !assistant.Callable) throw new InvalidOperationException("Target disabled.");
        var info = CliStartInfo(exe, t.Target);
        if (review) info.Environment["AGENT_RALLY_DEPTH"] = "2";
        info.WorkingDirectory = t.Folder;
        if (t.Write && (!settings.AllowsEdits(assistant) || review))
            throw new InvalidOperationException("Target is read-only.");
        if (t.FullAccess != (t.Write && settings.FullAccess(assistant)))
            throw new InvalidOperationException("Full access policy changed. Start a new session.");
        assistant.Configure(info, t, Prompt(t, settings), settings, review);
        return info;
    }

    static string Prompt(Turn t, Preferences settings)
    {
        var language = Preferences.LanguageName(settings.ResolveLanguage());
        var preserve = settings.PreserveTechnicalText
            ? " Keep code, commands, file paths, identifiers and quoted logs verbatim." : "";
        var access = t.FullAccess
            ? "Full access task. Only perform the requested work. Access external files or network only as needed for this task. Preserve unrelated work. Do not change permissions, credentials or AgentRally settings, commit, publish or deploy. Report all changes including paths outside the project, commands and checks. "
            : t.Write
            ? "Workspace edit request. Implement only the requested changes in this workspace. Preserve unrelated and uncommitted work. Do not edit permissions, credentials or AgentRally settings, commit, publish or deploy. Report changed paths, verification, limitations and pending work. " +
              (settings.UseShell(Assistants.Get(t.Target))
                  ? (OperatingSystem.IsWindows()
                      ? "Use only mcp__agentrally__shell for PowerShell commands. It runs in a Windows AppContainer. If unavailable report it and never substitute another shell. "
                      : "Use only the sandboxed Bash tool for shell commands. It runs in an OS sandbox with restricted filesystem and network access. If blocked or unavailable report it and never attempt unsandboxed execution. ")
                  : Assistants.Get(t.Target).FileEditsOnly
                  ? "Only create or edit project files. No shell commands. Return suggested test commands for the caller to run. "
                  : "Run permitted tests. ")
            : "Read-only AgentRally request. Do not modify files or settings. ";
        if (t.Write && t.Reviewer.Length == 0 && settings.NestedDelegation == "review-once")
            access += "If independent review is useful, request one read-only review by ending your reply with a separate line AGENT_RALLY_REQUEST_REVIEW. AgentRally handles it. ";
        return access + "Do not delegate or call another assistant yourself. " +
            $"Use {language} for all questions, explanations and replies this turn.{preserve}\nAGENT_RALLY_TURN={t.Key}\n{t.Question}";
    }

    internal static async Task<Turn> Run(Turn t, CancellationToken userStop, Preferences settings, TimeProvider? clock, bool review = false)
    {
        userStop.ThrowIfCancellationRequested();
        var exe = Find(t.Target, settings) ?? throw new FileNotFoundException($"Cannot find {t.Target} CLI. Run doctor.");
        var adapter = Assistants.Get(t.Target);
        var allocated = t.Session.Length == 0 ? adapter.AllocateSessionId() : "";
        var expected = allocated.Length > 0 ? allocated : t.Session;
        var info = Prepare(allocated.Length > 0 ? t with { Session = allocated } : t, exe, settings, review);
        // Preflight sees the original request so a new ID is never treated as a resume.
        await adapter.CheckRunAsync(exe, t, userStop);
        userStop.ThrowIfCancellationRequested();
        using var p = Process.Start(info) ?? throw new IOException("Could not start CLI.");
        await using var idle = new IdleWatch(settings.IdleTimeoutMinutes, userStop, clock ?? TimeProvider.System);
        var cancel = idle.Token;
        var parser = adapter.CreateStreamParser();
        var captured = new ProviderStream(parser);
        bool cleanupOnFailure = allocated.Length > 0;
        var stdout = captured.Read(p.StandardOutput, idle);
        try
        {
            var stderr = ReadBoundedAsync(p.StandardError, 32 * 1024, cancel);
            if (adapter.SupportsStdin) await p.StandardInput.WriteAsync(Prompt(t, settings).AsMemory(), cancel);
            p.StandardInput.Close();
            await p.WaitForExitAsync(cancel);
            var errText = await stderr;
            await stdout;
            cancel.ThrowIfCancellationRequested();
            var output = captured.Output;
            if (p.ExitCode != 0) throw adapter.CreateError(p.ExitCode, output, errText);
            if (!captured.Complete && captured.RequiresCompletionSignal && !captured.Failed)
                throw new InvalidDataException($"{adapter.Name} stream ended before completion.");
            var (id, answer) = adapter.Parse(output);
            if (expected.Length > 0 && expected != id) throw new InvalidDataException("Unexpected session ID.");
            if (t.Session.Length == 0 && (t.Ephemeral || review || !settings.AutoSave) && id.Length > 0)
            {
                cleanupOnFailure = false;
                try { await adapter.CleanupEphemeralSessionAsync(exe, id, CancellationToken.None); }
                catch (IOException ex) when (allocated.Length > 0)
                {
                    ex.Data["uncleaned_session"] = allocated;
                    throw;
                }
                // A saved project-free chat has no remaining native session to resume.
                if (allocated.Length > 0 && t.Ephemeral) id = "";
            }
            return t with { Session = id, Answer = answer, ActualModel = adapter.ReportedModel(output), State = "已完成" };
        }
        catch (Exception ex)
        {
            if (!p.HasExited)
            {
                try { p.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (p.HasExited) { }
                await p.WaitForExitAsync();
            }
            try { await stdout; }
            catch (Exception readError) when (readError is IOException or OperationCanceledException) { }
            Exception failure = userStop.IsCancellationRequested ? new OperationCanceledException(userStop)
                : cancel.IsCancellationRequested ? new TimeoutException(settings.InterfaceLanguage() == "zh-CN"
                    ? $"助手连续 {settings.IdleTimeoutMinutes} 分钟无进度，已停止。"
                    : $"Stopped after {settings.IdleTimeoutMinutes} minutes without progress.") : ex;
            // Never delete an ID supplied by the event stream or an existing conversation.
            if (cleanupOnFailure)
            {
                try { await adapter.CleanupEphemeralSessionAsync(exe, allocated, CancellationToken.None); }
                catch (IOException cleanupError)
                {
                    failure.Data["cleanup"] = cleanupError.Message;
                    failure.Data["uncleaned_session"] = allocated;
                }
            }
            // Only retain a verified assistant response, never raw protocol events or stderr.
            var interrupted = captured.Output;
            if (interrupted.Length > 0)
            {
                try
                {
                    var (id, answer) = adapter.Parse(interrupted);
                    if (expected.Length == 0 || expected == id) failure.Data["partial"] = answer;
                }
                catch (InvalidDataException parseError)
                {
                    if (parseError.Data["partial"] is string text) failure.Data["partial"] = text;
                }
            }
            else if (captured.PartialText.Length > 0 && failure is not CliException { Code: "denied" } &&
                (expected.Length == 0 || parser.SessionId.Length == 0 || expected == parser.SessionId))
                failure.Data["partial"] = captured.PartialText;
            if (failure != ex) throw failure;
            throw;
        }
    }

    public static async Task<List<NativeSessionDeleteFailure>> DeleteNativeSessionsAsync(
        IEnumerable<NativeSessionRef> sessions,
        Preferences settings,
        Func<string, Preferences, string?>? find = null,
        CancellationToken token = default)
    {
        var lookup = find ?? Find;
        var groups = sessions
            .Where(s => s.Target.Length > 0 && s.Session.Length > 0)
            .GroupBy(s => s.Target, StringComparer.Ordinal)
            .ToArray();
        if (groups.Length == 0) return [];
        var failures = new System.Collections.Concurrent.ConcurrentBag<NativeSessionDeleteFailure>();
        await Task.WhenAll(groups.Select(async group =>
        {
            if (!AgentRegistry.TryGet(group.Key, out var adapter)) return;
            var exe = lookup(adapter!.Id, settings);
            foreach (var item in group.DistinctBy(s => s.Session, adapter.SessionComparer))
            {
                token.ThrowIfCancellationRequested();
                if (!adapter.ValidSession(item.Session)) continue;
                var error = await adapter.DeleteNativeSessionAsync(exe, item.Session, token).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(error))
                    failures.Add(new(item.Target, item.Session, error));
            }
        })).ConfigureAwait(false);
        return failures
            .OrderBy(f => f.Target, StringComparer.Ordinal)
            .ThenBy(f => f.Session, StringComparer.Ordinal)
            .ToList();
    }

    internal static async Task<string> ReadBoundedAsync(StreamReader reader, int maxChars, CancellationToken cancel)
    {
        var buffer = new char[4096];
        var sb = new StringBuilder();
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancel)) > 0)
        {
            sb.Append(buffer, 0, read);
            if (sb.Length > maxChars)
                sb.Remove(0, sb.Length - maxChars);
        }
        return sb.ToString();
    }
}
