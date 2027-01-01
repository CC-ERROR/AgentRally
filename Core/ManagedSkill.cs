using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AgentRally.Core;
public enum InstallState { Missing, Current, Outdated, Conflict }

public static class ManagedSkill
{
    private const string Prefix = "\n<!-- agent-rally:managed sha256=";
    private const string Suffix = " -->\n";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static InstallState Inspect(string root, string name, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var (dir, file) = Resolve(root, name);
        return InspectCore(dir, file, Hash(Normalize(content)));
    }
    public static void Install(string root, string name, string content, bool reinstall = false)
    {
        ArgumentNullException.ThrowIfNull(content);
        var (dir, file) = Resolve(root, name);
        var body = Normalize(content);
        var hash = Hash(body);
        var state = InspectCore(dir, file, hash);
        if (state == InstallState.Current && !reinstall) return;
        if (state == InstallState.Conflict) throw new InvalidOperationException("Target SKILL.md is unmanaged or modified.");
        Directory.CreateDirectory(dir);
        Probe(dir);
        var tmp = Path.Combine(dir, $".skill.{Guid.NewGuid():N}.tmp");
        try
        {
            var data = Utf8.GetBytes($"{body}{Prefix}{hash}{Suffix}");
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { fs.Write(data); fs.Flush(true); }
            if (InspectCore(dir, file, hash) != state) throw new IOException("Skill changed during installation.");
            File.Move(tmp, file, overwrite: state is InstallState.Outdated or InstallState.Current);
        }
        catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } throw; }
    }
    public static void Uninstall(string root, string name)
    {
        var (dir, file) = Resolve(root, name);
        var state = InspectCore(dir, file, null);
        if (state == InstallState.Missing) return;
        if (state == InstallState.Conflict) throw new InvalidOperationException("Target SKILL.md is unmanaged or modified.");
        Probe(dir); Probe(file);
        File.Delete(file);
        if (Directory.Exists(dir) && IsEmpty(dir)) Directory.Delete(dir, false);
    }
    private static (string Dir, string File) Resolve(string root, string name)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) throw new ArgumentException("Root must be absolute.", nameof(root));
        if (!Assistants.All.Any(a => name.StartsWith(a.SkillPrefix, StringComparison.Ordinal) &&
            AgentRegistry.TryGet(name[a.SkillPrefix.Length..], out _)))
            throw new ArgumentException("Unsupported skill name.", nameof(name));
        var fullRoot = Path.GetFullPath(root);
        Probe(fullRoot);
        if (File.Exists(fullRoot)) throw new IOException("Root path is a file.");
        var dir = Path.GetFullPath(Path.Combine(fullRoot, name));
        return (dir, Path.GetFullPath(Path.Combine(dir, "SKILL.md")));
    }
    private static InstallState InspectCore(string dir, string file, string? expectedHash)
    {
        var da = Probe(dir);
        if (da is null) return InstallState.Missing;
        if ((da.Value & FileAttributes.Directory) == 0) return InstallState.Conflict;
        var fa = Probe(file);
        if (fa is null) return InstallState.Missing;
        if ((fa.Value & FileAttributes.Directory) != 0) return InstallState.Conflict;
        string raw;
        try { raw = Utf8.GetString(File.ReadAllBytes(file)); } catch (DecoderFallbackException) { return InstallState.Conflict; }
        var stored = ParseManagedHash(raw);
        if (stored is null) return InstallState.Conflict;
        return expectedHash is null || string.Equals(stored, expectedHash, StringComparison.Ordinal) ? InstallState.Current : InstallState.Outdated;
    }
    private static string? ParseManagedHash(string raw)
    {
        if (!raw.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var idx = raw.LastIndexOf(Prefix, StringComparison.Ordinal);
        if (idx < 0 || idx + Prefix.Length + 64 + Suffix.Length != raw.Length) return null;
        var candidate = raw.Substring(idx + Prefix.Length, 64);
        return string.Equals(Hash(raw[..idx]), candidate, StringComparison.Ordinal) ? candidate : null;
    }
    private static FileAttributes? Probe(string path)
    {
        try
        {
            var a = File.GetAttributes(path);
            if ((a & FileAttributes.ReparsePoint) != 0) throw new IOException($"Reparse point rejected: {path}");
            return a;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }
    private static bool IsEmpty(string dir) { using var e = Directory.EnumerateFileSystemEntries(dir).GetEnumerator(); return !e.MoveNext(); }
    private static string Normalize(string s) => s.Replace("\r\n", "\n");
    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(s))).ToLowerInvariant();
}
