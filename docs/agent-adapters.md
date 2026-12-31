# AgentRally 助手扩展指南

桌面端和 CLI 都使用 [Core/AgentAdapter.cs](../Core/AgentAdapter.cs) 中的 `AgentRegistry`。新增适配器需要重新构建两端。当前没有从配置文件装载第三方代码的机制。

## 新增适配器

1. 在 `Core` 中继承 [Assistant](../Core/Assistants.cs)，实现命令参数、流式解析和最终结果解析。为助手选择稳定的小写 ID，可包含数字和连字符，首字符不能是连字符。这个 ID 同时用于配置、历史记录和技能目录。
2. 声明支持的角色。仅接收任务时将 `CanHost` 设为 `false`，仅发起请求时将 `Callable` 设为 `false`。目前技能安装器只实现了 `SkillDirectory`，其他注入方式还需单独实现。每个发起方都需要独立的技能根目录。
3. 声明 `Capabilities`。基类默认只读。支持写入时按实际协议选择 `FileEdit` 或 `WorkspaceWrite`，单独声明 `FullAccess`。只在有实际隔离实现和可用性检测时启用 `SandboxShell`。`Configure` 仍须把这些权限落实到 CLI 参数。
4. 使用 `ValidSession` 和 `ValidSourceSession` 分别验证接收方和发起方的会话 ID。默认采用 UUID。大小写不敏感的标识可覆盖 `SessionComparer`，用于最近会话筛选和原生清理去重。按需实现临时会话回收、历史删除、模型发现、思考强度和深链接。
5. 通过 `KeptEnvironmentVariables` 或 `KeptEnvironmentPrefixes` 声明仅该助手需要的认证变量。优先声明明确的变量名。`SourceSessionEnvVar` 只用于识别来源，不传给子进程。通用凭据过滤规则仍然优先。
6. 在注册表的内置列表中添加实例。向导、连接、协作权限、技能方向和 CLI 会读取同一份目录。助手超过三位时，向导与连接页会显示搜索框，可按名称、ID 和命令查找。没有专属图标时使用通用图标。

## 验证

- 参考 [AdapterContractChecks.cs](../Checks/AdapterContractChecks.cs) 的临时适配器。`UseScoped` 的注册只在当前进程有效，退出作用域会撤销。批量用例覆盖单向角色、只读上限和注册替换。
- 在 [Smoke](../Smoke/Program.cs) 增加该协议的模拟输入与输出，覆盖授权、拒绝、超时、停止、续聊和清理。执行 [README 中的测试命令](../README.zh-CN.md#从源码构建)。
- 在隔离项目验证每种支持的操作系统和协作方向，单独记录 CLI 版本、实测权限、原生会话清理及不可用时的降级行为。模拟测试和桌面实测分别记录。

## 助手图标

在 [更新脚本](../tools/update-icons.py) 的 `ICONS` 中添加助手 ID 和 [Lobe Icons](https://github.com/lobehub/lobe-icons) 资源名，例如 `"codex": "openai"`。在仓库根目录执行以下命令。

```sh
python -m pip install resvg-py==0.6.0
python tools/update-icons.py
```

脚本校验固定版本的 npm 包，保存原始 SVG 到 `tools/icons`，并生成 `Desktop/Assets/Agents/<id>.png`（72×72）。两份文件一起提交。构建和运行时无需 Python 或联网下载图标。若图标库没有对应资源，可直接放入同名透明 PNG。没有图片时优先使用适配器的矢量路径，最后使用通用图标。
