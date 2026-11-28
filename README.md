# AURIX

**An independent, local-first, multi-engine AI workspace.**

AURIX brings together conversational AI, research, coding agents, creative media, interactive 3D website creation, skills, plugins, tools and evidence-led application investigation.

This repository is the independent AURIX project. It is separate from the AURIX-REA investigation-console repository.

## Product direction

AURIX uses specialist systems instead of pretending one model is best at every task:

- **OpenAI / ChatGPT / Codex:** optional high-level reasoning, review and local coding-agent integration. Prefer supported ChatGPT sign-in for eligible open-source/local usage; do not require an API key as the default.
- **Claude:** coding-agent workflows and Claude Code interoperability through authorised official routes.
- **Grok:** general conversation and research where authorised; Grok Build as a local coding-agent companion.
- **Higgsfield:** image, video, audio and supported 3D media workflows through its official CLI, MCP or API.
- **21st.dev:** component discovery, design workflows, UI drafting where enabled, themes and publishing.
- **REA:** local, evidence-backed reverse engineering of authorised applications, websites and binaries.

AURIX owns task routing, projects, memory, skills, plugins, tools, permissions, execution records and the user experience. Provider systems are replaceable adapters.

## First principle: no false integrations

AURIX must distinguish:
1. a native AURIX feature;
2. a feature provided by a locally installed companion;
3. a feature delivered by a connected provider account;
4. a planned feature.

A model product is not automatically an embeddable API. Subscription sign-in is not permission to extract or relay private credentials. AURIX must not claim to have recovered private model weights, internal prompts or inaccessible server code.

## Documentation

- [Windows code-signing policy and current status](docs/CODE_SIGNING_POLICY.md)
- [Windows release handoff checklist](docs/WINDOWS_RELEASE_HANDOFF.md)

- [AURIX launch readiness and release gates](docs/LAUNCH_READINESS.md)

- [Windows desktop architecture and limits](docs/WINDOWS_DESKTOP_ARCHITECTURE.md)

- [Windows desktop companion guide](windows/Aurix.Desktop/README.md)
- [Dexter-class copilot upgrade plan and reference review](docs/DEXTER_PARITY_PLAN.md)

- [Complete feature catalogue](docs/FEATURE_CATALOG.md)
- [System architecture](docs/ARCHITECTURE.md)
- [Provider and authentication matrix](docs/PROVIDER_MATRIX.md)
- [Unified skills and plugin system](docs/EXTENSIONS.md)
- [3D website studio](docs/3D_WEBSITE_STUDIO.md)
- [Implementation roadmap and acceptance tests](docs/ROADMAP.md)
- [Phase 2 orchestration contract](docs/PHASE_2_CONTRACT.md)
- [Phase 2 implementation notes](docs/PHASE_2_IMPLEMENTATION.md)
- [Official Codex CLI local integration](docs/CODEX_LOCAL_INTEGRATION.md)
- [Stanford OpenJarvis primary AI integration](docs/OPENJARVIS-INTEGRATION.md)

## Initial technical direction

- **Desktop/local-first shell:** local companion processes and user-owned project folders.
- **Web UI:** React + TypeScript. Reuse proven patterns from existing projects, but do not blindly copy the AURIX-REA investigation console.
- **3D:** Three.js + React Three Fiber, GLB/GLTF asset support and an accessible non-3D fallback.
- **Agent integrations:** MCP and ACP adapters where supported, plus provider-specific official CLI/SDK adapters.
- **Storage:** local SQLite and project files initially; optional encrypted sync later.
- **Execution:** scoped workspaces, least-privilege permissions, approvals for sensitive actions, audit logs and emergency stop.

## Current status

**Windows desktop preview (November 27, 2026):** the latest verified build is [Windows workflow run 46038661597](https://github.com/kidsanimationjoy-dotcom/aurix/actions/runs/46038661597). All 13 Windows workflow steps passed, including native compilation, desktop policy tests, the read-only readiness diagnostic, package contents/checksum validation, portable ZIP upload and unsigned MSIX validation. This workflow built PR #49's reviewed source tree immediately before it was merged into `main` as `7ebd83d2bacff89738800d18f00c2337f6810e3f`. [Download the AURIX-Windows-x64 preview artifact](https://github.com/kidsanimationjoy-dotcom/aurix/actions/runs/46038661597/artifacts/15219442256). Its GitHub artifact ZIP digest is `sha256:e17a87700fb5776f6e7215c275a8e248e91b9fca31264ce2ecbd8449ffe4915c`. The [unsigned MSIX validation artifact](https://github.com/kidsanimationjoy-dotcom/aurix/actions/runs/46038661597/artifacts/15219392178) is also available for packaging review only. **Neither artifact is a trusted signed release or a public-launch installer. Do not disable SmartScreen or Microsoft Defender to run it.** See [launch readiness](docs/LAUNCH_READINESS.md), [release handoff](docs/WINDOWS_RELEASE_HANDOFF.md) and [code-signing policy](docs/CODE_SIGNING_POLICY.md).

The Phase 0–1 application source is tracked and its clean-source CI verifies dependency installation, TypeScript checks, unit tests, production build and browser smoke tests.

The local Task Center supports project-scoped Codex coding tasks through the official Codex CLI when the companion is paired, the user has signed in, the selected project folder passes local preflight validation, and AURIX has passed a fresh OS sandbox verification. Codex command and file-change requests pause for one-time approval cards showing the exact command, working folder and proposed changes. Network access and persistent folder-root grants are refused. Pending approval requests expire and are declined automatically. Specialist agent profiles support user-defined instructions and per-agent terminal/file-write restrictions; each task uses a saved profile snapshot. These policies do not permit network access.

The source also includes local REA investigation through the companion for explicitly approved application and browser targets, and Higgsfield media workflows through its official CLI with account status, model discovery, fresh credit estimates and confirmation before credit-consuming generation. Claude, Grok and 21st.dev currently expose interface-only adapters, not live provider execution. AURIX is not yet deployed, and CI does not establish that a user's provider account is connected.

The native Windows companion provides tray, opt-in local wake-word listening, bounded application launching, read-only window/control inspection, approval-gated named UI Automation, Microsoft Defender status/confirmed quick scan, emergency stop, reversible startup and a privacy-limited local audit log. Voice requests outside the documented desktop command grammar can use the paired local Codex CLI for AI conversation and bounded desktop-action proposals, with local speech synthesis; pairing tokens are protected with Windows DPAPI and conversation context is session-memory-only. AURIX strictly validates proposed plans and asks for whole-plan approval; button clicks and text entry require separate approvals. AI-proposed UI mutations are currently restricted to Notepad, not browsers or messaging clients. The companion remains a bounded desktop assistant, not a general-purpose autonomous AI desktop agent.
## Legal and technical note

AURIX may independently implement similar user-facing capabilities and reuse code only where the upstream licence permits it. Reused dependencies, components, skills, plugins and models must retain applicable notices, comply with provider terms and be reviewed before use.
