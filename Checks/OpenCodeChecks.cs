using AgentRally.Core;
using Avalonia.Controls;
using Desktop;
using System.Text.Json;

static class OpenCodeChecks
{
    const string Mode = "AGENT_RALLY_TEST_DISCOVERY";
    const string Models = "zeta/team/alpha#high\nlocal/alpha\nlocal/beta\nlocal/alpha\nwarning: a/b\n-bad/id\nlocal/\nlocal/#high\n";
    public static ToolReport Catalog => new(OpenCode.VerifiedVersion, false,
        ModelDiscovery.OpenCodeModels(Models), new(true, 0));

    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }

    public static bool Simulate(string[] args)
    {
        if (Environment.GetEnvironmentVariable(Mode) is not string mode) return false;
        if (args is ["--version"]) Console.WriteLine(mode == "old" ? "opencode v1.0.0" : "opencode v2.6.7");
        else if (args is ["models", "--standalone"])
        {
            if (mode == "offline") Environment.ExitCode = 1;
            else Console.WriteLine(Models);
        }
        else if (args is ["auth", "list", "--standalone", "--format", "json"])
        {
            Console.WriteLine(mode switch
            {
                "empty" => "[]",
                "malformed" => "not json",
                _ => """[{"id":"local","connections":[]},{"id":"zeta","connections":[{"type":"env","name":"PRIVATE_TEST_KEY"},{"type":"oauth"}]}]"""
            });
        }
        else Environment.ExitCode = 2;
        return true;
    }

    public static void Discovery()
    {
        ToolReport Query(string mode)
        {
            Environment.SetEnvironmentVariable(Mode, mode);
            return ModelDiscovery.Query(Environment.ProcessPath!, "opencode", default).GetAwaiter().GetResult();
        }
        try
        {
            var info = Query("normal");
            Check(info.Version == "2.6.7" && info.OpenCode is { Compatible: true, CredentialProviders: 1 } &&
                !JsonSerializer.Serialize(info).Contains("PRIVATE_TEST_KEY"), "OpenCode retains only credential counts");
            Check(info.Models.Select(x => x.Id).SequenceEqual(["local/alpha", "local/beta", "zeta/team/alpha#high"]),
                "OpenCode filters noise and duplicates, preserving nested IDs and variants");
            Check(!OpenCode.ValidModel("local/#high"), "OpenCode rejects empty model name before variant");
            var probeDir = Path.GetFullPath(Environment.CurrentDirectory);
            var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            Check(OpenCode.SameDirectory(probeDir.Replace('\\', '/'), probeDir, cmp), "OpenCode normalizes resume directory separators");
            var empty = Query("empty");
            Check(!empty.SignedIn && empty.CanCache && empty.OpenCode?.CredentialProviders == 0,
                "OpenCode local models remain selectable without sign-in");
            var partial = Query("malformed");
            Check(!partial.CanCache && partial.Models.Length == 3 && partial.OpenCode?.CredentialProviders == null,
                "OpenCode malformed credentials do not discard catalog");
            var offline = Query("offline");
            Check(offline.Models.Length == 0 && offline.OpenCode?.CredentialProviders == 1, "OpenCode independent model failure");
            Check(Query("old").OpenCode is { Compatible: false }, "OpenCode incompatible version");
        }
        finally { Environment.SetEnvironmentVariable(Mode, null); }
    }

    public static void Guide(MainWindow win, StackPanel form, bool english)
    {
        AvaloniaHarness.Click(win.FindControl<Button>("SaveButton")!);
        AvaloniaHarness.Flush(win);
        var row = Find<DockPanel>(form, "Env_opencode");
        Check(AvaloniaHarness.FindAll<TextBlock>(row).Any(t => t.Text?.Contains(english ? "3 models" : "3 个模型") == true),
            "OpenCode guide reports models even without credentials");
        AvaloniaHarness.Click(win.FindControl<Button>("SaveButton")!);
        AvaloniaHarness.Flush(win);
        Click(form, "CardModel_codex_opencode");
        var picker = win.OwnedWindows.Single();
        Find<ListBox>(picker, "ModelResults").SelectedIndex = 0;
        Click(picker, "ApplyModel");
        AvaloniaHarness.Flush(win);
        Check(Preferences.Load(out _).Model("opencode") == "local/alpha", "OpenCode skill card saves immediately");
    }

    static T Find<T>(Control parent, string name) where T : Control =>
        AvaloniaHarness.FindAll<T>(parent).Single(c => c.Name == name);

    static void Click(Control parent, string name)
    {
        AvaloniaHarness.Click(Find<Button>(parent, name));
        AvaloniaHarness.Flush();
    }

    public static void Picker(MainWindow win, WorkspaceViewModel vm, StackPanel form, bool english)
    {
        Click(form, "Accordion_opencode");
        Check(Find<TextBlock>(form, "Detection_opencode").Text!.Contains(english ? "No credentials" : "未检测到凭据"),
            "OpenCode connections show credential state");
        Click(form, "ChooseModel_opencode");
        var picker = win.OwnedWindows.Single();
        AvaloniaHarness.Flush(picker);
        var providers = Find<ComboBox>(picker, "ModelProvider");
        var list = Find<ListBox>(picker, "ModelResults");
        providers.SelectedIndex = 2;
        Find<TextBox>(picker, "ModelSearch").Text = "ALPHA";
        AvaloniaHarness.Flush(picker);
        Check(providers.ItemCount == 3 && list.ItemCount == 1, "OpenCode provider and text filters combine");
        list.SelectedIndex = 0;
        Click(picker, "ApplyModel");
        Check(vm.Draft.Model("opencode") == "zeta/team/alpha#high", "OpenCode picker preserves full model ID");
        vm.Save();
        Check(Preferences.Load(out _).Model("opencode") == "zeta/team/alpha#high", "OpenCode persists selected model");
        Click(form, "ChooseModel_opencode");
        picker = win.OwnedWindows.Single();
        var input = Find<TextBox>(picker, "SelectedModel");
        input.Text = "missing-provider";
        AvaloniaHarness.Flush(picker);
        Check(!Find<Button>(picker, "ApplyModel").IsEnabled, "OpenCode manual ID validation");
        input.Text = "manual/test";
        AvaloniaHarness.Flush(picker);
        Click(picker, "ApplyModel");
        Check(vm.Draft.Model("opencode") == "manual/test", "OpenCode custom model selection");
        Click(form, "ChooseModel_opencode");
        Click(win.OwnedWindows.Single(), "DefaultModel");
        Check(vm.Draft.Model("opencode") == "", "OpenCode restore CLI default");
        vm.Save();
    }
}
