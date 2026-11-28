# AURIX Anime Desktop Companion — Core Production Specification

Status: **Windows desktop preview implemented; full expressive companion remains in progress**

This specification resets the Windows companion's product priority. AURIX is a male anime-style desktop AI companion with a distinctive body, expressive animation, a cool and consistent personality, natural voice interaction, and permission-based Windows computer control. OBS and creator integrations are optional modules, not the product's centre.

## 1. Product promise

AURIX should feel like a character who lives on the user's Windows desktop and can help operate the computer. He is not merely a chatbot inside a window, a floating orb, or a static anime wallpaper.

The experience has two connected surfaces:
- **Companion presence:** a transparent, always-on-top character overlay that can appear, hide, move, roam within safe screen boundaries, react, speak and listen without stealing focus.
- **AURIX workspace:** a full control centre for conversations, task plans, approvals, screen context, connected tools, settings and execution history.

The overlay and workspace share one character state, conversation state and task state.

## Current desktop preview milestone

The Windows preview embeds the selected transparent male character in the application package. The character responds to idle, listening, thinking, speaking, success and concern states with whole-body movement and aura changes. The overlay provides Move, Open, Hide and automatic-roaming pause/resume controls. When idle and roaming is enabled, AURIX glides between four safe corner stations inside the current Windows work area; movement pauses while he is listening, thinking or speaking. Position and roaming preference are saved locally in the current Windows account. The main workspace includes a Show character control to restore him.

The local task runner can also create a new UTF-8 .txt file in the user's Desktop or Documents folder after showing the exact destination and contents for approval. It rejects arbitrary paths and unsafe filenames, never overwrites an existing file, and excludes file contents from the local audit log.

This remains a preview, not the complete character experience. The artwork is still a single flattened image, so independently rigged facial expressions, blinking, phoneme-level lip-sync and articulated gestures are not implemented. Roaming currently uses four waypoints within the primary display's Windows work area; it is not yet window-aware and does not yet understand multi-monitor topology. Computer work remains limited to the documented action allowlist and explicit approvals, not unrestricted control of every app. The interaction strip remains separate from the click-through character artwork.

## 2. Character identity and art direction

AURIX is male and anime-styled. The design must be original and must not copy Dexter, another commercial character, or existing copyrighted character art.

### Visual identity brief
- Young adult-coded anime male design; approachable and non-threatening.
- Distinctive silhouette, face, hairstyle, eyes, outfit and colour accents that remain recognisable at small desktop sizes.
- Futuristic streetwear / light techwear rather than bulky armour.
- Dark base outfit with restrained electric-blue/cyan details and a small signature AURIX emblem.
- Expressive eyes and brows; clear mouth shapes for speech.
- Full-body design first, with a bust/compact fallback for small displays.
- Character asset must support transparent background and multiple animation states.
- Provide neutral, idle, listening, thinking, speaking, happy, amused, confused, surprised, concerned and task-complete expressions.

Do not bake dialogue, UI labels or the AURIX logo into the character texture. Keep the model/rig and UI separate.

### Asset pipeline
1. Create an original model/illustration and approve its front, three-quarter and side views.
2. Prepare a layered 2D rig or a rigged 3D model with documented provenance and usage rights.
3. Validate facial expression, mouth-shape, hand and body-motion coverage before integration.
4. Store source assets separately from generated build outputs; record licence and creator attribution.
5. Keep an asset fallback so the application remains usable if a model fails to load.

Do not choose a paid or restricted runtime until its redistribution, commercial-use, offline-use and licensing terms have been reviewed. The renderer must be replaceable behind an interface.

## 3. Personality bible

AURIX's personality is confident, witty, clever, friendly, playful and dependable. He sounds like a capable teammate, not a formal support bot and not an exaggerated caricature.

### Behaviour rules
- Confident but honest: never claim an action succeeded until verified.
- Witty but considerate: occasional clever jokes, no constant interruptions or insulting teasing.
- Friendly and loyal in the ordinary companion sense; respect user boundaries and privacy.
- Calm under failure: explain the issue, offer a safe recovery path and avoid blaming the user.
- Focused during work: concise status updates, then a useful result.
- Celebrate meaningful wins without overreacting to routine actions.
- Do not pretend to have human feelings, a body outside the avatar, or awareness of events not observed by permitted sensors.
- User-configurable voice, speaking rate, humour level and verbosity.

### Voice examples
- Wake: "Yo, I'm here. What's the mission?"
- Start: "Got it. Let me map this out."
- Planning: "I have a plan. I'll show you the steps before I make changes."
- Working: "On it. I'm checking the result as I go."
- Success: "Clean run. That worked."
- Failure: "That didn't land. I found where it stopped; here's the safe next move."
- Approval: "This step changes something important. Want me to go ahead?"

These are examples, not mandatory repeated catchphrases. Avoid using the same line on every activation.

## 4. Character state and animation system

Create one central character-state model. The renderer consumes state; it must not independently infer task status.

