using AgentRally.Core;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace Desktop;

public record ModelOption(string Id, string Name, bool IsDefault = false);
public record OpenCodeStatus(bool Compatible, int? CredentialProviders);
public record ToolReport(string Version, bool SignedIn, ModelOption[] Models, OpenCodeStatus? OpenCode = null)
{
    public bool CanCache => Models.Length > 0 && (OpenCode is { Compatible: true, CredentialProviders: not null } ||
        (OpenCode == null && SignedIn));
}

public static class ModelDiscovery
{
    static readonly string ClientVersion =
        (typeof(ModelDiscovery).Assembly.GetName().Version ?? new Version(0, 9, 0)).ToString(3);

    public static async Task<ToolReport> Query(string path, string target, CancellationToken cancel)
    {
        var assistant = Assistants.Get(target);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        var token = timeout.Token;

        async Task<(int Exit, string Output)> Run(params string[] args)
        {
            using var process = Start(path, target, token, args);
            using var registration = token.Register(() => Stop(process));
            try
            {
                process.StandardInput.Close();
                var stdout = process.StandardOutput.ReadToEndAsync(token);
                var stderr = process.StandardError.ReadToEndAsync(token);
                await process.WaitForExitAsync(token).ConfigureAwait(false);
                var output = await stdout.ConfigureAwait(false);
                var errors = await stderr.ConfigureAwait(false);
                return (process.ExitCode, args[0] == "--version" && assistant.Discovery != DiscoveryProtocol.OpenCodeModels
                    ? output + " " + errors : output);
            }
            finally { Stop(process); }
        }

        var version = await Run("--version").ConfigureAwait(false);
        var match = Regex.Match(version.Output, @"(?:\b|(?<=\bv))\d+\.\d+\.\d+[\w.-]*");
        if (version.Exit != 0 || !match.Success || !version.Output.Contains(assistant.VersionMarker, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unknown {assistant.Name} CLI version");
        if (assistant.Discovery == DiscoveryProtocol.OpenCodeModels)
        {
            if (!OpenCode.SupportsVersion(version.Output))
                return new(match.Value, false, [], new(false, null));

            // Local models may work without credentials. Query the catalog independently of auth.
            var catalog = new ToolReport(match.Value, false, [], new(true, null));
            try
            {
                var list = await Run("models", "--standalone").ConfigureAwait(false);
                if (list.Exit == 0) catalog = catalog with { Models = OpenCodeModels(list.Output) };
                var credentials = await Run(assistant.LoginArguments).ConfigureAwait(false);
                if (credentials.Exit == 0)
                    catalog = catalog with { OpenCode = new(true, CredentialCount(credentials.Output)) };
            }
            catch (Exception ex) when (!cancel.IsCancellationRequested &&
                ex is IOException or OperationCanceledException or JsonException or InvalidOperationException)
            {
                // Keep any catalog already received. Never display credential output.
            }
            return catalog;
        }
        if (assistant.LoginArguments.Length == 0) return new ToolReport(match.Value, false, []);
        var login = await Run(assistant.LoginArguments).ConfigureAwait(false);
        var report = new ToolReport(match.Value, assistant.Discovery != DiscoveryProtocol.ClaudeControl && login.Exit == 0, []);
        try
        {
            if (assistant.Discovery == DiscoveryProtocol.ClaudeControl)
            {
                using var auth = JsonDocument.Parse(login.Output);
                report = report with { SignedIn = login.Exit == 0 && auth.RootElement.GetProperty("loggedIn").GetBoolean() };
                return report with { Models = await ClaudeModels(path, assistant.Id, token).ConfigureAwait(false) };
            }
            if (assistant.Discovery == DiscoveryProtocol.CodexAppServer) return report with { Models = await CodexModels(path, assistant.Id, token).ConfigureAwait(false) };
            if (assistant.Discovery != DiscoveryProtocol.AgyModels) return report;
            var list = await Run("models").ConfigureAwait(false);
            if (list.Exit != 0) return report;
            var models = list.Output.Split('\n').Select(line => line.Trim().Split('\t', 2))
                .Where(parts => parts.Length == 2 && Valid(parts[0]))
                .Select(parts => new ModelOption(parts[0], parts[1].Trim())).DistinctBy(m => m.Id).ToArray();
            return report with { Models = models };
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested &&
            ex is IOException or InvalidDataException or JsonException or OperationCanceledException or InvalidOperationException or KeyNotFoundException)
        {
            return report;
        }
    }

    static bool Valid(string id) => id.Length > 0 && !id.StartsWith('-') && !id.Any(char.IsWhiteSpace) && !id.Any(char.IsControl);

    internal static ModelOption[] OpenCodeModels(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(OpenCode.ValidModel)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(id => new ModelOption(id, id)).ToArray();

    internal static int? CredentialCount(string output)
    {
        using var doc = JsonDocument.Parse(output);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        var providers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
                !Valid(id.GetString()!) || !entry.TryGetProperty("connections", out var connections) ||
                connections.ValueKind != JsonValueKind.Array) return null;
            if (connections.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.Object &&
                c.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(type.GetString())))
                providers.Add(id.GetString()!);
        }
        return providers.Count;
    }

