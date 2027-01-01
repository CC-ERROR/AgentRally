# OpenCode CLI 协议探测

本轮在 Windows x64 用 OpenCode Desktop 自带的 CLI 2.6.7 实测。使用临时 HOME、XDG 目录、工作区与回环地址上的模拟 OpenAI 兼容服务。CLI、权限判断、文件工具、会话数据库均为真实实现。没有使用用户模型凭据。以上是隔离探测的范围。第六阶段另行使用真实云端模型，结果见文末。其他系统、版本和原生桌面端技能调用尚未实测。

## 复现

在仓库根目录用 Python 3.10+ 运行 [探测脚本](../tools/probe-opencode.py)，仅依赖标准库。参数为实际 CLI 路径。

~~~powershell
python tools/probe-opencode.py "$env:LOCALAPPDATA/Programs/ai.opencode.desktop/opencode-cli.exe"
~~~

使用临时目录时也要避开带 OpenCode 项目配置的父目录。脚本使用独立服务和临时配置，未提供操作系统级沙箱。可对照[命令文档](https://opencode.ai/docs/cli/commands/)、[自定义供应商](https://opencode.ai/docs/providers/)与[配置优先级](https://opencode.ai/docs/config/)。

## 启动和发现

| 参数 | 实测结果 | 接入建议 |
| --- | --- | --- |
| `--version` | `opencode v2.6.7` | [ModelDiscovery](../Desktop.Shared/ModelDiscovery.cs) 的数字前单词边界不匹配 v 前缀，增加专用解析与测试 |
| `debug paths` | 可获取 home、config、data、db 等路径 | 先验证隔离，再做会话写入测试 |
| `auth list --standalone --format json` | 空配置输出 `[]`，退出码 0 | 退出码只说明查询成功。不要记录完整凭据列表 |
| `models --standalone` | 每行一个模型 ID，含 `probe/mock` 和内置选项 | 保留完整 ID，列表可见不保证能调用 |

[Runner.Find](../Core/Runner.cs) 在 Windows 只拼接一个命令名。除了 PATH 中的 opencode.exe，还需兼容上述 opencode-cli.exe 文件名。仅加 ExtraFolders 不够。手动指定绝对路径可以作为回退。

## 输入、输出与会话

以项目为工作目录，执行 `run --standalone --format json --model probe/mock --title probe`。UTF-8 多行中文通过 stdin 写入后关闭管道，模拟端收到原文。无需将问题拼入命令行。stdout 逐行解析 JSON，以下为精简样例。

~~~jsonl
{"type":"step_start","sessionID":"ses_…","part":{"type":"step-start"}}
{"type":"text","sessionID":"ses_…","part":{"type":"text","text":"收到"}}
{"type":"step_finish","sessionID":"ses_…","part":{"type":"step-finish","reason":"stop"}}
~~~

- 会话 ID 取顶层 `sessionID`，保留大小写，校验同一轮所有事件。采样为 `ses_` 后跟 26 位字母数字，样本不足以把长度定为永久约束。
- 只提取助手的 `part.text`，过滤推理和工具内容。样例中没有可靠的实际模型字段，不能把请求的模型当成已确认的实际模型。
- `--session <id>` 续聊时模拟端收到了前一轮内容。独立服务仍会持久化会话。`session list --standalone --format json` 返回数组，含 id、directory 和 projectId。使用 `session delete --standalone <id>` 可删除会话，帮助说明会同时删除子会话。
- **已删除的 ID 会被重新创建**，返回相同 ID，模型收到的历史为空。仅靠 Runner 现有的 ID 相等检查无法识别。续聊前应核实会话存在且属于预期项目，列表可能受数量限制。无法确认时明确报错，避免静默丢失上下文。预检与执行之间仍有竞态。

## 工具、失败与停止

- 文件读取产生 `step_start → tool_use → step_finish (tool-calls) → step_start → text → step_finish (stop)`。第一个 finish 是中间步骤。解析时要求进程成功、未出现 error、最终原因为 stop 且存在有效回复。其他结束原因需单独验证。不要保存完整工具参数和结果。
- 模拟端返回 HTTP 400 时，stdout 出现 `step_start → error`，退出码非零。另一次缺少供应商运行包的配置错误直接返回 `error`，含 `error.type`、`error.message` 和 sessionID。失败时也可能已经新建会话。当前 Runner 仅成功解析后才清理临时会话，接入时需覆盖异常路径且不能误删续聊会话。
- 在模型请求未返回时终止独立 CLI，模拟端观察到连接断开。未覆盖工具子进程、共享服务、云端计费或 Runner 本身的超时逻辑。

## 只读权限边界

在项目配置显式允许全部操作的情况下，仅给子进程传入以下 `OPENCODE_CONFIG_CONTENT`，未使用 `--auto`。规则语义见[权限说明](https://opencode.ai/docs/permissions/)。

~~~json
{
  "permissions": [
    {"action":"*", "resource":"*", "effect":"deny"},
    {"action":"read", "resource":"*", "effect":"allow"},
    {"action":"glob", "resource":"*", "effect":"allow"},
    {"action":"grep", "resource":"*", "effect":"allow"}
  ]
}
~~~

| 模拟模型发出的请求 | 2.6.7 结果 |
| --- | --- |
| 查看可用工具 | 只有 read、glob、grep |
| read 工作区内文件 | 返回预置内容。参数名为 path |
| read 工作区外文件 | permission.rejected，原因 external_directory |
| 强制请求 write 和 shell | 工具不可用，未创建标记文件 |

上述拒绝均能在下一步生成正常回复，最终退出码为 0。适配器需要识别工具失败并提示复核范围受限，不能根据退出码认定工具调用成功。

**发布前仍需验证** Git 仓库子目录与 worktree 的实际边界、符号链接、用户自定义 Agent、插件、MCP 和托管策略。此探测只证明上述临时工作区和配置组合中的行为。不同大版本应独立检测，不能直接复用这套权限规则。

## AgentRally 第二阶段接入

[OpenCode 适配器](../Core/Adapters/OpenCode/OpenCode.cs) 默认关闭，仅允许作为只读接收方。连接页启用“接收任务”后，可以从以下入口验证。按需传入 `--model provider/model`，省略时使用 OpenCode 的配置。自动列出模型与登录状态留待桌面端接入阶段。

~~~powershell
$cli = "./Cli/bin/Release/net8.0/agent-rally-cli.exe"
& $cli providers --json
& $cli ask opencode --from codex --read-only --cwd $PWD.Path --task "概括项目结构" --json
~~~

- Windows 优先采用显式路径（`AGENT_RALLY_OPENCODE` 或连接设置），然后查找 PATH 上的 `opencode.exe`，最后查找桌面版内置 CLI。运行前严格检查版本为 2.6.7，避免将已验证的策略直接用于不同版本。
- 使用独立服务和指定的 `rally` Agent，进程内同时设置全局和 Agent 权限。不会写入用户的 OpenCode 配置。继承的 `OPENCODE_*` 变量仅保留 `OPENCODE_API_KEY`。现有凭据过滤同样适用，建议使用 OpenCode 自身保存的认证。
- [事件解析器](../Core/Adapters/OpenCode/OpenCodeStreamParser.cs) 只保存最后一步回复，检查会话一致性，拒绝将截断、工具失败或非正常结束视为成功。第五阶段将新会话 ID 的分配提前到了进程启动前，清理规则见下文。
- 本机端到端验证使用编译后的 AgentRally CLI、真实 OpenCode 2.6.7 和临时目录中的模拟模型。工作区内读取、按原 ID 续聊通过。跨目录读取返回 `denied`，该次 `--no-save` 的临时会话被清理，原会话仍存在。
- [Smoke 用例](../Smoke/OpenCodeSmoke.cs) 使用模拟 CLI 覆盖三个发起方、版本检查、写入拒绝、续聊预检、错误脱敏、流截断、ID 冲突和清理。运行方式见 [README](../README.zh-CN.md#从源码构建)。

## 第三阶段双向技能

在 OpenCode 2.6.7 中以真实 CLI、临时配置与本地模拟模型验证了以下行为。测试使用单独的技能目录，没有向用户目录安装技能。

- 四位助手同时启用发起和接收时生成 12 个独立技能文件。原来六个方向的模板输出保持一致。发给 OpenCode 的三个 `ask-opencode` 技能只包含只读流程。
- OpenCode 兼容读取 Claude 的技能目录。为防止同名覆盖，OpenCode 作为发起方时使用 `opencode-ask-codex`、`opencode-ask-antigravity`、`opencode-ask-claude`。实际调用 `skill` 工具时传入 `id` 字段。三个技能均已在真实 CLI 中加载并核对发起方。参见 [OpenCode 技能发现和加载规则](https://opencode.ai/docs/skills/)。
- Shell 工具提供 `OPENCODE=1` 和 `OPENCODE_SESSION_ID=ses_…`。同时检测到这两个有效标记时，CLI 拒绝不一致的发起方或会话 ID。环境标记用于减少误调用，不能作为身份认证。缺少有效会话 ID 时不自动续聊。向接收端启动子进程前移除宿主标记。
- 同一 OpenCode 会话通过真实 Shell 两次调用 AgentRally，接收方使用模拟 Codex，返回相同来源 ID，第二轮成功续聊。三个接收方的自动续聊均有 Smoke 覆盖。桌面端按来源 ID 关联会话，无需构造未经验证的深链接。
- 安装和卸载测试覆盖 12 个方向、目录冲突、停用后卸载以及保留其他助手的技能。OpenCode 默认关闭，启用方式见[中文说明](../README.zh-CN.md)。

## 第四阶段桌面端与模型发现

[模型检测](../Desktop.Shared/ModelDiscovery.cs) 先核对接收端支持的版本，再独立执行 `models --standalone` 和 `auth list --standalone --format json`。检测以用户主目录为工作目录，项目私有模型可在选择器中手动输入。检测不会发送模型对话。命令语义见 [OpenCode CLI 文档](https://opencode.ai/docs/cli/commands/)。

- 模型按完整 ID 去重，保留额外的路径段与 `#variant`。在 AI 连接、向导和首页技能卡片中共用[模型选择器](../Desktop/OpenCodePicker.cs)。选择按接收助手保存，使用默认模型时清空覆盖值。
- 凭据数量按存在有效连接记录的供应商去重。空数组表示未检测到凭据，查询失败或格式错误显示状态未知。检测结果只保存汇总数和模型 ID。模型可见、配置了凭据都不能保证实际调用成功。
- 版本不兼容时显示接收任务所需版本。正常检测结果可缓存五分钟，重新检测时绕过缓存。登录状态未知时仍可使用已获取的列表。
- 图标来自仓库固定版本的 [Lobe Icons](https://github.com/lobehub/lobe-icons)，沿用仓库的[许可说明](../notices/LobeIcons.txt)与[生成脚本](../tools/update-icons.py)。
- Windows x64 上使用 2.6.7、隔离的全局配置与一个测试供应商运行桌面端检测，获得 11 个模型、1 个配置凭据的供应商。数量随配置与内置模型目录变化。以下命令可在本机运行只输出汇总的检测。

~~~powershell
dotnet run --project Checks -c Release -- --opencode-probe "$env:LOCALAPPDATA/Programs/ai.opencode.desktop/opencode-cli.exe"
~~~

## 第五阶段会话管理与清理

- 新建时，AgentRally 生成带 `ses_` 前缀的随机 ID，通过 `--session` 指定。只接受与预期 ID 一致的回复。新任务失败、取消或超时后，即使尚未收到第一条事件，也只尝试删除自己分配的 ID。成功的新建临时会话（不保存、无项目或复核）同样清理。无项目问答可以保留本地记录，但不会留下已失效的续聊 ID。
- 续聊先检查本地已完成记录的接收方、发起助手、工作目录和权限，再执行 `session list --standalone --format json --max-count 5000`，核对唯一匹配的 ID 和目录。ID 区分大小写。若会话已删除、超出查询范围或目录不符，停止发送并提示使用 `--new-session`。检查与调用之间仍有时间差，应避免同时从外部删除该会话。
- `--no-save` 续聊不会清空原生会话，OpenCode 仍可能保存该轮。需要独立临时会话时使用 `--new-session --no-save`。任务运行期间若本地记录被删除，迟到的新建结果不会恢复记录，并会触发清理。
- 桌面端支持复制 OpenCode 来源 ID。单项删除和清空历史按接收方 ID 去重，不以来源 ID 为删除目标。OpenCode 会连同子会话一起删除。仅在错误消息精确匹配 `Session not found: <id>` 时视为已清理。其他删除错误会报告给用户。进程崩溃、强制终止或删除失败仍可能留下原生记录。
- 在隔离目录中使用真实 2.6.7 CLI 和回环模拟模型验证了指定 ID、中断后定向删除、重复删除，以及通过 AgentRally 新建、续聊、临时任务、模型失败和原生记录缺失时的行为。[冒烟测试](../Smoke/OpenCodeSmoke.cs) 覆盖取消、无进度超时、ID 异常和清理失败。[桌面检查](../Checks/CleanupChecks.cs) 覆盖跨助手批量删除和发起方保护。

## 第六阶段真实模型与发布前验证

### 真实模型联调

Windows x64 上使用 OpenCode 2.6.7 和本机已配置的 Google 账号。桌面检测返回 39 个模型、1 个配置凭据的供应商。数量只反映本次环境。

[联调脚本](../tools/check-opencode-live.py) 通过 AgentRally CLI 指定 `google/gemini-3.1-flash-lite`，以 Codex 为来源标识，OpenCode 为只读接收方。第一轮准确返回临时文件中的 12 位随机十六进制字符串。移除文件后，第二轮用 `--resume <id> --no-save` 准确复述同一字符串，返回相同的会话 ID 和 `saved=false`。最后 OpenCode 确认删除测试会话。测试没有启动 Codex，也没有在其他供应商上进行真实推理。

下列命令会调用真实模型，可能消耗额度。脚本使用独立工作目录和 AgentRally 历史目录，沿用本机 OpenCode 配置与凭据。请仅在信任本机配置时执行。它不参加默认 CI。

~~~powershell
dotnet build AgentRally.sln -c Release
$oc = "$env:LOCALAPPDATA/Programs/ai.opencode.desktop/opencode-cli.exe"
python tools/check-opencode-live.py ./Cli/bin/Release/net8.0/agent-rally-cli.exe $oc google/gemini-3.1-flash-lite
~~~

### 发布检查范围

- 使用 .NET SDK 8.0.405 构建 Release，零警告、零错误。NuGet 针对七个项目及其传递依赖的检查未报告已知漏洞。
- 真实 CLI 配合本地模拟模型的协议探测通过 36 项。Windows 沙箱通过 4 项，覆盖工作区内写入、越界写入拒绝和子进程限制。
- 按[构建工作流](../.github/workflows/build.yml) 使用 `publish.ps1 -Rid win-x64` 生成自包含测试包。校验 ZIP 的 SHA-256、项目许可证，以及解压目录与便携目录的文件内容。发布版启动器检查覆盖移动安装目录、CLI 被替换或缺失。
- 源码构建版通过中文检查 366 项、英文检查 365 项和冒烟测试 172 项。解压版通过中文检查 367 项和冒烟测试 172 项。两次运行覆盖大量相同用例，计数分别列出。
- 解压版 CLI 在真实 OpenCode 和本地模拟模型上验证了新建、跳过本轮保存的续聊、新临时会话清理、模型失败清理和拒绝续聊已删除会话。包内 13 个文件通过 CRC 检查，两个可执行文件均为 x64。
- 本次保留仓库原版本号，未创建发布标签。macOS ARM64 和 Linux x64 仍需在相应平台执行构建、解压后回归与桌面验收。
