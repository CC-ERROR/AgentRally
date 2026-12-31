using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using AgentRally.Core;

static class LauncherChecks
{
    public static void Run(string packaged, string temp)
    {
        var home = Path.Combine(temp, "portable test");
        var previous = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", home);
        try
        {
            var dir1 = Directory.CreateDirectory(Path.Combine(home, "便携 A")).FullName;
            var dir2 = Directory.CreateDirectory(Path.Combine(home, "B's tools")).FullName;
            var path1 = Path.Combine(dir1, SkillLauncher.CliFileName);
            var path2 = Path.Combine(dir2, SkillLauncher.CliFileName);
            File.Copy(packaged, path1);
            using var source = File.OpenRead(packaged);
            var hash = Convert.ToHexString(SHA256.HashData(source));
            Desktop.WorkspaceViewModel Open(string cli)
            {
                var vm = new Desktop.WorkspaceViewModel { Home = home, CliPath = cli, PublishedCliHash = hash };
                if (vm.Load() != null || vm.LauncherProblem != null) throw new Exception("Unexpected launcher error");
                return vm;
            }
            void CheckCommand(bool expected)
            {
                var info = new ProcessStartInfo(SkillLauncher.Entry)
                {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = SkillLauncher.Folder,
                    RedirectStandardError = true, RedirectStandardOutput = true,
                    ArgumentList = { "language", "--json" }
                };
                using var p = Process.Start(info)!;
                var output = p.StandardOutput.ReadToEndAsync();
                var errors = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(25000)) { p.Kill(true); throw new TimeoutException(); }
                if ((p.ExitCode == 0) != expected || (expected ? !output.Result.Contains("targets") : !errors.Result.Contains("error")))
                    throw new Exception($"Launcher failure {p.ExitCode} {errors.Result}");
            }
            var first = Open(path1);
            first.EnsureLauncher();
            foreach (var s in first.Skills())
            {
                s.Install();
                var body = File.ReadAllText(s.FileName);
                if (body.Contains(dir1) || !body.Contains(SkillLauncher.Entry)) throw new Exception("Portable path leaked");
            }
            CheckCommand(true);
            File.Move(path1, path2);
            CheckCommand(false);
            var moved = Open(path2);
            CheckCommand(true);
            if (moved.Skills().Any(s => s.Inspect() != InstallState.Current)) throw new Exception("Move invalidated skills");
            File.WriteAllText(path1, "untrusted");
            File.WriteAllText(SkillLauncher.Registration, JsonSerializer.Serialize(new { CliPath = path1, Version = "1" }));
            CheckCommand(false);
            try { SkillLauncher.Register(path1, hash); throw new Exception("Accepted mismatched CLI"); }
            catch (InvalidDataException) { }
            moved.EnsureLauncher();
            CheckCommand(true);
            try { first.CleanUp(true, false, false); throw new Exception("Removed another copy's launcher"); }
            catch (IOException) { }
            CheckCommand(true);
            if (moved.CleanUp(true, false, false).Count != 0 || File.Exists(SkillLauncher.Entry) || File.Exists(SkillLauncher.Registration))
                throw new Exception("Incomplete launcher cleanup");
        }
        finally { Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", previous); }
    }
}
