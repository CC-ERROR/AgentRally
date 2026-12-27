<p align="center">
  <img src="docs/logo.png" width="96" alt="AgentRally 图标" />
</p>

<h1 align="center">AgentRally</h1>

<p align="center">
  <strong>通过本机 CLI 连接 Codex、Antigravity 与 Claude Code。</strong><br />
  在现有对话中发起只读复核、按权限委派修改，并在本地桌面端统一管理协作记录。
</p>

<p align="center">
  <img src="https://img.shields.io/badge/version-0.8.4-2563eb" alt="Version 0.8.4" />
  <img src="https://img.shields.io/badge/platform-Windows%20x64%20%7C%20跨平台%20CLI-0ea5e9" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-8.0-512bd4" alt=".NET 8" />
</p>

<p align="center">
  <a href="README.md">English</a> ·
  简体中文 ·
  <a href="https://github.com/CC-ERROR/AgentRally/releases/latest"><strong>下载 Windows x64 便携版</strong></a> ·
  <a href="docs/V0.8.4.md">更新日志</a> ·
  <a href="docs/V0.8.md">会话管理</a>
</p>

<p align="center">
  <img src="docs/preview.png" alt="AgentRally 桌面端协作记录界面" />
</p>

---

## 项目简介

**AgentRally** 用于桥接你本机已安装的 AI 编程助手 —— **Codex**、**Antigravity** 和 **Claude Code**，让它们可以在同一个项目工作区内互相请教、复核代码或按权限委派修改任务。它不捆绑 AI 服务、不经过第三方中转，直接调用本机已登录的 CLI，并将协作过程清晰地记录在本地桌面查看器中。

### 核心特性

- **多助手双向协作** — 任选两位或全选三位助手（最多 6 个协作方向），支持按方向独立选择模型与管理技能文件。
- **分级权限与独立回审** — 支持 `read-only`、`on-request`（默认）和 `workspace-write` 三档委派权限，以及一次独立回审（`review-once`）；Claude Code 默认只读，授权后可新建或编辑项目文件。
- **桌面端向导与技能管理** — 提供首次引导向导、CLI 与模型自动检测、技能一键安装 / 重装 / 卸载，以及系统托盘驻留。
- **本地记录与隐私优先** — 本地 SQLite 存储，按工作目录与原始对话自动分组，支持导出 Markdown、环境变量脱敏过滤以及单轮 `--no-save` 跳过记录。
- **跨平台命令行** — Windows x64 提供含 .NET 运行时的免安装便携包；Linux 与 macOS 可单独构建 CLI 使用。

---

## 快速开始

### 1. 解压并启动

