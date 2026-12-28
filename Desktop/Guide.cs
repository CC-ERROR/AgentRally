using AgentRally.Core;
using System.Windows;
using System.Windows.Controls;
using Ui = Wpf.Ui.Controls;

namespace Desktop;

public partial class MainWindow
{
    const int GuideStart = 7;
    bool InGuide => Options.Visibility == Visibility.Visible && section >= GuideStart;

    void FinishGuide()
    {
        if (current.NeedsSetup())
        {
            // Skip discards uncommitted edits. Step 3 already saved any confirmed changes.
            var pending = draft;
            draft = current with { SetupCompleted = true, SetupVersion = Math.Max(current.SetupVersion, Preferences.CurrentSetupVersion) };
            try { vm.Save(); }
            catch (Exception ex)
            {
                draft = pending;
                ErrorText.Text = L("无法保存向导状态，请重试。", "Could not save setup status. Please retry. ") + ex.Message;
                return;
            }
        }
        LeaveOptions();
    }

    void RenderGuide()
    {
        int step = section - GuideStart;
        string[] steps = [L("选择助手", "Assistants"), L("连接与模型", "Connections"), L("委派权限", "Permissions"), L("安装与试用", "Skills")];
        bool pending = current.NeedsSetup();
        bool update = pending && current.SetupVersion < Preferences.CurrentSetupVersion && System.IO.File.Exists(Preferences.FilePath);
        Back.Text = pending ? L("跳过向导", "Skip setup") : L("退出向导", "Exit setup");
        CancelButton.Content = step > 0 ? L("上一步", "Back") :
            pending ? L("稍后提醒", "Remind me later") : L("取消", "Cancel");
        SaveButton.Content = step switch
        {
            0 or 1 => L("下一步", "Next"),
            2 => L("保存并继续", "Save and continue"),
            _ => L("完成", "Finish")
        };
        for (int i = 0; i < steps.Length; i++)
        {
            var text = Caption($"{i + 1}     {steps[i]}", 14, step == i ? "Link" : "Muted", step == i);
            Sections.Children.Add(new Border
            {
                Child = text, CornerRadius = new(8), Padding = new(15, 12, 15, 12), Margin = new(0, 2, 0, 2),
                Background = step == i ? Paint("Selected") : System.Windows.Media.Brushes.Transparent
            });
        }
        var title = update ? L("配置更新", "Setup update") : L("设置向导", "Setup");
        Form.Children.Add(Caption($"{title}    {step + 1} / {steps.Length}", 13, "Link", true));
        var heading = Caption(step switch
        {
            0 => L("选择协作助手", "Choose your assistants"),
            1 => L("连接助手，选择模型", "Connect your assistants"),
            2 => L("决定助手能做什么", "Choose what assistants can do"),
            _ => L("安装技能，开始协作", "Install skills and get started")
        }, 25, "Ink", true);
        heading.Margin = new(0, 10, 0, 6);
        Form.Children.Add(heading);
        var intro = Caption(step switch
        {
            0 when update => L("已保留原有选择。第 4 步请更新旧技能，启用固定入口。以后移动便携版后，打开新位置的 AgentRally 即可。",
                "Your choices are preserved. Update older skills in step 4. After moving the portable app, open AgentRally in its new folder."),
            0 => L("任选两位助手即可协作，也可以全选。默认可互相指派任务，下一步可调整各自的角色。",
                "Choose any two or all three. Each can send and receive tasks by default. Adjust roles in the next step."),
            1 => L("每位助手至少保留一个角色。只需安装并登录接收方的命令行工具。返回上一步可更换助手。",
                "Keep at least one role per assistant. Only recipients need a signed-in CLI. Go back to change assistants."),
            2 => L("先选择全局权限，再为接收任务的助手设置权限。仅向可信项目开放修改。", "Set global access, then limit each recipient. Allow edits only in trusted projects."),
            _ => L("可以只安装一个方向。模型选择自动保存，随时可改。直接点「完成」不会安装技能。",
                "Choose the skills you need. Model changes save immediately. Finish without installing if you prefer.")
        }, 14, "Muted");
        intro.Margin = new(0, 0, 0, 18);
        Form.Children.Add(intro);
        if (step == 1) { ToolsPanel(); return; }
        if (step == 2) { PermissionRows(); return; }
        if (step == 3) { SkillCards(Form, false); return; }
        AssistantPicker();
        CommunicationRow();
        var toggle = new Ui.ToggleSwitch { IsChecked = draft.AutoSave, Name = "GuideHistory" };
        toggle.Click += (_, _) => draft = draft with { AutoSave = toggle.IsChecked == true };
        Row(L("自动记录协作问答", "Save AgentRally history automatically"),
            L("仅记录通过 AgentRally 发起的任务。问题、答复和项目路径以明文保存在本机。",
              "AgentRally requests, replies and project paths are stored in plaintext on this device."), toggle);
        var note = Caption(L("下一步会检测接收方的登录状态和模型，可能联网，不会发送提问。第 3 步保存设置，第 4 步按需安装技能。",
            "The next step checks recipients’ sign-in and models. It may go online without sending a prompt. Save in step 3 and install skills in step 4."), 13, "Muted");
        note.Margin = new(0, 16, 0, 0);
        Form.Children.Add(note);
    }

