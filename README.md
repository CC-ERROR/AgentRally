# AgentRally 0.8.2

English · [简体中文](README.zh-CN.md) · [Release notes](docs/V0.8.2.md) · [Conversation management](docs/V0.8.md)

Connect Codex, Antigravity and Claude Code through local CLIs. Request a review or delegate edits within configured limits. Claude Code can review or edit project files when authorized.

![First launch setup guide](docs/guide-en.png)

## Get started

Minimizing or closing the window sends AgentRally to the Windows system tray by default. Click **∧** on the taskbar to find the icon. Click the icon or launch the same copy again to restore the window. Right-click the icon and choose **Exit** to quit. You can change both behaviors separately in **Settings → General**.

1. Extract the entire **AgentRally-win-x64.zip** into a permanent folder on Windows x64. Open **AgentRally.exe** and keep **agent-rally-cli.exe** next to it. The .NET runtime is bundled. AgentRally needs no PATH changes.
2. In **Assistants**, choose any two or keep all three selected. New profiles start with Codex, Antigravity and Claude Code. Choose the communication language and review recording. By default, assistants follow the interface language and **local plaintext history is on**. The guide preserves existing settings and prompts when important settings change.
3. In **Connections**, only selected assistants appear. Each can send and receive by default. For one-way use, choose a sender and a different recipient. Check the recipient’s CLI. Sign in to **agy.exe** for Codex to ask Antigravity or **codex.exe** for the reverse direction. Choose a model or follow the CLI default.
4. In **Permissions**, choose edit and review permissions, then click **Save and continue**.
5. In **Skills**, choose a sender and install individual skills or all pending skills. **Finish** does not install skills. Copy an installed skill’s example into a new chat in the calling app. Restart that app if the skill is missing. Real requests may consume provider quota.

Two assistants with both roles give two skills. All three give six. Deselecting an assistant leaves its existing skill files, paths, model and permission choices intact. To change your selection later, reopen the guide.

**Finish** or **Skip setup** dismisses the current guide version. **Remind me later**, Escape and closing the window leave setup pending without undoing saved changes. Reopen the guide anytime from **Manage skills → Open setup guide**.

![Skill cards and model selection on the home page](docs/setup-en.png)

