using System.Diagnostics;
using System.Text.Json;

namespace AgentRally.Core;

public static class Assistants
{
    public static IReadOnlyList<Assistant> All => AgentRegistry.All;
    public static Assistant Get(string id) => AgentRegistry.Get(id);
    public static string Display(string id) => AgentRegistry.Display(id);
}

public enum DiscoveryProtocol { Manual, CodexAppServer, AgyModels, ClaudeControl, OpenCodeModels }

public abstract class Assistant(string id, string name, string command, string skills, string installUrl) : IAgentAdapter
{
    public virtual AgentDescriptor Descriptor => new(
        Id: Id,
        Name: Name,
        Command: Command,
        SkillsPath: skills,
        InstallUrl: InstallUrl,
        DeepLinkTemplate: DeepLinkTemplate,
        SourceSessionEnvVar: SourceSessionEnvVar,
        Prefix: Prefix,
        Discovery: Discovery,
        SkillStrategy: SkillStrategy,
        Capabilities: Capabilities,
        IconPathData: IconPathData,
        IconColor: IconColor);

    public string Id => id;
    public string Name => name;
    // Keep installed skill templates stable when the display name changes.
    internal virtual string SkillProgramName => Name;
    internal virtual string SkillPrefix => "ask-";
    internal virtual string SkillSessionLabel => "UUID";
    internal virtual string SkillHostHint => "";
    public string Command => command;
    public string EnvKey => "AGENT_RALLY_" + command.ToUpperInvariant();
    public string InstallUrl => installUrl;
    public virtual string Prefix => "/";
    public virtual string DeepLinkTemplate => "";
    public virtual string SourceSessionEnvVar => "";
    public virtual SkillInjectionStrategy SkillStrategy => SkillInjectionStrategy.SkillDirectory;
    // New adapters are read-only until they explicitly declare write capabilities.
    public virtual AgentCapabilities Capabilities => AgentCapabilities.ReadOnly;
    public bool SupportsFullAccess => Capabilities.HasFlag(AgentCapabilities.FullAccess);
    public virtual string IconPathData => "";
    public virtual string IconColor => "";
    public virtual DiscoveryProtocol Discovery => DiscoveryProtocol.Manual;
    public virtual string[] LoginArguments => [];
    public virtual string VersionMarker => "";
    public virtual bool ExplicitInvocationOnly => false;
    public string DefaultRoot(string home) => Path.Combine(home, skills.Replace('/', Path.DirectorySeparatorChar));
    public virtual ProviderSettings Defaults => new() { HostEnabled = CanHost, TargetEnabled = Callable };
    public virtual bool CanEdit => (Capabilities & (AgentCapabilities.FileEdit | AgentCapabilities.WorkspaceWrite)) != 0;
    public bool FileEditsOnly => Capabilities.HasFlag(AgentCapabilities.FileEdit) && !Capabilities.HasFlag(AgentCapabilities.WorkspaceWrite);
    public bool SupportsSandboxShell => Capabilities.HasFlag(AgentCapabilities.SandboxShell);
    public virtual bool SandboxShellAvailable => SupportsSandboxShell &&
        (OperatingSystem.IsWindows() ? WindowsShell.Available : UnixNativeSandboxAvailable());

