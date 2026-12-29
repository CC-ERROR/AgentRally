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
    AgentCapabilities Capabilities = AgentCapabilities.ReadOnly | AgentCapabilities.WorkspaceWrite | AgentCapabilities.FullAccess,
    string IconPathData = "",
    string IconColor = "");

public interface IAgentStreamParser
{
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
    IAgentStreamParser CreateStreamParser();
    Task CheckWriteAsync(string exe, CancellationToken token);
    string ReportedModel(string output);
    void Configure(ProcessStartInfo info, Turn turn, string prompt, Preferences settings, bool review);
    (string Id, string Answer) Parse(string output);
    string? ExtractError(string stdout, string stderr);
    CliException CreateError(int exitCode, string stdout, string stderr);
    string RenderSkillPromptHint();
}

public static class AgentRegistry
{
    static readonly object Gate = new();
    static List<Assistant> adapters = [new Codex(), new Antigravity(), new ClaudeCode()];
    static Dictionary<string, Assistant> index = BuildIndex(adapters);

    static Dictionary<string, Assistant> BuildIndex(IEnumerable<Assistant> items) =>
        items.ToDictionary(a => a.Id, StringComparer.Ordinal);

    public static IReadOnlyList<Assistant> All
    {
        get { lock (Gate) return adapters.ToArray(); }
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

    public static void Register(Assistant adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        lock (Gate)
        {
            if (index.ContainsKey(adapter.Id))
                throw new InvalidOperationException("Duplicate assistant ID: " + adapter.Id);
            adapters = [.. adapters, adapter];
            index = BuildIndex(adapters);
        }
    }

    public static bool Unregister(string id)
    {
        lock (Gate)
        {
            if (!index.ContainsKey(id)) return false;
            adapters = adapters.Where(a => a.Id != id).ToList();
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
        return new Scope(adapter.Id);
    }

    sealed class Scope(string id) : IDisposable
    {
        int disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
                Unregister(id);
        }
    }
}
