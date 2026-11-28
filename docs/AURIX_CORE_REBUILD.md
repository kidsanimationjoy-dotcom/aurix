# AURIX Core Rebuild — Computer Copilot First

Status: implementation in progress. The target experience below is not a claim that every capability is complete.

## Product reset

The primary product is a reliable Windows computer copilot. The character, voice and animation support that experience; they are not substitutes for it. AURIX must not respond to ambient noise with canned acknowledgements, and must never claim that a task succeeded before verifying the result.

## Implemented in the current rebuild branch

- Hands-free activation no longer requires a clap. AURIX listens for the narrow local wake grammar and opens one-command dictation only after an accepted wake phrase.
- Removed the canned “Yes, boss” greeting. The assistant prompt requests a natural, calm, confident personality and bounded follow-up context.
- Added Voice Studio: enumerate enabled English Windows voices, prioritize female options, preview the selected voice, tune rate/volume and save the preference. Startup uses the saved selection or prefers an available English female voice; if no female voice is installed, it reports the limitation.
- Spoken output removes Markdown markers, code blocks and raw URLs before sending text to Windows speech synthesis. This improves readability but does not change the underlying TTS engine quality.
- Replaced the flattened male PNG with an original layered female vector companion. Its head, arms, legs, eyes and mouth have independent transforms; it is compact, descends from above on every wake phrase, tracks the desktop pointer with its gaze and can roam with a simple walking cycle.
- Expanded desktop interaction to exact visible window titles using `window:<title>`. In addition to buttons and editable fields, the AI planner can propose activation of named tabs, menu items, links, list items, checkboxes and radio buttons exposed by Windows UI Automation. Every target must be unique, exact and revalidated after approval.
- Added a restricted keyboard shortcut action (e.g. Ctrl+S, Ctrl+F, Ctrl+Z, F5) that requires explicit user wording and a fresh approval, re-resolves the exact target and verifies that window is the foreground window before sending the shortcut.
- Added bounded text-file listing and reading within the current user's Desktop/Documents folders. Listing only shows top-level `.txt` names and metadata; reading one exact `.txt` file requires approval, is size-limited, blocks credential-like filenames and refuses reparse points.
- Expanded AURIX Studio's OBS WebSocket v5 control room with scenes, streaming/recording controls, audio input mute and conservative 0–200% volume adjustment, scene-source visibility, Studio Mode, configurable transition selection/duration, and preview-to-program transition. The app checks OBS state after a change.
- Added a lower-third overlay workflow in Studio: enter a title/subtitle, choose Azure/Gold/Graphite, preview text, generate a local HTML file with HTML-encoded user content, add it as an OBS Browser Source in a selected scene, and verify the new source is present and enabled.
- Added a read-only OBS performance page for CPU, memory, available recording disk, active render FPS, average frame-render time and skipped-frame counters.

## Current limitations that remain

- AURIX still needs a configured local AI provider (OpenJarvis, Ollama with a model, or a paired Codex provider) to reason conversationally and propose AI-driven tasks. The desktop app does not ship a cloud AI model.
- General window control remains limited to controls exposed by Windows UI Automation and the restricted foreground shortcut list. This is not yet universal screenshot understanding, unrestricted coordinate input or complete control of every application.
- The Studio module currently controls OBS locally. Twitch OAuth/chat moderation, Discord bot integration, Twitch OAuth/chat moderation, Discord bot integration, advanced overlay packs, stream analytics history/dashboards and cross-service creator workflows remain separate integrations and are not included yet.
- The companion's mouth movement is a simple speech animation, not phoneme-accurate lip-sync. Pointer gaze is not semantic recognition of every object on screen.
- Voice quality depends on voices installed in Windows. Voice Studio can preview and select them but does not manufacture a neural voice if the machine only has basic SAPI voices.
- Wake phrase reliability, the installed voice's clarity, OBS behavior and animation smoothness still need testing on the user's actual Windows PC.
## Non-negotiable experience

- A user can type a request even when the microphone is unavailable.
- AURIX answers ordinary questions conversationally through a configured AI provider. If no provider is available, it explains the missing connection and offers a useful local fallback; it never loops a canned phrase.
- For computer tasks, AURIX follows Observe → Understand → Plan → Preview → Approve → Act → Verify → Report.
- The task timeline displays the current step, target application/window, approval state, progress, result and any error.
- The emergency stop cancels queued and cancellable in-progress work.
- Every operation is scoped to the signed-in Windows user's session. No covert remote control, permission bypass, credential extraction or hidden persistence.

## Priority 0 — Make the assistant useful

1. Separate conversational answers from computer-action proposals.
2. Add provider health checks and a visible selected-provider status. Do not silently swallow provider errors.
3. Maintain bounded conversation context for follow-up questions; expose clear-chat and local memory controls.
4. Remove automatic acknowledgements triggered by arbitrary sound or recognizer events.
5. Add typed-command fallback everywhere voice is offered.
6. Report precise failures: provider unavailable, microphone unavailable, unsupported task, target not found, approval declined, execution failed, verification failed.

