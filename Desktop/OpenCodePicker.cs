using AgentRally.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace Desktop;

public partial class MainWindow
{
    delegate string PopulatePicker(ModelOption[] options, Action<string> select);

    PopulatePicker BindModelPicker(Button button, Assistant assistant, Func<string> selected, Action edit)
    {
        if (assistant.Discovery != DiscoveryProtocol.OpenCodeModels)
        {
            var menu = AttachModelMenu(button);
            return (options, select) => ModelMenu(menu, options, selected(), select, edit);
        }

        // Keep one click handler as detection and selection refresh the card.
        ModelOption[] catalog = [];
        Action<string>? apply = null;
        button.Click += async (_, _) =>
        {
            var picker = OpenCodePicker(catalog, selected());
            if (await picker.ShowDialog<string?>(this) is string id) apply?.Invoke(id);
        };
        return (options, select) =>
        {
            catalog = options;
            apply = select;
            return L("跟随 OpenCode 默认模型", "OpenCode default");
        };
    }

    internal Window OpenCodePicker(ModelOption[] models, string selected)
    {
        var dialog = new Window
        {
            Title = L("选择 OpenCode 模型", "Choose OpenCode model"),
            Width = 580, Height = 550, MinWidth = 430, MinHeight = 400,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Paint("Page"), Foreground = Paint("Ink"), FontFamily = FontFamily,
            RequestedThemeVariant = ActualThemeVariant
        };
        var layout = new Grid
        {
            Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto")
        };
        void Row(Control item, int index)
        {
            Grid.SetRow(item, index);
            layout.Children.Add(item);
        }

        var filters = new DockPanel();
        var providers = models.Select(m => m.Id.Split('/', 2)[0]).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var provider = new ComboBox
        {
            Name = "ModelProvider", Width = 162, Margin = new Thickness(0, 0, 10, 0),
            ItemsSource = providers.Prepend(L("全部供应商", "All providers")).ToArray(), SelectedIndex = 0
        };
        var search = new TextBox { Name = "ModelSearch", Watermark = L("搜索供应商或模型", "Search provider or model") };
        DockPanel.SetDock(provider, Dock.Left);
        filters.Children.Add(provider);
        filters.Children.Add(search);
        Row(filters, 0);

        var count = Caption("", 12, "Muted");
        count.Margin = new Thickness(0, 10, 0, 7);
        Row(count, 1);
        var results = new ListBox { Name = "ModelResults", Background = Paint("Card") };
        Row(results, 2);

        var details = new StackPanel { Spacing = 6, Margin = new Thickness(0, 12, 0, 16) };
        details.Children.Add(Caption(L("模型 ID · 可手动输入，留空使用默认模型",
            "Model ID · Enter manually or leave blank for the default"), 13, "Muted"));
        var model = new TextBox { Name = "SelectedModel", Text = selected, Watermark = "provider/model" };
        details.Children.Add(model);
        var validation = Caption(L("请使用 供应商/模型 格式。", "Use the provider/model format."), 12, "Warning");
        details.Children.Add(validation);
        Row(details, 3);

        var actions = new DockPanel();
        var reset = ActionButton(L("使用默认模型", "Use default"), () => dialog.Close(""));
        reset.Name = "DefaultModel";
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = ActionButton(L("取消", "Cancel"), () => dialog.Close());
        var ok = new Button { Name = "ApplyModel", Content = L("确定", "Apply"), MinWidth = 80,
            HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Classes.Add("primary");
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        DockPanel.SetDock(reset, Dock.Left);
        actions.Children.Add(reset);
        actions.Children.Add(buttons);
        Row(actions, 4);

        void Filter()
        {
            var query = search.Text?.Trim() ?? "";
            var prefix = provider.SelectedIndex > 0 ? providers[provider.SelectedIndex - 1] + "/" : "";
            var ids = models.Select(m => m.Id).Where(id => id.StartsWith(prefix, StringComparison.Ordinal) &&
                id.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            results.ItemsSource = ids;
            results.SelectedItem = ids.FirstOrDefault(id => id == model.Text);
            count.Text = ids.Length == 0 ? L("没有匹配的模型，可在下方输入 ID。", "No matches. Enter a model ID below.")
                : L($"共 {ids.Length} 个模型", $"{ids.Length} {(ids.Length == 1 ? "model" : "models")}");
        }
        void Validate()
        {
            var id = model.Text?.Trim() ?? "";
            ok.IsEnabled = id.Length == 0 || OpenCode.ValidModel(id);
            validation.IsVisible = !ok.IsEnabled;
        }
        void Apply()
        {
            Validate();
            if (ok.IsEnabled) dialog.Close(model.Text?.Trim() ?? "");
        }

        results.SelectionChanged += (_, _) => { if (results.SelectedItem is string id) model.Text = id; };
        results.DoubleTapped += (_, _) => { if (results.SelectedItem is string) Apply(); };
        provider.SelectionChanged += (_, _) => Filter();
        search.TextChanged += (_, _) => Filter();
        model.TextChanged += (_, _) => Validate();
        ok.Click += (_, _) => Apply();
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) dialog.Close();
            else if (e.Key == Key.Enter && !provider.IsDropDownOpen)
            {
                if (search.IsFocused && results.ItemCount > 0) { results.SelectedIndex = 0; results.Focus(); }
                else if (!search.IsFocused) Apply();
            }
            else return;
            e.Handled = true;
        };
        dialog.Content = layout;
        dialog.Opened += (_, _) => { if (models.Length == 0) model.Focus(); else search.Focus(); };
        Filter();
        Validate();
        return dialog;
    }
}
