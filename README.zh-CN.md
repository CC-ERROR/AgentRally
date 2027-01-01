<p align="center">
  <img src="docs/logo.png" width="96" alt="AgentRally 图标" />
</p>

<h1 align="center">AgentRally</h1>

<p align="center">
  <strong>通过本机 CLI 连接 Codex、Antigravity 与 Claude Code。</strong><br />
  在现有对话中发起只读复核、按权限委派修改，并在本地桌面端统一管理协作记录。
</p>

<p align="center">
  <img src="https://img.shields.io/badge/version-0.9.1-2563eb" alt="Version 0.9.1" />
  <img src="https://img.shields.io/badge/platform-Windows%20x64%20%7C%20Avalonia-0ea5e9" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-8.0-512bd4" alt=".NET 8" />
</p>

<p align="center">
  <a href="README.md">English</a> ·
  简体中文 ·
  <a href="https://github.com/CC-ERROR/AgentRally/releases/latest"><strong>下载 Windows x64 便携版</strong></a> ·
  <a href="CHANGELOG.md">更新日志</a> ·
  <a href="docs/V0.9.1.md">v0.9.1 说明</a> ·
  <a href="docs/V0.8.md">会话管理</a>
</p>

<p align="center">
  <img src="docs/preview.png" alt="AgentRally 桌面端协作记录界面" />
</p>

---

## 项目简介

**AgentRally** 用于桥接你本机已安装的 AI 编程助手 —— **Codex**、**Antigravity** 和 **Claude Code**，让它们可以在同一个项目工作区内互相请教、复核代码或按权限委派修改任务。它不捆绑 AI 服务、不经过第三方中转，直接调用本机已登录的 CLI，并将协作过程清晰地记录在本地桌面查看器中。

### 核心特性

- **多助手双向协作** — 默认三位助手支持 6 个协作方向，启用 OpenCode 2.6.7 后可达 12 个方向，支持按接收方选择模型、按协作方向管理技能文件。
- **分级权限与独立回审** — 支持 `read-only`（默认）、`workspace-write` 和 `full-access` 三档委派权限（对话直接按所选权限执行），以及一次独立回审（`review-once`）；Claude Code 默认只读，授权后可新建或编辑项目文件。
- **桌面端向导与技能管理** — 提供首次引导向导、CLI 与模型自动检测、技能一键安装 / 重装 / 卸载，以及系统托盘驻留。
- **本地记录与隐私优先** — 本地 SQLite 存储，按工作目录与原始对话自动分组，支持导出 Markdown、环境变量脱敏过滤以及单轮 `--no-save` 跳过记录。
- **桌面端与命令行** — Windows x64 便携包自带 .NET 运行时。macOS ARM64 和 Linux x64 提供同一套 Avalonia 桌面端的预览构建，详见[平台说明](docs/V0.9.1.md)。

---

## 快速开始

### 1. 解压并启动

