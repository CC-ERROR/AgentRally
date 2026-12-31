namespace AgentRally.Markdown;

public static class SafeLocalFileLink
{
    static bool HasUnsafeChars(string value) => value.Any(ch => char.IsControl(ch) || ch == '"');

    public static bool TryResolve(string? raw, string? projectRoot, out string? fullPath)
    {
        fullPath = null;
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(projectRoot))
            return false;

        var trimmed = raw.Trim();
        if (HasUnsafeChars(trimmed) || !trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || !uri.IsFile || uri.IsUnc)
            return false;

        var localPath = uri.LocalPath;
        if (string.IsNullOrWhiteSpace(localPath) || HasUnsafeChars(localPath))
            return false;

        try
        {
            var resolved = Path.GetFullPath(localPath);
            if (!IsWithinRoot(resolved, projectRoot)) return false;
            fullPath = resolved;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsWithinRoot(string? candidatePath, string? projectRoot) =>
        AgentRally.Paths.ProjectPath.Contains(candidatePath, projectRoot);
}
