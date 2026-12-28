namespace AgentRally.Core;

public sealed record SkillSetup(string Source, string Target, string Root, string Executable)
{
    public string Host => Assistants.Get(Source).Name;
    public bool Conflict { get; init; }
    public string Name => "ask-" + Target;
    public string FileName => Path.Combine(Root, Name, "SKILL.md");
    static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    static bool ContainsPath(string parent, string path) =>
        path.StartsWith(parent, PathComparison) && (parent.Length == path.Length ||
            Path.EndsInDirectorySeparator(parent) || path[parent.Length] == Path.DirectorySeparatorChar);
    static bool Overlaps(string a, string b) => ContainsPath(a, b) || ContainsPath(b, a);

    public static IEnumerable<(Assistant Host, Assistant Target)> Directions(Preferences p) =>
        from host in Assistants.All
        where host.CanHost && p.For(host.Id).HostEnabled
        from target in Assistants.All
        where target != host && target.Callable && p.For(target.Id).TargetEnabled
        select (host, target);

    public static SkillSetup[] For(Preferences p, string home, string executable)
    {
        if (!Path.IsPathFullyQualified(home) || !Path.IsPathFullyQualified(executable))
            throw new ArgumentException("Absolute paths required.");
        var roots = Assistants.All.ToDictionary(host => host.Id, host =>
        {
            var root = p.For(host.Id).SkillsRoot;
            return Normalize(root == "" ? host.DefaultRoot(home) : root);
        });
        bool Conflicts(Assistant host, string root) =>
            Assistants.All.Any(other => other.Id != host.Id &&
                (Overlaps(root, Normalize(other.DefaultRoot(home))) || Overlaps(root, roots[other.Id])));
        return Directions(p).Select(pair =>
        {
            var root = roots[pair.Host.Id];
            return new SkillSetup(pair.Host.Id, pair.Target.Id, root, executable)
            {
                Conflict = Conflicts(pair.Host, root)
            };
        }).ToArray();
    }

    string PowerShellCommand => "& '" + Executable.Replace("'", "''") + "' ";

    public bool UsesLauncher() => File.ReadAllText(FileName).Contains(PowerShellCommand, StringComparison.OrdinalIgnoreCase);

    public string Render()
    {
        using var stream = typeof(SkillSetup).Assembly.GetManifestResourceStream("agent-rally-template.md")
            ?? throw new InvalidDataException("Missing embedded template");
        using var reader = new StreamReader(stream);
        var template = reader.ReadToEnd().Replace("\r\n", "\n");
        if (Executable.Any(char.IsControl) || Executable.Contains("\x60\x60\x60"))
            throw new InvalidDataException("Unsupported executable path.");
        var bash = "'" + Executable.Replace("\\", "/").Replace("'", "'\"'\"'") + "'";
        var spec = Assistants.Get(Target);
        return template.Replace("{{target}}", Target).Replace("{{source}}", Source)
            .Replace("{{entryDir}}", Path.GetDirectoryName(Executable)).Replace("{{name}}", spec.Name).Replace("{{host}}", Host)
            .Replace("{{manual}}", Assistants.Get(Source).ExplicitInvocationOnly ? "disable-model-invocation: true\n" : "")
            .Replace("{{limit}}", spec.FileEditsOnly
                ? "获准修改时，file-edit 仅允许文件编辑，sandbox-shell 另可使用 mcp__agentrally__shell 运行沙箱命令，full-access 可直接运行命令。\nWhen authorized, if writeMode is file-edit delegate file edits only. If sandbox-shell, allow commands only via mcp__agentrally__shell. Full-access tasks can run native commands.\n" : "")
            .Replace("\nagent-rally-cli ", "\n" + PowerShellCommand)
            .Replace("{{bash}}", "Bash 等效命令 / Bash equivalents (pipe UTF-8 stdin)\n" +
                $"~~~bash\n{bash} language --json\n# No project / 无项目\n{bash} ask {Target} --from {Source} --no-project --task - --read-only --json\n# Verified project only / 仅在已确认的项目中\n{bash} ask {Target} --from {Source} --cwd \"$PWD\" --task - --read-only --json\n~~~");
    }
    void CheckRoute()
    {
        if (Conflict) throw new IOException("Shared skill path. Select separate skill folders.");
    }
    public InstallState Inspect() => Conflict ? InstallState.Conflict : ManagedSkill.Inspect(Root, Name, Render());
    public void Install(bool reinstall = false)
    {
        CheckRoute();
        if (!File.Exists(Executable)) throw new FileNotFoundException("Missing agent-rally-cli.exe. Extract the entire ZIP.");
        ManagedSkill.Install(Root, Name, Render(), reinstall);
    }
    public void Uninstall() { CheckRoute(); ManagedSkill.Uninstall(Root, Name); }
}
