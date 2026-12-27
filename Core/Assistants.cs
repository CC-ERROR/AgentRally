using System.Diagnostics;

namespace AgentRally.Core;

public static class Assistants
{
    public static IReadOnlyList<Assistant> All { get; } = [new Codex(), new Antigravity(), new ClaudeCode()];
    static readonly Dictionary<string, Assistant> Index = All.ToDictionary(a => a.Id);
    public static Assistant Get(string id) => Index.TryGetValue(id, out var a) ? a : throw new ArgumentException("Unknown assistant: " + id);
    public static string Display(string id) => Index.TryGetValue(id, out var a) ? a.Name : id;
}

public enum DiscoveryProtocol { Manual, CodexAppServer, AgyModels, ClaudeControl }

public abstract class Assistant(string id, string name, string command, string skills, string installUrl)
{
    public string Id => id;
    public string Name => name;
    public string Command => command;
    public string EnvKey => "AGENT_RALLY_" + command.ToUpperInvariant();
    public string InstallUrl => installUrl;
    public virtual string Prefix => "/";
    public virtual DiscoveryProtocol Discovery => DiscoveryProtocol.Manual;
    public virtual string[] LoginArguments => [];
    public virtual string VersionMarker => "";
    public virtual bool ExplicitInvocationOnly => false;
    public string DefaultRoot(string home) => Path.Combine(home, skills.Replace('/', Path.DirectorySeparatorChar));
    public virtual ProviderSettings Defaults => new() { HostEnabled = CanHost, TargetEnabled = Callable };
    public virtual bool CanEdit => true;
    public virtual bool FileEditsOnly => false;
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
    public virtual bool ValidSession(string id) => Guid.TryParseExact(id, "D", out _) && id.Length == 36;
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
    public override string VersionMarker => "codex-cli";
    public override string[] LoginArguments => ["login", "status"];
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.CodexAppServer;
    public override IEnumerable<string> ExtraFolders() => OperatingSystem.IsWindows() ? Runner.StoreCodexFolders() : [];
    public override (string Id, string Answer) Parse(string output) => Replies.Codex(output);
    public override string? ExtractError(string stdout, string stderr) => Replies.ExtractCodexError(stdout, stderr);
    public override void Configure(ProcessStartInfo info, Turn t, string prompt, Preferences settings, bool review)
    {
        Add(info, "exec", "--json", "--skip-git-repo-check", "-s", t.Write ? "workspace-write" : "read-only", "-C", t.Folder);
        Model(info, t);
        if (t.Session.Length > 0) Add(info, "resume", t.Session);
        Add(info, "-");
    }
}

sealed class Antigravity() : Assistant("antigravity", "Antigravity", "agy", ".gemini/config/skills", "https://antigravity.google/docs/getting-started/?tab=cli")
{
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.AgyModels;
    public override string[] LoginArguments => ["login", "--status"];
    public override bool CanEdit => Runner.AgyPlatformAllowsEdits();
    public override bool SupportsStdin => false;
    public override IEnumerable<string> ExtraFolders() => [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin")];
    public override (string Id, string Answer) Parse(string output) => Replies.Antigravity(output);
    public override string? ExtractError(string stdout, string stderr) => Replies.ExtractAntigravityError(stdout, stderr);
    public override void Configure(ProcessStartInfo info, Turn t, string prompt, Preferences settings, bool review)
    {
        if (t.Write && !CanEdit) throw new InvalidOperationException("Windows sandbox support unavailable. Use --read-only for Antigravity.");
        Add(info, "--output-format", "json", "--mode", t.Write ? "accept-edits" : "plan", "--print-timeout", $"{Math.Max(1, settings.TimeoutMinutes - 1)}m");
        // Use the same isolated server for direct read-only requests and nested reviews.
        Add(info, "--sandbox", "--no-server");
        if (!t.Write)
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
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.ClaudeControl;
    public override bool ExplicitInvocationOnly => true;
    public override string VersionMarker => "Claude Code";
    public override string[] LoginArguments => ["auth", "status"];
    public override ProviderSettings Defaults => base.Defaults with { AccessLimit = "read-only" };
    public override bool FileEditsOnly => true;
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
    public static void Restrict(ProcessStartInfo info)
    {
        Add(info, "--safe-mode", "--permission-mode", "plan", "--tools", "Read,Glob,Grep", "--disallowedTools", "mcp__*",
            "--disable-slash-commands", "--strict-mcp-config", "--setting-sources", "user",
            "--settings", """{"disableAllHooks":true,"autoMemoryEnabled":false}""");
    }
    public override void Configure(ProcessStartInfo info, Turn t, string prompt, Preferences settings, bool review)
    {
        Add(info, "-p", "--output-format", "json");
        if (t.Write)
        {
            if (review || !settings.AllowsEdits(this)) throw new InvalidOperationException("Claude Code is read-only.");
            // acceptEdits also allows some shell actions. Expose only the five file tools.
            Add(info, "--safe-mode", "--restricted", "--permission-mode", "acceptEdits", "--permission-prompts", "none",
                "--tools", "Read,Glob,Grep,Edit,Write", "--disallowedTools", "mcp__*", "--strict-mcp-config",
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
