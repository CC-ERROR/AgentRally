using System;
using System.IO;
using AgentRally.Core;

public static class ManagedSkillChecks
{
    public static void Run(string temp)
    {
        var work = Path.Combine(Path.GetFullPath(temp), "ms_" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(work, "技能 根目录 中文");
        var v1 = "---\nname: ask-codex\n---\n你好 v1";
        var v2 = "---\nname: ask-codex\n---\n你好 v2";
        try
        {
            Check(ManagedSkill.Inspect(root, "ask-codex", v1) == InstallState.Missing, "missing");
            ManagedSkill.Install(root, "ask-codex", v1);
            var f1 = Path.Combine(root, "ask-codex", "SKILL.md");
            var first = File.ReadAllText(f1);
            Check(first.StartsWith("---\nname: ask-codex\n---\n", StringComparison.Ordinal), "yaml");
            Check(ManagedSkill.Inspect(root, "ask-codex", v1) == InstallState.Current, "current");
            ManagedSkill.Install(root, "ask-codex", v1);
            Check(File.ReadAllText(f1) == first, "idempotent");
            File.SetLastWriteTimeUtc(f1, DateTime.UnixEpoch);
            ManagedSkill.Install(root, "ask-codex", v1, reinstall: true);
            Check(File.GetLastWriteTimeUtc(f1) > DateTime.UnixEpoch && File.ReadAllText(f1) == first, "reinstall regenerates current file");
            Check(ManagedSkill.Inspect(root, "ask-codex", v2) == InstallState.Outdated, "outdated");
            ManagedSkill.Install(root, "ask-codex", v2);
            Check(ManagedSkill.Inspect(root, "ask-codex", v2) == InstallState.Current, "updated");
            var extra = Path.Combine(root, "ask-codex", "keep.txt");
            File.WriteAllText(extra, "keep");
            ManagedSkill.Uninstall(root, "ask-codex");
            Check(!File.Exists(f1) && File.Exists(extra), "non-recursive");
            ManagedSkill.Install(root, "ask-antigravity", v1);
            ManagedSkill.Uninstall(root, "ask-antigravity");
            Check(!Directory.Exists(Path.Combine(root, "ask-antigravity")), "clean-uninstall");
            ManagedSkill.Install(root, "ask-antigravity", v1);
            var f2 = Path.Combine(root, "ask-antigravity", "SKILL.md");
            File.AppendAllText(f2, "\nuser-edit");
            Check(ManagedSkill.Inspect(root, "ask-antigravity", v2) == InstallState.Conflict, "modified");
            Expect<InvalidOperationException>(() => ManagedSkill.Install(root, "ask-antigravity", v2));
            Expect<InvalidOperationException>(() => ManagedSkill.Install(root, "ask-antigravity", v2, reinstall: true));
            Expect<InvalidOperationException>(() => ManagedSkill.Uninstall(root, "ask-antigravity"));
            Check(File.ReadAllText(f2).EndsWith("user-edit", StringComparison.Ordinal), "keep-modified");
            File.WriteAllText(f1, "custom");
            Check(ManagedSkill.Inspect(root, "ask-codex", v1) == InstallState.Conflict, "unmanaged");
            Expect<InvalidOperationException>(() => ManagedSkill.Install(root, "ask-codex", v1));
            Expect<InvalidOperationException>(() => ManagedSkill.Uninstall(root, "ask-codex"));
            Check(File.ReadAllText(f1) == "custom", "keep-unmanaged");
            Expect<ArgumentException>(() => ManagedSkill.Inspect("relative\\root", "ask-codex", v1));
            Expect<ArgumentException>(() => ManagedSkill.Inspect("\\rooted", "ask-codex", v1));
            Expect<ArgumentException>(() => ManagedSkill.Install(root, "../ask-codex", v1));
            Expect<ArgumentException>(() => ManagedSkill.Install(root, "ask-codex\\..\\x", v1));
            Expect<ArgumentException>(() => ManagedSkill.Uninstall(root, "other"));
        }
        finally { if (Directory.Exists(work)) Directory.Delete(work, true); }
    }
    private static void Check(bool ok, string msg) { if (!ok) throw new Exception(msg); }
    private static void Expect<T>(Action act) where T : Exception { try { act(); } catch (T) { return; } throw new Exception($"Expected {typeof(T).Name}"); }
}

