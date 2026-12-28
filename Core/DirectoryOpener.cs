using System.Diagnostics;

namespace AgentRally.Core;

public interface IDirectoryOpener
{
    bool OpenDirectory(string? directory, bool chinese, out string? error);
    bool RevealInDirectory(string? fullPath, string? projectRoot, bool chinese, out string? error);
}

public sealed class PlatformDirectoryOpener : IDirectoryOpener
{
    public static PlatformDirectoryOpener Default { get; } = new();

    static bool HasUnsafeChars(string value) => value.Any(ch => char.IsControl(ch) || ch == '"');

    static bool IsWithinRoot(string? path, string? root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(root)) return false;
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return fullPath.Equals(fullRoot, comparison) ||
            (fullPath.StartsWith(fullRoot, comparison) &&
             fullPath.Length > fullRoot.Length &&
             fullPath[fullRoot.Length] == Path.DirectorySeparatorChar);
    }

    public bool OpenDirectory(string? directory, bool chinese, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(directory) || HasUnsafeChars(directory) || !Path.IsPathFullyQualified(directory))
            return false;

        try
        {
            var normalized = Path.GetFullPath(directory);
            if (!Directory.Exists(normalized))
            {
                error = chinese ? "找不到该文件或目录" : "File or folder not found";
                return false;
            }
            LaunchDirectory(normalized);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool RevealInDirectory(string? fullPath, string? projectRoot, bool chinese, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(fullPath) || HasUnsafeChars(fullPath) || !IsWithinRoot(fullPath, projectRoot))
            return false;

        try
        {
            var normalized = Path.GetFullPath(fullPath);
            if (Directory.Exists(normalized))
                return OpenDirectory(normalized, chinese, out error);

            if (File.Exists(normalized))
            {
                LaunchRevealFile(normalized);
                return true;
            }

            var parent = Path.GetDirectoryName(normalized);
            if (IsWithinRoot(parent, projectRoot) && Directory.Exists(parent))
                return OpenDirectory(parent!, chinese, out error);

            error = chinese ? "找不到该文件或目录" : "File or folder not found";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    static void LaunchDirectory(string directory)
    {
        ProcessStartInfo info;
        if (OperatingSystem.IsWindows())
        {
            info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            info.ArgumentList.Add(directory);
        }
        else if (OperatingSystem.IsMacOS())
        {
            info = new ProcessStartInfo("open") { UseShellExecute = false };
            info.ArgumentList.Add(directory);
        }
        else
        {
            info = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            info.ArgumentList.Add(directory);
        }
        Process.Start(info);
    }

    static void LaunchRevealFile(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = false });
            return;
        }
        if (OperatingSystem.IsMacOS())
        {
            var mac = new ProcessStartInfo("open") { UseShellExecute = false };
            mac.ArgumentList.Add("-R");
            mac.ArgumentList.Add(filePath);
            Process.Start(mac);
            return;
        }
        // On Linux, never open or execute the file itself; open its containing parent directory.
        var parent = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
            LaunchDirectory(parent);
    }
}
