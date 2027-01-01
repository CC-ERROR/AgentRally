namespace AgentRally.Core;

public sealed record SkillSetup(string Source, string Target, string Root, string Executable)
{
    public string Host => Assistants.Get(Source).Name;
    public bool Conflict { get; init; }
    public string Name => Assistants.Get(Source).SkillPrefix + Target;
    public string FileName => Path.Combine(Root, Name, "SKILL.md");
    static readonly StringComparison PathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    static bool ContainsPath(string parent, string path) =>
        path.StartsWith(parent, PathComparison) && (parent.Length == path.Length ||
            Path.EndsInDirectorySeparator(parent) || path[parent.Length] == Path.DirectorySeparatorChar);
    static bool Overlaps(string a, string b) => ContainsPath(a, b) || ContainsPath(b, a);

    public static IEnumerable<(Assistant Host, Assistant Target)> Directions(Preferences p) =>
        Directions(p, AgentRegistry.All);

    static IEnumerable<(Assistant Host, Assistant Target)> Directions(Preferences p, IReadOnlyList<Assistant> agents)
    {
        var targets = agents.Where(a => a.Callable && p.For(a.Id).TargetEnabled).ToArray();
        foreach (var host in agents)
        {
            if (!host.CanHost || host.SkillStrategy != SkillInjectionStrategy.SkillDirectory || !p.For(host.Id).HostEnabled) continue;
            foreach (var target in targets)
                if (target != host) yield return (host, target);
        }
    }

    public static SkillSetup[] For(Preferences p, string home, string executable)
    {
        if (!Path.IsPathFullyQualified(home) || !Path.IsPathFullyQualified(executable))
            throw new ArgumentException("Absolute paths required.");
        var agents = AgentRegistry.All;
        // Reserve disabled hosts' paths too. Compute conflicts once per host, not once per route.
        var roots = agents.Where(a => a.CanHost && a.SkillStrategy == SkillInjectionStrategy.SkillDirectory)
            .ToDictionary(a => a.Id, a =>
            {
                var configured = p.For(a.Id).SkillsRoot;
                var original = Normalize(a.DefaultRoot(home));
                return (Original: original, Current: configured == "" ? original : Normalize(configured));
            });
        var conflicts = roots.Where(host => roots.Any(other => other.Key != host.Key &&
            (Overlaps(host.Value.Current, other.Value.Original) || Overlaps(host.Value.Current, other.Value.Current))))
            .Select(host => host.Key).ToHashSet(StringComparer.Ordinal);
        return Directions(p, agents).Select(pair =>
            new SkillSetup(pair.Host.Id, pair.Target.Id, roots[pair.Host.Id].Current, executable)
            {
                Conflict = conflicts.Contains(pair.Host.Id)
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
        var host = Assistants.Get(Source);
        bool readOnly = spec.Capabilities == AgentCapabilities.ReadOnly;
        template = System.Text.RegularExpressions.Regex.Replace(template, @"{{#(edit|readonly)}}(.*?){{/\1}}",
            match => (match.Groups[1].Value == "readonly") == readOnly ? match.Groups[2].Value : "",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        var projectFlag = readOnly ? " --read-only" : "";
        return template.Replace("{{skill}}", Name).Replace("{{target}}", Target).Replace("{{source}}", Source)
            .Replace("{{entryDir}}", Path.GetDirectoryName(Executable)).Replace("{{name}}", spec.SkillProgramName).Replace("{{host}}", host.SkillProgramName)
            .Replace("{{manual}}", host.ExplicitInvocationOnly ? "disable-model-invocation: true\n" : "")
            .Replace("{{hostHint}}", host.SkillHostHint)
            .Replace("{{sourceId}}", host.SkillSessionLabel).Replace("{{targetId}}", spec.SkillSessionLabel)
            .Replace("{{limit}}", spec.RenderSkillPromptHint())
            .Replace("\nagent-rally-cli ", "\n" + PowerShellCommand)
            .Replace("{{bash}}", "Bash 等效命令 / Bash equivalents (pipe UTF-8 stdin)\n" +
                $"~~~bash\n{bash} language --json\n# Project (default, auto-resumes; add --new-session for a fresh topic) / 项目内（默认自动续聊；新话题加 --new-session）\n{bash} ask {Target} --from {Source} --cwd \"$PWD\" --task -{projectFlag} --json\n# Only when no project is open / 仅当未打开任何项目时\n{bash} ask {Target} --from {Source} --no-project --task - --read-only --json\n~~~");
    }
    void CheckRoute()
    {
        if (Conflict) throw new IOException("Shared skill path. Select separate skill folders.");
    }
    public InstallState Inspect() => Conflict ? InstallState.Conflict : ManagedSkill.Inspect(Root, Name, Render());
    public void Install(bool reinstall = false)
    {
        CheckRoute();
        if (!File.Exists(Executable)) throw new FileNotFoundException($"Missing {SkillLauncher.CliFileName}. Extract the entire ZIP.");
        ManagedSkill.Install(Root, Name, Render(), reinstall);
    }
    public void Uninstall() { CheckRoute(); ManagedSkill.Uninstall(Root, Name); }
}