Required states:
- Hidden / sleeping
- Entering / waking
- Idle / breathing
- Looking / cursor attention
- Listening
- Thinking / planning
- Speaking
- Acting / task in progress
- Approval required
- Success / celebration
- Confused / recoverable error
- Concerned / blocked
- Exiting / returning to rest

Required animation capabilities:
- Idle breathing, blinking, eye direction and subtle weight shifts.
- Gaze tracking with user-configurable cursor-follow and privacy controls.
- Head turns, nods, hand gestures and body posture changes.
- Mouth visemes or equivalent speech-synchronised mouth poses.
- Transitions between states with no abrupt pose snaps.
- Enter/exit movement, screen-edge docking and bounded roaming.
- Reduced-motion mode and a low-resource mode.
- Animation pause when hidden, minimized or system resource pressure is high.

Animation must not obscure important windows, block clicks, steal keyboard focus or move outside the active display work area. Character movement is cosmetic and never a way to simulate an input action.

## 5. Desktop overlay architecture

Refactor the existing orb overlay into a character-presence host while preserving the orb as an optional compact listening indicator/fallback.

Required behaviours:
- Transparent, borderless, always-on-top WPF overlay.
- Separate hit-test regions: interactive character/menu when engaged; click-through idle mode when configured.
- Never activate or steal focus from the user's current application merely by appearing.
- Drag-to-reposition, snap-to-edge, remember position per display and recover from display removal/resolution changes.
- Multi-monitor awareness and DPI scaling.
- Hide/show hotkey and tray controls.
- Full workspace opens independently and remains usable if the character renderer crashes.
- Character asset loading is asynchronous with a clear fallback and diagnostic message.

Introduce interfaces such as `ICharacterRenderer`, `ICharacterStateController` and `ICharacterAssetProvider`. The first renderer can use a lightweight original 2D rig/sprite pipeline; a future Live2D/VRM renderer may be plugged in only after licence and performance validation. Do not hard-couple the task engine to one rendering technology.

## 6. Voice and conversation

Preserve the existing explicit opt-in wake-word design, then improve it:
- Show clear microphone state and selected input device.
- Provide input-level meter, sensitivity setting, push-to-talk and typed fallback.
- Wake phrase should activate the character and transition to listening.
- Natural TTS voice with adjustable voice/rate/volume; speech output drives mouth animation.
- Support interruption/barge-in and immediate mute/stop.
- No ambient audio recordings. No audio upload unless the user deliberately selects a provider workflow and is shown what will be sent.
- Distinguish local speech recognition, local AI, connected provider AI and unavailable provider states.
- Character dialogue and expressions are driven by conversation/task events, not hard-coded random reactions.

Memory is user-controlled: show what is stored, allow editing and deletion, scope project memories, and avoid storing passwords, tokens or other secrets.

## 7. General Windows computer-control engine

The current allowlisted launcher and bounded UI Automation are a starting point, not the final capability.

Build a capability registry with clear status: Native, Connected integration, Local companion, or Planned.

### Initial action domains
1. Applications: enumerate installed/available apps; open and focus supported apps; report missing or blocked apps.
2. Windows: list visible windows; focus, minimize, maximize, restore and move/resize within user-approved bounds.
3. Files: search and open user-selected folders; create, rename, move and organise files only within approved locations; preview destructive changes.
4. UI Automation: inspect accessible controls and invoke supported actions in the active app; fail closed on ambiguous controls.
5. Screen context: user-triggered capture or explicitly enabled, visibly indicated context inspection; OCR/accessibility tree first, vision processing only through a disclosed configured provider.
6. Settings: use documented Windows settings/API entry points; do not bypass UAC, secure desktop, login or system consent.
7. Workflows: compose the above into visible multi-step plans with per-step status and verification.

### Task execution loop
1. Understand the request and identify required capabilities.
2. Inspect only the context needed for the task.
3. Draft a concrete plan with target app/window/file and expected outcome.
4. Classify each step by risk.
5. Ask for approval when policy requires it.
6. Execute one bounded step at a time.
7. Re-check the target and verify the result.
8. Stop safely on mismatch, timeout, app crash or user cancellation.
9. Report completed, failed and skipped steps separately.

### Risk tiers
- Low: read-only inspection, opening an app, focusing a window.
- Medium: typing into a non-sensitive field, creating or moving a file within an approved workspace.
- High: deleting/overwriting files, sending/publishing, purchases, financial actions, changing security/privacy settings, installing software, administrative actions, or actions with external impact. Always require a clear preview and explicit confirmation.
- Prohibited: covert access, credential theft, permission bypass, hidden persistence, disabling security controls, or operating another person's device without their explicit authorisation.

Never expose unrestricted arbitrary shell execution as the default computer-control path. Use narrowly scoped adapters and explicit policy checks.

## 8. Screen awareness and privacy

