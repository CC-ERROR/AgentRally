namespace AgentRally.Markdown;

public static class SafeExternalLink
{
    public static bool TryCreate(string? raw, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var trimmed = raw.Trim();
        if (trimmed.Any(char.IsControl)) return false;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(parsed.Host))
            return false;

        uri = parsed;
        return true;
    }
}
