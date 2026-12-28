using System.Text;
using System.Text.Json;

namespace AgentRally.Core;

// Keep only final protocol fields and assistant text. Never retain tool payloads or reasoning.
internal sealed class ProviderStream(string target)
{
    readonly StringBuilder codex = new();
    string result = "";
    public string Output => target == "codex" ? codex.ToString() : result;
    public StringBuilder Partial { get; } = new();
    int lastStep = -1;
    string lastState = "";
    public bool Complete { get; private set; }
    public bool Failed { get; private set; }

    public async Task Read(StreamReader reader, IdleWatch watch)
    {
        while (await reader.ReadLineAsync(watch.Token) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                bool progress = target switch
                {
                    "codex" => Codex(root, line),
                    "antigravity" => Antigravity(root),
                    "claude" => Claude(root, line),
                    _ => false
                };
                if (progress) watch.Progress();
            }
            catch (JsonException) { } // Non-protocol diagnostics cannot extend the wait.
        }
    }

    static string Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var prop) &&
        prop.ValueKind == JsonValueKind.String ? prop.GetString()! : "";

    bool Codex(JsonElement root, string line)
    {
        switch (Text(root, "type"))
        {
            case "thread.started":
                codex.AppendLine(line);
                return false;
            case "turn.started": return true;
            case "turn.completed": Complete = true; return true;
            case "error": case "turn.failed":
                Failed = true;
                codex.AppendLine(line);
                return false;
            case "item.started": case "item.updated": case "item.completed":
                if (!root.TryGetProperty("item", out var item)) return false;
                var kind = Text(item, "type");
                if (Text(root, "type") == "item.completed" && kind is "agent_message" or "error")
                    codex.AppendLine(line);
                return kind is "agent_message" or "reasoning" or "command_execution" or "file_change"
                    or "mcp_tool_call" or "web_search" or "todo_list" or "collab_tool_call";
            default: return false;
        }
    }

    bool Antigravity(JsonElement root)
    {
        switch (Text(root, "event"))
        {
            case "result" when root.TryGetProperty("result", out var final) && final.ValueKind == JsonValueKind.Object:
                result = final.GetRawText();
                return true;
            case "step_update" when root.TryGetProperty("step_update", out var step):
                var kind = Text(step, "step_type");
                var state = Text(step, "state");
                if (kind is "" or "heartbeat" or "ping" || state is not ("ACTIVE" or "DONE")) return false;
                var delta = Text(step, "text_delta");
                if (kind == "agent_response") Partial.Append(delta);
                if (!step.TryGetProperty("step_index", out var index) || index.ValueKind != JsonValueKind.Number ||
                    !index.TryGetInt32(out var number)) return delta.Length > 0;
                bool changed = number != lastStep || state != lastState;
                lastStep = number;
                lastState = state;
                return changed || delta.Length > 0 || step.TryGetProperty("tool_info", out _);
            default: return false;
        }
    }

    bool Claude(JsonElement root, string line)
    {
        switch (Text(root, "type"))
        {
            case "result":
                result = line;
                return true;
            case "assistant": case "tool_progress": case "tool_use_summary": return true;
            case "stream_event" when root.TryGetProperty("event", out var ev):
                switch (Text(ev, "type"))
                {
                    case "content_block_delta" when ev.TryGetProperty("delta", out var delta):
                        var kind = Text(delta, "type");
                        if (kind == "text_delta") Partial.Append(Text(delta, "text"));
                        return kind switch
                        {
                            "text_delta" => Text(delta, "text").Length > 0,
                            "thinking_delta" => Text(delta, "thinking").Length > 0,
                            "input_json_delta" => Text(delta, "partial_json").Length > 0,
                            _ => false
                        };
                    case "content_block_start": case "content_block_stop": case "message_start": case "message_stop":
                        return true;
                }
                return false;
            default: return false;
        }
    }
}
