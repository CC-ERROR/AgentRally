using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentRally.Core;

public sealed class CliException(string code, string message) : IOException(message)
{
    public string Code { get; } = code;
}

public static partial class Replies
{
    const int MaxErrorLength = 400;

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.CultureInvariant, 200)]
    private static partial Regex AnsiPattern();

    [GeneratedRegex(@"(?i)(authorization\s*[:=]\s*|bearer\s+)[A-Za-z0-9._\-+/=]{8,}", RegexOptions.CultureInvariant, 200)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(@"\b(sk-[A-Za-z0-9_\-]{12,}|AIza[A-Za-z0-9_\-]{20,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})\b", RegexOptions.CultureInvariant, 200)]
    private static partial Regex TokenPrefixPattern();

    [GeneratedRegex(@"(?i)\b(api[_-]?key|access[_-]?token|refresh[_-]?token|secret|password)\s*[:=]\s*[""']?[^\s""',;]{6,}[""']?", RegexOptions.CultureInvariant, 200)]
    private static partial Regex SecretAssignPattern();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 200)]
    private static partial Regex WhitespacePattern();

    public static string SanitizeError(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var clean = AnsiPattern().Replace(text, "");
        clean = BearerPattern().Replace(clean, "$1[REDACTED]");
        clean = TokenPrefixPattern().Replace(clean, "[REDACTED]");
        clean = SecretAssignPattern().Replace(clean, "$1=[REDACTED]");
        clean = WhitespacePattern().Replace(clean, " ").Trim();
        return clean.Length > MaxErrorLength ? clean[..MaxErrorLength].TrimEnd() + "…" : clean;
    }

    public static string ClassifyError(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return "cli_error";
        var s = detail.ToLowerInvariant();
        if (ContainsAny(s, "usage limit", "quota", "insufficient_quota", "rate limit", "rate_limit",
                "too many requests", "429", "credit balance", "out of credits", "billing", "limit reached", "capacity"))
            return "quota";
        if (ContainsAny(s, "unauthorized", "unauthenticated", "401", "not logged in", "login required",
                "sign in", "sign-in", "invalid api key", "invalid_api_key", "token expired", "authentication", "auth failed"))
            return "auth";
        if (ContainsAny(s, "error_max_turns", "max turns", "maximum turns", "turn limit"))
            return "max_turns";
        if (ContainsAny(s, "model not found", "model_not_found", "unsupported model", "not supported when using",
                "invalid model", "unknown model", "model metadata"))
            return "model";
        if (ContainsAny(s, "permission denied", "access denied", "forbidden", "403", "denied", "sandbox"))
            return "denied";
        if (ContainsAny(s, "econnrefused", "econnreset", "etimedout", "connection timed out", "connection timeout", "connect timeout",
                "dns lookup", "dns error", "enotfound", "no such host", "failed to lookup address", "os error 11001",
                "stream disconnected", "connection refused", "network", "connection reset", "502", "503", "504"))
            return "network";
        if (ContainsAny(s, "timeout", "timed out", "deadline exceeded")) return "timeout";
        return "cli_error";
    }

    public static string FormatError(string provider, int? exitCode, string? rawDetail, out string code)
    {
        var detail = SanitizeError(rawDetail);
        code = ClassifyError(detail);
        if (detail.Length == 0)
            return exitCode is int c
                ? $"{provider} CLI exited with code {c}. Check sign-in, model and permissions."
                : $"{provider} reported an error. Check sign-in, model and permissions.";
        return code switch
        {
            "quota" => $"{provider} quota/rate limit reached: {detail}",
            "auth" => $"{provider} authentication required: {detail}",
            "max_turns" => $"{provider} reached max turns: {detail}",
            "model" => $"{provider} model unavailable: {detail}",
            "denied" => $"{provider} permission denied: {detail}",
            "network" => $"{provider} network error: {detail}",
            "timeout" => $"{provider} timed out: {detail}",
            _ => exitCode is int c ? $"{provider} CLI failed (exit code {c}): {detail}" : $"{provider} reported an error: {detail}"
        };
    }

    public static string? ExtractStderrError(string? stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return null;
        string? bestMatch = null;
        string? lastLine = null;
        using var reader = new StringReader(stderr);
        while (reader.ReadLine() is { } raw)
        {
            var line = AnsiPattern().Replace(raw, "").Trim();
            if (line.Length == 0 || line.StartsWith("at ", StringComparison.Ordinal) || line.StartsWith("--- End of", StringComparison.Ordinal))
                continue;
            lastLine = line;
            var lower = line.ToLowerInvariant();
            if (ContainsAny(lower, "error", "failed", "limit", "quota", "unauthorized", "forbidden", "denied",
                    "401", "403", "429", "not found", "invalid", "timeout", "exception", "cannot", "unable"))
                bestMatch = line;
        }
        return bestMatch ?? lastLine;
    }

    public static string? ExtractCodexError(string? stdout, string? stderr)
    {
        string? turnFailed = null;
        string? topError = null;
        string? itemError = null;
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            using var reader = new StringReader(stdout);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                    var root = doc.RootElement;
                    if (!TryGetString(root, "type", out var type)) continue;
                    if (type == "turn.failed")
                        turnFailed = ExtractMessageField(root) ?? turnFailed;
                    else if (type == "error")
                        topError = ExtractMessageField(root) ?? topError;
                    else if (type == "item.completed" &&
                             root.TryGetProperty("item", out var item) &&
                             item.ValueKind == JsonValueKind.Object &&
                             TryGetString(item, "type", out var itemType) &&
                             itemType == "error")
                        itemError = ExtractMessageField(item) ?? itemError;
                }
                catch (JsonException) { }
            }
        }
        return turnFailed ?? topError ?? itemError ?? ExtractStderrError(stderr);
    }

    public static string? ExtractAntigravityError(string? stdout, string? stderr)
    {
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            try
            {
                using var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var root = doc.RootElement;
                    var detail = ExtractMessageField(root);
                    if (!string.IsNullOrWhiteSpace(detail)) return detail;
                    if (TryGetString(root, "status", out var status) && status != "SUCCESS")
                    {
                        if (TryGetString(root, "response", out var resp) && !string.IsNullOrWhiteSpace(resp))
                            return resp;
                        return $"status={status}";
                    }
                }
            }
            catch (JsonException) { }
        }
        return ExtractStderrError(stderr);
    }

    public static string? ExtractClaudeError(string? stdout, string? stderr)
    {
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            try
            {
                using var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var detail = ExtractClaudeErrorFromObject(doc.RootElement);
                    if (!string.IsNullOrWhiteSpace(detail)) return detail;
                }
            }
            catch (JsonException) { }
        }
        return ExtractStderrError(stderr);
    }

    static string? ExtractClaudeErrorFromObject(JsonElement root)
    {
        var subtype = TryGetString(root, "subtype", out var st) && st != "success" ? st : null;
        string? detail = null;
        if (TryGetString(root, "result", out var res) && !string.IsNullOrWhiteSpace(res))
            detail = res;
        else
            detail = ExtractMessageField(root);

        if (string.IsNullOrWhiteSpace(detail) && root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
        {
            var items = new List<string>();
            foreach (var el in errors.EnumerateArray())
            {
                var msg = el.ValueKind == JsonValueKind.String ? el.GetString() : ExtractMessageField(el);
                if (!string.IsNullOrWhiteSpace(msg)) items.Add(msg);
            }
            if (items.Count > 0) detail = string.Join("; ", items);
        }

        if (!string.IsNullOrWhiteSpace(subtype) && !string.IsNullOrWhiteSpace(detail))
            return detail.Contains(subtype, StringComparison.OrdinalIgnoreCase) ? detail : $"{subtype}: {detail}";
        return detail ?? subtype;
    }

    static string? ExtractMessageField(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        if (obj.TryGetProperty("error", out var err))
        {
            if (err.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(err.GetString()))
                return err.GetString();
            if (err.ValueKind == JsonValueKind.Object && TryGetString(err, "message", out var nested) && !string.IsNullOrWhiteSpace(nested))
                return nested;
        }
        if (TryGetString(obj, "message", out var msg) && !string.IsNullOrWhiteSpace(msg))
            return msg;
        return null;
    }

    static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (var n in needles)
            if (haystack.Contains(n, StringComparison.Ordinal)) return true;
        return false;
    }

    static InvalidDataException ProtocolError(string provider, string? rawDetail)
    {
        var msg = FormatError(provider, null, rawDetail, out var code);
        var ex = new InvalidDataException(msg);
        ex.Data["error_code"] = code;
        return ex;
    }

    public static (string Id, string Answer) Codex(string jsonLines)
    {
        if (string.IsNullOrWhiteSpace(jsonLines))
            throw new InvalidDataException("Codex response is empty.");

        string? threadId = null;
        string? answer = null;
        bool hasError = false;
        string? pendingError = null;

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
                    hasError = true;
                    pendingError = ExtractMessageField(root) ?? pendingError;
                    break;

                case "turn.failed":
                    var failure = ProtocolError("Codex", ExtractMessageField(root));
                    if (threadId != null && !string.IsNullOrWhiteSpace(answer))
                        failure.Data["partial"] = answer;
                    throw failure;

                case "turn.completed":
                    hasError = false;
                    pendingError = null;
                    break;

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

        if (hasError)
        {
            var failure = ProtocolError("Codex", pendingError);
            if (threadId != null && !string.IsNullOrWhiteSpace(answer))
                failure.Data["partial"] = answer;
            throw failure;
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
        {
            var detail = ExtractMessageField(root);
            if (string.IsNullOrWhiteSpace(detail) && TryGetString(root, "response", out var resp) && !string.IsNullOrWhiteSpace(resp))
                detail = resp;
            if (string.IsNullOrWhiteSpace(detail) && !string.IsNullOrWhiteSpace(status))
                detail = $"status={status}";
            var failure = ProtocolError("Antigravity", detail);
            if (failure.Data["error_code"] is "timeout" or "network" &&
                TryGetString(root, "response", out var fragment) && !string.IsNullOrWhiteSpace(fragment) &&
                fragment != detail && !root.TryGetProperty("denied_actions", out _))
                failure.Data["partial"] = fragment;
            throw failure;
        }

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
                        "Read" or "Glob" or "Grep" or "read_file" or "find_by_name" or "grep_search" or "list_dir" => $"file request ({name})",
                        _ => tool
                    };
            }
            var deniedEx = new InvalidDataException($"Antigravity denied a {tool}. The non-interactive CLI cannot prompt for approval. " +
                "For read-only reviews use built-in file tools. Check for partial changes before continuing. Do not retry automatically.");
            deniedEx.Data["error_code"] = "denied";
            throw deniedEx;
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
            throw ProtocolError("Claude Code", ExtractClaudeErrorFromObject(root));
        if (root.TryGetProperty("permission_denials", out var denied) &&
            (denied.ValueKind != JsonValueKind.Array || denied.GetArrayLength() != 0))
        {
            var deniedEx = new InvalidDataException("Claude Code denied a tool request. Check for partial changes before continuing. Do not retry automatically.");
            deniedEx.Data["error_code"] = "denied";
            throw deniedEx;
        }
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