1. 将 Windows x64 便携包 [**AgentRally-win-x64.zip**](https://github.com/CC-ERROR/AgentRally/releases/latest/download/AgentRally-win-x64.zip) 完整解压到准备长期使用的目录。
2. 双击运行 **AgentRally.exe**，保留同目录下的 **agent-rally-cli.exe**。包内已含 .NET 运行时，无需配置系统 `PATH`。

### 2. 完成向导并安装技能

首次启动按 4 步向导选择助手、检测本机 CLI 与模型、确认委派权限并安装技能。配置完成后，可在首页直接切换模型或管理各个协作方向：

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

---

## 功能配置与使用说明

### 首次设置向导与系统托盘

![首次启动设置向导](docs/guide.png)

1. **选择助手** — 任选两位或全选（新用户默认全选三位，升级保留原有选择）。同时可设置 AI 交流语言和是否开启本机明文记录（默认跟随界面语言并开启记录）。
2. **连接与模型** — 仅显示已选助手，默认双向协作；单向使用时选定发起方和接收方即可。Codex 请教 Antigravity 需登录 `agy.exe`，反向需登录 `codex.exe`。可指定模型或跟随工具默认值。
3. **委派权限** — 选择允许的操作范围和回审方式，点击 **保存并继续**。
4. **安装与试用** — 切换发起方逐个安装或批量安装待处理技能。点击 **完成** 不会自动安装。

双向使用时，选两位助手可安装 2 个技能，选三位可安装 6 个。取消选择会保留已有技能文件、路径、模型和权限设置。点击 **完成** 或 **跳过向导** 后当前版本不再自动弹出；**稍后提醒**、按 `Esc` 或关闭窗口会保持待完成状态且不撤销已保存设置。随时可从 **技能管理 → 重新打开设置向导** 再次进入。

> **任务栏与系统托盘** — 首次安装时，最小化会保留任务栏图标，点击 **×** 会将窗口隐藏到系统托盘。单击托盘图标或再次启动同一份程序可恢复窗口，右键单击托盘图标并选择 **退出** 可彻底关闭程序。
>
> 升级会保留已有设置。如果最小化后任务栏图标消失，请在 **设置 → 常规** 中关闭 **最小化到系统托盘**。你可以单独设置 **关闭窗口时最小化到托盘**。

### 启用 Claude Code

在向导第 1 步勾选 Claude Code，或在 **设置 → AI 连接** 勾选其「发起协作」或「接收任务」。例如仅在 Codex 中请 Claude 复核时，保留 Codex 发起方、启用 Claude 接收，保存后在 **技能管理 → Codex** 安装 `ask-claude` 即可。停用助手不会删除已有技能，仍可在技能管理中卸载。

![选择助手角色](docs/guide-models.png)

- 请单独[安装并登录 Claude Code CLI](https://code.claude.com/docs/en/setup)（Windows 请使用原生 `claude.exe`，并确保版本支持 `--safe-mode`）。
- 检测使用 `auth status` 与无提问的初始化请求；模型列表来自本机 CLI，检测不可用时可跟随默认值或手动输入模型 ID / 别名。
- 委派开发时，在向导第 3 步 **委派权限** 或 **设置 → 协作设置** 将全局权限设为「按任务授权」，将 Claude Code 设为「允许修改文件」，并在每个发起方安装或更新一次 `ask-claude`。例如在 Codex 中输入：`$ask-claude 请在 README.md 中补充启动命令，只修改这个文件。`
- 修改文件需要 Claude Code 2.1.314 或更高版本并支持受限参数。复核始终只读；Claude 可读取、新建和编辑项目文件，测试命令由发起方按授权执行。仅用于可信项目，运行项目脚本前请先检查改动。

![按发起方管理技能](docs/guide-install.png)

### 委派权限与独立回审

![设置协作权限](docs/guide-permissions.png)

在 **设置 → 协作设置** 保存后，各方向统一通过 `settings.json` 生效。

| 委派权限 | `DelegationPermission` | 行为 |
|---|---|---|
| 只读复核 | `read-only` | 拒绝所有写入请求 |
| 按任务授权（默认） | `on-request` | 仅当发起方传入 `--write` 时请求修改；技能依据用户明确指令决定，不再弹窗二次确认 |
| 允许工作区修改 | `workspace-write` | 默认允许写入；纯咨询需显式传入 `--read-only` |

命令行调用示例（在项目目录下执行；切换读写权限时请新建会话）：

```powershell
agent-rally-cli ask antigravity --write --task "修改 README.md 的安装步骤并检查链接"
```

- **独立回审（`NestedDelegation`）** — 默认为 `disabled`。开启 `review-once` 后，写入任务可追加 `--review` 或由执行方在回复末尾请求回审。默认使用 `--from` 指定的发起方发起一次独立只读会话（仅在明确指定第三方时使用 `--review --reviewer claude`）。无可用回审方时，显式请求会在写入前被拒绝。回审会消耗额外额度，与执行共用超时，不自动重试、返工或回滚。
- **工具沙箱** — 修改时分别请求 [Codex 的 workspace-write](https://developers.openai.com/codex/noninteractive/) 或 [Antigravity 的 accept-edits 与终端沙箱](https://antigravity.google/docs/sandbox/)；只读时分别请求 `read-only` 与 `plan`。Windows 上无法确认进程安全环境支持时会阻止 Antigravity 修改。提示词中的文件范围属于任务约束而非逐文件隔离。
- **并发与变更摘要** — 共享临时目录的 AgentRally 实例会对同一 Git 工作树或非 Git 目录做写入互斥（不限制外部编辑器）。`ReturnChangeSummary` 默认开启，按文件大小与修改时间对比（跳过 `.git` 与符号链接）；可在 JSON 输出中查看 `changes`、`access`、`review`，失败后请先检查工作区。

### 管理技能

![技能管理](docs/skills.png)

- **固定入口** — Windows 便携版在首次安装技能时会注册固定启动入口；移动整个便携目录后，在新位置打开一次 **AgentRally.exe** 即可自动更新位置。请始终保留相邻的两个可执行文件。
- **扫描 / 重装 / 卸载** — **重新扫描** 会离线读取已保存设置、CLI 路径与技能文件；**重新安装** 会重新生成所选技能；**卸载** 确认后仅移除该技能，保留手改文件和其他内容。
- **独立目录** — 各助手技能目录必须独立，不能共用或嵌套。更改目录前请先卸载旧目录技能；若助手缓存旧指令，请重启该助手。

### 外观、模型与 AI 交流语言

![外观设置](docs/settings.png)

- **外观与常规** — 支持跟随系统 / 浅色 / 深色主题、字体字号、界面语言和刷新频率；新配置默认任务超时为 30 分钟。
- **模型检测** — 首页、向导与 **AI 连接** 会运行 CLI 查询版本、登录状态与模型列表（可能联网但不发送提问，登录结果缓存 5 分钟）。切换账号或确认新路径可信后点击 **重新检测**。首页和安装卡片上的模型选择立即保存，下次调用即生效，无需重装技能；单次 `--model ID` 优先级最高。
- **保存设置** — 点击 **保存** 后，页面会短暂显示「已保存」。你可以在原位置继续编辑，或点击 **取消** 放弃上次保存后的修改并返回对话。
- **AI 交流语言** — `settings.json` 的 `CommunicationLanguage` 默认为 `ui`（跟随界面），可选 `auto`（跟随用户提问）、`zh-CN`、`zh-TW`、`en`、`ja`、`ko` 或其他受支持语言代码，默认保留代码、命令、路径、标识符和引用日志原文（`PreserveTechnicalText`）。可用 `agent-rally-cli language --json` 查看生效配置，或单次追加 `--language en` 临时指定；直接传入的 `--task` 与已有历史不会自动翻译。
- 使用 `ask --json` 时，成功结果写入标准输出，包含 `turn_id`、`session_id`、`answer` 和 `saved`。提示及错误写入标准错误流。任务失败时，先查看 `error`，再根据可选的 `error_code` 排查登录状态（`auth`）、额度或限流（`quota`）、模型（`model`）或权限（`denied`）。
---

## 协作记录与隐私安全

### 桌面端会话管理

- 桌面端关闭时，记录仍由 CLI 自动写入；打开查看器时仅读取已有数据库，不会空建文件。
- 按工作目录、原始对话和协作会话分层展示（缺少来源的旧会话直接列在项目下）。支持创建文件夹、拖拽整理、调整侧栏宽度、切换列表视图，以及按发起方 / 接收方 / 模型 / 任务类型组合筛选和搜索。
- 右键左侧条目或悬停点击 **···** 可置顶、移动、复制链接或纯 ID、打开工作目录、导出 Markdown、重命名（`F2`）或删除（`Delete`）。删除文件夹保留会话；删除整组对话会删除该组下的全部本地记录（含筛选隐藏项）；删除卡在「进行中」的记录不会中止运行中的任务，也不会因晚到回复而复活。以上操作均不影响项目文件及助手原生聊天记录。
- CLI 支持 `--from` 搭配 `--source-session UUID` 与 `--source-title "原始标题"` 用于本地分组；AgentRally 不会扫描助手的原生聊天数据库。

### 清空历史与卸载

在 **设置 → 存储与隐私** 中选择 **清空…**，确认路径后清空当前数据库中的对话、别名、置顶和分类，包括筛选隐藏的对话。空数据库、其他历史目录、导出的 Markdown 和助手原生记录会保留。

1. 等待协作结束，退出其他便携版。需要留存的记录请先导出。
2. 选择 **卸载与清理 → 选择清理项**。默认移除已配置的技能目录内由 AgentRally 管理的技能（含停用项）、固定入口和注册信息。手改文件和冲突路径会跳过。
3. 设置和历史默认保留。按需勾选删除设置或清空当前历史，选择 **清理并退出** 并确认。退出后手动删除便携包文件，保留自己放入的文件。
4. 如果程序无法启动，先从托盘退出并确认没有任务。在各助手技能目录中仅移除确认由本程序生成且未手改的 `ask-*/SKILL.md`。在配置根目录（默认 `%LOCALAPPDATA%\AgentRally\v1`，可由 `AGENT_RALLY_HOME` 指定）核对 `installation.json` 指向的 CLI，确认其他副本不再需要后移除该文件和 `bin\agent-rally.exe`。保留共享目录。更换过路径的用户还需检查原目录。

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

需要 Windows、**.NET 8 SDK** 和 **PowerShell 7**（测试使用临时目录与模拟助手）；Linux 与 macOS 可单独构建 `Cli` 项目。

```powershell
dotnet build AgentRally.sln -c Release
dotnet run --project Checks -c Release -- --cli .\Cli\bin\Release\net8.0\agent-rally-cli.exe
dotnet run --project Checks -c Release -- --en
dotnet run --project Smoke -c Release -- .\Cli\bin\Release\net8.0\agent-rally-cli.exe
./publish.ps1
```

- `./publish.ps1` 默认更新 `dist/AgentRally-win-x64`、ZIP 压缩包与 `.sha256` 校验文件（仅生成压缩包可用 `./publish.ps1 -ZipOnly`）。
- GitHub Actions 在 Windows / macOS / Linux 三端运行 CLI 测试，并在 Windows 上构建与校验便携包；可通过 `Get-FileHash ./dist/AgentRally-win-x64.zip -Algorithm SHA256` 核对校验值。

---

## 声明

独立项目，未捆绑任何 AI 服务。项目采用 [GNU AGPL v3](LICENSE)，[第三方声明](notices/README.md) 仅适用于所使用依赖。
