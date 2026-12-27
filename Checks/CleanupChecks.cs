using AgentRally.Core;
using Desktop;
using System.IO;

static class CleanupChecks
{
    public static void Run(string temp)
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }
        var home = Directory.CreateDirectory(Path.Combine(temp, "cleanup")).FullName;
        var previous = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", home);
        try
        {
            var vm = new WorkspaceViewModel { Home = home, CliPath = Environment.ProcessPath! };
            vm.Load();
            var storage = Path.Combine(home, "custom");
            vm.Draft = vm.Saved with { Storage = storage };
            vm.Save();
            var skills = vm.Skills();
            foreach (var skill in skills) skill.Install();
            File.AppendAllText(skills[0].FileName, "custom");
            var foreign = skills[1] with { Executable = Path.Combine(home, "another", "agent-rally.exe") };
            ManagedSkill.Install(foreign.Root, foreign.Name, foreign.Render(), true);
            vm.Draft = vm.Saved.Update("claude", new());
            vm.Save();
            using (var db = new History(storage))
            {
                db.Save(new Turn("a", "codex", "s", home, 1, "q", "a", "已完成", Write: true, SourceSessionTitle: "title"));
                db.SaveLayout("", "{}");
            }
            var keep = Path.Combine(storage, "keep.txt");
            File.WriteAllText(keep, "keep");
            using (ActivityGuard.Enter(false))
            using (ActivityGuard.Enter(false))
            {
                try { vm.CleanUp(true, true, true); throw new Exception("busy cleanup"); }
                catch (IOException) { }
                Check(File.Exists(Preferences.FilePath) && File.Exists(skills[1].FileName), "busy task protected");
            }
            var skipped = vm.CleanUp(true, false, false);
            Check(skipped.Count == 2 && File.Exists(skills[0].FileName) && File.Exists(foreign.FileName) &&
                skills.Skip(2).All(s => !File.Exists(s.FileName)),
                "remove managed and disabled skills only");
            Check(File.Exists(Preferences.FilePath) && History.ReadExisting(storage).Count == 1, "retain personal data");
            vm.CleanUp(false, false, true);
            Check(History.ReadExisting(storage, out var layout).Count == 0 && layout == "" &&
                File.Exists(keep) && File.Exists(Preferences.FilePath), "clear only active history");
            vm.CleanUp(false, true, false);
            Check(!File.Exists(Preferences.FilePath) && File.Exists(keep), "explicit settings removal");
            using (ActivityGuard.Enter(true))
            {
                try { using var ask = ActivityGuard.Enter(false); throw new Exception("ask allowed during cleanup"); }
                catch (IOException) { }
            }
            Console.WriteLine("PASS cleanup, active tasks, custom files, disabled skills and history");
        }
        finally { Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", previous); }
    }
}