    protected virtual bool UnixNativeSandboxAvailable() => false;
    public virtual Version? MinimumEditVersion => null;
    public string EditAccessLimit => FileEditsOnly ? "file-edit" : "inherit";
    public string EditMode => FileEditsOnly ? "file-edit" : "workspace-write";
    public virtual Task CheckWriteAsync(string exe, CancellationToken token) => Task.CompletedTask;
    // A provider that accepts client-assigned IDs can be cleaned up even before its first event.
    internal virtual string AllocateSessionId() => "";
    internal virtual Task CheckRunAsync(string exe, Turn turn, CancellationToken token) =>
        turn.Write ? CheckWriteAsync(exe, token) : Task.CompletedTask;
    public virtual Task CleanupEphemeralSessionAsync(string exe, string sessionId, CancellationToken token) => Task.CompletedTask;
    public virtual Task<string?> DeleteNativeSessionAsync(string? exe, string sessionId, CancellationToken token) => Task.FromResult<string?>(null);
    protected static bool IsEphemeral(Turn t, Preferences settings, bool review) =>
        t.Session.Length == 0 && (t.Ephemeral || review || !settings.AutoSave);
    public virtual string ReportedModel(string output) => "";
    public virtual bool SupportsStdin => true;
    public virtual bool CanHost => SkillStrategy == SkillInjectionStrategy.SkillDirectory;
    public virtual bool Callable => true;
    public virtual bool CanResume => true;
    public virtual IReadOnlyList<string> EffortLevels => [];
    public virtual IEnumerable<string> ExtraFolders() => [];
    internal virtual IEnumerable<string> ExtraExecutables() => [];
    public virtual string SessionLink(string sessionId) =>
        sessionId.Length == 0 || DeepLinkTemplate.Length == 0 ? "" : DeepLinkTemplate.Replace("{id}", Uri.EscapeDataString(sessionId));
    public virtual string? ReadSourceSessionFromEnvironment() =>
        SourceSessionEnvVar.Length == 0 ? null : Environment.GetEnvironmentVariable(SourceSessionEnvVar);
    public virtual IReadOnlyList<string> KeptEnvironmentPrefixes => [];
    public virtual IReadOnlyList<string> KeptEnvironmentVariables => [];
    public bool ShouldStripEnvironmentVariable(string key) =>
        new AgentEnvironment(this).ShouldStrip(key);

    public virtual bool ValidSourceSession(string id) => ValidSession(id);
    public virtual StringComparer SessionComparer => StringComparer.Ordinal;
    public virtual bool ValidSession(string id) => Guid.TryParseExact(id, "D", out _) && id.Length == 36;
    public abstract IAgentStreamParser CreateStreamParser();
    public virtual string RenderSkillPromptHint() => FileEditsOnly
        ? "file-edit 仅允许文件编辑，不可运行命令。\nIn file-edit mode, delegate file edits only. Do not run commands.\n"
        : "";
    public abstract void Configure(ProcessStartInfo info, Turn turn, string prompt, Preferences settings, bool review);
    public abstract (string Id, string Answer) Parse(string output);
    public virtual string? ExtractError(string stdout, string stderr) => Replies.ExtractStderrError(stderr);
    public CliException CreateError(int exitCode, string stdout, string stderr)
    {
        var message = Replies.FormatError(Name, exitCode, ExtractError(stdout, stderr), out var code);
        return new CliException(code, message);
    }
    protected static void Add(ProcessStartInfo info, params string[] args)
    {
        foreach (var arg in args) info.ArgumentList.Add(arg);
    }
    protected static void Model(ProcessStartInfo info, Turn t)
    {
        if (t.Model.Length > 0) Add(info, "--model", t.Model);
    }
    protected static bool IsReparsePoint(string path) =>
        File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    protected static void DeleteTreeSafely(string directory)
    {
        if (!Directory.Exists(directory)) return;
        if (IsReparsePoint(directory))
            throw new IOException("Refusing to traverse linked directory.");
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (IsReparsePoint(file))
                throw new IOException("Refusing to delete linked file.");
            File.Delete(file);
        }
        foreach (var sub in Directory.EnumerateDirectories(directory))
            DeleteTreeSafely(sub);
        Directory.Delete(directory, false);
    }

    protected static void Effort(ProcessStartInfo info, Turn t)
    {
        if (t.Effort.Length > 0) Add(info, "--effort", t.Effort);
    }
    protected async Task<string?> RunCleanupCommandAsync(string? exe, string[] args, CancellationToken token,
        bool ignoreNotFound = false, string? missingSessionMessage = null)
    {
        if (string.IsNullOrWhiteSpace(exe)) return "CLI not found";
        var info = Runner.CliStartInfo(exe, Id);
        info.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add(info, args);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        Process? p = null;
        Task<string>? stdoutTask = null;
        Task<string>? stderrTask = null;
        try
        {
            p = Process.Start(info);
            if (p == null) return "Could not start CLI";
            p.StandardInput.Close();
            stdoutTask = Runner.ReadBoundedAsync(p.StandardOutput, 16 * 1024, timeout.Token);
            stderrTask = Runner.ReadBoundedAsync(p.StandardError, 16 * 1024, timeout.Token);
            await p.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            if (p.ExitCode == 0) return null;
            var combined = (stderr + "\n" + stdout).Trim();
            if (combined == missingSessionMessage) return null;
            if (ignoreNotFound && combined.Contains("not found", StringComparison.OrdinalIgnoreCase)) return null;
            var detail = Replies.ExtractStderrError(stderr);
            if (string.IsNullOrWhiteSpace(detail)) detail = Replies.ExtractStderrError(stdout);
            return string.IsNullOrWhiteSpace(detail) ? $"Exit {p.ExitCode}" : detail;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return "Timed out";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return Replies.SanitizeError(ex.Message);
        }
        finally
        {
            if (p != null)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill(entireProcessTree: true);
                        p.WaitForExit(2000);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                foreach (var streamTask in new[] { stdoutTask, stderrTask })
                {
                    if (streamTask == null) continue;
                    try { await streamTask.ConfigureAwait(false); }
                    catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
                }
                p.Dispose();
            }
        }
    }
}

