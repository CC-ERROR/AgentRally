# Changelog

All notable changes to AgentRally are documented in this file. Detailed per-release notes remain available under [`docs/`](docs/).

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
