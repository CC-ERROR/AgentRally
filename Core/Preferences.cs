using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentRally.Core;

public sealed record ProviderSettings
{
    public bool HostEnabled { get; init; }
    public bool TargetEnabled { get; init; }
    public string Exe { get; init; } = "";
    public string Model { get; init; } = "";
    public string Effort { get; init; } = "";
    public string SkillsRoot { get; init; } = "";
    public string AccessLimit { get; init; } = "inherit";
    public bool SandboxShell { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
}

public sealed record Preferences
{
    // Bump only for important setup changes. This is independent of the JSON schema version.
    public const int CurrentSetupVersion = 5;
    public bool SetupCompleted { get; init; }
    public int SetupVersion { get; init; }
    public bool NeedsSetup() => !SetupCompleted || SetupVersion < CurrentSetupVersion;
    [JsonRequired] public int Version { get; init; } = 2;
    public string Theme { get; init; } = "system";
    public string Language { get; init; } = "system";
    public string CommunicationLanguage { get; init; } = "ui";
    public bool PreserveTechnicalText { get; init; } = true;
    public string Font { get; init; } = "";
    public int TextSize { get; init; } = 15;
    public int RefreshSeconds { get; init; } = 3;
    public bool MinimizeToTray { get; init; } = false;
    public bool CloseToTray { get; init; } = true;
    public bool AutoSave { get; init; } = true;
    public string Storage { get; init; } = "";
    public static IReadOnlyList<int> IdleTimeoutOptions { get; } = Array.AsReadOnly<int>([3, 5, 10, 20, 30]);
    [JsonPropertyName("TimeoutMinutes")]
    public int IdleTimeoutMinutes { get; init; } = 5;
    public string DelegationPermission { get; init; } = "read-only";
    public string NestedDelegation { get; init; } = "disabled";
    public bool ReturnChangeSummary { get; init; } = true;
    public bool ClaudeSandboxShell { get; init; }
    public bool SandboxShellEnabled(Assistant a) =>
        a.SupportsSandboxShell && (For(a.Id).SandboxShell || (a.Id == "claude" && ClaudeSandboxShell));
    public bool UseShell(Assistant a) =>
        a.SupportsSandboxShell && a.SandboxShellAvailable && SandboxShellEnabled(a) && AllowsEdits(a) && !FullAccess(a);
    public string DataDirectory() => Storage.Length == 0 ? History.Root : Storage;
    public static string FilePath => Path.Combine(History.Root, "settings.json");

    public Dictionary<string, ProviderSettings> Providers { get; init; } =
        Assistants.All.ToDictionary(a => a.Id, a => a.Defaults);
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extensions { get; init; }
    public ProviderSettings For(string id) => Providers.GetValueOrDefault(id) ?? Assistants.Get(id).Defaults;
    public bool Selected(string id) => For(id) is { HostEnabled: true } or { TargetEnabled: true };
    public string Model(string target) => For(target).Model;
    public string Effort(string target) => For(target).Effort;
    // Only an explicit opt-in enables file tools.
    public bool FullAccess(Assistant a) => a.Callable && a.SupportsFullAccess && DelegationPermission == "full-access" && For(a.Id).TargetEnabled &&
        For(a.Id).AccessLimit == a.EditAccessLimit;
    public bool AllowsEdits(Assistant a) => FullAccess(a) || (a.Callable && DelegationPermission != "read-only" && For(a.Id).TargetEnabled &&
        (For(a.Id).AccessLimit == a.EditAccessLimit || For(a.Id).AccessLimit == "workspace-write") && a.CanEdit);
    public string Access(Assistant a) => !AllowsEdits(a) ? "read-only" :
        DelegationPermission == "full-access" && !FullAccess(a) ? "workspace-write" : DelegationPermission;
    public string WriteMode(Assistant a) => !AllowsEdits(a) ? "read-only" : FullAccess(a) ? "full-access" :
        UseShell(a) ? "sandbox-shell" : a.EditMode;
    public Preferences Update(string id, ProviderSettings value)
    {
        var key = Assistants.Get(id).Id;
        var next = this with { Providers = new(Providers) { [key] = value } };
        if (key == "claude") next = next with { ClaudeSandboxShell = value.SandboxShell };
        return next;
    }

    static Preferences Decode(string json)
    {
        var p = JsonSerializer.Deserialize<Preferences>(json) ?? throw new InvalidDataException("Empty settings");
        if (p.Providers == null) throw new InvalidDataException("Missing providers.");
        // Migrate legacy top-level ClaudeSandboxShell flag into generic per-provider SandboxShell.
        if (p.ClaudeSandboxShell && AgentRegistry.TryGet("claude", out _) && !p.For("claude").SandboxShell)
            p = p.Update("claude", p.For("claude") with { SandboxShell = true });
        // Preserve valid profiles, rounding previous durations up to the next available choice.
        if (p.IdleTimeoutMinutes is >= 0 and <= 60 && !IdleTimeoutOptions.Contains(p.IdleTimeoutMinutes))
        {
            int value = IdleTimeoutOptions.FirstOrDefault(m => p.IdleTimeoutMinutes > 0 && m >= p.IdleTimeoutMinutes, IdleTimeoutOptions[^1]);
            p = p with { IdleTimeoutMinutes = value };
        }
        // Migrate legacy on-request permission to read-only.
        if (p.DelegationPermission == "on-request")
            p = p with { DelegationPermission = "read-only", NestedDelegation = "disabled" };
        p.Validate();
        return p;
    }

