<p align="center">
  <img src="docs/logo.png" width="96" alt="AgentRally logo" />
</p>

<h1 align="center">AgentRally</h1>

<p align="center">
  <strong>Connect Codex, Antigravity, and Claude Code through local CLIs.</strong><br />
  Request code reviews, delegate edits within configured limits, and manage collaboration history locally.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/version-0.9.1-2563eb" alt="Version 0.9.1" />
  <img src="https://img.shields.io/badge/platform-Windows%20x64%20%7C%20Avalonia-0ea5e9" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-8.0-512bd4" alt=".NET 8" />
</p>

<p align="center">
  English ·
  <a href="README.zh-CN.md">简体中文</a> ·
  <a href="https://github.com/CC-ERROR/AgentRally/releases/latest"><strong>Download for Windows x64</strong></a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="docs/V0.9.1.md">v0.9.1 Notes</a> ·
  <a href="docs/V0.8.md">Conversation Management</a>
</p>

<p align="center">
  <img src="docs/preview-en.png" alt="AgentRally desktop conversation viewer" />
</p>

---

## Overview

**AgentRally** bridges your local AI coding assistants — **Codex**, **Antigravity**, and **Claude Code** — so one assistant can consult another directly from your existing chat workflow. No hosted proxy or bundled AI service is required: AgentRally invokes the CLIs already installed and signed in on your machine, enforces your delegation boundaries, and records collaboration turns in a local desktop viewer.

### Key Features

- **Multi-Assistant Collaboration** — Use the three default assistants (6 directions) or enable OpenCode 2.6.7 (up to 12 directions) with managed skill files and per-recipient model selection.
- **Controlled Delegation & Review** — Choose `read-only` (default), `workspace-write`, or `full-access` (conversations directly follow the configured permission), plus optional one-shot independent review (`review-once`). Claude Code can review or, when authorized, create and edit project files.
- **Desktop App & Skill Manager** — Guided first-launch setup, live CLI/model detection, one-click skill install/reinstall/uninstall, and system tray support.
- **Local-First History & Privacy** — Local SQLite history grouped by working directory and originating conversation, Markdown export, environment credential filtering, and per-turn `--no-save` opt-out.
- **Desktop and CLI** — The Windows x64 portable bundle includes the .NET runtime. Preview builds for macOS ARM64 and Linux x64 use the same Avalonia desktop app. [Platform notes](docs/V0.9.1.md).

---

## Quick Start

### 1. Extract and Launch