sealed class Codex() : Assistant("codex", "Chat GPT", "codex", ".codex/skills", "https://developers.openai.com/codex/cli/")
{
    public override AgentCapabilities Capabilities =>
        AgentCapabilities.ReadOnly | AgentCapabilities.WorkspaceWrite | AgentCapabilities.FullAccess;
    public override string Prefix => "$";
    public override StringComparer SessionComparer => StringComparer.OrdinalIgnoreCase;
    public override string DeepLinkTemplate => "codex://threads/{id}";
    public override string SourceSessionEnvVar => "CODEX_THREAD_ID";
    public override string VersionMarker => "codex-cli";
    public override string[] LoginArguments => ["login", "status"];
    internal override string SkillProgramName => "Codex";
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.CodexAppServer;
    public override IReadOnlyList<string> EffortLevels => ["low", "medium", "high", "xhigh"];
    public override IAgentStreamParser CreateStreamParser() => new CodexStreamParser();
    public override IEnumerable<string> ExtraFolders() => OperatingSystem.IsWindows() ? Runner.StoreCodexFolders() : [];
    public override (string Id, string Answer) Parse(string output) => Replies.Codex(output);
    public override string? ExtractError(string stdout, string stderr) => Replies.ExtractCodexError(stdout, stderr);
    public override Task<string?> DeleteNativeSessionAsync(string? exe, string sessionId, CancellationToken token) =>
        ValidSession(sessionId) ? RunCleanupCommandAsync(exe, ["delete", "--force", sessionId], token, ignoreNotFound: true) : Task.FromResult<string?>(null);
    public override void Configure(ProcessStartInfo info, Turn t, string prompt, Preferences settings, bool review)
    {
        Add(info, "exec", "--json", "--skip-git-repo-check", "-s", t.FullAccess ? "danger-full-access" : t.Write ? "workspace-write" : "read-only", "-C", t.Folder);
        if (IsEphemeral(t, settings, review)) Add(info, "--ephemeral");
        Model(info, t);
        Effort(info, t);
        if (t.Session.Length > 0) Add(info, "resume", t.Session);
        Add(info, "-");
    }
}

