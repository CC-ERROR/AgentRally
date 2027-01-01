using System.Diagnostics;
using System.Text.Json;

namespace AgentRally.Core;

public sealed class OpenCode() : Assistant("opencode", "OpenCode", "opencode",
    ".config/opencode/skills", "https://opencode.ai/download")
{
    public const string VerifiedVersion = "2.6.7";
    public static bool SupportsVersion(string output) => output.Trim() == $"opencode v{VerifiedVersion}";
    public static bool ValidModel(string id) => id.IndexOf('/') > 0 && !id.EndsWith('/') &&
        !id.StartsWith('-') && !id.Contains("//") && !id.Contains("/#") && !id.EndsWith('#') &&
        !id.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));
    public override DiscoveryProtocol Discovery => DiscoveryProtocol.OpenCodeModels;
    public override string[] LoginArguments => ["auth", "list", "--standalone", "--format", "json"];
    public override string SourceSessionEnvVar => "OPENCODE_SESSION_ID";
    // OpenCode also discovers ~/.claude/skills. Do not shadow Claude's ask-* commands.
    internal override string SkillPrefix => "opencode-ask-";
    internal override string SkillSessionLabel => "ID";
    public override string Prefix => "";
    internal override string SkillHostHint =>
        "仅在 OpenCode 中使用此技能。调用时保留 --from opencode，由 AgentRally 从 OPENCODE_SESSION_ID 读取当前对话 ID。请勿手动传入其他会话 ID。\n" +
        "Use this skill only in OpenCode. Keep --from opencode. AgentRally reads OPENCODE_SESSION_ID automatically. Never substitute another session ID.\n\n";
    public override ProviderSettings Defaults => new();
    public override string VersionMarker => "opencode";
    public override IReadOnlyList<string> KeptEnvironmentVariables => ["OPENCODE_API_KEY"];

    internal override IEnumerable<string> ExtraExecutables()
    {
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (Path.IsPathFullyQualified(local))
                yield return Path.Combine(local, "Programs", "ai.opencode.desktop", "opencode-cli.exe");
        }
        else
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (Path.IsPathFullyQualified(home))
                yield return Path.Combine(home, ".opencode", "bin", "opencode");
        }
    }

    public override bool ValidSession(string id) => id.Length is > 4 and <= 128 &&
        id.StartsWith("ses_", StringComparison.Ordinal) && id.Skip(4).All(char.IsAsciiLetterOrDigit);

    internal override string AllocateSessionId() =>
        "ses_" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(13)).ToLowerInvariant();

    // Apply the same restrictions to the selected agent and the global tool policy.
    static readonly string Policy = CreatePolicy();
    static string CreatePolicy()
    {
        var permissions = new[] { "*", "read", "glob", "grep" }
            .Select(action => new { action, resource = "*", effect = action == "*" ? "deny" : "allow" }).ToArray();
        return JsonSerializer.Serialize(new
        {
            permissions,
            agents = new { rally = new { description = "Read-only AgentRally review", permissions } }
        });
    }

    public override void Configure(ProcessStartInfo info, Turn turn, string prompt, Preferences settings, bool review)
    {
        if (turn.Write || turn.FullAccess || turn.SandboxShell)
            throw new InvalidOperationException("OpenCode is read-only.");
        if (turn.Model.Length > 0 && !ValidModel(turn.Model))
            throw new ArgumentException("OpenCode requires a provider/model ID.");
        if (turn.Effort.Length != 0)
            throw new ArgumentException("OpenCode uses --model provider/model#variant instead of --effort.");
        if (turn.Session.Length > 0 && !ValidSession(turn.Session))
            throw new ArgumentException("Invalid OpenCode session ID.");
        info.Environment["OPENCODE_CONFIG_CONTENT"] = Policy;
        Add(info, "run", "--standalone", "--format", "json", "--agent", "rally", "--title", "AgentRally");
        Model(info, turn);
        if (turn.Session.Length > 0) Add(info, "--session", turn.Session);
    }

    internal override async Task CheckRunAsync(string exe, Turn turn, CancellationToken token)
    {
        // Older CLIs may ignore the v2 permissions schema. Fail before sending any prompt.
        async Task<string> Query(params string[] args)
        {
            var info = Runner.CliStartInfo(exe, Id);
            info.WorkingDirectory = turn.Folder;
            info.Environment["OPENCODE_CONFIG_CONTENT"] = Policy;
            Add(info, args);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            using var process = Process.Start(info) ?? throw new IOException("Could not start OpenCode.");
            try
            {
                process.StandardInput.Close();
                var stdout = Runner.ReadBoundedAsync(process.StandardOutput, 4 * 1024 * 1024, timeout.Token);
                var stderr = Runner.ReadBoundedAsync(process.StandardError, 4096, timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(stdout, stderr);
                if (process.ExitCode != 0) throw CreateError(process.ExitCode, "", await stderr);
                return (await stdout).Trim();
            }
            finally
            {
                if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); }
            }
        }

        if (!SupportsVersion(await Query("--version")))
            throw new InvalidOperationException($"OpenCode read-only permissions require the verified CLI version {VerifiedVersion}.");
        if (turn.Session.Length == 0) return;

        // run --session silently creates a new empty session for a missing ID.
        // The CLI defaults to 100. Request metadata only, never export conversation text.
        var listing = await Query("session", "list", "--standalone", "--format", "json", "--max-count", "5000");
        try
        {
            using var doc = JsonDocument.Parse(listing);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                var matches = doc.RootElement.EnumerateArray()
                    .Where(item => ProviderStream.Text(item, "id") == turn.Session).Take(2).ToArray();
                if (matches.Length == 1 && SameDirectory(ProviderStream.Text(matches[0], "directory"), turn.Folder, comparison)) return;
            }
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid OpenCode session list.", ex); }
        throw new InvalidOperationException("Cannot verify the OpenCode session in this directory. Use --new-session.");
    }

    public static bool SameDirectory(string reported, string expected, StringComparison comparison)
    {
        static string Normalize(string path) =>
            Path.IsPathFullyQualified(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))
                : Path.TrimEndingDirectorySeparator(path);
        return Normalize(reported).Equals(Normalize(expected), comparison);
    }

    public override Task<string?> DeleteNativeSessionAsync(string? exe, string sessionId, CancellationToken token) =>
        ValidSession(sessionId) ? RunCleanupCommandAsync(exe, ["session", "delete", "--standalone", sessionId], token,
            missingSessionMessage: $"Session not found: {sessionId}")
            : Task.FromResult<string?>("Invalid OpenCode session ID.");

    public override async Task CleanupEphemeralSessionAsync(string exe, string sessionId, CancellationToken token)
    {
        if (await DeleteNativeSessionAsync(exe, sessionId, token) is string error)
            throw new IOException($"Could not delete OpenCode session {sessionId}: {error}");
    }

    public override IAgentStreamParser CreateStreamParser() => new OpenCodeStreamParser(this);
    public override (string Id, string Answer) Parse(string output)
    {
        var result = OpenCodeStreamParser.TryDecode(output) ?? throw new InvalidDataException("Invalid OpenCode response.");
        if (result.Error.Length > 0)
        {
            var failure = new InvalidDataException(result.Error);
            failure.Data["error_code"] = Replies.ClassifyError(result.Error);
            throw failure;
        }
        if (!result.Complete || !ValidSession(result.Session) || string.IsNullOrWhiteSpace(result.Answer))
            throw new InvalidDataException("Incomplete OpenCode response.");
        return (result.Session, result.Answer);
    }

    public override string? ExtractError(string stdout, string stderr)
    {
        if (OpenCodeStreamParser.TryDecode(stdout) is { Error.Length: > 0 } result) return result.Error;
        return base.ExtractError(stdout, stderr);
    }
}