| Calling app | Example | Default skill folder |
|---|---|---|
| Codex | `$ask-antigravity Review the project README.` | [Codex user skills](https://developers.openai.com/codex/skills/) · `~/.codex/skills/ask-antigravity` |
| Antigravity | `/ask-codex Review the project README.` | [Antigravity user skills](https://antigravity.google/docs/skills/) · `~/.gemini/config/skills/ask-codex` |
| Codex | `$ask-claude Review the README.` | `~/.codex/skills/ask-claude` |
| Antigravity | `/ask-claude Review the plan.` | `~/.gemini/config/skills/ask-claude` |
| Claude Code | `/ask-codex Review the README.` | `~/.claude/skills/ask-codex` |
| Claude Code | `/ask-antigravity Review the tests.` | `~/.claude/skills/ask-antigravity` |

### Enable Claude Code

Select Claude Code in step 1 of the guide or enable sending or receiving in **Settings → Connections**. To consult Claude from Codex, enable Codex as a sender and Claude Code as a recipient, save, then install `ask-claude` under Codex in **Manage skills**. Disabling an assistant leaves skill files in place. Disabled skills in the configured folders can still be uninstalled.

![Select assistant roles](docs/guide-models-en.png)

[Install Claude Code CLI](https://code.claude.com/docs/en/setup) and sign in separately. On Windows, use native `claude.exe`. Discovery uses `auth status` and a prompt-free initialization request. Choices reflect local CLI metadata. Account availability may vary. Use the CLI default or type an ID or alias if discovery fails. Use a version supporting `--safe-mode`.

To delegate development, use **Permissions → Global access → Per task** and **Claude Code → Allow file edits**. Install or update `ask-claude` once in each sending assistant. In Codex, try `$ask-claude Update README.md to document the startup command. Only edit README.md.`

Edits require Claude Code 2.1.314 or later and support for the restricted CLI flags. Reviews remain read-only. The edit tool set allows reading, creating and editing project files. The caller runs authorized tests. Use trusted projects only. File access follows Claude Code policy, which allows exceptions for its own files. Review changes before running project scripts.

![Skills by sender](docs/guide-install-en.png)

### Maintain skills

The Windows portable package registers a stable launcher on the first install. After moving the whole package, open **AgentRally.exe** in the new location. The launcher checks the CLI before forwarding. Keep both executables together.

In **Manage skills**, **Rescan** reads the saved settings, available CLI paths and skill files offline. **Reinstall** regenerates one managed skill, even if current. **Uninstall** removes only that skill after confirmation. Modified or unrelated files are preserved. Uninstall before changing a skill folder. Restart the host if it caches an older skill.

![Manage skills](docs/skills-en.png)


## History and privacy

Keep each assistant's skill folder separate. Shared and nested folders are blocked.

To recover damaged settings, choose **Settings → Restore defaults** and confirm. The app backs up the damaged file alongside the replacement. Check the history location and recording preference afterward. Defaults enable local plaintext history. Newer configuration formats are protected.

The viewer reads existing history without creating a database. You can delete a turn stuck in progress. Deleting history leaves running tasks active and prevents a late reply from restoring the record. Keep settings and history outside the projects you share with assistants.

![Conversation viewer](docs/preview-en.png)

The CLI records exchanges even when the viewer is closed. The sidebar groups sessions by working directory and originating conversation. Older sessions without a known origin appear directly under the project. Create folders, drag conversations or folders to organize them, resize the sidebar or switch to list view. Searching expands matching branches. Combine filters for caller, recipient, model and access.

The conversation header has shortcuts for copying the link and refreshing. Right-click a sidebar row or hover over it and select **···** to pin, move, copy a link or ID, open the working directory, export Markdown, rename (F2) or delete (Delete). Removing a folder preserves conversations. Deleting a group removes all its local sessions in that folder, including filtered entries. Project files and provider history are unaffected.

Use `--from` with optional `--source-session UUID` and `--source-title "original title"` for local grouping. The first request supplies a fallback title. AgentRally does not scan provider history. Copied links identify the provider. Opening them depends on the client.

- In **Settings → Storage & privacy**, disable recording or change database folders. By default, `settings.json` and `AgentRally.db` live under `%LOCALAPPDATA%\AgentRally\v1`. Changing databases leaves old records in place. Disabling recording keeps existing entries. Deletion affects the active database and removes the corresponding AgentRally resume history.
- History includes questions, replies or errors, working directories, targets, requested models, timestamps, status and IDs. Exports are also plaintext. Use `--no-save` to skip a turn or `--save` to opt in for one turn. Skipping takes precedence. Providers may keep their own logs. Antigravity receives the prompt in process arguments. Keep secrets out of prompts.
- Providers enforce permissions. Use trusted projects, binaries and configuration folders. Child processes inherit the environment. AgentRally filters `CODEX_*`, `OPENAI_*`, `CHATGPT_*`, some variables for other providers and common publishing credentials such as `GITHUB_TOKEN` and `NPM_TOKEN`. Remove other unrelated secrets before launch. Nested delegation is blocked.
- Redact usernames, paths, models and session IDs before sharing diagnostics. `doctor` prints local paths and installed skills contain the local launcher path. Keep those files, settings backups and your working directory private.

![Appearance settings](docs/settings-en.png)

Choose system, light or dark mode, font and size. General controls language and refresh interval. Collaboration sets the timeout (30 minutes for new profiles). Connections stores a model per provider. A one-off `--model ID` wins. Blank uses the provider default.

The home page, setup steps 2 and 4, and **Connections** run configured or detected CLIs to check versions, sign-in and available models. This may go online without sending a prompt. Successful signed-in results are cached in the window for five minutes. Click **Detect again** after switching accounts or confirming a new path is trusted. You can enter a model ID manually if discovery fails. Model selections on skill cards are saved immediately and apply on the next call without reinstalling.

### Delegated edits and review

![Delegation settings](docs/guide-permissions-en.png)

Changes in **Settings → Collaboration** apply across assistants via `settings.json`.

| DelegationPermission | Behavior |
|---|---|
| `read-only` | Reject edit requests. |
| `on-request` (default) | Only `--write` requests edits. The caller interprets the user's explicit instruction. AgentRally does not ask again. |
| `workspace-write` | Permit edits by default. Use `--read-only` for advice. |

From the project folder, try `agent-rally-cli ask antigravity --write --task "Update the installation steps in README.md and check links"`. Start a fresh session when changing access modes.

- `NestedDelegation` defaults to `disabled`. With `review-once`, pass `--review` on an edit or let the worker request a review. The default reviewer is the sender identified by `--from`. Use `--review --reviewer claude` only when the user selects Claude explicitly. Explicit requests require an available reviewer before editing. AgentRally starts one independent read-only session, sharing the original task and a subset of changed paths when enabled. Review uses additional quota. Results return to the caller. One timeout covers both calls. No automatic retries, rework or rollback.
- Edits request [Codex workspace-write](https://developers.openai.com/codex/noninteractive/) or [Antigravity accept-edits with terminal sandboxing](https://antigravity.google/docs/sandbox/). Read-only tasks request read-only or plan respectively. Windows without detectable process security environment support blocks Antigravity edits. CLI rules and system support determine actual access. File scope in a prompt is advisory.
- AgentRally writers sharing a temp folder lock the same Git working tree or non-Git working directory. Other apps can still edit files. `ReturnChangeSummary` defaults to true. It compares size and modification time excluding links and .git. It can include unrelated changes or miss edits with unchanged metadata. Check `changes`, `access` and `review` in JSON. Inspect partial edits on failure.

### AI communication language

Changes in **Settings → Collaboration** apply on the next turn, including follow-ups. By default, assistants are asked to preserve code, commands, paths, identifiers and quoted logs.

In `settings.json`, `CommunicationLanguage` defaults to `ui` (follow interface). Choose `auto` to match the user's question, a preset (`zh-CN`, `zh-TW`, `en`, `ja`, `ko`), or another supported language code. Run `agent-rally-cli language --json` to check the resolved language and `PreserveTechnicalText` preference. Add `--language en` to an `ask` command for a one-turn override. The skill composes the question and AgentRally instructs the recipient how to respond. Results depend on the assistants following instructions. Direct `--task` input and history are never automatically translated.

## CLI and troubleshooting

Run these PowerShell examples in the extracted folder. The first request explicitly saves history. The last skips recording.

```powershell
.\agent-rally-cli.exe doctor
$project = (Get-Location).Path
$first = .\agent-rally-cli.exe ask codex --read-only --cwd $project --task "Review README.md" --save --json | ConvertFrom-Json
if ($LASTEXITCODE -eq 0 -and $first.saved) {
    .\agent-rally-cli.exe ask codex --read-only --cwd $project --resume $first.session_id --task "Suggest a shorter opening"
}
.\agent-rally-cli.exe ask antigravity --read-only --task "Check README.md" --no-save
```

- `--task -` accepts UTF-8 stdin for multiline prompts. The current directory is the default for `--cwd`. With `--json`, read `turn_id`, `session_id`, `answer` and `saved` from stdout on success. Notices and errors go to stderr. Resume requires a successfully saved session ID, the same sender, target, access and directory.
- **Missing CLI** — run `doctor` in the calling app's terminal and verify sign-in separately. Absolute paths in `AGENT_RALLY_CODEX`, `AGENT_RALLY_AGY` and `AGENT_RALLY_CLAUDE` override saved paths, then automatic discovery applies. Select a native exe if only a .cmd wrapper is visible.
- **Empty viewer** — verify the request used AgentRally, saving was enabled and both processes share the same `AGENT_RALLY_HOME` (absolute configuration root) and database folder. Restart after environment changes. Set `AGENT_RALLY_LANG` to `zh` or `en` to override the interface language.

## Build from source

Use Windows, the .NET 8 SDK and PowerShell 7. Tests use temporary folders and mock providers. On Linux or macOS, build the Cli project separately.

```powershell
dotnet build AgentRally.sln -c Release
dotnet run --project Checks -c Release -- --cli .\Cli\bin\Release\net8.0\agent-rally-cli.exe
dotnet run --project Checks -c Release -- --en
dotnet run --project Smoke -c Release -- .\Cli\bin\Release\net8.0\agent-rally-cli.exe
./publish.ps1
```

The default build updates the portable folder in `dist/AgentRally-win-x64`, the ZIP and its checksum. Use `./publish.ps1 -ZipOnly` to skip the portable folder. Open the upgraded desktop app once to refresh an existing skill launcher.

GitHub Actions runs CLI tests on three operating systems and verifies the Windows bundle. Compare `Get-FileHash ./dist/AgentRally-win-x64.zip -Algorithm SHA256` with the adjacent .sha256 file. The workflow uploads build artifacts only.

Independent project. AI services are not bundled. No project license has been selected. [Third-party notices](notices/README.md) apply to dependencies only.
