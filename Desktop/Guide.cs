using AgentRally.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using System.IO;

namespace Desktop;

public partial class MainWindow
{
    const int GuideStart = 7;
    bool InGuide => Options.IsVisible && section >= GuideStart;

    void FinishGuide()
    {
        if (current.NeedsSetup())
        {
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
        string[] steps = [L("选择助手", "Assistants"), L("环境与权限", "Tools & access"), L("安装与试用", "Skills")];
        bool pending = current.NeedsSetup();
        bool update = pending && current.SetupVersion < Preferences.CurrentSetupVersion && File.Exists(Preferences.FilePath);

        Back.Text = pending ? L("跳过向导", "Skip setup") : L("退出向导", "Exit setup");
        CancelButton.Content = step > 0 ? L("上一步", "Back") :
            pending ? L("稍后提醒", "Remind me later") : L("取消", "Cancel");
        SaveButton.Content = step switch
        {
            0 => L("下一步", "Next"),
            1 => L("保存并继续", "Save and continue"),
            _ => L("完成", "Finish")
        };

        for (int i = 0; i < steps.Length; i++)
        {
            var text = Caption($"{i + 1}     {steps[i]}", 14, step == i ? "Link" : "Muted", step == i);
            Sections.Children.Add(new Border
            {
                Child = text,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(15, 11),
                Margin = new Thickness(0, 2),
                Background = step == i ? Paint("Selected") : Brushes.Transparent
            });
        }

        var title = update ? L("配置更新", "Setup update") : L("设置向导", "Setup");
        Form.Children.Add(Caption($"{title}    {step + 1} / {steps.Length}", 13, "Link", true));
        var heading = Caption(step switch
        {
            0 => L("选择协作助手", "Choose your assistants"),
            1 => L("确认环境与权限", "Check tools and access"),
            _ => L("安装技能，开始协作", "Install skills and get started")
        }, 25, "Ink", true);
        heading.Margin = new Thickness(0, 10, 0, 6);
        Form.Children.Add(heading);

        var intro = Caption(step switch
        {
            0 when update => L("已保留原有选择。第 3 步请更新旧技能，启用固定入口。以后移动便携版后，打开新位置的 AgentRally 即可。",
                "Your choices are preserved. Update older skills in step 3. After moving the portable app, open AgentRally in its new folder."),
            0 => L("任选两位助手即可协作，也可以全选。更多角色和语言选项可在设置中随时调整。",
                "Choose two or more assistants. You can fine-tune roles and language in Settings anytime."),
            1 => L("自动检测所选助手的命令行工具，并设置默认权限。细分权限与模型可在设置中调整。",
                "AgentRally checks the selected CLIs and sets your default access policy. Fine-tune per assistant anytime in Settings."),
            _ => L("可以只安装一个方向。模型选择自动保存，随时可改。直接点「完成」不会安装技能。",
                "Choose the skills you need. Model changes save immediately. Finish without installing if you prefer.")
        }, 14, "Muted");
        intro.Margin = new Thickness(0, 0, 0, 18);
        Form.Children.Add(intro);

        if (step == 1)
        {
            GuideEnvironmentRows();
            GlobalPermissionRow();
            return;
        }
        if (step == 2) { SkillCards(Form, false); return; }

        AssistantPicker();
        var toggle = new ToggleSwitch { Name = "GuideHistory", IsChecked = draft.AutoSave, OnContent = "", OffContent = "" };
        toggle.IsCheckedChanged += (_, _) =>
        {
            var next = toggle.IsChecked == true;
            if (next != draft.AutoSave) draft = draft with { AutoSave = next };
        };
        Row(L("自动记录协作问答", "Save AgentRally history automatically"),
            L("仅记录通过 AgentRally 发起的任务。问题、答复和项目路径以明文保存在本机。",
              "AgentRally requests, replies and project paths are stored in plaintext on this device."), toggle);
    }

    readonly Dictionary<string, (bool Send, bool Receive)> priorRoles = new();

    void AssistantPicker()
    {
        var all = AgentRegistry.All;
        var addSearchRow = AssistantSearch(all.Count, connections: false);
        var cards = new UniformGrid { Columns = all.Count == 4 ? 2 : Math.Clamp(all.Count, 1, 3) };
        Form.Children.Add(cards);
        var summary = Caption("", 13);
        summary.Margin = new Thickness(0, 10, 0, 4);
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
                Name = ControlName("Choose_", a.Id),
                Content = AssistantLabel(a.Id, a.Name, 15, "Ink", true, 18),
                IsChecked = draft.Selected(a.Id),
                Foreground = Paint("Ink"),
                FontSize = 15,
                FontWeight = FontWeight.SemiBold,
                Padding = new Thickness(6, 12, 0, 12),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            var card = new Border
            {
                Child = check,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(12, 3, 6, 3)
            };
            void StyleCard()
            {
                card.Background = Paint(check.IsChecked == true ? "Selected" : "Card");
                card.BorderBrush = Paint(check.IsChecked == true ? "Link" : "CardBorder");
            }
            bool lastSelected = draft.Selected(a.Id);
            check.IsCheckedChanged += (_, _) =>
            {
                var next = check.IsChecked == true;
                if (next == lastSelected) return;
                lastSelected = next;
                var config = draft.For(a.Id);
                if (next)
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
            addSearchRow(a, card);
            cards.Children.Add(card);
        }
        RefreshSelection();
    }
}
