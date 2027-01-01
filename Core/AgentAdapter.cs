using System.Diagnostics;
using System.Text.Json;

namespace AgentRally.Core;

[Flags]
public enum AgentCapabilities
{
    None = 0,
    ReadOnly = 1 << 0,
    FileEdit = 1 << 1,
    SandboxShell = 1 << 2,
    WorkspaceWrite = 1 << 3,
    FullAccess = 1 << 4
}

public enum SkillInjectionStrategy
{
    SkillDirectory,
    ProjectRules,
    Mcp
}

public sealed record AgentDescriptor(
    string Id,
    string Name,
    string Command,
    string SkillsPath,
    string InstallUrl,
    string DeepLinkTemplate = "",
    string SourceSessionEnvVar = "",
    string Prefix = "/",
    DiscoveryProtocol Discovery = DiscoveryProtocol.Manual,
    SkillInjectionStrategy SkillStrategy = SkillInjectionStrategy.SkillDirectory,
    AgentCapabilities Capabilities = AgentCapabilities.ReadOnly,
    string IconPathData = "",
    string IconColor = "");

public interface IAgentStreamParser
{
    string SessionId => "";
    string Output { get; }
    string PartialText { get; }
    bool Complete { get; }
    bool Failed { get; }
    bool RequiresCompletionSignal { get; }
    bool Feed(JsonElement root, string rawLine);
}

public interface IAgentAdapter
{
    AgentDescriptor Descriptor { get; }
    string Id { get; }
    string Name { get; }
    string Command { get; }
    string EnvKey { get; }
    string InstallUrl { get; }
    string Prefix { get; }
    DiscoveryProtocol Discovery { get; }
    string[] LoginArguments { get; }
    string VersionMarker { get; }
    bool ExplicitInvocationOnly { get; }
    ProviderSettings Defaults { get; }
    bool CanEdit { get; }
    bool FileEditsOnly { get; }
    bool SupportsSandboxShell { get; }
    bool SandboxShellAvailable { get; }
    Version? MinimumEditVersion { get; }
    string EditAccessLimit { get; }
    string EditMode { get; }
    bool SupportsStdin { get; }
    bool CanHost { get; }
    bool Callable { get; }
    bool CanResume { get; }
    IReadOnlyList<string> EffortLevels => [];
    string DefaultRoot(string home);
    IEnumerable<string> ExtraFolders();
    string SessionLink(string id);
    string? ReadSourceSessionFromEnvironment();
    bool ShouldStripEnvironmentVariable(string key);
    bool ValidSession(string id);
    bool ValidSourceSession(string id);
    StringComparer SessionComparer { get; }
    IAgentStreamParser CreateStreamParser();
    Task CleanupEphemeralSessionAsync(string exe, string sessionId, CancellationToken token);
    Task<string?> DeleteNativeSessionAsync(string? exe, string sessionId, CancellationToken token);
    Task CheckWriteAsync(string exe, CancellationToken token);
    string ReportedModel(string output);
    void Configure(ProcessStartInfo info, Turn turn, string prompt, Preferences settings, bool review);
    (string Id, string Answer) Parse(string output);
    string? ExtractError(string stdout, string stderr);
    CliException CreateError(int exitCode, string stdout, string stderr);
    string RenderSkillPromptHint();
}

internal sealed class AgentEnvironment
{
    readonly HashSet<string> sessions = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> reserved = new(StringComparer.OrdinalIgnoreCase) { "GOOGLE_API_KEY", "OPENCODE" };
    readonly HashSet<string> prefixes = new(StringComparer.OrdinalIgnoreCase)
        { "ANTHROPIC_", "CLAUDE_", "GEMINI_", "CODEX_", "OPENAI_", "CHATGPT_", "OPENCODE_" };
    readonly HashSet<string> allowed;
    readonly string[] allowedPrefixes;

    // Capture one catalog snapshot per process. Declaring a provider-specific
    // credential also hides it from every other provider.
    internal AgentEnvironment(Assistant? recipient)
    {
        foreach (var a in AgentRegistry.All)
        {
            if (a.SourceSessionEnvVar.Length > 0) sessions.Add(a.SourceSessionEnvVar);
            reserved.UnionWith(a.KeptEnvironmentVariables);
            prefixes.UnionWith(a.KeptEnvironmentPrefixes.Where(p => p.Length > 0));
        }
        allowed = new(recipient?.KeptEnvironmentVariables ?? [], StringComparer.OrdinalIgnoreCase);
        allowedPrefixes = recipient?.KeptEnvironmentPrefixes.Where(p => p.Length > 0).ToArray() ?? [];
    }

    internal bool ShouldStrip(string key)
    {
        if (sessions.Contains(key)) return true;
        if (allowed.Contains(key) || allowedPrefixes.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return false;
        return reserved.Contains(key) || prefixes.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }
}

public static class AgentRegistry
{
    static readonly object Gate = new();
    static IReadOnlyList<Assistant> adapters = Array.AsReadOnly<Assistant>([new Codex(), new Antigravity(), new ClaudeCode(), new OpenCode()]);
    static Dictionary<string, Assistant> index = BuildIndex(adapters);

    static Dictionary<string, Assistant> BuildIndex(IEnumerable<Assistant> items) =>
        items.ToDictionary(a => a.Id, StringComparer.Ordinal);

    public static IReadOnlyList<Assistant> All
    {
        get { lock (Gate) return adapters; }
    }

    public static Assistant Get(string id)
    {
        lock (Gate)
            return index.TryGetValue(id, out var a) ? a : throw new ArgumentException("Unknown assistant: " + id);
    }

    public static bool TryGet(string id, out Assistant? adapter)
    {
        lock (Gate) return index.TryGetValue(id, out adapter);
    }

    public static string Display(string id)
    {
        lock (Gate) return index.TryGetValue(id, out var a) ? a.Name : id;
    }

    public static bool ValidSourceSession(string source, string session) =>
        session.Length > 0 && !session.Any(char.IsControl) &&
        (source.Length == 0 ? Guid.TryParseExact(session, "D", out _) :
            TryGet(source, out var adapter) && adapter!.ValidSourceSession(session));

    public static void Register(Assistant adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        // IDs double as skill directory suffixes, CLI arguments and control names.
        if (string.IsNullOrEmpty(adapter.Id) || adapter.Id[0] == '-' ||
            adapter.Id.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-'))
            throw new ArgumentException("Use lowercase letters, digits and internal hyphens for assistant IDs.", nameof(adapter));
        lock (Gate)
        {
            if (index.ContainsKey(adapter.Id))
                throw new InvalidOperationException("Duplicate assistant ID: " + adapter.Id);
            adapters = Array.AsReadOnly<Assistant>([.. adapters, adapter]);
            index = BuildIndex(adapters);
        }
    }

    public static bool Unregister(string id)
    {
        lock (Gate)
        {
            if (!index.ContainsKey(id)) return false;
            adapters = Array.AsReadOnly(adapters.Where(a => a.Id != id).ToArray());
            index = BuildIndex(adapters);
            return true;
        }
    }

    /// <summary>
    /// Registers an adapter for the lifetime of the returned scope (useful for contract tests and plugins).
    /// </summary>
    public static IDisposable UseScoped(Assistant adapter)
    {
        Register(adapter);
        return new Scope(adapter);
    }

    sealed class Scope(Assistant adapter) : IDisposable
    {
        int disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            lock (Gate)
                if (index.TryGetValue(adapter.Id, out var current) && ReferenceEquals(current, adapter))
                    Unregister(adapter.Id);
        }
    }
}