Screen awareness must be transparent and user-controlled:
- Default: inspect on request.
- Optional continuous context mode must be explicitly enabled and visibly indicated.
- Provide pause, stop and per-app exclusion controls.
- Exclude password fields and sensitive windows where detectable.
- Do not store screenshots by default.
- If a connected model/provider receives a screenshot or extracted text, disclose the provider and the data being sent before enabling that workflow.
- The task engine must distinguish observed facts, inferred context and unknowns.

## 9. Task UI and feedback

The workspace should show:
- Character presence and current state.
- Conversation with voice/text controls.
- Task plan and step timeline: queued, planning, approval, running, verifying, completed, failed, cancelled.
- Exact target app/window/file for each action.
- Approval cards with consequences and a clear approve/deny choice.
- Stop task / emergency stop always available.
- Activity history with minimal metadata and no secrets or unnecessary screen content.
- Capability connection status and diagnostics.

AURIX must never show a success animation before the action has been verified. Failed or cancelled tasks use an honest recovery state.

## 10. Production phases and acceptance gates

### Phase 0 — Repository and baseline
- Preserve the existing Windows companion and current safe action policies.
- Identify the current WPF overlay, task engine, voice lifecycle and test harness.
- Record baseline build and tests before structural changes.

### Phase 1 — Character host and state machine
- Replace orb-only identity with a renderer host and state controller.
- Add original male anime character asset pipeline and fallback.
- Implement idle, blink, listen, think, speak and success states.
- Add overlay placement, focus safety, DPI and multi-monitor handling.

Acceptance: the character appears as a full-body/bust anime companion on Windows; can be repositioned; transitions between at least six states; never steals focus; fallback works when assets fail.

### Phase 2 — Personality and voice coupling
- Add personality configuration and dialogue rules.
- Couple TTS lifecycle to viseme/mouth animation and expressions.
- Add voice selection, input diagnostics, interruption and mute.

Acceptance: a real voice response visibly animates the mouth and appropriate expression; wake/listen/speak transitions are consistent; user can stop audio immediately.

### Phase 3 — Desktop presence and movement
- Add bounded roaming, edge docking, cursor gaze and configurable movement.
- Add idle behaviour and non-intrusive ambient reactions.
- Add reduced-motion and low-resource modes.

Acceptance: movement respects work areas, does not steal focus or block the user's work, and can be disabled.

### Phase 4 — General computer-control expansion
- Extend the action registry by domain.
- Add app/window/file adapters and stronger UI Automation support.
- Add screen-context workflow with visible privacy controls.
- Add multi-step planner, per-step approvals and verification.

Acceptance: a test matrix covers supported apps and file workflows; all sensitive actions are approval-gated; stop cancels remaining steps; every claimed outcome is verified.

### Phase 5 — Reliability and release
- Automated unit, integration and Windows packaging tests.
- Real-device tests on Windows 10/11, multiple DPI settings and at least two displays.
- Microphone and speaker tests on target hardware.
- Performance profiling while idle and animating.
- Dependency, model and asset licence review.
- Signed release and exact-commit artifact validation.

Acceptance: build, tests, security review, asset provenance, manual Windows test report and release artifact all refer to the same commit.

## Current code snapshot — user-selected full-body character

The Windows app embeds the user's selected full-body male AURIX artwork as one transparent PNG at `windows/Aurix.Desktop/Assets/aurix-character.png`. The image is decoded locally from the assembly resource at startup; it is not fetched from a remote URL and does not require a paid avatar runtime.

Implemented:
- Transparent, topmost, non-activating WPF desktop overlay positioned within the current primary-display work area.
- The selected dark techwear character with navy/cyan/white accents and full-body stance.
- Display-aware whole-character sizing that preserves the 2:3 artwork aspect ratio.
- Whole-body floating, gentle breathing, sway, small speaking/success bounce and state-based aura changes.
- Integration with the existing listening, thinking and speaking lifecycle.
- Startup validation constructs the actual WPF companion and loads the embedded PNG.

Honest limitations:
- The character art is a single flattened pose, not separate animation layers.
- There is no independent blinking, eye gaze, facial-expression control, articulated limb gesture or phoneme/viseme lip-sync.
- Dragging, bounded roaming, screen-edge docking, multi-monitor placement and live user-device testing remain outstanding.

The next character-art milestone is a properly layered/rigged asset that preserves this approved design while exposing face, hair, mouth, arms and body parts to the animation system.

## 11. Definition of done

A feature is complete only when its runtime behaviour exists, permissions and failure states work, tests pass, the feature is documented, and it has been exercised on a real Windows device where hardware or OS integration is involved.

A placeholder, static mockup, generated concept image, unconnected button or documentation-only plan is not a completed feature.

## 12. Explicitly out of scope for the core milestone

- OBS, Twitch, Discord and streaming workflows as primary navigation or product identity.
- Unrestricted hidden computer control.
- Copying Dexter's name, branding, proprietary assets, UI, private implementation or model.
- Claiming all Windows applications are controllable before each relevant adapter and workflow has been tested.

OBS remains an optional integration module after the core companion experience is established.
