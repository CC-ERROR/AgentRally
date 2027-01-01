# Changelog

All notable changes to AgentRally are documented in this file. Detailed per-release notes remain available under [`docs/`](docs/).

## [0.9.1]

- Added opt-in OpenCode 2.6.7 support for sending tasks and receiving read-only requests. The desktop app discovers models and credentials, manages six additional skill directions, and groups requests by source session.
- Added OpenCode session checks before resuming (with normalized directory matching), cleanup of temporary and interrupted tasks, and deletion of recipient sessions from history. See the [protocol and test notes](docs/opencode-cli-probe.md).
- Simplified delegation permissions into three clear modes (`read-only` default, `workspace-write`, and `full-access`), automatically migrating legacy `on-request` settings to `read-only`. Managed skills for writable targets now directly follow the configured permission without hardcoding `--read-only` or requiring `--write`.
- Added a persistent **Back to history** button in the Settings sidebar and kept the Settings view open with a saved indicator after clicking **Save** so users can continue adjusting options.
- Improved Antigravity tool-denial diagnostics to identify built-in file tools (`read_file`, `find_by_name`, `grep_search`, `list_dir`).
- [Release notes and upgrade instructions](docs/V0.9.1.md)

## [0.9.0]

- Moved the desktop app to Avalonia. Added macOS ARM64 and Linux x64 preview packaging alongside the Windows x64 portable bundle.
- Added syntax highlighting, cancellation for history searches and checks for project links that traverse symbolic links or junctions.
- Unified assistant capabilities, session validation and cleanup in the [adapter API](docs/agent-adapters.md).
- Markdown export now reads and renders the conversation before opening the destination. Failed reads and missing sessions leave existing files intact.
- Independent Windows profiles can run tasks and cleanup concurrently. Profiles sharing a history directory still block cleanup during active tasks.
- [Release notes and upgrade instructions](docs/V0.9.0.md)

## [0.8.7]

- **Light theme polish & desktop UX**: refined Codex-inspired light-mode palette (`Page` / `Side` / `Card` / `Control` surface hierarchy, aligned hover/selected states, crisper bubbles and Markdown contrast); simplified the sidebar to a pure 2-level folder-session tree with multi-turn counts and non-completed status tags; added sender/recipient assistant icons and model labels to conversation turns with multi-turn numbering and dividers; hid the redundant Settings back button so Save/Cancel returns directly to chat.
- **3-step onboarding & Connections accordion**: streamlined first-run setup from 4 steps to 3 (Assistants → Tools & access → Skills) with compact CLI probe cards, a quick `Send only` toggle when a CLI is missing, and a transparent one-click `Install CLI` action for Antigravity (`agy`); redesigned Settings → Connections into scalable collapsible accordion rows.
- **Reasoning effort (`--effort`)**: added per-assistant reasoning effort settings (`ProviderSettings.Effort`), side-by-side Model + Effort pickers in Connections and skill cards, and `agent-rally-cli ask --effort` override across Codex, Antigravity, and Claude Code.
- **Default same-origin auto-resume, ephemeral one-shots & workflow templates**: project tasks now auto-resume the latest matching same-origin session by default (with `--new-session` to start fresh); disposable turns (`--no-project`, `--review`, `--no-save`) run ephemerally (`codex --ephemeral`, `claude --no-session-persistence`, best-effort `agy conversations clean`); rewrote managed skill templates around independent opinions, delegated edits + iterative fixes, and bounded multi-AI consensus discussions, plus improved Codex transient stream-error recovery and network error classification.
- **Unified recipient native session cleanup on delete & clear**: deleting a conversation/group or clearing history (including via Uninstall & clean up) now removes both `AgentRally.db` records and the corresponding recipient AI's native session data (`codex delete --force`, `agy conversations clean --yes` plus `~/.gemini/antigravity-cli/brain/<uuid>`, and exact-UUID file cleanup under `~/.claude` for Claude Code), while leaving original host chats and project files untouched and reporting any non-blocking cleanup failures in the UI.
- Full notes: [docs/V0.8.7.md](docs/V0.8.7.md)

## [0.8.6]

- **Reading & filtering UX**: preserve scroll position on same-session refresh (with near-bottom auto-follow), one-click raw Markdown copy on every non-empty assistant answer header, 5-level `Access` filter (`read-only` / `file-edit` / `workspace-write` / `sandbox-shell` / `full-access`), unified safe Explorer directory opening (`UseShellExecute = false`), and early exit for task-stop polling.
- **Same-origin auto-resume**: added `agent-rally-cli ask --resume-last` (matching same host conversation, target, directory, and access mode with strict permission isolation and safe new-session fallback) and read-only `agent-rally-cli sessions --recent --json`, with updated skill templates.
- **SQLite summaries, pagination & performance**: sidebar now queries lightweight SQLite summaries without loading full bodies; long sessions paginate by stable `(started, id)` cursor with scroll-up loading and search-hit jump; added bounded LRU `MarkdownCache` and cancellable on-demand answer rendering, plus 1k / 10k / 100k synthetic benchmarks (`Checks --perf`).
- **Unified multi-agent adapter layer & desktop decoupling**: introduced `AgentDescriptor` + `IAgentAdapter` + `IAgentStreamParser` + `AgentRegistry`, generalized `ProviderSettings.SandboxShell` with legacy `ClaudeSandboxShell` migration, abstracted `PlatformDirectoryOpener`, split `Settings`/`Setup` into pure `SettingsLogic` + per-page data-driven panels, and added Adapter Contract Tests with a dynamically registered virtual adapter proof.
- Full notes: [docs/V0.8.6.md](docs/V0.8.6.md)

## [0.8.5]

- **WPF native Markdown reading** (`AgentRally.Markdown` + `Desktop/MarkdownView.cs`), project-scoped `file:///` folder links, per-stage idle timeout & task stop (`Ctrl+C` / desktop button), `full-access` mode, and Windows 11 AppContainer PowerShell sandbox (`mcp__agentrally__shell`) for Claude Code.
- Full notes: [docs/V0.8.5.md](docs/V0.8.5.md)

## [0.8.4]

- Delegation policy refinements, model discovery improvements, and desktop polish.
- Full notes: [docs/V0.8.4.md](docs/V0.8.4.md)

## [0.8.3]

- Claude Code support, multi-assistant skill routing, and setup guide enhancements.
- Full notes: [docs/V0.8.3.md](docs/V0.8.3.md)

## [0.8.2]

- System tray controls, portable launcher hardening, and UI refinements.
- Full notes: [docs/V0.8.2.md](docs/V0.8.2.md)

## [0.8.1]

- History viewer and CLI reliability updates.
- Full notes: [docs/V0.8.1.md](docs/V0.8.1.md)

## [0.8.0]

- Conversation tree management, project grouping, folders, pinning, search, and Markdown export.
- Full notes: [docs/V0.8.md](docs/V0.8.md)
