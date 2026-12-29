using System.Text;
using System.Text.Json;

namespace AgentRally.Core;

// Keep only final protocol fields and assistant text. Never retain tool payloads or reasoning.
internal sealed class ProviderStream(IAgentStreamParser parser)
{
    public ProviderStream(string target) : this(AgentRegistry.Get(target).CreateStreamParser()) { }

    public string Output => parser.Output;
    public string PartialText => parser.PartialText;
    public bool Complete => parser.Complete;
    public bool Failed => parser.Failed;
    public bool RequiresCompletionSignal => parser.RequiresCompletionSignal;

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
                if (parser.Feed(root, line)) watch.Progress();
            }
            catch (JsonException) { } // Non-protocol diagnostics cannot extend the wait.
        }
    }

    internal static string Text(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var prop) &&
        prop.ValueKind == JsonValueKind.String ? prop.GetString()! : "";
}

internal sealed class CodexStreamParser : IAgentStreamParser
{
    readonly StringBuilder output = new();
    public string Output => output.ToString();
    public string PartialText => "";
    public bool Complete { get; private set; }
    public bool Failed { get; private set; }
    public bool RequiresCompletionSignal => true;

    public bool Feed(JsonElement root, string line)
    {
        switch (ProviderStream.Text(root, "type"))
        {
            case "thread.started":
                output.AppendLine(line);
                return false;
            case "turn.started": return true;
            case "turn.completed":
                Complete = true;
                output.AppendLine("""{"type":"turn.completed"}""");
                return true;
            case "error": case "turn.failed":
                Failed = true;
                output.AppendLine(line);
                return false;
            case "item.started": case "item.updated": case "item.completed":
                if (!root.TryGetProperty("item", out var item)) return false;
                var kind = ProviderStream.Text(item, "type");
                if (ProviderStream.Text(root, "type") == "item.completed" && kind is "agent_message" or "error")
                    output.AppendLine(line);
                return kind is "agent_message" or "reasoning" or "command_execution" or "file_change"
                    or "mcp_tool_call" or "web_search" or "todo_list" or "collab_tool_call";
            default: return false;
        }
    }
}

internal sealed class AntigravityStreamParser : IAgentStreamParser
{
    readonly StringBuilder partial = new();
    string result = "";
    int lastStep = -1;
    string lastState = "";
    public string Output => result;
    public string PartialText => partial.ToString();
    public bool Complete => result.Length > 0;
    public bool Failed => false;
    public bool RequiresCompletionSignal => false;

    public bool Feed(JsonElement root, string line)
    {
        switch (ProviderStream.Text(root, "event"))
        {
            case "result" when root.TryGetProperty("result", out var final) && final.ValueKind == JsonValueKind.Object:
                result = final.GetRawText();
                return true;
            case "step_update" when root.TryGetProperty("step_update", out var step):
                var kind = ProviderStream.Text(step, "step_type");
                var state = ProviderStream.Text(step, "state");
                if (kind is "" or "heartbeat" or "ping" || state is not ("ACTIVE" or "DONE")) return false;
                var delta = ProviderStream.Text(step, "text_delta");
                if (kind == "agent_response") partial.Append(delta);
                if (!step.TryGetProperty("step_index", out var index) || index.ValueKind != JsonValueKind.Number ||
                    !index.TryGetInt32(out var number)) return delta.Length > 0;
                bool changed = number != lastStep || state != lastState;
                lastStep = number;
                lastState = state;
                return changed || delta.Length > 0 || step.TryGetProperty("tool_info", out _);
            default: return false;
        }
    }
}

internal sealed class ClaudeStreamParser : IAgentStreamParser
{
    readonly StringBuilder partial = new();
    string result = "";
    public string Output => result;
    public string PartialText => partial.ToString();
    public bool Complete => result.Length > 0;
    public bool Failed => false;
    public bool RequiresCompletionSignal => false;

    public bool Feed(JsonElement root, string line)
    {
        switch (ProviderStream.Text(root, "type"))
        {
            case "result":
                result = line;
                return true;
            case "assistant": case "tool_progress": case "tool_use_summary": return true;
            case "stream_event" when root.TryGetProperty("event", out var ev):
                switch (ProviderStream.Text(ev, "type"))
                {
                    case "content_block_delta" when ev.TryGetProperty("delta", out var delta):
                        var kind = ProviderStream.Text(delta, "type");
                        if (kind == "text_delta") partial.Append(ProviderStream.Text(delta, "text"));
                        return kind switch
                        {
                            "text_delta" => ProviderStream.Text(delta, "text").Length > 0,
                            "thinking_delta" => ProviderStream.Text(delta, "thinking").Length > 0,
                            "input_json_delta" => ProviderStream.Text(delta, "partial_json").Length > 0,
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
