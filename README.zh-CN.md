# AgentRally 0.8.2

[English](README.md) · 简体中文 · [本次更新](docs/V0.8.2.md) · [会话管理](docs/V0.8.md)

在 Codex、Antigravity 和 Claude Code 之间发起协作。AgentRally 通过本机 CLI 请求目标助手，支持只读复核、按权限修改项目和一次独立回审。Claude Code 默认只读，授权后可新建或编辑项目文件。

![首次启动设置向导](docs/guide.png)

## 第一次使用

默认情况下，最小化或关闭窗口会将 AgentRally 收到 Windows 系统托盘。点击任务栏右下角的 **∧** 找到图标，单击恢复窗口，右键选择 **退出** 可彻底关闭。也可以再次启动同一份程序恢复窗口。在 **设置 → 常规** 中可分别更改最小化和关闭行为。

1. 将 Windows x64 便携包 **AgentRally-win-x64.zip** 完整解压到准备长期使用的目录。双击 **AgentRally.exe**，保留旁边的 **agent-rally-cli.exe**。包内含 .NET 运行时，无需为 AgentRally 配置 PATH。
2. 在向导的 **选择助手** 中任选两个或全选。新用户默认选中 Codex、Antigravity 和 Claude Code。选择 AI 交流语言，确认是否自动记录协作问答。默认跟随界面语言，并开启本机明文记录。有重要设置更新时会提示确认。
3. **连接与模型** 只显示已选助手。默认可以互相指派任务。单向使用时，选择一位发起方和另一位接收方，确认接收方的命令行工具。Codex 请教 Antigravity 时需要登录 `agy.exe`，反向需要登录 `codex.exe`。选择模型或跟随工具默认值。
4. 在 **委派权限** 中选择允许的操作和回审方式，点 **保存并继续**。
5. 在 **安装与试用** 中切换发起方，按方向安装，或批量安装待处理技能。点击 **完成** 不会自动安装。复制已安装技能的示例，在发起方的新会话中试用。若未识别技能，请重启发起方。实际调用可能消耗服务额度。

双向使用时，选两位助手可安装 2 个技能，选三位可安装 6 个。取消选择会保留已有技能文件、路径、模型和权限设置。以后可重新打开向导更换组合。

点击 **完成** 或 **跳过向导** 后，当前向导版本不再自动提示。**稍后提醒**、按 Esc 退出或直接关闭窗口不会标记为完成，已保存的设置仍然有效。可随时从 **技能管理 → 重新打开设置向导** 进入。

![首页的技能卡片与模型选择](docs/setup.png)