    public string InterfaceLanguage()
    {
        var lang = Environment.GetEnvironmentVariable("AGENT_RALLY_LANG") ??
            (Language == "system" ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : Language);
        return lang == "zh" ? "zh-CN" : "en";
    }

    public string ResolveLanguage()
    {
        var code = CommunicationLanguage;
        if (code == "ui") return InterfaceLanguage();
        if (code is "auto" or "zh-CN" or "zh-TW" or "en" or "ja" or "ko") return code;
        if (!string.IsNullOrEmpty(code) && code.Length <= 35 && code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            var culture = CultureInfo.GetCultures(CultureTypes.AllCultures)
                .FirstOrDefault(c => c.Name.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (culture != null) return culture.Name;
        }
        throw new InvalidDataException("Invalid communication language. Use ui, auto or a supported language code.");
    }

    public static string LanguageName(string code) => code switch
    {
        "auto" => "the language of the question",
        "zh-CN" => "Simplified Chinese",
        "zh-TW" => "Traditional Chinese",
        _ => CultureInfo.GetCultureInfo(code).EnglishName
    };

    public static Preferences Load(out string? warning)
    {
        warning = null;
        try
        {
            if (!File.Exists(FilePath)) return new();
            return Decode(File.ReadAllText(FilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        {
            warning = "Cannot read settings.json. " + ex.Message;
            return new();
        }
    }

    void Validate()
    {
        ResolveLanguage();
        if (DelegationPermission is not ("read-only" or "workspace-write" or "full-access") ||
            NestedDelegation is not ("disabled" or "review-once"))
            throw new InvalidDataException("Invalid delegation settings.");
        if (!IdleTimeoutOptions.Contains(IdleTimeoutMinutes) || Version != 2 || Theme is not ("system" or "light" or "dark") ||
            Language is not ("system" or "en" or "zh") || Font == null ||
            TextSize is < 12 or > 22 || RefreshSeconds is not (0 or 3 or 5 or 10 or 30))
            throw new InvalidDataException("Invalid display settings or version.");
        foreach (var (id, p) in Providers)
        {
            if (p == null || (p.AccessLimit is not ("inherit" or "read-only" or "workspace-write") &&
                !(p.AccessLimit == "file-edit" && (!AgentRegistry.TryGet(id, out var known) || known!.FileEditsOnly)))) throw new InvalidDataException("Invalid provider settings.");
            var model = p.Model;
            if (model == null || model.StartsWith('-') || model.Any(char.IsControl))
                throw new InvalidDataException("Invalid model ID.");
            var effort = p.Effort;
            if (effort == null || effort.StartsWith('-') || effort.Any(char.IsWhiteSpace) || effort.Any(char.IsControl) ||
                (effort.Length > 0 && AgentRegistry.TryGet(id, out var adapter) && adapter!.EffortLevels.Count > 0 &&
                 !adapter.EffortLevels.Contains(effort, StringComparer.OrdinalIgnoreCase)))
                throw new InvalidDataException("Invalid reasoning effort.");
        }
        foreach (var path in Providers.Values.SelectMany(p => new[] { p.Exe, p.SkillsRoot }).Append(Storage))
            if (path == null || (path.Length > 0 && (!Path.IsPathFullyQualified(path) || path.Any(char.IsControl))))
                throw new InvalidDataException("Expected an absolute path.");
    }

    static bool IsDamaged(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            // Never replace settings from a different schema during recovery.
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Version", out var v) &&
                (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || n != 2)) return false;
            Decode(text);
            return false;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException) { return true; }
    }

    public static bool CanRecover() => File.Exists(FilePath) && IsDamaged(File.ReadAllText(FilePath));

    public static string RecoverDefaults()
    {
        if (!CanRecover()) throw new InvalidDataException("Only damaged settings can be reset this way.");
        string backup = FilePath + ".damaged-" + Guid.NewGuid().ToString("N") + ".bak";
        new Preferences().WriteSettings(backup);
        return backup;
    }

    public void Save()
    {
        Validate();
        Directory.CreateDirectory(History.Root);
        if (File.Exists(FilePath)) _ = Decode(File.ReadAllText(FilePath));
        WriteSettings(null);
    }

    void WriteSettings(string? backup)
    {
        var temp = FilePath + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            if (backup == null) File.Move(temp, FilePath, true);
            else
            {
                if (!CanRecover()) throw new IOException("Settings changed during recovery.");
                File.Replace(temp, FilePath, backup);
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