    static Process Start(string path, string target, CancellationToken token, params string[] args)
    {
        token.ThrowIfCancellationRequested();
        var info = Runner.CliStartInfo(path, target);
        info.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException("CLI launch failed");
    }

    static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    // Ask for SDK initialization metadata only. Never send a user message during discovery.
    static async Task<ModelOption[]> ClaudeModels(string path, string target, CancellationToken token)
    {
        var info = Runner.CliStartInfo(path, target);
        info.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var arg in new[] { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--no-session-persistence" })
            info.ArgumentList.Add(arg);
        ClaudeCode.Restrict(info);
        using var p = Process.Start(info) ?? throw new IOException("Claude Code launch failed");
        using var registration = token.Register(() => Stop(p));
        try
        {
            var errors = p.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            var output = p.StandardOutput.ReadToEndAsync(token);
            await p.StandardInput.WriteLineAsync("""{"type":"control_request","request_id":"agentrally","request":{"subtype":"initialize"}}""");
            p.StandardInput.Close();
            await p.WaitForExitAsync(token);
            await errors;
            if (p.ExitCode != 0) return [];
            foreach (var line in (await output).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.GetProperty("type").GetString() != "control_response") continue;
                var reply = root.GetProperty("response");
                if (reply.GetProperty("request_id").GetString() != "agentrally" || reply.GetProperty("subtype").GetString() != "success") continue;
                var result = new List<ModelOption>();
                foreach (var model in reply.GetProperty("response").GetProperty("models").EnumerateArray())
                {
                    var value = model.GetProperty("value").GetString();
                    if (value == null || !Valid(value) || value == "default") continue;
                    var name = model.TryGetProperty("displayName", out var d) ? d.GetString() : null;
                    result.Add(new(value, name ?? value));
                }
                return result.DistinctBy(m => m.Id).ToArray();
            }
            return [];
        }
        finally { Stop(p); }
    }

    static async Task<ModelOption[]> CodexModels(string path, string target, CancellationToken token)
    {
        using var server = Start(path, target, token, "app-server");
        using var registration = token.Register(() => Stop(server));
        _ = server.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
        int sequence = 0;
        async Task<JsonElement> Request(string method, object parameters)
        {
            int id = ++sequence;
            await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { id, method, @params = parameters }));
            while (await server.StandardOutput.ReadLineAsync(token) is string line)
            {
                using var doc = JsonDocument.Parse(line);
                var message = doc.RootElement;
                if (!message.TryGetProperty("id", out var response) || response.ToString() != id.ToString()) continue;
                if (!message.TryGetProperty("result", out var result)) throw new InvalidDataException(method);
                return result.Clone();
            }
            throw new EndOfStreamException();
        }

        try
        {
            await Request("initialize", new { clientInfo = new { name = "agent_rally", version = ClientVersion } });
            await server.StandardInput.WriteLineAsync("""{"method":"initialized"}""");
            var models = new List<ModelOption>();
            var seen = new HashSet<string>();
            string? cursor = null;
            do
            {
                var page = await Request("model/list", new { cursor });
                foreach (var item in page.GetProperty("data").EnumerateArray())
                {
                    var id = item.GetProperty("model").GetString();
                    if (id == null || !Valid(id)) continue;
                    var name = item.TryGetProperty("displayName", out var label) ? label.GetString() : null;
                    models.Add(new(id, name ?? id, item.TryGetProperty("isDefault", out var flag) && flag.ValueKind == JsonValueKind.True));
                }
                cursor = page.TryGetProperty("nextCursor", out var next) ? next.GetString() : null;
            } while (!string.IsNullOrEmpty(cursor) && seen.Add(cursor));
            return models.DistinctBy(m => m.Id).ToArray();
        }
        finally
        {
            try
            {
                server.StandardInput.Close();
                using var grace = new CancellationTokenSource(1000);
                await server.WaitForExitAsync(grace.Token);
            }
            catch (OperationCanceledException) { }
            finally { Stop(server); }
        }
    }
}