1. Extract the entire [**AgentRally-win-x64.zip**](https://github.com/CC-ERROR/AgentRally/releases/latest/download/AgentRally-win-x64.zip) into a permanent folder on Windows x64.
2. Open **AgentRally.exe** and keep **agent-rally-cli.exe** next to it. The .NET runtime is bundled, and no `PATH` changes are required.

### 2. Run the Setup Guide & Install Skills

On first launch, follow the 3-step guide to choose assistants, check local CLIs and default permissions, and install skills. Once ready, manage directions, models, and reasoning effort directly from the home page:

![Skill cards and model selection on the home page](docs/setup-en.png)

### 3. Invoke from Any Calling App

Open a new chat in the calling app and run an installed skill (restart the host app if a newly installed skill does not appear immediately; real requests may consume provider quota):

| Calling app | Example | Default skill folder |
|---|---|---|
| Codex | `$ask-antigravity Review the project README.` | [Codex user skills](https://developers.openai.com/codex/skills/) · `~/.codex/skills/ask-antigravity` |
| Antigravity | `/ask-codex Review the project README.` | [Antigravity user skills](https://antigravity.google/docs/skills/) · `~/.gemini/config/skills/ask-codex` |
| Codex | `$ask-claude Review the README.` | `~/.codex/skills/ask-claude` |
| Antigravity | `/ask-claude Review the plan.` | `~/.gemini/config/skills/ask-claude` |
| Claude Code | `/ask-codex Review the README.` | `~/.claude/skills/ask-codex` |
| Claude Code | `/ask-antigravity Review the tests.` | `~/.claude/skills/ask-antigravity` |

### OpenCode 2.6.7 (opt-in)

OpenCode starts disabled. In **Settings → AI connections**, select **Send requests**, **Receive tasks**, or both and save. Install the corresponding skills in **Manage skills**. Start a new chat in the calling app.

| Calling app | Example |
|---|---|
| Codex | `$ask-opencode Review the README.` |
| Antigravity or Claude Code | `/ask-opencode Review the README.` |
| OpenCode | `Use skill opencode-ask-codex to review the README.` |
| OpenCode | `Use skill opencode-ask-antigravity to check the tests.` |
| OpenCode | `Use skill opencode-ask-claude to review the plan.` |

In **AI connections** or on a home skill card, filter by provider, search model IDs, enter `provider/model` or `provider/model#variant`, or restore the OpenCode default. Save changes in Connections. Home cards save immediately. All senders share the recipient's model setting. The model list and number of providers with credentials are separate. A listed model may still be unavailable.

OpenCode receives read-only requests. Outgoing tasks follow the recipient’s configured permissions. OpenCode also scans Claude’s skills, so use the dedicated `opencode-ask-*` skills under `~/.config/opencode/skills`. The CLI reads the source session from `OPENCODE_SESSION_ID` when available. See the [protocol and test notes](docs/opencode-cli-probe.md).

When OpenCode receives a task, `--no-save` skips local history for that turn. OpenCode may still retain the turn in a resumed session. Use `--new-session --no-save` for a separate conversation that AgentRally attempts to delete afterward. Deleting collaboration history asks OpenCode to remove the corresponding recipient sessions and their children. Original host chats are preserved.

---

## Configuration & Guides

### Setup Guide & System Tray

![First launch setup guide](docs/guide-en.png)

1. **Assistants** — Select at least two assistants (new profiles start with Codex, Antigravity, and Claude Code; upgrades keep your existing choices) and toggle local plaintext history recording (enabled by default). Fine-tune roles and language anytime in Settings.
2. **Tools & access** — Automatically checks local CLI status for selected assistants (with a quick **Send only** toggle when a CLI is missing, plus a transparent one-click **Install CLI** option for Antigravity) and sets your default delegation permission, then click **Save and continue**.
3. **Skills** — Choose a sender, adjust models or reasoning effort directly on each card, and install individual skills or all pending skills. **Finish** does not install skills automatically.

Two assistants with both roles provide 2 skills; three provide 6 and four provide 12. Deselecting an assistant leaves its existing skill files, paths, model, and permission choices intact. Clicking **Finish** or **Skip setup** dismisses the current guide version, while **Remind me later**, `Escape`, or closing the window leaves setup pending without undoing saved changes. Reopen the guide anytime from **Manage skills → Open setup guide**.

> **Taskbar and system tray** — On a fresh installation, minimizing keeps AgentRally on the taskbar. Clicking **×** hides the window in the system tray. Click the tray icon or relaunch the same copy to restore the window. To quit, right-click the tray icon and select **Exit**.
>
> Upgrades preserve your preferences. If the taskbar button disappears when you minimize, turn off **Settings → General → Minimize to system tray**. You can set **Close to system tray** independently.

### Enabling Claude Code

Select Claude Code in step 1 of the guide or enable sending/receiving in **Settings → Connections**. For example, to consult Claude from Codex, enable Codex as a sender and Claude Code as a recipient, save, then install `ask-claude` under Codex in **Manage skills**. Disabling an assistant leaves skill files in place, and disabled skills in configured folders can still be uninstalled.

![Select assistant roles](docs/guide-models-en.png)

- [Install Claude Code CLI](https://code.claude.com/docs/en/setup) and sign in through the CLI if using an account. On Windows, use native `claude.exe` with support for `--safe-mode`.
- For third-party APIs, file edits support `ANTHROPIC_BASE_URL` paired with `ANTHROPIC_AUTH_TOKEN` or `ANTHROPIC_API_KEY` in the `env` object of the user's `~/.claude/settings.json` (or the same file under `CLAUDE_CONFIG_DIR`). Use HTTPS or loopback HTTP. If the process already defines any of these variables or `CLAUDE_CODE_OAUTH_TOKEN`, configure the entire connection in the environment. AgentRally passes selected connection and model settings only to the Claude child process and ignores project credentials.
- Discovery uses `auth status` and a prompt-free initialization request. Choices reflect local CLI metadata; use the CLI default or type a model ID/alias manually if discovery fails.
- To delegate edits, set **Tools & access** (guide step 2) or **Settings → Collaboration → Global access → Workspace read & write** and **Claude Code → Use global** (file edits only by default), then install or update `ask-claude` once in each sending assistant. Example in Codex: `$ask-claude Update README.md to document the startup command. Only edit README.md.`
- Edits require Claude Code 2.1.314 or later with restricted CLI flag support. Reviews remain read-only. The caller runs authorized tests unless sandbox commands are enabled. Use trusted projects only, and inspect changes before running project scripts.
- **Optional PowerShell sandbox** — Enable **Allow Claude Code to run PowerShell in a Windows sandbox** under Collaboration, save, update existing `ask-claude` skills and start a new session. Requires 64-bit Windows 11 with the [experimental sandbox API](https://learn.microsoft.com/windows/win32/secauthz/createprocessinsandbox). No WSL or Docker installation is needed. Writable tasks can use `mcp__agentrally__shell` (`writeMode: sandbox-shell`). Native shells stay disabled. This mode uses `--restricted` and `--strict-mcp-config` to load the dedicated server and omits `--safe-mode`, which blocks it.
- Commands and children run in an AppContainer with only the local project granted additional read/write access and no network capabilities. System tools and resources permitted by Windows may remain readable. Each command has a 120-second limit and returns at most 32 KiB. Downloads, user caches and linked paths may be unavailable. Missing support leaves file tools only. Launch failures never fall back to an unrestricted shell. Test with `dotnet run --project Checks -c Release -- --sandbox-test`.

![Skills by sender](docs/guide-install-en.png)

### Delegated Edits & Independent Review

![Delegation settings](docs/guide-permissions-en.png)

Update existing skills in **Manage skills** once; subsequent changes in **Settings → Collaboration** apply across all directions via `settings.json`.

| `DelegationPermission` | Behavior |
|---|---|
| `read-only` (default) | Inspect the project and suggest changes only. Cannot edit files or run commands. |
| `workspace-write` | Read/edit files and run sandboxed commands inside the current project directly. |
| `full-access` | Read/edit files inside or outside the project, run commands and use the network directly. |

**High risk**  Select Full access under Collaboration and check the affected assistants in the confirmation dialog before saving. This applies across projects until changed. Cap individual assistants at Read only or Workspace access only. Update existing skills and start fresh sessions. Read-only requests, no-project chats and reviews never receive full access.

AgentRally requests `danger-full-access` for Codex, `always-proceed` with terminal sandboxing off for Antigravity, and [`bypassPermissions`](https://code.claude.com/docs/en/permission-modes) with native shells for Claude Code. OS, organization and provider restrictions still apply. The project lock and change summary do not cover external changes. There is no automatic rollback.

From a project folder, try:

```powershell
agent-rally-cli ask antigravity --write --task "Update the installation steps in README.md and check links"
```

Start a fresh session when switching access modes.

- **Idle timeout and stop** — In Collaboration, choose 3, 5, 10, 20 or 30 minutes (default 5). Execution and review each start a fresh idle timer. Assistant output, reasoning events and tool progress reset it. Logs and heartbeats do not. There is no total runtime limit. Tools that report no progress can time out. Click **Stop task** on a running turn in history or press Ctrl+C in the launching terminal. Unsaved tasks require the terminal. Stopping keeps existing edits and marks any recoverable partial answer as incomplete. JSON `status` distinguishes `completed`, `cancelled`, `timeout` and `network`. Other failures retain their specific error codes.
- **Independent review (`NestedDelegation`)** — Defaults to `disabled`. With `review-once`, pass `--review` on an edit or let the worker request a review. The default reviewer is the sender identified by `--from` (use `--review --reviewer claude` only when explicitly selecting Claude). Explicit requests require an available reviewer before editing. AgentRally starts one independent read-only session sharing the original task and a subset of changed paths when enabled. Review uses additional quota; each call tracks inactivity separately, with no automatic retries, rework, or rollback.
- **Provider sandboxing** — Workspace edits request [Codex workspace-write](https://developers.openai.com/codex/noninteractive/) or [Antigravity accept-edits with terminal sandboxing](https://antigravity.google/docs/sandbox/). Read-only tasks request `read-only` or `plan` respectively. Windows without detectable process security environment support blocks sandboxed Antigravity edits. File scope in a prompt is advisory.
- **Workspace scope** — Provider sandboxes may permit reads outside the project or writes to additional locations. For example, Codex `workspace-write` allowed writes in the system temp directory in our Windows test. The change list covers the project only.
- **Antigravity command approval** — For workspace edits, AgentRally sets [`toolPermission` to `proceed-in-sandbox`](https://antigravity.google/docs/cli/reference/) via session-only `--settings`. Permitted sandboxed commands run automatically. Commands requiring further approval may still be denied. Read-only tasks and reviews omit this override.
- **Concurrency & change summary** — AgentRally writers sharing a temp folder lock the same Git working tree or non-Git working directory (other apps can still edit files). `ReturnChangeSummary` defaults to `true` and compares size and modification time (excluding links and `.git`). Inspect `changes`, `access`, and `review` in JSON output, and check partial edits on failure.

### Managing Skills

![Manage skills](docs/skills-en.png)

- **Portable launcher** — The Windows portable package registers a stable launcher on first skill install. After moving the whole folder, open **AgentRally.exe** once in the new location to refresh the launcher. Always keep both executables together.
- **Rescan / Reinstall / Uninstall** — **Rescan** reads saved settings, CLI paths, and skill files offline. **Reinstall** regenerates a managed skill even if current. **Uninstall** removes only that skill after confirmation while preserving manually modified or unrelated files.
- **Isolated skill folders** — Keep each assistant's skill folder separate; shared and nested folders are blocked. Uninstall before changing a skill folder, and restart the host app if it caches an older skill.

### Appearance, Models & Communication Language

![Appearance settings](docs/settings-en.png)

- **Saving settings** — Click **Save** to see a brief “Saved” message and keep your place on the page. Continue editing or click **Cancel** to discard unsaved changes since your last save and return to sessions.
- **Appearance & General** — Choose system, light, or dark mode, font family and size, UI language, and refresh interval.
- **CLI, models & reasoning effort** — The home page, setup guide, and **Connections** run configured or detected CLIs to check versions, sign-in status, and available models (may go online without sending a prompt; signed-in results are cached for 5 minutes). Click **Detect again** after switching accounts or trusting a new path. Model and reasoning effort selections on skill cards save immediately and apply on the next call without reinstalling skills. One-off `--model ID` and `--effort LEVEL` flags always win.
- **AI communication language** — `CommunicationLanguage` in `settings.json` defaults to `ui` (follow interface). Choose `auto` to match the user's question, a preset (`zh-CN`, `zh-TW`, `en`, `ja`, `ko`), or another supported language code. By default, assistants are instructed to preserve code, commands, paths, identifiers, and quoted logs (`PreserveTechnicalText`). Run `agent-rally-cli language --json` to inspect the resolved settings, or pass `--language en` for a one-turn override. Direct `--task` input and saved history are never auto-translated.

---

## History, Privacy & Security

### Conversation Viewer

- The CLI writes exchanges even when the desktop viewer is closed; opening the viewer reads existing history without creating a database.
- Sessions are shown in a clean 2-level `Folder → Session` sidebar (grouped by working directory, with originating chat metadata surfaced in the detail header and tooltips, plus multi-turn counts and non-completed status tags). Create folders, drag conversations or folders to organize, resize the sidebar, switch to list view, or combine search with caller/recipient/model/5-level access filters.
- Right-click any sidebar row or click **···** on hover to pin, move, copy link or ID, open the working directory, export Markdown, rename (`F2`), or delete (`Delete`). Removing a folder keeps its conversations; deleting a conversation or group removes all local sessions in that scope (including filtered entries) and also cleans up the corresponding recipient AI native session data (`codex delete --force`, `agy conversations clean --yes` plus `~/.gemini/antigravity-cli/brain/<uuid>`, exact-UUID files under `~/.claude` for Claude Code, or `opencode session delete --standalone <id>` for OpenCode). Deleting a turn stuck in progress leaves running tasks active and prevents a late reply from restoring the record. Original host chats, project files, and exported Markdown files are unaffected.
- Pass `--from` with optional `--source-session ID` and `--source-title "original title"` for local grouping. AgentRally never scans provider chat databases.

### Clear history and uninstall

In **Settings → Storage & privacy**, choose **Clear…** and confirm the database path. This clears all conversations, aliases, favorites and folders in that database (including filtered items) and cleans up their corresponding recipient native sessions. The empty database, other history locations, Markdown exports and original host chats remain.

1. Wait for tasks to finish, exit other portable copies and export anything you need.
2. Choose **Uninstall and clean up → Options**. Cleanup removes managed skills in configured folders (including disabled skills), the launcher and its registration. It skips edited files and conflicting paths.
3. Settings and history are kept by default. Select any additional data to remove, choose **Clean up and exit** and confirm. After exit, delete the portable package files, keeping any personal files.
4. If the app cannot start, exit from the tray and check that tasks have finished. In each assistant’s skill folder, remove only verified, unmodified `ask-*/SKILL.md` and `opencode-ask-*/SKILL.md` files generated by AgentRally. Check the CLI path in `installation.json` under `%LOCALAPPDATA%\AgentRally\v1` or your `AGENT_RALLY_HOME`. Remove that file and `bin\agent-rally.exe` only if no other copy needs them. Keep shared directories intact. Check previous locations if you changed paths.

**Settings → About** links to GitHub, the license and the latest release. Checking for updates only opens your browser.

### Storage & Privacy

- **Location** — By default, `settings.json` and `AgentRally.db` live under `%LOCALAPPDATA%\AgentRally\v1`. Keep settings and history outside projects shared with assistants.
- **Recording controls** — Disable recording or change database folders in **Settings → Storage & privacy**. Changing folders leaves old records in place; disabling recording keeps existing entries. Use `--no-save` to skip a turn or `--save` to opt in for one turn (`--no-save` takes precedence).
- **Plaintext notice** — Local history and Markdown exports are plaintext (questions, replies/errors, working directories, targets, requested models, timestamps, status, and IDs). Providers may keep their own logs, and Antigravity receives prompts via process arguments — **keep secrets out of prompts**.
- **Environment filtering** — Child processes inherit the environment, while AgentRally filters `CODEX_*`, `OPENAI_*`, `CHATGPT_*`, select variables for other providers, and common publishing tokens such as `GITHUB_TOKEN` and `NPM_TOKEN`. Remove other unrelated secrets before launch. Nested delegation is blocked by default.
- **Redacting diagnostics** — Redact usernames, paths, models, and session IDs before sharing diagnostics. `doctor` prints local paths, and installed skills contain the local launcher path.

---

## CLI Usage & Troubleshooting

Run these PowerShell examples in the extracted folder (the first turn explicitly saves history; the last skips recording):

```powershell
.\agent-rally-cli.exe doctor
$project = (Get-Location).Path
$first = .\agent-rally-cli.exe ask codex --read-only --cwd $project --task "Review README.md" --save --json | ConvertFrom-Json
if ($LASTEXITCODE -eq 0 -and $first.saved) {
    .\agent-rally-cli.exe ask codex --read-only --cwd $project --resume $first.session_id --task "Suggest a shorter opening"
}
.\agent-rally-cli.exe ask antigravity --read-only --task "Check README.md" --no-save
```

- `--task -` reads UTF-8 stdin for multiline prompts; `--cwd` defaults to the current directory.
- With `ask --json`, successful results on stdout include `turn_id`, `session_id`, `answer`, and `saved`. Notices and errors go to stderr. If a task fails, read `error` and check the optional `error_code` for sign-in issues (`auth`), usage or rate limits (`quota`), model selection (`model`), or permissions (`denied`).
- `--resume` requires a previously saved session ID with the same sender, target, access mode, and working directory.

### Troubleshooting

- **Missing CLI** — Run `doctor` in the calling app's terminal and verify sign-in separately. Absolute paths in `AGENT_RALLY_CODEX`, `AGENT_RALLY_AGY`, and `AGENT_RALLY_CLAUDE` override saved paths before automatic discovery. Select a native `.exe` if only a `.cmd` wrapper is visible.
- **Empty viewer** — Verify the request went through AgentRally, saving was enabled, and both processes share the same `AGENT_RALLY_HOME` (absolute configuration root) and database folder. Restart after environment changes. Set `AGENT_RALLY_LANG` to `zh` or `en` to override the UI language.
- **Damaged settings** — Open **Settings → Restore defaults** and confirm. AgentRally backs up the damaged file alongside the replacement while preserving history and installed skills (newer config formats are protected).

---

## Build from Source

AgentRally uses **.NET 8 SDK** and Avalonia. Run these commands in **PowerShell 7**. Tests use temporary directories and mock providers. The last command opens the desktop app with your local profile.

```powershell
dotnet build AgentRally.sln -c Release
$cli = if ($IsWindows) { "./Cli/bin/Release/net8.0/agent-rally-cli.exe" } else { "./Cli/bin/Release/net8.0/agent-rally-cli" }
dotnet run --project Checks -c Release -- --cli $cli
dotnet run --project Checks -c Release -- --en
dotnet run --project Smoke -c Release -- $cli
dotnet run --project Desktop -c Release
```

- `./publish.ps1 -Rid win-x64` creates the portable directory, ZIP and SHA-256 checksum. Use `-ZipOnly` to skip the portable directory. Other targets include `win-arm64`, `osx-arm64`, `osx-x64`, `linux-x64` and `linux-arm64`.
- GitHub Actions is configured to build, run headless tests, package and check the extracted CLI on Windows x64, macOS ARM64 and Linux x64. Desktop validation on macOS and Linux is pending.
- On Linux, extract and run `./AgentRally`. Optionally run `sh install-desktop.sh` to add a per-user application menu entry. Repeat after moving the folder. The window stays accessible from the taskbar if `gdbus` cannot confirm a tray host.
- See the [adapter development guide (Chinese)](docs/agent-adapters.md) for extension points and tests.

---

## Notices

Independent project. AI services are not bundled. AgentRally uses the [GNU AGPL v3](LICENSE). [Third-party notices](notices/README.md) apply to dependencies only.