1. 将 Windows x64 便携包 [**AgentRally-win-x64.zip**](https://github.com/CC-ERROR/AgentRally/releases/latest/download/AgentRally-win-x64.zip) 完整解压到准备长期使用的目录。
2. 双击运行 **AgentRally.exe**，保留同目录下的 **agent-rally-cli.exe**。包内已含 .NET 运行时，无需配置系统 `PATH`。

### 2. 完成向导并安装技能

首次启动按 3 步向导选择助手、检测本机 CLI 并确认默认权限、安装技能。配置完成后，可在首页直接切换模型、思考强度或管理各个协作方向：

![首页的技能卡片与模型选择](docs/setup.png)

### 3. 在助手中直接调用

打开对应发起方的新会话，输入已安装的技能指令即可（如未识别新安装的技能，请重启发起方；实际调用可能消耗对应服务额度）：

| 在哪里输入 | 示例 | 默认安装目录 |
|---|---|---|
| Codex | `$ask-antigravity 请复核这个项目的 README。` | [用户技能目录](https://developers.openai.com/codex/skills/) 下的 `~/.codex/skills/ask-antigravity` |
| Antigravity | `/ask-codex 请检查这个项目的 README。` | [用户技能目录](https://antigravity.google/docs/skills/) 下的 `~/.gemini/config/skills/ask-codex` |
| Codex | `$ask-claude 请复核项目说明。` | `~/.codex/skills/ask-claude` |
| Antigravity | `/ask-claude 请检查设计方案。` | `~/.gemini/config/skills/ask-claude` |
| Claude Code | `/ask-codex 请复核项目说明。` | `~/.claude/skills/ask-codex` |
| Claude Code | `/ask-antigravity 请检查测试。` | `~/.claude/skills/ask-antigravity` |

### OpenCode 2.6.7（按需启用）

OpenCode 默认关闭。在 **设置 → AI 连接** 勾选「发起协作」「接收任务」或同时勾选两项，保存后在 **技能管理** 安装相应技能。打开对应发起方的新会话即可使用。

| 发起方 | 示例 |
|---|---|
| Codex | `$ask-opencode 请复核项目说明。` |
| Antigravity 或 Claude Code | `/ask-opencode 请复核项目说明。` |
| OpenCode | `使用技能 opencode-ask-codex 请复核项目说明。` |
| OpenCode | `使用技能 opencode-ask-antigravity 请检查测试。` |
| OpenCode | `使用技能 opencode-ask-claude 请复核设计方案。` |

在 **AI 连接** 或首页技能卡片中打开模型选择器，可按供应商筛选、搜索完整 ID、手动输入 `provider/model` 或 `provider/model#variant`，也可恢复 OpenCode 默认模型。连接页的修改需保存，首页技能卡片的修改即时保存。同一接收方共用模型设置。模型列表和已配置凭据的供应商数分别显示，实际调用时才会验证可用性。

OpenCode 仅接收只读任务。它发起的任务遵循接收方的权限设置。OpenCode 也会扫描 Claude 的技能目录，请使用 `~/.config/opencode/skills` 下的专用技能 `opencode-ask-*`。CLI 会在可用时自动读取 `OPENCODE_SESSION_ID` 用于分组和续聊。详见[协议与验证记录](docs/opencode-cli-probe.md)。

OpenCode 作为接收方时，`--no-save` 跳过本轮本地记录。续聊时 OpenCode 仍可能保存本轮内容。若要单独提问并在结束后尝试删除临时会话，请同时使用 `--new-session --no-save`。删除协作历史时，AgentRally 会请求 OpenCode 删除对应的接收方会话及其子会话，保留发起方原对话。

---

## 功能配置与使用说明

### 首次设置向导与系统托盘

![首次启动设置向导](docs/guide.png)

1. **选择助手** — 至少选择两位（新用户默认选中原有三位，升级保留原有选择），并可设置是否自动记录本机明文历史（默认开启）。更多角色和语言选项可在设置中随时调整。
2. **环境与权限** — 自动检测所选助手的本机 CLI 状态（缺失 CLI 时可一键切为「仅作发起方」，Antigravity 支持透明确认的一键安装 CLI），并设置全局默认委派权限，点击 **保存并继续**。
3. **安装与试用** — 切换发起方逐个安装或批量安装待处理技能，并可直接在卡片上切换模型与思考强度。点击 **完成** 不会自动安装。

双向使用时，选两位助手可安装 2 个技能，选三位可安装 6 个，选四位可安装 12 个。取消选择会保留已有技能文件、路径、模型和权限设置。点击 **完成** 或 **跳过向导** 后当前版本不再自动弹出；**稍后提醒**、按 `Esc` 或关闭窗口会保持待完成状态且不撤销已保存设置。随时可从 **技能管理 → 重新打开设置向导** 再次进入。

> **任务栏与系统托盘** — 首次安装时，最小化会保留任务栏图标，点击 **×** 会将窗口隐藏到系统托盘。单击托盘图标或再次启动同一份程序可恢复窗口，右键单击托盘图标并选择 **退出** 可彻底关闭程序。
>
> 升级会保留已有设置。如果最小化后任务栏图标消失，请在 **设置 → 常规** 中关闭 **最小化到系统托盘**。你可以单独设置 **关闭窗口时最小化到托盘**。

### 启用 Claude Code

在向导第 1 步勾选 Claude Code，或在 **设置 → AI 连接** 勾选其「发起协作」或「接收任务」。例如仅在 Codex 中请 Claude 复核时，保留 Codex 发起方、启用 Claude 接收，保存后在 **技能管理 → Codex** 安装 `ask-claude` 即可。停用助手不会删除已有技能，仍可在技能管理中卸载。

![选择助手角色](docs/guide-models.png)

- 请先[安装 Claude Code CLI](https://code.claude.com/docs/en/setup)（Windows 请使用支持 `--safe-mode` 的原生 `claude.exe`）。使用账号时，在 CLI 中登录即可。
- 使用第三方 API 时，文件编辑模式支持用户级 `~/.claude/settings.json`（或 `CLAUDE_CONFIG_DIR` 下的同名文件）中 `env` 里的 `ANTHROPIC_BASE_URL` 和配套的 `ANTHROPIC_AUTH_TOKEN` 或 `ANTHROPIC_API_KEY`。地址需使用 HTTPS 或本机回环 HTTP。若进程已指定上述任一变量或 `CLAUDE_CODE_OAUTH_TOKEN`，请在进程环境里配齐连接信息。AgentRally 仅将选定的连接和模型配置传给 Claude 子进程，不从项目配置读取凭据。
- 检测使用 `auth status` 与无提问的初始化请求；模型列表来自本机 CLI，检测不可用时可跟随默认值或手动输入模型 ID / 别名。
- 委派开发时，在向导第 2 步 **环境与权限** 或 **设置 → 协作设置** 将全局权限设为「项目内读写」，将 Claude Code 设为「跟随全局」（默认仅编辑文件），并在每个发起方安装或更新一次 `ask-claude`。例如在 Codex 中输入：`$ask-claude 请在 README.md 中补充启动命令，只修改这个文件。`
- 修改文件需要 Claude Code 2.1.314 或更高版本并支持受限参数。复核始终只读。未启用沙箱命令时，由发起方按授权执行测试。仅用于可信项目，运行项目脚本前请先检查改动。
- **可选的 PowerShell 沙箱** — 在「协作设置」勾选「允许 Claude Code 在 Windows 沙箱内运行 PowerShell」，保存后在「技能管理」更新已有的 `ask-claude`，再开始新会话。仅适用于支持 [Windows 11 实验性沙箱接口](https://learn.microsoft.com/windows/win32/secauthz/createprocessinsandbox) 的 64 位系统，无需 WSL 或 Docker。只对可写任务提供 `mcp__agentrally__shell`（`writeMode: sandbox-shell`）。内置终端仍关闭，命令模式用 `--restricted` 和 `--strict-mcp-config` 加载专用工具，不使用会屏蔽该工具的 `--safe-mode`。
- 命令及其子进程在 AppContainer 中运行，仅为本地项目目录额外授予读写权限，不授予网络能力。系统工具和系统允许的其他资源仍可能可读。每条命令限时 120 秒，最多返回 32 KiB 输出。依赖下载、用户缓存和目录链接可能不可用。缺少沙箱时只保留文件工具，启动失败时不会改用普通终端。可用 `dotnet run --project Checks -c Release -- --sandbox-test` 测试。

![按发起方管理技能](docs/guide-install.png)

### 委派权限与独立回审

![设置协作权限](docs/guide-permissions.png)

在 **设置 → 协作设置** 保存后，各方向统一通过 `settings.json` 生效。

| 委派权限 | `DelegationPermission` | 行为 |
|---|---|---|
| 仅只读（默认） | `read-only` | 只能查看当前项目并提出建议，不能修改文件或运行命令 |
| 项目内读写 | `workspace-write` | 对话直接允许在当前项目内读写文件并在沙箱内运行命令，不触及项目外 |
| 完全访问 | `full-access` | 对话直接允许读写项目内外的文件、运行命令并访问网络 |

**高风险**　在「协作设置」选择「完全访问」并保存时，确认框会列出受影响的助手。设置对所有项目持续生效，可将单个助手限制为「仅只读」或「限于项目内读写」。切换后请新建会话，并在「技能管理」更新旧技能。只读请求、无项目对话和回审不会获得完全访问权限。

完全访问模式使用 Codex 的 `danger-full-access`、Antigravity 的 `always-proceed`（关闭终端沙箱）或 Claude Code 的 [`bypassPermissions`](https://code.claude.com/docs/en/permission-modes)（原生命令，不经过 AgentRally 沙箱）。系统、组织和工具策略仍可限制操作。变更清单和写入互斥只覆盖项目范围，无法追踪或回滚所有外部改动。

命令行调用示例（在项目目录下执行；切换读写权限时请新建会话）：

```powershell
agent-rally-cli ask antigravity --write --task "修改 README.md 的安装步骤并检查链接"
```

- **无响应超时与停止** — 在「协作设置」可选 3、5、10、20 或 30 分钟，默认 5 分钟。任务没有总时长上限。执行和回审分别计时，收到助手回复、推理或工具进度后重新计时。普通日志和心跳不续时。长时间不报告进度的工具可能触发超时。可在已记录的进行中对话点击「停止任务」，或在启动任务的终端按 Ctrl+C。未记录的任务只能从终端停止。停止不会撤销文件修改。可解析的部分回复会标记为未完成。JSON 中的 `status` 区分 `completed`、`cancelled`、`timeout` 和 `network`，其他失败保留具体错误码。
- **独立回审（`NestedDelegation`）** — 默认为 `disabled`。开启 `review-once` 后，写入任务可追加 `--review` 或由执行方在回复末尾请求回审。默认使用 `--from` 指定的发起方发起一次独立只读会话（仅在明确指定第三方时使用 `--review --reviewer claude`）。无可用回审方时，显式请求会在写入前被拒绝。回审会消耗额外额度，单独计算无响应时间，不自动重试、返工或回滚。
- **工具沙箱** — 工作区修改时分别请求 [Codex 的 workspace-write](https://developers.openai.com/codex/noninteractive/) 或 [Antigravity 的 accept-edits 与终端沙箱](https://antigravity.google/docs/sandbox/)；只读时分别请求 `read-only` 与 `plan`。Windows 上无法确认进程安全环境支持时会阻止 Antigravity 的沙箱写入。提示词中的文件范围属于任务约束而非逐文件隔离。
- **工作区范围** — 各 CLI 的沙箱可能允许读取工作区外的文件，或写入额外目录。例如，本机 Codex 的 `workspace-write` 允许写入系统临时目录。工作区变更清单只涵盖项目目录。
- **Antigravity 命令审批** — 工作区修改任务通过会话级 `--settings` 设置 [`toolPermission` 为 `proceed-in-sandbox`](https://antigravity.google/docs/cli/reference/)，自动运行沙箱内获准的命令。只读任务和回审不传此设置。需要额外审批的命令仍可能被拒绝。
- **并发与变更摘要** — 共享临时目录的 AgentRally 实例会对同一 Git 工作树或非 Git 目录做写入互斥（不限制外部编辑器）。`ReturnChangeSummary` 默认开启，按文件大小与修改时间对比（跳过 `.git` 与符号链接）；可在 JSON 输出中查看 `changes`、`access`、`review`，失败后请先检查工作区。

### 管理技能

![技能管理](docs/skills.png)

- **固定入口** — Windows 便携版在首次安装技能时会注册固定启动入口；移动整个便携目录后，在新位置打开一次 **AgentRally.exe** 即可自动更新位置。请始终保留相邻的两个可执行文件。
- **扫描 / 重装 / 卸载** — **重新扫描** 会离线读取已保存设置、CLI 路径与技能文件；**重新安装** 会重新生成所选技能；**卸载** 确认后仅移除该技能，保留手改文件和其他内容。
- **独立目录** — 各助手技能目录必须独立，不能共用或嵌套。更改目录前请先卸载旧目录技能；若助手缓存旧指令，请重启该助手。

### 外观、模型与 AI 交流语言

![外观设置](docs/settings.png)

- **外观与常规** — 支持跟随系统 / 浅色 / 深色主题、字体字号、界面语言和刷新频率。
- **模型与思考强度** — 首页、向导与 **AI 连接** 会运行 CLI 查询版本、登录状态与模型列表（可能联网但不发送提问，登录结果缓存 5 分钟）。切换账号或确认新路径可信后点击 **重新检测**。首页和安装卡片上的模型与思考强度选择立即保存，下次调用即生效，无需重装技能；单次 `--model ID` 与 `--effort LEVEL` 优先级最高。
- **保存设置** — 点击 **保存** 后，页面会短暂显示「已保存」。你可以在原位置继续编辑，或点击 **取消** 放弃上次保存后的修改并返回对话。
- **AI 交流语言** — `settings.json` 的 `CommunicationLanguage` 默认为 `ui`（跟随界面），可选 `auto`（跟随用户提问）、`zh-CN`、`zh-TW`、`en`、`ja`、`ko` 或其他受支持语言代码，默认保留代码、命令、路径、标识符和引用日志原文（`PreserveTechnicalText`）。可用 `agent-rally-cli language --json` 查看生效配置，或单次追加 `--language en` 临时指定；直接传入的 `--task` 与已有历史不会自动翻译。
- 使用 `ask --json` 时，成功结果写入标准输出，包含 `turn_id`、`session_id`、`answer` 和 `saved`。提示及错误写入标准错误流。任务失败时，先查看 `error`，再根据可选的 `error_code` 排查登录状态（`auth`）、额度或限流（`quota`）、模型（`model`）或权限（`denied`）。
---

## 协作记录与隐私安全

### 桌面端会话管理

- 桌面端关闭时，记录仍由 CLI 自动写入；打开查看器时仅读取已有数据库，不会空建文件。
- 侧栏以「文件夹 → 会话」两层结构展示（按工作目录自动归类，原始对话来源收至右侧标题与提示），多轮会话直接显示轮数与非完成状态。支持创建文件夹、拖拽整理、调整侧栏宽度、切换列表视图，以及按发起方 / 接收方 / 模型 / 权限类型（5 档 `Access`）组合筛选和搜索。
- 右键左侧条目或悬停点击 **···** 可置顶、移动、复制链接或纯 ID、打开工作目录、导出 Markdown、重命名（`F2`）或删除（`Delete`）。删除文件夹保留会话；删除对话或整组对话会删除该范围内的全部本地记录（含筛选隐藏项），并同步清理被调用 AI 的对应原生会话资料（Codex 调用 `codex delete --force`，Antigravity 调用 `agy conversations clean --yes` 并清理 `~/.gemini/antigravity-cli/brain/<uuid>`，Claude Code 按精确 UUID 清理 `~/.claude` 下对应会话文件，OpenCode 调用 `opencode session delete --standalone <id>`）；删除卡在「进行中」的记录不会中止运行中的任务，也不会因晚到回复而复活。以上操作均不影响发起方原对话、项目文件及已导出的 Markdown。
- CLI 支持 `--from` 搭配 `--source-session ID` 与 `--source-title "原始标题"` 用于本地分组；AgentRally 不会扫描助手的原生聊天数据库。

### 清空历史与卸载

在 **设置 → 存储与隐私** 中选择 **清空…**，确认路径后清空当前数据库中的对话、别名、置顶和分类（包括筛选隐藏的对话），并同步清理这些记录对应的被调用方原生会话。空数据库、其他历史目录、导出的 Markdown 和发起方原对话会保留。

1. 等待协作结束，退出其他便携版。需要留存的记录请先导出。
2. 选择 **卸载与清理 → 选择清理项**。默认移除已配置的技能目录内由 AgentRally 管理的技能（含停用项）、固定入口和注册信息。手改文件和冲突路径会跳过。
3. 设置和历史默认保留。按需勾选删除设置或清空当前历史，选择 **清理并退出** 并确认。退出后手动删除便携包文件，保留自己放入的文件。
4. 如果程序无法启动，先从托盘退出并确认没有任务。在各助手技能目录中仅移除确认由本程序生成且未手改的 `ask-*/SKILL.md` 和 `opencode-ask-*/SKILL.md`。在配置根目录（默认 `%LOCALAPPDATA%\AgentRally\v1`，可由 `AGENT_RALLY_HOME` 指定）核对 `installation.json` 指向的 CLI，确认其他副本不再需要后移除该文件和 `bin\agent-rally.exe`。保留共享目录。更换过路径的用户还需检查原目录。

**设置 → 关于** 提供 GitHub、许可证和最新发布页入口。检查更新只打开浏览器。

### 存储位置与隐私说明

- **默认路径** — `settings.json` 与 `AgentRally.db` 默认位于 `%LOCALAPPDATA%\AgentRally\v1`。请勿将配置与数据库放入交给助手访问的项目目录中。
- **记录控制** — 可在 **设置 → 存储与隐私** 中关闭记录或切换数据库目录（旧记录保留在原处）。命令行可用 `--no-save` 单轮跳过，或 `--save` 临时开启（同时传入时跳过优先）。
- **明文提示** — 本地记录与导出的 Markdown 均为明文，包含问题、答复/错误、工作目录、目标、模型、时间、状态和 ID。目标服务方也可能保留自身日志，且 Antigravity 的提问会进入进程参数，**请勿在提问中包含密钥**。
- **环境变量过滤** — 子进程继承当前环境，AgentRally 会自动过滤 `CODEX_*`、`OPENAI_*`、`CHATGPT_*`、非目标助手的部分变量以及 `GITHUB_TOKEN`、`NPM_TOKEN` 等常见发布凭据，启动前仍建议移除其他无关密钥。默认阻止嵌套调用。
- **诊断脱敏** — 分享诊断信息前请遮盖用户名、本机路径、模型与会话 ID；`doctor` 输出及已安装技能文件包含本机路径，请勿直接公开。

---

## 命令行与常见问题

在解压目录运行以下 PowerShell 示例（第一条显式保存记录，最后一条跳过保存）：

```powershell
.\agent-rally-cli.exe doctor
$project = (Get-Location).Path
$first = .\agent-rally-cli.exe ask codex --read-only --cwd $project --task "Review README.md" --save --json | ConvertFrom-Json
if ($LASTEXITCODE -eq 0 -and $first.saved) {
    .\agent-rally-cli.exe ask codex --read-only --cwd $project --resume $first.session_id --task "Suggest a shorter opening"
}
.\agent-rally-cli.exe ask antigravity --read-only --task "Check README.md" --no-save
```

- `--task -` 支持从 UTF-8 标准输入读取多行提示词；省略 `--cwd` 默认使用当前目录。
- 传入 `--json` 时，成功结果从标准输出读取 `turn_id`、`session_id`、`answer`、`saved`，提示与错误输出到标准错误流。
- `--resume` 续聊要求使用已保存的会话 ID，且工作目录、发起方、目标助手与权限保持一致。

### 常见排查

- **找不到 CLI** — 在发起方终端运行 `doctor` 并单独验证目标工具登录状态。环境变量 `AGENT_RALLY_CODEX`、`AGENT_RALLY_AGY`、`AGENT_RALLY_CLAUDE`（绝对路径）优先级高于界面设置，其次为自动检测；仅有 `.cmd` 包装器时请指定原生 `.exe`。
- **查看器记录为空** — 确认调用经过 AgentRally、未跳过保存，且 CLI 与桌面端使用相同的 `AGENT_RALLY_HOME`（配置根目录绝对路径）与数据库目录。修改环境变量后请重启。可用 `AGENT_RALLY_LANG=zh` 或 `en` 覆盖界面语言。
- **配置文件损坏** — 打开 **设置 → 恢复默认** 确认即可，程序会在原目录备份损坏文件并恢复默认设置，历史数据库与已安装技能不受影响（高版本配置不会被旧程序重置）。

---

## 从源码构建

AgentRally 使用 **.NET 8 SDK** 与 Avalonia。以下命令适用于 **PowerShell 7**。自动测试使用临时目录与模拟助手，最后一条命令启动本机桌面程序。

```powershell
dotnet build AgentRally.sln -c Release
$cli = if ($IsWindows) { "./Cli/bin/Release/net8.0/agent-rally-cli.exe" } else { "./Cli/bin/Release/net8.0/agent-rally-cli" }
dotnet run --project Checks -c Release -- --cli $cli
dotnet run --project Checks -c Release -- --en
dotnet run --project Smoke -c Release -- $cli
dotnet run --project Desktop -c Release
```

- `./publish.ps1 -Rid win-x64` 生成便携目录、ZIP 和 SHA-256 校验文件。可用 `-ZipOnly` 跳过便携目录。脚本也接受 `win-arm64`、`osx-arm64`、`osx-x64`、`linux-x64` 和 `linux-arm64`。
- GitHub Actions 配置了 Windows x64、macOS ARM64、Linux x64 的编译、无界面测试、打包和解压后 CLI 验证。macOS 与 Linux 桌面仍待实机验收。
- Linux 解压后可直接运行 `./AgentRally`。可选运行 `sh install-desktop.sh` 注册当前用户的应用菜单入口，移动目录后重新运行。未通过 `gdbus` 检测到托盘服务时，窗口保留在任务栏。
- 开发新适配器请参考[助手扩展指南](docs/agent-adapters.md)。

---

## 声明

独立项目，未捆绑任何 AI 服务。项目采用 [GNU AGPL v3](LICENSE)，[第三方声明](notices/README.md) 仅适用于所使用依赖。