Acceptance tests:
- Asking a general question produces a meaningful answer from the selected provider, not a default phrase.
- An unavailable provider produces an actionable error, not a fake answer.
- Background noise alone produces no spoken response and no task.
- Follow-up questions retain the current conversation context until cleared.

## Priority 1 — Reliable computer-use engine

Build a provider-independent computer-use layer around small, testable interfaces:

- IDesktopObserver: enumerate visible windows and inspect supported UI Automation trees; screenshot observation only with a clear user permission and visible indicator.
- IDesktopPlanner: convert a user request into a typed, schema-validated plan. The model proposes; deterministic policy validates.
- IDesktopPolicy: enforce app/window scope, action allowlists, approval requirements and deny rules.
- IDesktopExecutor: execute supported UI Automation patterns and explicit file operations; never execute model-generated shell/code.
- IDesktopVerifier: re-observe the target and verify the requested state change.
- ITaskJournal: record action kind, target, timestamps, approval and outcome without storing secrets or raw microphone audio.

Initial app workflow scope:
- Open and switch between supported applications.
- Inspect visible windows and accessible controls.
- Interact with uniquely identified UI Automation buttons and editable fields in supported applications.
- Create, read, rename and organize files only inside user-selected, explicitly granted folders. Deletion and overwrite require a separate confirmation and recoverability check.
- Browser workflows must use a visible browser window and supported UI Automation or an explicitly connected official integration.
- Multi-step tasks show a preview and progress. If a step cannot be verified, stop and say so.

Never claim broad arbitrary desktop control until the capability exists and is tested on real Windows hardware. Never bypass UAC, secure desktop, sign-in, MFA, app permissions or platform restrictions. High-impact actions (send, publish, purchase, transfer, delete, overwrite, install, security settings) require a fresh final approval.

Acceptance tests:
- A user asks AURIX to open Calculator, calculate a supplied expression, and report the displayed result; each step is executed and independently verified.
- A user asks AURIX to create a named file in a selected folder; the exact path and contents are previewed, approval is required, and the created file is read back for verification.
- Missing or ambiguous controls fail closed with an understandable explanation.
- Cancellation stops remaining steps and is visible in the task timeline.
- The audit log contains outcomes but no passwords, tokens, dictated secrets or ambient audio.

## Priority 2 — Voice that behaves correctly

- Add explicit input-device selection and a live input-level meter.
- Add push-to-talk as the reliable default; hands-free wake phrase is a separate opt-in.
- Use a narrow wake-only recognizer while idle. Open one-command dictation only after a confirmed wake phrase; then return to wake-only mode.
- Add configurable wake sensitivity, a short cooldown and confidence threshold. Noise, music and unrelated speech must not trigger a response.
- Never speak a repetitive "Yes boss" acknowledgement on a timer or for every detected sound.
- Provide a visible listening state, mute/stop control, microphone test, permission diagnostics and a typed fallback.
- Do not save ambient recordings or upload audio without a clearly disclosed, user-selected provider flow.

Acceptance tests:
- Ten minutes of representative room noise with no wake phrase produces zero spoken replies and zero actions.
- A valid wake phrase starts one command capture; after one response, the recognizer returns to standby.
- Microphone removal/permission denial is reported and does not crash the app.

## Priority 3 — Female companion redesign

Replace the current large flattened male artwork with an original, compact female character. Do not imitate another product's copyrighted character or assets.

- Default compact footprint approximately 120–160 device-independent pixels tall; user-adjustable scale and hide/show.
- Use a layered/rigged 2D or 3D character renderer so head, eyes, mouth, torso, upper/lower arms and hands can animate independently.
- Idle animation: subtle breathing, blinking, gaze shifts and small posture adjustments.
- Interaction animation: listening gaze, thinking pose, speech-synchronised mouth movement, natural arm/hand gestures, approval-needed and completion reactions.
- Avoid constant motion; respect reduced-motion and battery/performance settings.
- Keep the assistant workspace and task status usable when the character is hidden.

Acceptance tests:
- The character is visibly smaller than the current 320x506 overlay and does not cover essential controls.
- Arms/hands and facial features move independently; a single flattened image bobbing is not considered complete.
- Animation pauses or reduces when hidden, idle for a configured period, or reduced-motion is enabled.

## Priority 4 — Natural female voice

- Enumerate installed Windows voices and allow a voice preview before selection.
- Prefer a natural installed female voice where available; clearly disclose if only a basic system voice is installed.
- Add speech rate, volume and voice selection settings.
- Do not hard-code a single voice name that may not exist on another PC.
- Support interruption/stop-speaking and never overlap multiple TTS responses.

## Delivery gates

Each priority must be delivered as a separate reviewed change with tests and a Windows x64 artifact built from the reviewed commit. The release notes must distinguish implemented, partially implemented and planned capabilities. Do not call AURIX complete until the acceptance tests pass on a real Windows device.

## First implementation order

1. Diagnose and repair the existing conversational AI path and its error reporting.
2. Replace sound-triggered acknowledgements with strict push-to-talk / wake-state handling.
3. Expand the verified desktop action engine with one complete end-to-end workflow and read-back verification.
4. Add the task timeline and visible approvals.
5. Replace the character renderer and artwork.
6. Add the female voice selector and animation polish.
