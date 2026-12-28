using System.Diagnostics;
using System.Text.Json;

namespace AgentRally.Core;

public static class Assistants
{
    public static IReadOnlyList<Assistant> All => AgentRegistry.All;
    public static Assistant Get(string id) => AgentRegistry.Get(id);
    public static string Display(string id) => AgentRegistry.Display(id);
}

public enum DiscoveryProtocol { Manual, CodexAppServer, AgyModels, ClaudeControl }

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
    public string Command => command;
    public string EnvKey => "AGENT_RALLY_" + command.ToUpperInvariant();
    public string InstallUrl => installUrl;
    public virtual string Prefix => "/";
    public virtual string DeepLinkTemplate => "";
    public virtual string SourceSessionEnvVar => "";
    public virtual SkillInjectionStrategy SkillStrategy => SkillInjectionStrategy.SkillDirectory;
    public virtual AgentCapabilities Capabilities => FileEditsOnly
        ? (AgentCapabilities.ReadOnly | AgentCapabilities.FileEdit | (SupportsSandboxShell ? AgentCapabilities.SandboxShell : AgentCapabilities.None) | AgentCapabilities.FullAccess)
        : (AgentCapabilities.ReadOnly | AgentCapabilities.WorkspaceWrite | AgentCapabilities.FullAccess);
    public virtual string IconPathData => "";
    public virtual string IconColor => "";
    public virtual DiscoveryProtocol Discovery => DiscoveryProtocol.Manual;
    public virtual string[] LoginArguments => [];
    public virtual string VersionMarker => "";
    public virtual bool ExplicitInvocationOnly => false;
    public string DefaultRoot(string home) => Path.Combine(home, skills.Replace('/', Path.DirectorySeparatorChar));
    public virtual ProviderSettings Defaults => new() { HostEnabled = CanHost, TargetEnabled = Callable };
    public virtual bool CanEdit => true;
    public virtual bool FileEditsOnly => false;
    public virtual bool SupportsSandboxShell => false;
    public virtual bool SandboxShellAvailable => SupportsSandboxShell && WindowsShell.Available;
    public virtual Version? MinimumEditVersion => null;
    public string EditAccessLimit => FileEditsOnly ? "file-edit" : "inherit";
    public string EditMode => FileEditsOnly ? "file-edit" : "workspace-write";
    public virtual Task CheckWriteAsync(string exe, CancellationToken token) => Task.CompletedTask;
    public virtual string ReportedModel(string output) => "";
    public virtual bool SupportsStdin => true;
    public virtual bool CanHost => true;
    public virtual bool Callable => true;
    public virtual bool CanResume => true;
    public virtual IEnumerable<string> ExtraFolders() => [];
    public virtual string SessionLink(string sessionId) =>
        sessionId.Length == 0 || DeepLinkTemplate.Length == 0 ? "" : DeepLinkTemplate.Replace("{id}", Uri.EscapeDataString(sessionId));
    public virtual string? ReadSourceSessionFromEnvironment() =>
        SourceSessionEnvVar.Length == 0 ? null : Environment.GetEnvironmentVariable(SourceSessionEnvVar);
    public virtual IReadOnlyList<string> KeptEnvironmentPrefixes => [];
    public virtual IReadOnlyList<string> KeptEnvironmentVariables => [];
    public bool ShouldStripEnvironmentVariable(string key)
    {
        if (KeptEnvironmentVariables.Any(v => key.Equals(v, StringComparison.OrdinalIgnoreCase)) ||
            KeptEnvironmentPrefixes.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            return false;
        return key.StartsWith("ANTHROPIC_", StringComparison.OrdinalIgnoreCase) ||
               key.StartsWith("CLAUDE_", StringComparison.OrdinalIgnoreCase) ||
               key.StartsWith("GEMINI_", StringComparison.OrdinalIgnoreCase) ||
               key.Equals("GOOGLE_API_KEY", StringComparison.OrdinalIgnoreCase) ||
               key.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase) ||
               key.StartsWith("OPENAI_", StringComparison.OrdinalIgnoreCase) ||
               key.StartsWith("CHATGPT_", StringComparison.OrdinalIgnoreCase);
    }
    public virtual bool ValidSession(string id) => Guid.TryParseExact(id, "D", out _) && id.Length == 36;
    public abstract IAgentStreamParser CreateStreamParser();
    public virtual string RenderSkillPromptHint() => FileEditsOnly
        ? "获准修改时，file-edit 仅允许文件编辑，sandbox-shell 另可使用 mcp__agentrally__shell 运行沙箱命令，full-access 可直接运行命令。\nWhen authorized, if writeMode is file-edit delegate file edits only. If sandbox-shell, allow commands only via mcp__agentrally__shell. Full-access tasks can run native commands.\n"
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
}

