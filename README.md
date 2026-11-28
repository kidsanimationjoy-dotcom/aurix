# AURIX

**A male anime-style AI companion that lives on Windows and helps operate the computer.**

AURIX combines an expressive desktop character, a consistent conversational personality, voice interaction, screen awareness and permission-based Windows computer control. The broader AURIX AI workspace and specialist integrations remain part of the product, but the desktop companion is the defining experience.

This repository is the independent AURIX project. It is separate from the AURIX-REA investigation-console repository.

## Core product direction

- **Character first:** original male anime character with a distinctive full-body design, expressive face, animated movement, gestures and speech-synchronised mouth motion.
- **Personality:** confident, witty, playful, intelligent and dependable; configurable without becoming repetitive or intrusive.
- **Desktop presence:** transparent overlay, idle animation, automatic idle roaming between four corners of the primary display's work area, a visible pause/resume control and saved placement. Window-aware movement, cursor gaze and full multi-monitor roaming remain planned.
- **Voice:** opt-in wake phrase, natural conversation, speech output, interruption, microphone diagnostics and visible privacy state.
- **Computer control:** supported Windows application launching, read-only window/control inspection, explicitly named approval-gated UI Automation in supported apps, new .txt file creation in Desktop/Documents without overwriting, and stoppable multi-step task execution.
- **Safety and trust:** scoped permissions, approval for sensitive actions, transparent activity history, privacy controls and emergency stop.
- **Optional integrations:** OBS, Twitch, Discord and other services are secondary modules, not the product's identity.

AURIX owns character state, task planning, permissions, execution records, user-controlled memory and the desktop experience. Provider systems are replaceable adapters.

## First principle: no false integrations

AURIX must distinguish:
1. a native AURIX feature;
2. a feature provided by a locally installed companion;
3. a feature delivered by a connected provider account;
4. a planned feature.

A model product is not automatically an embeddable API. Subscription sign-in is not permission to extract or relay private credentials. AURIX must not claim to have recovered private model weights, internal prompts or inaccessible server code.

## Documentation

- [Anime desktop companion production specification](docs/ANIME_DESKTOP_COMPANION_SPEC.md)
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

- **Windows companion:** native WPF shell and transparent character overlay, with a replaceable character renderer.
- **Character runtime:** original rigged 2D character first; evaluate 3D/Live2D runtimes only after licensing, offline operation and performance checks.
- **AI workspace:** React + TypeScript for broader project, research, coding and media workflows.
- **Agent integrations:** MCP and ACP adapters where supported, plus provider-specific official CLI/SDK adapters.
- **Storage:** local SQLite and project files initially; optional encrypted sync later.
- **Execution:** scoped workspaces, least-privilege permissions, approvals for sensitive actions, audit logs and emergency stop.

## Current verified baseline

The existing Windows companion retains its bounded WPF task engine, tray controls, opt-in local wake listening, limited application launcher, read-only window/control inspection, approval-gated UI Automation and local task audit log. The current production branch now embeds the user-selected full-body AURIX anime artwork as a transparent PNG and renders it in a topmost, non-activating WPF desktop overlay. The old vector placeholder is no longer the active character art. The overlay provides whole-body floating, gentle breathing, sway and state-based aura changes. The illustration is a single flattened pose, so independent facial expressions, true phoneme-level lip-sync, articulated gestures, dragging/roaming, edge docking and multi-monitor-aware placement are not implemented yet.

The latest previously documented Windows preview is described in [launch readiness](docs/LAUNCH_READINESS.md). Its unsigned preview artifact is not a trusted signed release; do not disable SmartScreen or Microsoft Defender to run it. Each new release must be built from the exact reviewed commit and manually tested on Windows hardware.

## Legal and technical note

AURIX may independently implement similar user-facing capabilities and reuse code only where the upstream licence permits it. Reused dependencies, components, skills, plugins and models must retain applicable notices, comply with provider terms and be reviewed before use.