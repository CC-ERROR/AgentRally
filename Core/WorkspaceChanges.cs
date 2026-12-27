using System.Security.Cryptography;
using System.Text;

namespace AgentRally.Core;

// Serialize AgentRally writers for a Git working tree (or the requested non-Git directory).
// This coordinates AgentRally processes; the provider sandbox enforces access to files.
internal sealed class WorkspaceChanges : IDisposable
{
    readonly FileStream lease;
    readonly string folder;
    readonly Dictionary<string, (long Size, long Modified)>? before;

    public WorkspaceChanges(string folder, bool report, CancellationToken cancel)
    {
        this.folder = folder;
        var root = new DirectoryInfo(folder);
        // Resolve platform aliases such as /var -> /private/var before choosing a lock.
        var parts = new Stack<string>();
        for (var dir = root; dir.Parent != null; dir = dir.Parent) parts.Push(dir.Name);
        root = root.Root;
        while (parts.TryPop(out var name))
        {
            root = new DirectoryInfo(Path.Combine(root.FullName, name));
            if (root.Attributes.HasFlag(FileAttributes.ReparsePoint))
                root = root.ResolveLinkTarget(true) as DirectoryInfo ?? throw new IOException("Cannot resolve project path.");
        }
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (root.Parent == null || root.FullName.Equals(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), comparison))
            throw new InvalidOperationException("Select a project directory for workspace edits.");
        var project = root.FullName;
        for (var dir = root; dir != null; dir = dir.Parent)
        {
            if (Path.Exists(Path.Combine(dir.FullName, ".git"))) project = dir.FullName;
        }
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) project = project.ToUpperInvariant();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(project)));
        var path = Path.Combine(Path.GetTempPath(), $"agent-rally-{key}.lock");
        try { lease = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("Workspace busy or write lock unavailable. No task started.", ex); }
        try { if (report) before = Snapshot(cancel); }
        catch { lease.Dispose(); throw; }
    }

    Dictionary<string, (long Size, long Modified)> Snapshot(CancellationToken cancel)
    {
        var entries = new Dictionary<string, (long, long)>();
        var dirs = new Stack<DirectoryInfo>();
        dirs.Push(new DirectoryInfo(folder));
        while (dirs.TryPop(out var dir))
        {
            foreach (var entry in dir.EnumerateFileSystemInfos())
            {
                cancel.ThrowIfCancellationRequested();
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
                if (entry is DirectoryInfo sub) dirs.Push(sub);
                else if (entry is FileInfo file)
                    entries[Path.GetRelativePath(folder, file.FullName)] = (file.Length, file.LastWriteTimeUtc.Ticks);
            }
        }
        return entries;
    }

    public string[] ListChanges(CancellationToken cancel)
    {
        if (before == null) return [];
        cancel.ThrowIfCancellationRequested();
        var after = Snapshot(cancel);
        var changes = new List<string>();
        foreach (var (name, stamp) in after)
        {
            if (!before.TryGetValue(name, out var old)) changes.Add("+ " + name);
            else if (old != stamp) changes.Add("~ " + name);
        }
        foreach (var name in before.Keys)
            if (!after.ContainsKey(name)) changes.Add("- " + name);
        changes.Sort(StringComparer.Ordinal);
        return changes.ToArray();
    }

    public void Dispose() => lease.Dispose();
}