sealed class Codex() : Assistant("codex", "Codex", "codex", ".codex/skills", "https://developers.openai.com/codex/cli/")
{
    public override string Prefix => "$";
    public override string DeepLinkTemplate => "codex://threads/{id}";
    public override string SourceSessionEnvVar => "CODEX_THREAD_ID";
    public override string VersionMarker => "codex-cli";
    public override string[] LoginArguments => ["login", "status"];
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.CodexAppServer;
    public override IAgentStreamParser CreateStreamParser() => new CodexStreamParser();
    public override IEnumerable<string> ExtraFolders() => OperatingSystem.IsWindows() ? Runner.StoreCodexFolders() : [];
    public override (string Id, string Answer) Parse(string output) => Replies.Codex(output);
    public override string? ExtractError(string stdout, string stderr) => Replies.ExtractCodexError(stdout, stderr);
    public override void Configure(ProcessStartInfo info, Turn t, string prompt, Preferences settings, bool review)
    {
        Add(info, "exec", "--json", "--skip-git-repo-check", "-s", t.FullAccess ? "danger-full-access" : t.Write ? "workspace-write" : "read-only", "-C", t.Folder);
        Model(info, t);
        if (t.Session.Length > 0) Add(info, "resume", t.Session);
        Add(info, "-");
    }
}

sealed class Antigravity() : Assistant("antigravity", "Antigravity", "agy", ".gemini/config/skills", "https://antigravity.google/docs/getting-started/?tab=cli")
{
    public override string DeepLinkTemplate => "antigravity://conversations/{id}";
    public override string SourceSessionEnvVar => "ANTIGRAVITY_CONVERSATION_ID";
    public override IReadOnlyList<string> KeptEnvironmentPrefixes => ["GEMINI_"];
    public override IReadOnlyList<string> KeptEnvironmentVariables => ["GOOGLE_API_KEY"];
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.AgyModels;
    public override string[] LoginArguments => ["login", "--status"];
    public override IAgentStreamParser CreateStreamParser() => new AntigravityStreamParser();
    public override bool CanEdit => Runner.AgyPlatformAllowsEdits();
    public override bool SupportsStdin => false;
    public override IEnumerable<string> ExtraFolders() => [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin")];
    public override (string Id, string Answer) Parse(string output) => Replies.Antigravity(output);
    public override string? ExtractError(string stdout, string stderr) => Replies.ExtractAntigravityError(stdout, stderr);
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
        if (t.Session.Length > 0) Add(info, "--conversation", t.Session);
        Add(info, "-p", prompt);
    }
}

public sealed class ClaudeCode() : Assistant("claude", "Claude Code", "claude", ".claude/skills", "https://code.claude.com/docs/en/setup")
{
    public override string DeepLinkTemplate => "claude://sessions/{id}";
    public override string SourceSessionEnvVar => "CLAUDE_CODE_SESSION_ID";
    public override IReadOnlyList<string> KeptEnvironmentPrefixes => ["ANTHROPIC_", "CLAUDE_"];
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.ClaudeControl;
    public override bool ExplicitInvocationOnly => true;
    public override string VersionMarker => "Claude Code";
    public override string[] LoginArguments => ["auth", "status"];
    public override IAgentStreamParser CreateStreamParser() => new ClaudeStreamParser();
    public override ProviderSettings Defaults => base.Defaults with { AccessLimit = "read-only" };
    public override bool FileEditsOnly => true;
    public override bool SupportsSandboxShell => true;
    public override Version MinimumEditVersion { get; } = new(2, 1, 314);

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
        else Restrict(info);
        Model(info, t);
        if (t.Session.Length > 0) Add(info, "--resume", t.Session);
        if (!settings.AutoSave) Add(info, "--no-session-persistence");
    }
}
