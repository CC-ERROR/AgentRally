using System.Text.Json;

namespace AgentRally.Core;

public static class Replies
{
    public static (string Id, string Answer) Codex(string jsonLines)
    {
        if (string.IsNullOrWhiteSpace(jsonLines))
            throw new InvalidDataException("Codex response is empty.");

        string? threadId = null;
        string? answer = null;

        using var reader = new StringReader(jsonLines);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            using var doc = ParseObject(line, "Codex");
            var root = doc.RootElement;
            if (!TryGetString(root, "type", out var type))
                continue;

            switch (type)
            {
                case "error":
                case "turn.failed":
                    throw new InvalidDataException("Codex response reported a failure.");

                case "thread.started":
                    if (!TryGetString(root, "thread_id", out var id) || !IsValidUuid(id))
                        throw new InvalidDataException("Codex response has an invalid thread ID.");
                    if (threadId != null && threadId != id)
                        throw new InvalidDataException("Conflicting thread IDs.");
                    threadId = id;
                    break;

                case "item.completed":
                    if (root.TryGetProperty("item", out var item) &&
                        item.ValueKind == JsonValueKind.Object &&
                        TryGetString(item, "type", out var itemType) &&
                        itemType == "agent_message")
                    {
                        answer = TryGetString(item, "text", out var text) ? text : null;
                    }
                    break;
            }
        }

        if (threadId is null)
            throw new InvalidDataException("Codex response is missing a valid thread ID.");

        if (string.IsNullOrWhiteSpace(answer))
            throw new InvalidDataException("Codex response is missing a non-empty answer.");

        return (threadId, answer);
    }

    public static (string Id, string Answer) Antigravity(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("Antigravity response is empty.");

        using var doc = ParseObject(json, "Antigravity");
        var root = doc.RootElement;

        if (!TryGetString(root, "status", out var status) || status != "SUCCESS")
            throw new InvalidDataException("Antigravity response did not succeed.");

        if (root.TryGetProperty("denied_actions", out var denied) &&
            (denied.ValueKind != JsonValueKind.Array || denied.GetArrayLength() != 0))
        {
            // Never copy raw commands or arguments into plaintext history.
            var tool = "tool request";
            if (denied.ValueKind == JsonValueKind.Array && denied[0].ValueKind == JsonValueKind.Object)
            {
                var first = denied[0];
                if (TryGetString(first, "tool_name", out var name) || TryGetString(first, "tool", out name) ||
                    TryGetString(first, "action", out name))
                    tool = name switch
                    {
                        "Bash" or "PowerShell" or "command" or "run_command" => $"shell command ({name})",
                        "Read" or "Glob" or "Grep" => $"file request ({name})",
                        _ => tool
                    };
            }
            throw new InvalidDataException($"Antigravity denied a {tool}. The non-interactive CLI cannot prompt for approval. " +
                "For read-only reviews use built-in file tools. Check for partial changes before continuing. Do not retry automatically.");
        }

        if (!TryGetString(root, "conversation_id", out var id) || !IsValidUuid(id))
            throw new InvalidDataException("Antigravity response has an invalid conversation ID.");

        if (!TryGetString(root, "response", out var answer) || string.IsNullOrWhiteSpace(answer))
            throw new InvalidDataException("Antigravity response is missing a non-empty answer.");

        return (id, answer);
    }

    public static (string Id, string Answer) Claude(string json)
    {
        using var doc = ParseObject(json, "Claude Code");
        var root = doc.RootElement;
        if (!TryGetString(root, "type", out var type) || type != "result" ||
            !TryGetString(root, "subtype", out var subtype) || subtype != "success" ||
            !root.TryGetProperty("is_error", out var error) || error.ValueKind != JsonValueKind.False)
            throw new InvalidDataException("Claude Code reported an error. Check login, permissions and quota.");
        if (root.TryGetProperty("permission_denials", out var denied) &&
            (denied.ValueKind != JsonValueKind.Array || denied.GetArrayLength() != 0))
            throw new InvalidDataException("Claude Code denied a tool request. Check for partial changes before continuing. Do not retry automatically.");
        if (!TryGetString(root, "session_id", out var id) || !IsValidUuid(id) ||
            !TryGetString(root, "result", out var result) || string.IsNullOrWhiteSpace(result))
            throw new InvalidDataException("Claude Code returned an invalid session or empty answer.");
        return (id, result);
    }

    private static JsonDocument ParseObject(string json, string source)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new InvalidDataException($"{source} response contains invalid JSON.");
        }

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            doc.Dispose();
            throw new InvalidDataException($"{source} response must be a JSON object.");
        }

        return doc;
    }

    private static bool TryGetString(JsonElement element, string propertyName, out string value)
    {
        if (element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.String &&
            property.GetString() is { } text)
        {
            value = text;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool IsValidUuid(string value) =>
        value.Length == 36 && Guid.TryParseExact(value, "D", out _);
}