    // Keep asymmetric roles when the user deselects and reselects a card before saving.
    readonly Dictionary<string, (bool Send, bool Receive)> priorRoles = new();

    void AssistantPicker()
    {
        var all = AgentRegistry.All;
        var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = Math.Clamp(all.Count, 1, 3) };
        Form.Children.Add(cards);
        var summary = Caption("", 13);
        summary.Margin = new(0, 10, 0, 4);
        Form.Children.Add(summary);
        void RefreshSelection()
        {
            var (count, directions, canContinue) = SettingsLogic.EvaluateSelection(draft);
            SaveButton.IsEnabled = canContinue;
            summary.Foreground = Paint(count < 2 ? "Warning" : "Muted");
            summary.Text = count < 2
                ? L("请至少选择两位助手才能继续。", "Select at least two assistants to continue.")
                : directions == 0 ? L("下一步请选择一位发起方和另一位接收方。", "Choose a sender and a different recipient next.")
                : L($"已选 {count} 位助手 · {directions} 个协作方向", $"{count} selected · {directions} " + (directions == 1 ? "direction" : "directions"));
        }
        foreach (var a in all)
        {
            var check = new CheckBox
            {
                Name = ControlName("Choose_", a.Id), Content = AssistantLabel(a.Id, a.Name, 15, "Ink", true, 18), IsChecked = draft.Selected(a.Id),
                Foreground = Paint("Ink"), FontSize = 15, FontWeight = FontWeights.SemiBold,
                Padding = new(6, 12, 0, 12), HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            var card = new Border
            {
                Child = check, CornerRadius = new(7), BorderThickness = new(1), Margin = new(0, 0, 6, 0), Padding = new(12, 3, 6, 3)
            };
            void StyleCard()
            {
                card.Background = Paint(check.IsChecked == true ? "Selected" : "Field");
                card.BorderBrush = Paint(check.IsChecked == true ? "Link" : "Line");
            }
            check.Click += (_, _) =>
            {
                var config = draft.For(a.Id);
                if (check.IsChecked == true)
                {
                    var (send, receive) = priorRoles.GetValueOrDefault(a.Id, (a.CanHost, a.Callable));
                    draft = draft.Update(a.Id, config with { HostEnabled = send, TargetEnabled = receive });
                }
                else
                {
                    priorRoles[a.Id] = (config.HostEnabled, config.TargetEnabled);
                    draft = draft.Update(a.Id, config with { HostEnabled = false, TargetEnabled = false });
                }
                StyleCard();
                RefreshSelection();
            };
            StyleCard();
            cards.Children.Add(card);
        }
        RefreshSelection();
    }
}
