using AgentRally.Core;
using System.IO;

namespace Desktop;

/// <summary>
/// Pure, UI-framework-agnostic state and validation logic for Settings and Setup flows.
/// </summary>
internal static class SettingsLogic
{
    public static string ExecutableFileName(string command) =>
        OperatingSystem.IsWindows() ? command + ".exe" : command;

    public static string? ValidateToolPath(string path, string file, bool chinese)
    {
        if (path.Length == 0) return null;
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            return chinese ? $"文件不存在，请选择 {file} 的完整路径。" : $"File not found. Select the full path to {file}.";
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var name = Path.GetFileName(path);
        bool desktopCli = OperatingSystem.IsWindows() && file == "opencode.exe" &&
            name.Equals("opencode-cli.exe", comparison);
        if ((!file.Equals(name, comparison) && !desktopCli) || !Runner.IsConsoleProgram(path))
            return chinese ? $"请选择命令行工具 {file}，请勿选择桌面应用。" : $"Select the {file} command-line tool, not the desktop app.";
        return null;
    }

    public static void ValidateProviders(Preferences draft, Preferences current, bool chinese)
    {
        foreach (var a in AgentRegistry.All)
        {
            var model = draft.Model(a.Id);
            if (a.Discovery == DiscoveryProtocol.OpenCodeModels && model.Length > 0 && !OpenCode.ValidModel(model) &&
                (model != current.Model(a.Id) || draft.For(a.Id).TargetEnabled))
                throw new InvalidDataException(chinese ? "请使用 供应商/模型 格式的 OpenCode 模型 ID，或留空使用默认模型。"
                    : "Use provider/model for OpenCode or leave the field empty for the default model.");
            if (model.StartsWith('-') || model.Any(char.IsControl))
                throw new InvalidDataException(a.Name + (chinese ? " 的模型 ID 不能以 - 开头或包含控制字符。" : " model ID cannot start with - or contain control characters."));
            var path = draft.For(a.Id).Exe;
            if (path != current.For(a.Id).Exe && ValidateToolPath(path, ExecutableFileName(a.Command), chinese) is string error)
                throw new IOException(error);
        }
    }

    public static bool NeedsFullAccessConfirmation(Preferences draft, Preferences current) =>
        draft.DelegationPermission == "full-access" &&
        (current.DelegationPermission != "full-access" || AgentRegistry.All.Any(a => draft.FullAccess(a) && !current.FullAccess(a)));

    public static string[] FullAccessAssistantNames(Preferences draft) =>
        AgentRegistry.All.Where(draft.FullAccess).Select(a => a.Name).ToArray();

    public static void ValidateStorageDirectory(Preferences draft, Preferences current, bool chinese)
    {
        if (draft.Storage == current.Storage) return;
        var directory = draft.DataDirectory();
        if (!Path.IsPathFullyQualified(directory) || File.Exists(directory))
            throw new InvalidDataException(chinese ? "请选择有效的历史数据库目录。" : "Choose a valid history folder.");
        if (draft.AutoSave)
        {
            using var check = new History(directory);
            check.Read();
        }
        else History.ReadExisting(directory);
    }

    public sealed record AssistantPermissionState(
        bool Locked,
        bool FullMode,
        bool Unrestricted,
        bool Outdated,
        bool CanSelect,
        int SelectedIndex,
        bool ShowSandboxShell,
        bool SandboxShellChecked,
        bool SandboxShellEnabled);

    public static AssistantPermissionState EvaluatePermission(
        Assistant assistant, Preferences draft, string? detectedVersion)
    {
        bool locked = draft.DelegationPermission == "read-only";
        bool full = assistant.SupportsFullAccess && draft.DelegationPermission == "full-access";
        var config = draft.For(assistant.Id);
        var edit = assistant.EditAccessLimit;
        var minimum = assistant.MinimumEditVersion;
        bool outdated = minimum != null && !string.IsNullOrEmpty(detectedVersion) &&
            Version.TryParse(detectedVersion, out var installed) && installed < minimum;
        bool unrestricted = draft.FullAccess(assistant);
        bool canSelect = !locked && (assistant.CanEdit || full) && !outdated;
        int selected = config.AccessLimit == edit ? 1 : config.AccessLimit == "workspace-write" ? (full ? 2 : 1) : 0;
        int effectiveIndex = canSelect ? selected : 0;
        bool showSandbox = assistant.SupportsSandboxShell && !unrestricted;
        bool sandboxEnabled = assistant.SandboxShellAvailable && canSelect && effectiveIndex != 0;
        return new(locked, full, unrestricted, outdated, canSelect, effectiveIndex,
            showSandbox, draft.SandboxShellEnabled(assistant), sandboxEnabled);
    }

    public static (int SelectedCount, int DirectionCount, bool CanContinue) EvaluateSelection(Preferences draft)
    {
        int count = AgentRegistry.All.Count(a => draft.Selected(a.Id));
        int directions = SkillSetup.Directions(draft).Count();
        return (count, directions, count >= 2);
    }
}
