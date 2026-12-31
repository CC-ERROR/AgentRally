namespace AgentRally.Paths;

// Shared by the Markdown parser and the desktop opener. Recheck at click time
// because a previously parsed path may have changed since it was cached.
internal static class ProjectPath
{
    public static bool Contains(string? candidate, string? root)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(root) ||
            !Path.IsPathFullyQualified(candidate) || !Path.IsPathFullyQualified(root)) return false;
        try
        {
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (path.Equals(directory, comparison)) return true;
            var prefix = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, comparison)) return false;

            // The chosen project root is trusted. Reject all redirections below it,
            // including junctions and dangling links. A missing leaf is valid.
            foreach (var part in path[prefix.Length..].Split(Path.DirectorySeparatorChar))
            {
                directory = Path.Combine(directory, part);
                if (OperatingSystem.IsMacOS() && part.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    return false;
                try
                {
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return false;
                }
                catch (FileNotFoundException) { return true; }
                catch (DirectoryNotFoundException) { return true; }
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
