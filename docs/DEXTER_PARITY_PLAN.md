# AURIX Dexter-class Copilot Upgrade

Status: **implementation target / not yet shipped**

This document translates the user's reference video and Dexter Copilot's public product description into an independent AURIX product plan. It is not a claim that the listed capabilities already exist.

## Reference review

The supplied 23-second video shows the Dexter Copilot desktop application on a Windows monitor. The visible app uses a dark desktop workspace, a compact left navigation rail, a central assistant/work area and a small animated character/assistant mark. The video is too short and the screen text too small to verify every operation shown. The video is a visual reference, not source code or permission to copy Dexter's branding, assets, text, or implementation.

Dexter's public site describes a streamer-focused copilot with:
- OBS scene/source/audio control and stream start/stop workflows.
- Twitch chat moderation, commands, polls, giveaways, timers and audience engagement.
- Stream overlays, widgets and scene design.
- Multi-app voice workflows, browser research, links, notes/reminders, music and email drafting.
- Post-stream summaries, highlights, chat/activity analysis and recommendations.

Public product claims are not proof that every feature is generally available or works in every environment. Integrations must be verified against official APIs and tested with real connected accounts.

## AURIX product goal

AURIX should become a **general desktop copilot with a creator/streamer operating mode**. It should retain its own identity and local-first safety model while delivering the same broad categories of user-facing capability.

### Visual direction

Create an original AURIX interface inspired by the reference's overall interaction pattern, not a pixel-copy:
- Dark, cinematic desktop workspace with restrained electric-blue/cyan accents.
- Compact left navigation: Home, Assistant, Computer, Stream Studio, Chat & Community, Automations, Research, Activity, Settings.
- Main area centred on the live task/conversation, with a small AURIX animated avatar/orb that reacts to idle, listening, thinking, acting, approval-needed and completed states.
- A persistent command composer supporting typed commands and voice.
- Clear connected-service status (OBS, Twitch, Discord, browser, local AI) and a visible microphone/listening indicator.
- When idle, keep the compact AURIX orb hidden/quiet according to the user's chosen wake setting. On wake, show the centred liquid-light orb; opening the full app reveals the workspace.
- Show task steps and results rather than pretending that a command succeeded. Provide a persistent stop control.

### Capability matrix

| Area | Current verified AURIX baseline | Target |
|---|---|---|
| Voice | Opt-in local wake phrase, one-command dictation, local speech; real-device reliability still needs testing | Reliable wake/voice lifecycle, device selector, input meter, adjustable sensitivity, push-to-talk and text fallback |
| PC control | Allowlisted app launch, window inspection, limited UI Automation and approval-gated actions | Broader permission-scoped app control, file workflows, window management, browser workflows and read-back verification |
| OBS | No OBS integration documented as implemented | Connect to a locally enabled OBS WebSocket endpoint; inspect scenes/sources; switch scenes; mute/adjust selected audio; manage recording; require explicit confirmation before going live or changing broadcast state |
| Twitch | No Twitch integration documented as implemented | Official OAuth connection with minimum scopes; chat reading; user-defined moderation rules; commands, polls, giveaways and timers; confirmations for bans/timeouts and public-facing actions |
| Discord / community | App launching only; no bot integration documented as implemented | Official bot/OAuth integration; draft announcements and post only to user-selected channels after preview/approval |
| Stream design | No live OBS scene designer documented as implemented | Generate original scene/overlay/widget layouts, preview, revise, then explicitly add to OBS |
| Research | Existing REA and provider workflows exist in the web workspace; native streamer research not verified | Current web research with source links, concise spoken answers and browser handoff |
| Analytics | No Twitch post-stream analytics integration documented as implemented | Import authorised stream/chat metrics, highlight timeline, engagement summary and actionable recommendations |
| Automations | Existing local task runner is bounded | User-authored workflows, schedules, triggers, dry-run, approval policies, execution history and pause/stop |
| Personalisation | Existing provider/profile concepts in web workspace | Voice/tone, verbosity, preferred workflows, stream brand and safety preferences |

## Architecture and implementation sequence

### Phase A — Desktop experience foundation
1. Refactor the WPF shell into the AURIX workspace layout described above.
2. Add a typed/voice command composer and a task timeline with states: queued, planning, awaiting approval, running, verifying, completed, failed, cancelled.
3. Reuse the existing orb as the listening/attention surface; do not replace it with an always-visible full-screen animation.
4. Add microphone diagnostics: selected input device, live level meter, permission/readiness status and sensitivity control. Listening must be visibly opt-in and stoppable.

Acceptance:
- Idle state is quiet and follows the saved wake preference.
- Wake shows the orb centred on the primary display and the full workspace remains available on demand.
- Every action displays its actual state and never claims completion without verification.
- Emergency stop cancels queued and running cancellable steps.

