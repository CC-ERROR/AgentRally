using AgentRally.Core;
using Avalonia;
using Avalonia.Controls;

namespace Desktop;

public partial class MainWindow
{
    double CollaborationSelectorWidth => Chinese ? 196 : 226;

    void CommunicationRow()
    {
        string[] codes = ["ui", "auto", "zh-CN", "zh-TW", "en", "ja", "ko"];
        string[] labels = [L("跟随界面语言", "Follow interface"), L("跟随用户提问语言", "Match user question"),
            "简体中文", "繁體中文", "English", "日本語", "한국어", L("自定义语言…", "Custom language…")];
        int index = Array.IndexOf(codes, draft.CommunicationLanguage);
        var selector = Selector(labels, index < 0 ? codes.Length : index,
            i => draft = draft with { CommunicationLanguage = i == codes.Length ? "" : codes[i] });
        selector.Name = "CommunicationLanguage";
        selector.Width = CollaborationSelectorWidth;
        Row(L("AI 交流语言", "AI communication language"),
            L("各助手提问和回复使用同一种语言，修改后从下一轮生效。", "Applies to questions and replies in all directions from the next turn."), selector);
        if (index < 0)
        {
            var code = new TextBox
            {
                Name = "CustomLanguageCode",
                Text = draft.CommunicationLanguage,
                Watermark = "fr / pt-BR",
                Width = 158,
                Background = Paint("Field"),
                Foreground = Paint("Ink"),
                BorderBrush = Paint("Line"),
                BorderThickness = new Thickness(1)
            };
            string lastCode = draft.CommunicationLanguage;
            code.TextChanged += (_, _) =>
            {
                var next = (code.Text ?? "").Trim();
                if (next == lastCode) return;
                lastCode = next;
                draft = draft with { CommunicationLanguage = next };
            };
            Row(L("语言代码", "Language code"), L("例如 fr（法语）或 pt-BR（巴西葡萄牙语）。", "For example, fr for French or pt-BR for Brazilian Portuguese."), code);
        }
        var preserve = new CheckBox
        {
            Content = L("保留代码、命令、路径、标识符和日志原文", "Keep code, commands, paths, identifiers and logs verbatim"),
            IsChecked = draft.PreserveTechnicalText,
            Foreground = Paint("Ink"),
            Margin = new Thickness(0, 7, 0, 0)
        };
        preserve.IsCheckedChanged += (_, _) =>
        {
            var next = preserve.IsChecked == true;
            if (next != draft.PreserveTechnicalText) draft = draft with { PreserveTechnicalText = next };
        };
        Form.Children.Add(preserve);
    }

    void CollaborationPanel()
    {
        CommunicationRow();
        var note = Caption(L("升级后请在「技能管理」更新已有技能。以后更改语言和权限无需重装。",
            "Update existing skills once in Manage skills. Language and permission changes need no reinstall."), 12, "Muted");
        note.Margin = new Thickness(0, 6, 0, 4);
        Form.Children.Add(note);
        PermissionRows();
    }

    void GlobalPermissionRow()
    {
        string[] modes = ["read-only", "on-request", "workspace-write", "full-access"];
        bool full = draft.DelegationPermission == "full-access";
        var access = Selector([L("只读复核", "Read only"), L("按任务授权（推荐）", "Per task (recommended)"),
            L("允许工作区修改", "Workspace edits"), L("完全访问权限", "Full access")], Array.IndexOf(modes, draft.DelegationPermission), i =>
            draft = draft with { DelegationPermission = modes[i], NestedDelegation = i == 0 ? "disabled" : draft.NestedDelegation });
        access.Name = "DelegationPermission";
        access.Width = CollaborationSelectorWidth;
        Row(L("全局权限", "Global access"), draft.DelegationPermission switch
        {
            "read-only" => L("仅分析和提出建议。桥接程序拒绝写入请求。", "Analysis and suggestions only. AgentRally rejects edit requests."),
            "workspace-write" => L("默认允许修改，仍受各助手权限限制。仅用于可信项目。", "Allow edits by default within each assistant’s limits. Use trusted projects only."),
            "full-access" => L("跟随全局的助手可以读写项目外的文件、运行命令并访问网络。", "Assistants using global access can edit files outside the project, run commands and use the network."),
            _ => L("默认只读。明确要求开发时，发起方用 --write 请求本轮修改，不会另弹确认框。", "Read only by default. For explicit edit tasks the caller passes --write. No additional confirmation dialog.")
        }, access);
        if (full)
        {
            var warning = Caption(L("高风险：命令可能无需确认就执行。此设置对所有项目生效，变更清单只显示项目内的文件。",
                "High risk. Commands may run without confirmation across all projects. The change list covers project files only."), 13, "Warning", true);
            warning.Margin = new Thickness(0, 12, 0, 0);
            Form.Children.Add(warning);
        }
    }

