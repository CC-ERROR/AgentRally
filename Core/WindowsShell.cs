using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace AgentRally.Core;

// Windows 11 processmodel sandbox. Never run the command outside an AppContainer.
public static class WindowsShell
{
    public static bool Available { get; } = Detect();

    static bool Detect()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess || !Runner.AgyPlatformAllowsEdits() ||
            !NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "processmodel.dll"), out var library)) return false;
        try { return NativeLibrary.TryGetExport(library, nameof(Experimental_CreateProcessInSandbox), out _); }
        finally { NativeLibrary.Free(library); }
    }

    // Minimal SBOX 0.1.0 FlatBuffer. Only version, app_container and fs_read_write
    // are set. No network capabilities, additional paths or inherited handles.
    static byte[] Specification(string root)
    {
        using var buffer = new MemoryStream();
        using var w = new BinaryWriter(buffer);
        w.Write(28); w.Write("SBOX"u8);
        w.Write((short)20); w.Write((short)16);
        foreach (short offset in new short[] { 4, 8, 0, 0, 0, 0, 0, 12 }) w.Write(offset);
        w.Write(20); w.Write(12); w.Write(1); w.Write(16);
        w.Write(5); w.Write("0.1.0"u8); w.Write(new byte[3]);
        w.Write(1); w.Write(4);
        var path = Encoding.UTF8.GetBytes(root);
        w.Write(path.Length); w.Write(path); w.Write(0);
        return buffer.ToArray();
    }

    static string EnvironmentBlock(string root)
    {
        var env = new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { "SystemRoot", "SystemDrive", "windir", "USERPROFILE", "LOCALAPPDATA", "APPDATA",
            "ProgramData", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "USERNAME", "HOMEDRIVE", "HOMEPATH", "PUBLIC" })
            if (Environment.GetEnvironmentVariable(key) is { } value) env[key] = value;
        var system = Environment.SystemDirectory;
        env["ComSpec"] = Path.Combine(system, "cmd.exe");
        env["PATH"] = system + ";" + Path.Combine(system, @"WindowsPowerShell\v1.0") + ";" +
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        env["TEMP"] = env["TMP"] = env["DOTNET_CLI_HOME"] = root;
        env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        return string.Join('\0', env.Select(kv => kv.Key + "=" + kv.Value)) + "\0\0";
    }

    public static (int ExitCode, string Output) Execute(string root, string command)
    {
        if (!Available) throw new PlatformNotSupportedException("Windows sandbox unavailable.");
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (root.StartsWith(@"\\") || root == Path.GetPathRoot(root) || !Directory.Exists(root))
            throw new ArgumentException("A local project directory is required.");
        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked project paths are unsupported.");
        if (string.IsNullOrWhiteSpace(command) || command.Length > 2500) throw new ArgumentException("Expected 1–2500 characters.");
        var file = "rally-" + Guid.NewGuid().ToString("N") + ".log";
        // Pin the new file without requesting data access so cmd can redirect to it.
        var path = Path.Combine(root, file);
        using var pin = CreateFileW(path, 0, 3, 0, 1, 0, 0);
        if (pin.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var script = "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); $ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue';\n" +
                command + "\nif (!$?) {exit 1}; exit $LASTEXITCODE";
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var exe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            var ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            var line = new StringBuilder($"\"{exe}\" /d /s /c \"\"{ps}\" -NoLogo -NoProfile -NonInteractive -OutputFormat Text -EncodedCommand {encoded} >{file} 2>&1\"");
            var exitCode = Launch(exe, line, root);
            using var handle = ReOpenFile(pin, 0x80000000, 3, 0);
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
            using var log = new FileStream(handle, FileAccess.Read);
            var data = new byte[Math.Min(32768, log.Length)];
            log.ReadExactly(data);
            return (exitCode, Encoding.UTF8.GetString(data) + (log.Length > data.Length ? "\n[truncated]" : ""));
        }
        finally
        {
            pin.Dispose();
            File.Delete(path);
        }
    }

    static int Launch(string exe, StringBuilder line, string root)
    {
        var spec = Specification(root);
        var start = new byte[104]; // STARTUPINFOW.cb on Win64
        start[0] = 104;
        const uint flags = 0x08000000 | 0x400 | 4; // no window, Unicode environment, suspended
        if (!Experimental_CreateProcessInSandbox(exe, line, 0, 0, false, flags, EnvironmentBlock(root), root,
            start, "AgentRally." + Guid.NewGuid().ToString("N"), spec, spec.Length, out var pi))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        nint job = 0, token = 0;
        try
        {
            if (!OpenProcessToken(pi.Process, 8, out token) ||
                !GetTokenInformation(token, 29, out int isolated, 4, out _) || isolated != 1)
                throw new IOException("Missing AppContainer token.");
            job = CreateJobObjectW(0, 0);
            var limits = new byte[144]; // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on Win64
            BitConverter.GetBytes(0x2000).CopyTo(limits, 16); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (job == 0 || !SetInformationJobObject(job, 9, limits, limits.Length) ||
                !AssignProcessToJobObject(job, pi.Process) || ResumeThread(pi.Thread) == uint.MaxValue)
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            if (WaitForSingleObject(pi.Process, 120000) != 0) throw new TimeoutException("Shell time limit exceeded.");
            if (!GetExitCodeProcess(pi.Process, out var code)) throw new Win32Exception(Marshal.GetLastPInvokeError());
            return code;
        }
        finally
        {
            TerminateProcess(pi.Process, 1);
            if (job != 0) CloseHandle(job);
            if (token != 0) CloseHandle(token);
            CloseHandle(pi.Thread);
            CloseHandle(pi.Process);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { public nint Process, Thread; public int ProcessId, ThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path, uint access, int share, nint security, int creation, int flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle ReOpenFile(Microsoft.Win32.SafeHandles.SafeFileHandle original, uint access, int share, int flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("processmodel.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern bool Experimental_CreateProcessInSandbox(string exe, StringBuilder line, nint processAttributes,
        nint threadAttributes, bool inherit, uint flags, string environment, string cwd, byte[] startup,
        string identity, byte[] specification, int length, out ProcessInfo process);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(nint process, int access, out nint token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(nint token, int kind, out int value, int size, out int length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern nint CreateJobObjectW(nint attributes, nint name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(nint job, int kind, byte[] data, int length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint ResumeThread(nint thread);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetExitCodeProcess(nint process, out int code);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(nint process, int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
}

