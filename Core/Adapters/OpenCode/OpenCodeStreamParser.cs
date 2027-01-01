using System.Text;
using System.Text.Json;

namespace AgentRally.Core;

internal sealed class OpenCodeStreamParser(OpenCode adapter) : IAgentStreamParser
{
    internal sealed record Result(string Session, string Answer, string Error, bool Complete);
    readonly StringBuilder text = new();
    string error = "";
    bool started;
    bool invalidSession;
    public string SessionId { get; private set; } = "";
    public bool Failed => error.Length > 0;
    public bool Complete { get; private set; }
    public bool RequiresCompletionSignal => true;
    public string PartialText => Failed ? "" : text.ToString();
    public string Output => !Complete && !Failed ? "" :
        JsonSerializer.Serialize(new Result(SessionId, PartialText, error, Complete));

    internal static Result? TryDecode(string output)
    {
        if (string.IsNullOrEmpty(output)) return null;
        try
        {
            if (JsonSerializer.Deserialize<Result>(output) is { Session: not null, Answer: not null, Error: not null } result)
                return result;
        }
        catch (JsonException) { }
        return null;
    }

    bool Fail(string message)
    {
        if (!Failed) error = message;
        Complete = false;
        return false;
    }

    public bool Feed(JsonElement root, string rawLine)
    {
        var kind = ProviderStream.Text(root, "type");
        if (kind is not ("step_start" or "step_finish" or "tool_use" or "text" or "error" or "reasoning"))
            return false;
        var id = ProviderStream.Text(root, "sessionID");
        root.TryGetProperty("part", out var part);
        var nested = ProviderStream.Text(part, "sessionID");
        if (invalidSession || !adapter.ValidSession(id) || (SessionId.Length > 0 && SessionId != id) ||
            (nested.Length > 0 && nested != id))
        {
            invalidSession = true;
            SessionId = "";
            return Fail("Invalid or inconsistent OpenCode session ID.");
        }
        SessionId = id;
        if (Failed) return false;
        if (kind == "error")
        {
            root.TryGetProperty("error", out var detail);
            var message = Replies.SanitizeError(ProviderStream.Text(detail, "message"));
            return Fail(message.Length == 0 ? "OpenCode reported an error." : message);
        }
        if (Complete) return Fail("Unexpected OpenCode event after completion.");
        if (kind == "step_start" && !started)
        {
            started = true;
            text.Clear();
            return true;
        }
        if (!started || part.ValueKind != JsonValueKind.Object)
            return Fail("Invalid OpenCode step.");
        switch (kind)
        {
            case "text":
                var value = ProviderStream.Text(part, "text");
                text.Append(value);
                return value.Length > 0;
            case "tool_use":
                part.TryGetProperty("state", out var state);
                if (ProviderStream.Text(part, "tool") is not ("read" or "glob" or "grep") ||
                    ProviderStream.Text(state, "error").Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
                    return Fail("OpenCode tool denied by read-only permissions. Review incomplete.");
                return ProviderStream.Text(state, "status") == "completed" ||
                    Fail("OpenCode file tool failed. Review incomplete.");
            case "step_finish":
                started = false;
                var reason = ProviderStream.Text(part, "reason");
                if (reason == "tool-calls") return true;
                if (reason != "stop") return Fail("OpenCode stopped without a final response.");
                Complete = true;
                return true;
            case "reasoning": return false;
            default: return Fail("Unexpected OpenCode step.");
        }
    }
}