    string SandboxCheckboxLabel(Assistant a)
    {
        if (a.SandboxShellAvailable)
        {
            if (OperatingSystem.IsWindows())
                return L($"允许 {a.Name} 在 Windows 沙箱内运行 PowerShell", $"Allow {a.Name} to run PowerShell in a Windows sandbox");
            if (OperatingSystem.IsMacOS())
                return L($"允许 {a.Name} 在 macOS 原生沙箱（Seatbelt）内运行 Bash", $"Allow {a.Name} to run Bash in macOS Seatbelt sandbox");
            return L($"允许 {a.Name} 在 Linux 原生沙箱（bubblewrap）内运行 Bash", $"Allow {a.Name} to run Bash in Linux bubblewrap sandbox");
        }
        if (OperatingSystem.IsLinux())
            return L($"未检测到 bubblewrap 与 socat（可安装 bubblewrap socat 启用），{a.Name} 仅可使用文件工具。",
                $"Missing bubblewrap/socat (install bubblewrap and socat to enable). {a.Name} uses file tools only.");
        return L($"此系统不支持沙箱命令，{a.Name} 仅可使用文件工具。", $"Sandbox unavailable on this system. {a.Name} uses file tools only.");
    }

    void PermissionRows()
    {
        bool locked = draft.DelegationPermission == "read-only";
        bool full = draft.DelegationPermission == "full-access";
        GlobalPermissionRow();
        string[] choices = full
            ? [L("只读复核", "Read only"), L("跟随全局", "Use global"), L("限于工作区权限", "Workspace access only")]
            : [L("只读复核", "Read only"), L("跟随全局", "Use global")];

        foreach (var a in AgentRegistry.All.Where(a => a.Callable && draft.For(a.Id).TargetEnabled))
        {
            var config = draft.For(a.Id);
            var edit = a.EditAccessLimit;
            string? detectedVersion = modelCache.TryGetValue(a.Id, out var cached) &&
                cached.Until > DateTime.UtcNow && cached.Path == vm.Find(a.Id, draft) ? cached.Report.Version : null;
            var state = SettingsLogic.EvaluatePermission(a, draft, detectedVersion);
            var limit = Selector(full && !a.SupportsFullAccess ? choices[..2] : choices, state.SelectedIndex,
                i => draft = draft.Update(a.Id, config with { AccessLimit = i switch { 1 => edit, 2 => "workspace-write", _ => "read-only" } }));
            limit.Name = ControlName("Access_", a.Id);
            limit.Width = CollaborationSelectorWidth;
            limit.IsEnabled = state.CanSelect;

            var when = draft.DelegationPermission == "on-request" ? L("本轮获得授权后，", "When authorized for a task, ") : "";
            var capabilities = a.FileEditsOnly && !draft.UseShell(a)
                ? L("可以新建和修改项目文件，不能运行命令。", $"{a.Name} can create and edit project files but cannot run commands.")
                : L("可以修改项目文件，并在沙箱内运行命令。", $"{a.Name} can edit project files and run commands in the sandbox.");

            Row(a.Name, state.Locked ? L("全局权限设为只读，暂时无法修改项目文件。", "Global read-only access prevents project edits.")
                : !a.CanEdit && !state.Unrestricted ? L("当前环境不支持沙箱写入，实际只读。", "Sandboxed edits unavailable. Read only.")
                : state.Outdated ? L($"当前版本仅支持只读。请升级到 {a.MinimumEditVersion} 或更高版本，再到「AI 连接」重新检测。",
                    $"Read only. Update to {a.MinimumEditVersion} or later, then detect again in Connections.")
                : limit.SelectedIndex == 0 ? L("可以查看项目并提出建议，不能修改文件。", "Can review the project and suggest changes without editing files.")
                : state.Unrestricted ? L("可以读写项目外的文件、运行命令并访问网络。", "Can edit files outside the project, run commands and use the network.")
                : when + capabilities, limit, indent: true);

            if (state.ShowSandboxShell)
            {
                var shell = new CheckBox
                {
                    Name = a.Id == "claude" ? "ClaudeSandboxShell" : ControlName("SandboxShell_", a.Id),
                    IsChecked = state.SandboxShellChecked,
                    IsEnabled = state.SandboxShellEnabled,
                    Content = SandboxCheckboxLabel(a),
                    Foreground = Paint("Ink"),
                    Margin = new Thickness(20, 10, 0, 0)
                };
                bool lastShell = state.SandboxShellChecked;
                shell.IsCheckedChanged += (_, _) =>
                {
                    var next = shell.IsChecked == true;
                    if (next == lastShell) return;
                    lastShell = next;
                    draft = draft.Update(a.Id, draft.For(a.Id) with { SandboxShell = next });
                    RenderSection();
                };
                Form.Children.Add(shell);
            }
        }

        var review = Selector([L("禁止二次委派", "Disabled"), L("允许一次只读回审", "One read-only review")],
            draft.NestedDelegation == "review-once" ? 1 : 0, i => draft = draft with { NestedDelegation = i == 0 ? "disabled" : "review-once" });
        review.Name = "NestedDelegation";
        review.Width = CollaborationSelectorWidth;
        review.IsEnabled = !locked;
        Row(L("二次委派", "Nested delegation"), locked ? L("只读任务不能继续委派。", "Read-only tasks cannot delegate.") :
            draft.NestedDelegation == "review-once"
            ? L("默认由发起方新开只读会话回审一次。指定第三方需明确授权，会额外消耗额度。", "Reviews use a new read-only session with the sender. Other reviewers require explicit selection. Extra quota applies.")
            : L("被委派方不能继续调用助手。发起方仍可安排后续任务。", "The recipient cannot call another assistant. The caller can still assign follow-up tasks."), review);

        int[] minutes = Preferences.IdleTimeoutOptions.ToArray();
        var timeout = Selector(minutes.Select(x => x + L(" 分钟", " min")).ToArray(), Array.IndexOf(minutes, draft.IdleTimeoutMinutes), n => draft = draft with { IdleTimeoutMinutes = minutes[n] });
        timeout.Name = "IdleTimeoutMinutes";
        timeout.Width = CollaborationSelectorWidth;
        Row(L("无响应超时", "Idle timeout"), L("收到任务进度后重新计时。工具长时间静默也会超时，已写入的文件会保留。", "Progress resets the timer. Silent tools can time out. Edits are kept."), timeout);

        var summary = new CheckBox
        {
            Content = L("返回工作区文件变更清单", "Include a workspace change list"),
            IsChecked = draft.ReturnChangeSummary,
            Foreground = Paint("Ink"),
            Margin = new Thickness(0, 12, 0, 0),
            IsEnabled = !locked
        };
        summary.IsCheckedChanged += (_, _) =>
        {
            var next = summary.IsChecked == true;
            if (next != draft.ReturnChangeSummary) draft = draft with { ReturnChangeSummary = next };
        };
        Form.Children.Add(summary);

        var note = Caption(L("AgentRally 阻止同一项目的并发写入任务。请避免在编辑器或其他助手里同时修改相同文件。实际权限由目标 CLI 执行。",
            "AgentRally blocks concurrent AgentRally edits in the same project. Avoid editing the same files in other apps. The target CLI enforces access."), 13, "Muted");
        note.Margin = new Thickness(0, 10, 0, 0);
        Form.Children.Add(note);
    }
}