| 在哪里输入 | 示例 | 默认安装目录 |
|---|---|---|
| Codex | `$ask-antigravity 请复核这个项目的 README。` | [用户技能目录](https://developers.openai.com/codex/skills/) 下的 `~/.codex/skills/ask-antigravity` |
| Antigravity | `/ask-codex 请检查这个项目的 README。` | [用户技能目录](https://antigravity.google/docs/skills/) 下的 `~/.gemini/config/skills/ask-codex` |
| Codex | `$ask-claude 请复核项目说明。` | `~/.codex/skills/ask-claude` |
| Antigravity | `/ask-claude 请检查设计方案。` | `~/.gemini/config/skills/ask-claude` |
| Claude Code | `/ask-codex 请复核项目说明。` | `~/.claude/skills/ask-codex` |
| Claude Code | `/ask-antigravity 请检查测试。` | `~/.claude/skills/ask-antigravity` |

### 启用 Claude Code

在向导第 1 步选择 Claude Code，也可以在 **设置 → AI 连接** 勾选它的「发起协作」或「接收任务」。若只在 Codex 里请 Claude 复核，保留 Codex 发起方，启用 Claude 接收，保存后在 **技能管理 → Codex** 安装 `ask-claude` 即可。停用助手不会删除技能，仍可在技能管理中卸载当前技能目录里的已停用技能。

![选择助手角色](docs/guide-models.png)

请单独[安装并登录 Claude Code CLI](https://code.claude.com/docs/en/setup)。Windows 使用原生 `claude.exe`。检测使用 `auth status` 和无提问的初始化请求。模型选项来自本机 CLI，未登录或无权限时可能无法调用。检测不支持当前版本时，可跟随默认值或手动输入 ID 或别名。请使用支持 `--safe-mode` 的版本。

委派开发时，在向导第 3 步 **委派权限** 或 **设置 → 协作设置** 中，将全局权限设为「按任务授权」，将 Claude Code 设为「允许修改文件」。在每个发起方安装或更新一次 `ask-claude`。例如在 Codex 中输入 `$ask-claude 请在 README.md 中补充启动命令，只修改这个文件。`

修改文件需要 Claude Code 2.1.314 或更高版本，并支持受限模式所需的参数。复核始终只读。Claude 可以读、新建和编辑项目文件，测试命令由发起方按授权执行。仅用于可信项目。Claude Code 的文件权限对自身文件有例外，运行项目脚本前请检查改动。

![按发起方管理技能](docs/guide-install.png)

### 管理技能

Windows 便携版在安装技能时注册固定入口。以后移动整个便携目录，在新位置打开 **AgentRally.exe** 即可更新程序位置。请始终保留相邻的两个程序文件。

在 **技能管理** 点击「重新扫描」可离线读取已保存的设置、可用 CLI 路径和技能文件。「重新安装」会重新生成所选技能，即使内容已是最新版。「卸载」确认后只删除所选技能，保留手改文件和其他内容。更改技能目录前请先处理旧目录下的技能。若助手缓存旧指令，请重新打开助手。

各助手的技能目录必须独立，不能共用或嵌套。

![技能管理](docs/skills.png)


## 查看记录与隐私

查看历史时只读已有数据库。可以删除因中断而停留在「进行中」的记录。删除不会停止任务，稍后返回的答复也不会恢复该记录。请将配置和数据库放在项目之外，避免将它们作为工作目录交给助手。

![协作记录](docs/preview.png)

桌面端可以关闭，记录由 CLI 写入。0.8 按工作目录、原始对话和协作会话分组。缺少来源的旧会话直接列在项目下。点击左上方的文件夹按钮创建分类，拖动会话或文件夹进行整理，旁边的按钮切换列表视图。拖动侧栏右边缘调整宽度。搜索会自动展开匹配分组，支持按发起方、接收方、模型和任务类型组合筛选。

右上角保留复制对话链接和刷新。右键单击左侧会话，或悬停后点击行内 **···**，均可置顶、移动、复制链接或纯 ID、打开工作目录、导出 Markdown、重命名（F2）和删除（Delete）。删除文件夹保留会话。删除整组对话会删除该文件夹中属于该组的所有本地会话，包含筛选隐藏的记录。两种删除都不操作项目文件或助手的原生聊天记录。

CLI 支持 `--from` 搭配 `--source-session UUID` 和 `--source-title "原始标题"`。来源 ID 和标题仅用于本地分组，缺少标题时显示首次问题。AgentRally 不扫描原生聊天数据库。复制的链接带有助手标识，能否打开由目标客户端决定。

- **设置 → 存储与隐私** 可关闭记录或切换数据库目录。默认 `%LOCALAPPDATA%\AgentRally\v1` 下有 `settings.json` 和 `AgentRally.db`。切换只改变数据库读写位置，旧记录留在原处。关闭记录不清除历史。删除仅影响当前库，也会失去对应的 AgentRally 续聊依据。
- 保存问题、答复或错误、工作目录、目标、指定模型、时间、状态和标识符。导出的文件也是明文。单轮跳过用 `--no-save`，临时开启用 `--save`，同时传入时跳过优先。目标服务仍可能记录请求。Antigravity 的问题会进入进程参数，请勿发送密钥。
- 实际权限由目标工具执行。只使用可信的项目、程序和配置目录。子进程会继承环境。AgentRally 过滤 `CODEX_*`、`OPENAI_*`、`CHATGPT_*`、非目标助手的部分变量和常见发布凭据（如 `GITHUB_TOKEN`、`NPM_TOKEN`）。请在启动前移除其他无关密钥。阻止嵌套调用。
- 分享诊断信息前请遮盖用户名、目录、模型和会话 ID。`doctor` 会显示本机路径，安装后的技能文件包含本机启动器路径。请勿直接公开这些文件、配置备份或整个工作目录。

![外观设置](docs/settings.png)

外观支持跟随系统、浅色、深色、字体和字号。常规设置可调整语言与刷新频率。新配置的任务超时默认 30 分钟，已有配置保留原时限。AI 连接中可为每个助手分别设置模型，单次 `--model ID` 优先，留空使用目标工具默认值。

首页、向导的连接和安装步骤及 **AI 连接** 会运行已配置或自动找到的 CLI，查询版本、登录状态和模型列表。查询可能联网，不发送提问。已登录时成功获取的列表在窗口内缓存 5 分钟。切换账号后请点 **重新检测**。新输入的路径须确认可信后再点 **重新检测**。列表不可用时仍可直接填写模型 ID。首页和安装卡片上的模型选择立即保存，下一次调用生效，无需重装技能。

### 委派权限和二次委派

![设置协作权限](docs/guide-permissions.png)

在 **设置 → 协作设置** 保存即可。各方向使用同一份 `settings.json`。

| 委派权限 | DelegationPermission | 行为 |
|---|---|---|
| 只读复核 | `read-only` | 拒绝写入请求 |
| 按任务授权（默认） | `on-request` | 只有发起方传入 `--write` 才请求修改。技能依据用户的明确要求决定是否传入，不再弹窗核实 |
| 允许工作区修改 | `workspace-write` | 默认允许写入。纯咨询应显式传入 `--read-only` |

例如在 Codex 中输入「$ask-antigravity 请实际修改 README.md 的安装步骤，只改该文件并检查链接」。发起方应明确工作范围，避免同时修改同一批文件。命令行调用时从指定项目启动，使用 `agent-rally-cli ask antigravity --write --task "修改 README.md 的安装步骤并检查链接"`。切换读写权限时需新建会话。

- `NestedDelegation` 默认为 `disabled`。选 `review-once` 后，写入任务可追加 `--review` 或由执行方在回复末尾请求回审。AgentRally 默认使用 `--from` 指定的发起方创建独立只读会话。仅在明确指定第三方时使用 `--review --reviewer claude`。无可用回审方时，显式请求会在写入前被拒绝。回审会传递原任务和开启清单时的部分文件路径，结果交回发起方。回审会额外消耗额度。执行和回审共用超时，不自动重试、返工或回滚。
- 修改时请求 [Codex 的 workspace-write](https://developers.openai.com/codex/noninteractive/) 或 [Antigravity 的 accept-edits 和终端沙箱](https://antigravity.google/docs/sandbox/)。只读时分别请求 read-only 和 plan。Windows 上无法确认系统支持进程安全环境时阻止 Antigravity 修改。CLI 本身的授权、规则与系统环境仍会影响可用操作。指定文件范围属于任务指令，不是逐文件隔离。
- 同一临时目录下的 AgentRally 实例会互斥写入同一 Git 工作树，非 Git 项目按工作目录互斥。外部编辑器不受限制。`ReturnChangeSummary` 默认开启，按文件大小和修改时间对比，跳过 .git 和链接，可能包含外部变化或漏掉元数据未变的修改。JSON 中查看 `changes`、`access`、`review`。失败后先检查工作区。

### AI 交流语言

在 **设置 → 协作设置** 中修改即可，下轮生效，续聊也适用。默认保留代码、命令、路径、标识符和引用的日志原文。

`settings.json` 的 `CommunicationLanguage` 默认是 `ui`（跟随界面）。可选 `auto`（跟随用户提问）、`zh-CN`、`zh-TW`、`en`、`ja`、`ko`，或系统支持的其他语言代码。用 `agent-rally-cli language --json` 查看生效语言和 `PreserveTechnicalText` 设置。单次 `ask` 追加 `--language en` 可临时要求英文回复。技能负责组织提问，桥接程序向目标助手传递回复要求，不自动翻译直接传入的 `--task` 或旧记录。实际输出取决于助手执行指令的情况。

## 命令行与排查

若设置文件损坏，打开 **设置 → 恢复默认**，确认后会在原目录备份损坏文件并恢复默认配置。历史数据库和已安装技能不变。恢复后请检查历史目录和记录开关，默认开启本机明文记录。高版本配置不会被旧程序重置。

在解压目录运行以下 PowerShell 示例。第一条问答会明确保存，最后一条跳过保存。

```powershell
.\agent-rally-cli.exe doctor
$project = (Get-Location).Path
$first = .\agent-rally-cli.exe ask codex --read-only --cwd $project --task "Review README.md" --save --json | ConvertFrom-Json
if ($LASTEXITCODE -eq 0 -and $first.saved) {
    .\agent-rally-cli.exe ask codex --read-only --cwd $project --resume $first.session_id --task "Suggest a shorter opening"
}
.\agent-rally-cli.exe ask antigravity --read-only --task "Check README.md" --no-save
```

- `--task -` 接收 UTF-8 标准输入，适合多行文本。省略 `--cwd` 使用当前目录。`--json` 成功时从标准输出读取 `turn_id`、`session_id`、`answer`、`saved`。提示和错误走标准错误流。续聊须使用相同目录、相同目标、相同发起方和权限及此前成功保存的会话 ID。
- **找不到 CLI** 时在发起方终端运行 `doctor` 并独立验证目标登录。绝对路径变量 `AGENT_RALLY_CODEX`、`AGENT_RALLY_AGY` 和 `AGENT_RALLY_CLAUDE` 优先于设置，其次才是自动查找。仅有 .cmd 包装器时请指定原生 exe。
- **记录为空** 时确认实际调用了 AgentRally、未跳过保存，两个进程使用相同的 `AGENT_RALLY_HOME`（配置根目录，须为绝对路径）及数据库目录。更改环境变量后重启。可用 `AGENT_RALLY_LANG=zh` 或 `en` 覆盖界面语言。

## 从源码构建

Windows、.NET 8 SDK、PowerShell 7。测试使用临时目录和模拟助手。Linux 和 macOS 可单独构建 Cli 项目。

```powershell
dotnet build AgentRally.sln -c Release
dotnet run --project Checks -c Release -- --cli .\Cli\bin\Release\net8.0\agent-rally-cli.exe
dotnet run --project Checks -c Release -- --en
dotnet run --project Smoke -c Release -- .\Cli\bin\Release\net8.0\agent-rally-cli.exe
./publish.ps1
```

打包默认更新 `dist/AgentRally-win-x64`、ZIP 和校验文件。只生成压缩包和校验文件可用 `./publish.ps1 -ZipOnly`。升级后打开新版桌面程序一次，自动刷新已有技能的固定入口。

GitHub Actions 在三个系统运行 CLI 测试，在 Windows 构建和验证便携包。用 `Get-FileHash ./dist/AgentRally-win-x64.zip -Algorithm SHA256` 与同名 .sha256 文件核对。工作流只上传构建产物。

独立项目，未捆绑 AI 服务。项目许可证尚未确定。[第三方声明](notices/README.md) 仅适用于依赖。
