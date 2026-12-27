using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AgentRally.Core;

public static class Runner
{
    [DllImport("processmodel.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int QueryProcessSecurityEnvironmentSupport(out uint flags);

    // agy may ignore --sandbox on Windows without process security environments.
    public static bool AgyPlatformAllowsEdits()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try { return QueryProcessSecurityEnvironmentSupport(out var flags) == 0 && flags != 0; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    public static string? Find(string target, Preferences? settings = null)
    {
        var assistant = Assistants.Get(target);
        var name = assistant.Command;
        var custom = Environment.GetEnvironmentVariable(assistant.EnvKey);
        if (string.IsNullOrEmpty(custom) && settings != null) custom = settings.For(target).Exe;
        if (!string.IsNullOrEmpty(custom))
            return Path.IsPathFullyQualified(custom) && IsExecutable(custom) ? custom : null;

        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator).Select(p => p.Trim('"'));
        if (OperatingSystem.IsWindows()) name += ".exe";
        paths = paths.Concat(assistant.ExtraFolders());
        return paths.Where(Path.IsPathFullyQualified)
            .Select(x => Path.Combine(x, name)).FirstOrDefault(IsExecutable);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static string[] StoreCodexFolders()
    {
        // Explorer may not inherit the PATH additions made by the Codex app.
        try
        {
            using var packages = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            return (packages?.GetSubKeyNames() ?? [])
                .Where(p => p.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) &&
                            p.EndsWith("__2p2nqsd0c76g0", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => Version.TryParse(p.Split('_')[1], out var version) ? version : null)
                .Select(p => Path.Combine(root, p, "app", "resources")).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    public static bool IsConsoleProgram(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new System.Reflection.PortableExecutable.PEReader(stream);
            return reader.PEHeaders.PEHeader?.Subsystem == System.Reflection.PortableExecutable.Subsystem.WindowsCui;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return false;
        }
    }

    private static bool IsExecutable(string file)
    {
        if (!File.Exists(file)) return false;
        if (OperatingSystem.IsWindows()) return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && IsConsoleProgram(file);
        const UnixFileMode mask = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(file) & mask) != 0;
    }

    // These credentials are unrelated to provider login, including during model detection.
    static readonly HashSet<string> PrivateVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "GH_TOKEN", "GITHUB_TOKEN", "GH_ENTERPRISE_TOKEN", "GITHUB_ENTERPRISE_TOKEN",
        "GITLAB_TOKEN", "GL_TOKEN", "NPM_TOKEN", "NODE_AUTH_TOKEN", "NUGET_API_KEY",
        "PYPI_TOKEN", "TWINE_PASSWORD", "DOCKER_AUTH_CONFIG", "CI_JOB_TOKEN"
    };

    public static ProcessStartInfo CliStartInfo(string exe, string target = "")
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var key in info.Environment.Keys.ToArray())
            if (PrivateVariables.Contains(key) ||
                key.Equals("ANTIGRAVITY_CONVERSATION_ID", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("CLAUDE_CODE_SESSION_ID", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("CLAUDECODE", StringComparison.OrdinalIgnoreCase) || key.Equals("AGENT_RALLY_CLIENT", StringComparison.OrdinalIgnoreCase) ||
                (target != "claude" && (key.StartsWith("ANTHROPIC_", StringComparison.OrdinalIgnoreCase) ||
                 key.StartsWith("CLAUDE_", StringComparison.OrdinalIgnoreCase))) ||
                (target != "antigravity" && (key.StartsWith("GEMINI_", StringComparison.OrdinalIgnoreCase) || key.Equals("GOOGLE_API_KEY", StringComparison.OrdinalIgnoreCase))) ||
                key.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("OPENAI_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("CHATGPT_", StringComparison.OrdinalIgnoreCase))
                info.Environment.Remove(key);
        info.Environment["AGENT_RALLY_DEPTH"] = "1";
        return info;
    }

    public static ProcessStartInfo Prepare(Turn t, string exe, Preferences settings, bool review = false)
    {
        var assistant = Assistants.Get(t.Target);
        var config = settings.For(t.Target);
        if (!config.TargetEnabled || !assistant.Callable) throw new InvalidOperationException("Target disabled.");
        var info = CliStartInfo(exe, t.Target);
        if (review) info.Environment["AGENT_RALLY_DEPTH"] = "2";
        info.WorkingDirectory = t.Folder;
        if (t.Write && (!settings.AllowsEdits(assistant) || review))
            throw new InvalidOperationException("Target is read-only.");
        assistant.Configure(info, t, Prompt(t, settings), settings, review);
        return info;
    }

    static string Prompt(Turn t, Preferences settings)
    {
        var language = Preferences.LanguageName(settings.ResolveLanguage());
        var preserve = settings.PreserveTechnicalText
            ? " Keep code, commands, file paths, identifiers and quoted logs verbatim." : "";
        var access = t.Write
            ? "Workspace edit request. Implement only the requested changes in this workspace. Preserve unrelated and uncommitted work. Do not edit permissions, credentials or AgentRally settings, commit, publish or deploy. Report changed paths, verification, limitations and pending work. " +
              (Assistants.Get(t.Target).FileEditsOnly
                  ? "Only create or edit project files. No shell commands. Return suggested test commands for the caller to run. "
                  : "Run permitted tests. ")
            : "Read-only AgentRally request. Do not modify files or settings. ";
        if (t.Write && t.Reviewer.Length == 0 && settings.NestedDelegation == "review-once")
            access += "If independent review is useful, request one read-only review by ending your reply with a separate line AGENT_RALLY_REQUEST_REVIEW. AgentRally handles it. ";
        return access + "Do not delegate or call another assistant yourself. " +
            $"Use {language} for all questions, explanations and replies this turn.{preserve}\nAGENT_RALLY_TURN={t.Key}\n{t.Question}";
    }

    internal static async Task<Turn> Run(Turn t, CancellationToken cancel, Preferences settings, bool review = false)
    {
        var exe = Find(t.Target, settings) ?? throw new FileNotFoundException($"Cannot find {t.Target} CLI. Run doctor.");
        cancel.ThrowIfCancellationRequested();
        var info = Prepare(t, exe, settings, review);
        var adapter = Assistants.Get(t.Target);
        if (t.Write) await adapter.CheckWriteAsync(exe, cancel);
        cancel.ThrowIfCancellationRequested();
        using var p = Process.Start(info) ?? throw new IOException("Could not start CLI.");
        try
        {
            var stdout = p.StandardOutput.ReadToEndAsync(cancel);
            var stderr = ReadBoundedAsync(p.StandardError, 32 * 1024, cancel);
            if (adapter.SupportsStdin) await p.StandardInput.WriteAsync(Prompt(t, settings).AsMemory(), cancel);
            p.StandardInput.Close();
            await p.WaitForExitAsync(cancel);
            var errText = await stderr;
            var output = await stdout;
            if (p.ExitCode != 0) throw adapter.CreateError(p.ExitCode, output, errText);
            var (id, answer) = adapter.Parse(output);
            if (t.Session.Length > 0 && t.Session != id) throw new InvalidDataException("Unexpected session ID.");
            return t with { Session = id, Answer = answer, ActualModel = adapter.ReportedModel(output), State = "已完成" };
        }
        finally
        {
            if (!p.HasExited) { p.Kill(true); await p.WaitForExitAsync(); }
        }
    }

    static async Task<string> ReadBoundedAsync(StreamReader reader, int maxChars, CancellationToken cancel)
    {
        var buffer = new char[4096];
        var sb = new StringBuilder();
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancel)) > 0)
        {
            sb.Append(buffer, 0, read);
            if (sb.Length > maxChars)
                sb.Remove(0, sb.Length - maxChars);
        }
        return sb.ToString();
    }
}