public sealed class Antigravity() : Assistant("antigravity", "Antigravity", "agy", ".gemini/config/skills", "https://antigravity.google/docs/getting-started/?tab=cli")
{
    public override AgentCapabilities Capabilities =>
        AgentCapabilities.ReadOnly | AgentCapabilities.WorkspaceWrite | AgentCapabilities.FullAccess;
    public override StringComparer SessionComparer => StringComparer.OrdinalIgnoreCase;
    public override string DeepLinkTemplate => "antigravity://conversations/{id}";
    public override string SourceSessionEnvVar => "ANTIGRAVITY_CONVERSATION_ID";
    public override IReadOnlyList<string> KeptEnvironmentPrefixes => ["GEMINI_"];
    public override IReadOnlyList<string> KeptEnvironmentVariables => ["GOOGLE_API_KEY"];
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.AgyModels;
    public override IReadOnlyList<string> EffortLevels => ["none", "low", "medium", "high", "xhigh", "max"];
    public override string[] LoginArguments => ["login", "--status"];
    public override IAgentStreamParser CreateStreamParser() => new AntigravityStreamParser();
    public override bool CanEdit => Runner.AgyPlatformAllowsEdits();
    public override bool SupportsStdin => false;
    public override IEnumerable<string> ExtraFolders() => [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin")];
    public override (string Id, string Answer) Parse(string output) => Replies.Antigravity(output);
    public override string? ExtractError(string stdout, string stderr) => Replies.ExtractAntigravityError(stdout, stderr);
    public override async Task CleanupEphemeralSessionAsync(string exe, string sessionId, CancellationToken token)
    {
        try { await DeleteNativeSessionAsync(exe, sessionId, token).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }
    public static string? CleanBrainDirectory(string dataDirectory, string sessionId)
    {
        if (!Guid.TryParseExact(sessionId, "D", out _) || sessionId.Length != 36) return null;
        if (string.IsNullOrWhiteSpace(dataDirectory) || !Directory.Exists(dataDirectory)) return null;
        try
        {
            if (IsReparsePoint(dataDirectory)) return "Linked Antigravity directory skipped";
            var brainRoot = Path.Combine(dataDirectory, "brain");
            if (!Directory.Exists(brainRoot)) return null;
            if (IsReparsePoint(brainRoot)) return "Linked Antigravity brain directory skipped";
            var sessionDir = Path.Combine(brainRoot, sessionId);
            if (!Directory.Exists(sessionDir)) return null;
            if (IsReparsePoint(sessionDir)) return "Linked directory skipped";
            DeleteTreeSafely(sessionDir);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Replies.SanitizeError(ex.Message);
        }
    }
    public override async Task<string?> DeleteNativeSessionAsync(string? exe, string sessionId, CancellationToken token)
    {
        if (!ValidSession(sessionId)) return null;
        var error = await RunCleanupCommandAsync(exe, ["conversations", "clean", "--yes", sessionId], token, ignoreNotFound: true).ConfigureAwait(false);
        if (error != null) return error;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home)) return null;
        var dataDir = Path.Combine(home, ".gemini", "antigravity-cli");
        return await Task.Run(() => CleanBrainDirectory(dataDir, sessionId), token).ConfigureAwait(false);
    }
    public override void Configure(ProcessStartInfo info, Turn t, string prompt, Preferences settings, bool review)
    {
        if (t.Write && !t.FullAccess && !CanEdit) throw new InvalidOperationException("Windows sandbox support unavailable. Use --read-only for Antigravity.");
        Add(info, "--output-format", "stream-json", "--mode", t.Write ? "accept-edits" : "plan", "--print-timeout", "0");
        // Use the same isolated server for direct read-only requests and nested reviews.
        Add(info, "--no-server");
        if (!t.FullAccess) Add(info, "--sandbox");
        // accept-edits covers file edits only. Keep command approval scoped to this sandboxed session.
        if (t.FullAccess)
            Add(info, "--settings", """{"toolPermission":"always-proceed","enableTerminalSandbox":false}""");
        else if (t.Write)
            Add(info, "--settings", """{"toolPermission":"proceed-in-sandbox"}""");
        else
            prompt = "Non-interactive review. Use only built-in file listing, search and read tools for inspection. " +
                "Do not run shell commands (including Bash and PowerShell) or request approval. " +
                "If access is unavailable, report the limitation and answer from available evidence.\n" + prompt;
        Model(info, t);
        Effort(info, t);
        if (t.Session.Length > 0) Add(info, "--conversation", t.Session);
        Add(info, "-p", prompt);
    }
}

public sealed class ClaudeCode() : Assistant("claude", "Claude Code", "claude", ".claude/skills", "https://code.claude.com/docs/en/setup")
{
    public override StringComparer SessionComparer => StringComparer.OrdinalIgnoreCase;
    public override string DeepLinkTemplate => "claude://sessions/{id}";
    public override string SourceSessionEnvVar => "CLAUDE_CODE_SESSION_ID";
    public override IReadOnlyList<string> KeptEnvironmentPrefixes => ["ANTHROPIC_", "CLAUDE_"];
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.ClaudeControl;
    public override IReadOnlyList<string> EffortLevels => ["low", "medium", "high", "max"];
    public override bool ExplicitInvocationOnly => true;
    public override string VersionMarker => "Claude Code";
    public override string[] LoginArguments => ["auth", "status"];
    public override IAgentStreamParser CreateStreamParser() => new ClaudeStreamParser();
    public override ProviderSettings Defaults => base.Defaults with { AccessLimit = "read-only" };
    public override AgentCapabilities Capabilities =>
        AgentCapabilities.ReadOnly | AgentCapabilities.FileEdit | AgentCapabilities.SandboxShell | AgentCapabilities.FullAccess;
    public override Version MinimumEditVersion { get; } = new(2, 1, 314);