### Phase B — OBS integration
1. Implement an isolated OBS WebSocket v5 client using .NET WebSocket APIs.
2. Require the user to enable OBS WebSocket locally and explicitly enter/confirm endpoint and password. Store secrets using Windows DPAPI; never log them.
3. Authenticate using the documented OBS challenge-response protocol.
4. Add read-only connection health, version, scene list, source list and stream/recording status first.
5. Add narrow actions: switch scene, set source visibility, mute/unmute selected audio, set volume, start/stop recording.
6. Treat Start Streaming, Stop Streaming, and any action that changes a live broadcast as high-impact: show the exact action and target, ask for confirmation, then verify status from OBS.
7. Handle disconnects, timeouts, stale scene/source names and OBS not running without crashing AURIX.

Acceptance:
- Unit tests cover challenge authentication, malformed responses, timeout/disconnect, unknown request types and confirmation gating.
- Integration tests use a local OBS test instance where available.
- No OBS action is reported successful until OBS returns success and the relevant state is re-read.

### Phase C — Twitch and community integrations
1. Use official Twitch OAuth and only request scopes needed for selected features.
2. Start with read-only channel/chat status, then user-configured chat commands and polls.
3. Add moderation as explicit, configurable rules with a visible action log. High-impact bans/timeouts require user approval unless the user deliberately enables a narrowly scoped rule with clear limits.
4. Discord uses a user-created bot/app with explicit server/channel selection. Public posts are previewed and approved.
5. Keep credentials encrypted per Windows user and provide disconnect/revoke controls.

Acceptance:
- No password collection, credential scraping, hidden browser sessions or bypassing service permissions.
- Clear per-service permissions, connected identity and last-sync state.
- Public messages and moderation actions are auditable and attributable.

### Phase D — Stream design and analytics
1. Generate original scene/overlay/widget plans using AURIX's own visual language.
2. Preview before applying; never overwrite an existing OBS scene without a backup/restore point and explicit approval.
3. Read only authorised stream metrics and chat events.
4. Produce a post-stream report with timestamps, evidence and uncertainty labels; distinguish measured viewer/chat data from AI interpretation.

### Phase E — Cross-app desktop copilot
1. Extend the current bounded UI Automation engine through per-app adapters.
2. Add supported browser, media, calendar and email integrations through official APIs or documented UI Automation.
3. Multi-app commands become visible plans with exact targets and per-step verification.
4. Sensitive actions (sending, publishing, purchasing, deleting, changing security settings) require a final preview and explicit confirmation.
5. Never bypass UAC, secure desktop, app permission prompts, login/MFA, platform rate limits or user consent.

## Security and privacy requirements

- Local wake listening is opt-in, clearly indicated, and can be stopped from the tray or workspace.
- Do not save ambient audio. Do not upload audio unless the user explicitly selects a provider/workflow that requires it and is told what is sent.
- Use least-privilege OAuth scopes and DPAPI-protected local secrets.
- No hidden control, persistence, credential extraction, or remote access without explicit pairing and authorisation.
- Require approval for public, financial, destructive, security-sensitive or live-broadcast actions.
- Keep an audit trail of action type, target service/app, time, approval and verified outcome; do not log passwords, tokens, private message contents or sensitive form values.
- Every connected service must have a disconnect/revoke option.
- Clearly label each capability as Native, Connected integration, Local companion, or Planned.

## Release gates

A feature is not "done" because its UI exists. Each integration needs:
1. Unit tests for parsing, permission rules and failure handling.
2. Integration tests against a local/mock service.
3. Windows build and regression tests.
4. Manual test on a real Windows laptop with the actual microphone and target apps.
5. A user-facing permission/connection flow and troubleshooting guidance.
6. A release artifact built from the exact tested commit.

## Source references

- Dexter Copilot official product site: https://dextercopilot.ai/
- Dexter product/feature overview: https://www.dexterai.org/
- Dexter Terms (service scope and early-access caveat): https://dextercopilot.ai/terms
- OBS WebSocket documentation: https://obsproject.com/kb/remote-control-guide
- Twitch developer documentation: https://dev.twitch.tv/docs/
- Discord developer documentation: https://discord.com/developers/docs/intro

## Current status snapshot

The existing AURIX Windows README and architecture docs describe a real WPF companion, opt-in local wake listening, a limited application allowlist, read-only window/control inspection, approval-gated UI Automation and local AI task proposals. They explicitly describe the current desktop companion as a bounded assistant, not a general-purpose autonomous desktop agent. OBS, Twitch chat, Discord bot control, scene design and stream analytics are not documented as implemented in the Windows companion. This plan must be delivered incrementally and must not be represented as a finished feature set.
