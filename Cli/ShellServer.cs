using AgentRally.Core;
using System.Text.Json;

// One private stdio MCP server per writable Claude session. The caller fixes the
// workspace at startup. Tool arguments never choose a path or permission mode.
internal static class ShellServer
{
    public static int Run(string encodedRoot)
    {
        var root = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encodedRoot));
        if (!WindowsShell.Available || !Path.IsPathFullyQualified(root)) return 1;
        while (Console.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var request = doc.RootElement;
            if (!request.TryGetProperty("id", out var id)) continue;
            try
            {
                object result = request.GetProperty("method").GetString() switch
                {
                    "initialize" => new { protocolVersion = "2025-06-18", capabilities = new { tools = new { } },
                        serverInfo = new { name = "agentrally", version = "1.0" } },
                    "ping" => new { },
                    "tools/list" => new { tools = new[] { new {
                        name = "shell", description = "Run Windows PowerShell in the project AppContainer. No network. 120 second limit.",
                        inputSchema = new { type = "object", properties = new { command = new { type = "string", maxLength = 2500 } },
                            required = new[] { "command" }, additionalProperties = false }
                    } } },
                    "tools/call" => Call(root, request.GetProperty("params")),
                    _ => null!
                };
                if (result == null) Reply(new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Unknown method" } });
                else Reply(new { jsonrpc = "2.0", id, result });
            }
            catch (Exception ex)
            {
                Reply(new { jsonrpc = "2.0", id, error = new { code = -32000, message = "Sandbox error: " + ex.Message } });
            }
        }
        return 0;
    }

    static void Reply(object value) => Console.WriteLine(JsonSerializer.Serialize(value));

    static object Call(string root, JsonElement args)
    {
        if (args.GetProperty("name").GetString() != "shell") throw new ArgumentException("Unknown tool.");
        var command = args.GetProperty("arguments").GetProperty("command").GetString();
        var (exit, output) = WindowsShell.Execute(root, command ?? "");
        return new { isError = exit != 0, content = new[] { new { type = "text", text = $"Exit {exit}\n{output}" } } };
    }
}