    // On macOS, Claude Code's native Bash sandbox uses built-in Seatbelt (sandbox-exec).
    // On Linux, it requires both bubblewrap (bwrap) and socat.
    internal static bool HasUnixNativeSandboxTools()
    {
        if (OperatingSystem.IsMacOS()) return File.Exists("/usr/bin/sandbox-exec");
        if (OperatingSystem.IsLinux()) return FindUnixExecutable("bwrap") && FindUnixExecutable("socat");
        return false;
    }

    static bool FindUnixExecutable(string name)
    {
        if (OperatingSystem.IsWindows()) return false;
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Concat(["/usr/bin", "/usr/local/bin", "/bin"]);
        const UnixFileMode mask = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        foreach (var dir in dirs)
        {
            var candidate = Path.Combine(dir, name);
            if (!File.Exists(candidate)) continue;
            try
            {
                if ((File.GetUnixFileMode(candidate) & mask) != 0) return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return false;
    }

    protected override bool UnixNativeSandboxAvailable() => HasUnixNativeSandboxTools();

    public const string UnixNativeSandboxSettingsJson = """
        {"disableAllHooks":true,"autoMemoryEnabled":false,"permissions":{"blockWritesOutsideWorkingDirectories":true,"blockReadsOutsideWorkingDirectories":true,"deny":["Edit(/**/.git/**)","Edit(/**/.claude/**)","Write(/**/.git/**)","Write(/**/.claude/**)"]},"sandbox":{"enabled":true,"failIfUnavailable":true,"allowUnsandboxedCommands":false,"autoAllowBashIfSandboxed":true,"filesystem":{"denyRead":["~/.ssh","~/.aws","~/.gnupg"]},"network":{"allowedDomains":[]}}}
        """;

    public static void ConfigureUnixNativeSandboxArgs(ProcessStartInfo info)
    {
        Add(info, "--safe-mode", "--disallowedTools", "mcp__*",
            "--restricted", "--permission-mode", "acceptEdits", "--permission-prompts", "none",
            "--tools", "Read,Glob,Grep,Edit,Write,Bash", "--strict-mcp-config",
            "--disable-slash-commands", "--settings", UnixNativeSandboxSettingsJson);
    }

    public override string RenderSkillPromptHint() => OperatingSystem.IsWindows()
        ? "获准修改时，file-edit 仅允许文件编辑，sandbox-shell 另可使用 mcp__agentrally__shell 运行沙箱命令，full-access 可直接运行命令。\nWhen authorized, if writeMode is file-edit delegate file edits only. If sandbox-shell, allow commands only via mcp__agentrally__shell. Full-access tasks can run native commands.\n"
        : "获准修改时，file-edit 仅允许文件编辑，sandbox-shell 可在 OS 沙箱内运行 Bash 命令，full-access 可直接运行命令。\nWhen authorized, if writeMode is file-edit delegate file edits only. If sandbox-shell, allow commands only inside the OS sandbox. Full-access tasks can run native commands.\n";

    public override async Task CheckWriteAsync(string exe, CancellationToken token)
    {
        var info = Runner.CliStartInfo(exe, Id);
        info.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add(info, "--version");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var p = Process.Start(info) ?? throw new IOException("Cannot check Claude Code version.");
        try
        {
            p.StandardInput.Close();
            var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = p.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
            await stderr;
            var output = (await stdout).Trim();
            if (p.ExitCode != 0 || !output.EndsWith("(Claude Code)", StringComparison.Ordinal) ||
                !Version.TryParse(output.Split(' ')[0], out var version) || version < MinimumEditVersion)
                throw new InvalidOperationException($"File edits require Claude Code {MinimumEditVersion} or later. Update Claude Code or use --read-only.");
        }
        finally
        {
            if (!p.HasExited) { p.Kill(true); await p.WaitForExitAsync(); }
        }
    }

    public override string ReportedModel(string output)
    {
        using var result = System.Text.Json.JsonDocument.Parse(output);
        if (!result.RootElement.TryGetProperty("modelUsage", out var usage) || usage.ValueKind != System.Text.Json.JsonValueKind.Object) return "";
        var models = usage.EnumerateObject().Select(p => p.Name).ToArray();
        return models.Length == 1 && models[0].Length <= 150 && !models[0].Any(char.IsControl) ? models[0] : "";
    }
    public override IEnumerable<string> ExtraFolders() => [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin")];
    public override (string Id, string Answer) Parse(string output) => Replies.Claude(output);
    public override string? ExtractError(string stdout, string stderr) => Replies.ExtractClaudeError(stdout, stderr);

    static string? ResolveConfigDirectory(out string? error)
    {
        error = null;
        var custom = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            if (!Path.IsPathFullyQualified(custom))
            {
                error = "Invalid CLAUDE_CONFIG_DIR";
                return null;
            }
            return custom;
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(home) ? null : Path.Combine(home, ".claude");
    }

    public override Task<string?> DeleteNativeSessionAsync(string? exe, string sessionId, CancellationToken token)
    {
        if (!ValidSession(sessionId)) return Task.FromResult<string?>(null);
        return Task.Run<string?>(() =>
        {
            var dir = ResolveConfigDirectory(out var configError);
            if (configError != null) return configError;
            if (dir == null || !Directory.Exists(dir)) return null;
            if (IsReparsePoint(dir)) return "Linked Claude directory skipped";

            string? firstError = null;
            void RecordError(string message) { firstError ??= Replies.SanitizeError(message); }
            void TryDeleteFile(string path)
            {
                token.ThrowIfCancellationRequested();
                if (!File.Exists(path)) return;
                try
                {
                    if (IsReparsePoint(path)) { RecordError("Linked file skipped"); return; }
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { RecordError(ex.Message); }
            }
            void TryDeleteDirectory(string path)
            {
                token.ThrowIfCancellationRequested();
                if (!Directory.Exists(path)) return;
                try
                {
                    if (IsReparsePoint(path)) { RecordError("Linked directory skipped"); return; }
                    DeleteTreeSafely(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { RecordError(ex.Message); }
            }

            var projectsDir = Path.Combine(dir, "projects");
            if (Directory.Exists(projectsDir) && !IsReparsePoint(projectsDir))
            {
                try
                {
                    foreach (var project in Directory.EnumerateDirectories(projectsDir))
                    {
                        token.ThrowIfCancellationRequested();
                        if (IsReparsePoint(project)) continue;
                        TryDeleteFile(Path.Combine(project, sessionId + ".jsonl"));
                        TryDeleteDirectory(Path.Combine(project, sessionId));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { RecordError(ex.Message); }
            }

            TryDeleteDirectory(Path.Combine(dir, "session-env", sessionId));
            TryDeleteDirectory(Path.Combine(dir, "file-history", sessionId));
            TryDeleteDirectory(Path.Combine(dir, "tasks", sessionId));
            TryDeleteFile(Path.Combine(dir, "debug", sessionId + ".txt"));

            var todosDir = Path.Combine(dir, "todos");
            if (Directory.Exists(todosDir) && !IsReparsePoint(todosDir))
            {
                try
                {
                    foreach (var todo in Directory.EnumerateFiles(todosDir, sessionId + "-*.json"))
                        TryDeleteFile(todo);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { RecordError(ex.Message); }
            }
            return firstError;
        }, token);
    }
    // Restricted mode ignores settings.json. Keep native login and explicit process credentials
    // untouched. Never combine a gateway URL from one source with a token from another.
    static void ApplyUserGateway(ProcessStartInfo info)
    {
        var env = info.Environment;
        if (env.ContainsKey("ANTHROPIC_BASE_URL") || env.ContainsKey("ANTHROPIC_AUTH_TOKEN") ||
            env.ContainsKey("ANTHROPIC_API_KEY") || env.ContainsKey("CLAUDE_CODE_OAUTH_TOKEN")) return;
        var dir = env.TryGetValue("CLAUDE_CONFIG_DIR", out var custom) ? custom :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir)) return;
        var path = Path.Combine(dir, "settings.json");
        if (!File.Exists(path)) return;
        try
        {
            using var file = File.OpenRead(path);
            using var doc = JsonDocument.Parse(file, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("env", out var values) || values.ValueKind != JsonValueKind.Object) return;
            string? Read(string key) => values.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
            var url = Read("ANTHROPIC_BASE_URL");
            if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) ||
                (endpoint.Scheme != "https" && !(endpoint.Scheme == "http" && endpoint.IsLoopback))) return;
            var credential = Read("ANTHROPIC_AUTH_TOKEN") != null ? "ANTHROPIC_AUTH_TOKEN" : "ANTHROPIC_API_KEY";
            if (Read(credential) is not { } token) return;
            env["ANTHROPIC_BASE_URL"] = url;
            env[credential] = token;
            foreach (var key in new[] { "ANTHROPIC_MODEL", "ANTHROPIC_DEFAULT_SONNET_MODEL", "ANTHROPIC_DEFAULT_OPUS_MODEL",
                "ANTHROPIC_DEFAULT_HAIKU_MODEL", "ANTHROPIC_DEFAULT_FABLE_MODEL", "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC" })
                if (!env.ContainsKey(key) && Read(key) is { } value) env[key] = value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Leave authentication to Claude Code when user settings cannot be read.
        }
    }
    public static void Restrict(ProcessStartInfo info)
    {
        Add(info, "--safe-mode", "--permission-mode", "plan", "--tools", "Read,Glob,Grep", "--disallowedTools", "mcp__*",
            "--disable-slash-commands", "--strict-mcp-config", "--setting-sources", "user",
            "--settings", """{"disableAllHooks":true,"autoMemoryEnabled":false}""");
    }
    public override void Configure(ProcessStartInfo info, Turn t, string prompt, Preferences settings, bool review)
    {
        Add(info, "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages");
        if (t.FullAccess)
        {
            if (review || !t.Write || !settings.FullAccess(this)) throw new InvalidOperationException("Full access is disabled.");
            Add(info, "--safe-mode", "--permission-mode", "bypassPermissions", "--permission-prompts", "none",
                "--tools", "Read,Glob,Grep,Edit,Write,Bash,PowerShell,WebFetch,WebSearch", "--disallowedTools", "mcp__*",
                "--strict-mcp-config", "--disable-slash-commands", "--setting-sources", "user",
                "--settings", """{"disableAllHooks":true,"autoMemoryEnabled":false}""");
        }
        else if (t.Write)
        {
            if (review || !settings.AllowsEdits(this)) throw new InvalidOperationException("Claude Code is read-only.");
            ApplyUserGateway(info);
            if (!OperatingSystem.IsWindows() && settings.UseShell(this))
            {
                // macOS (Seatbelt) and Linux (bubblewrap + socat): use Claude Code's native OS sandbox (fail-closed).
                ConfigureUnixNativeSandboxArgs(info);
            }
            else
            {
                // Windows 11 AppContainer path (unchanged) and file-edit-only fallback.
                // Keep native shells disabled. Only our explicit stdio server can run commands.
                if (settings.UseShell(this))
                {
                    var command = Environment.ProcessPath!;
                    var root = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(t.Folder));
                    string[] args = Path.GetFileNameWithoutExtension(command).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                        ? [Environment.GetCommandLineArgs()[0], "sandbox-stdio", root] : ["sandbox-stdio", root];
                    var config = JsonSerializer.Serialize(new { mcpServers = new { agentrally = new { command, args } } });
                    Add(info, "--no-chrome", "--mcp-config", config, "--allowedTools", "mcp__agentrally__shell");
                }
                else Add(info, "--safe-mode", "--disallowedTools", "mcp__*");
                Add(info, "--restricted", "--permission-mode", "acceptEdits", "--permission-prompts", "none",
                    "--tools", "Read,Glob,Grep,Edit,Write", "--strict-mcp-config",
                    "--disable-slash-commands", "--settings", """
                    {"disableAllHooks":true,"autoMemoryEnabled":false,"permissions":{
                        "blockWritesOutsideWorkingDirectories":true,"blockReadsOutsideWorkingDirectories":true,
                        "deny":["Edit(/**/.git/**)","Edit(/**/.claude/**)","Write(/**/.git/**)","Write(/**/.claude/**)"]}}
                    """);
            }
        }
        else Restrict(info);
        Model(info, t);
        Effort(info, t);
        if (t.Session.Length > 0) Add(info, "--resume", t.Session);
        if (IsEphemeral(t, settings, review)) Add(info, "--no-session-persistence");
    }
}
