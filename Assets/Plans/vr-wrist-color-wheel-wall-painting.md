# Project Overview
- Game Title: House Design Together (project folder name; working title).
- High-Level Concept: An asymmetric collaborative house-design prototype. A PC host observes a room while VR clients select colors and recolor individual wall faces using their controllers.
- Players: Networked multiplayer; existing AsymmetricSpawner assigns PC to host and VR to clients.
- Inspiration / Reference Games: None specified; use a familiar paint-palette interaction rather than introducing unrelated mechanics.
- Tone / Art Direction: Preserve the current simple 3D room; compact, readable wrist palette with neutral framing.
- Target Platform: Current StandaloneWindows64 target; preserve existing OpenXR configuration and do not add platform targets.
- Screen Orientation / Resolution: Existing PC landscape output and headset stereo display; wrist UI uses world-space dimensions, not a fixed monitor resolution.
- Render Pipeline: URP, package 17.3.0; Unity 6000.3.27f2.

# Game Mechanics
## Core Gameplay Loop
1. Point the right controller at the color wheel on the left wrist and press/drag the trigger to select hue and saturation.
2. Optionally adjust a brightness slider; inspect the selected-color swatch.
3. Aim at a wall face and press the right trigger once to apply the selected color to that face.
4. PC and VR players see the server-confirmed result. Repeat to explore room color combinations.

User-selected scope: one wall face per application, left-wrist palette, shared networked colors. This supports creative autonomy and low-friction experimentation (SDT), with immediate and unambiguous feedback (MDA). Brush strokes and whole-wall recoloring are not included.

## Controls and Input Methods
- Use the active New Input System (activeInputHandler=1), existing InputActionManager, and XR Interaction Toolkit 3.3.2.
- Reuse the right NearFarInteractor's UI ray and existing UI Press action for the wrist wheel.
- Subscribe to an appropriate existing right-hand trigger action for painting; verify its exact binding and API during implementation. No legacy Input polling.
- Painting is blocked while the ray is over UI, selecting/grabbing an object, or in teleport mode. UI selection must never paint a wall behind the palette.
- Palette visible only for the owning VR player and attached to the tracked left controller. Remote avatars must not run painting input or show another player's personal palette.
- Default palette size approximately 0.22–0.28 m wide, oriented above the left wrist for right-ray use. Tune after headset or simulator visual verification. Keep it out of the user's normal forward sightline.
- Maximum paint reach configurable, initially 8 m; one accepted application per trigger press, not a continuous brush.

# UI
Use uGUI world-space Canvas for XR controller ray compatibility. Existing scene EventSystem currently has InputSystemUIInputModule; the NearFarInteractor has UI interaction enabled but requires the appropriate XR UI input module and tracked-device graphic raycaster.

Wireframe (left wrist):
```text
+--------------------------+
|      COLOR PALETTE       |
|                          |
|     [ HSV color disk ]   |
|       selection dot      |
|                          |
| Brightness [----------]  |
| Selected [color swatch]  |
+--------------------------+
```
- Disk angle maps to hue; radial distance maps to saturation; slider controls value. This includes white, gray, and black without a second palette.
- Ignore pointer positions outside the disk rather than changing color unexpectedly.
- Selection marker has contrasting outlines and the swatch updates locally immediately.
- Right-ray target feedback should distinguish valid wall hits from empty space; reuse existing ray visuals where possible and avoid creating conflicting controller rays.
- Decorative UI graphics do not intercept raycasts; wheel/slider are the interactive targets.
- Use existing project-compatible labels; no new font package or font asset work is necessary.

# Key Asset & Context
## Verified current state
- Assets/Scripts/SpawnWalls.cs: SpawnCuboid(Vector3 position, Vector3 scale, Quaternion rotation, string objectTag = "") creates primitive cubes locally in Start(). Four walls and the PCInvisible ceiling are created on every peer; they are not network-spawned objects.
- Assets/Scripts/AsymmetricSpawner.cs: host gets Assets/Prefabs/Capsule.prefab; clients get Assets/Prefabs/XR Origin (XR Rig).prefab.
- Assets/Scripts/PlayerLocalSetup.cs: owner-only camera/input pattern with componentsToDisable for remote avatars.
- VR prefab: tracked left/right controllers, NearFarInteractor with UI interaction enabled, InputActionManager, NetworkObject and NetworkTransforms.
- Assets/Samples/XR Interaction Toolkit/3.3.2/Starter Assets/XRI Default Input Actions.inputactions: Select, Activate, and UI Press action references already assigned to controllers. Read rather than modify sample assets.
- Assets/Scenes/SampleScene.unity: GameManager carries SpawnWalls; EventSystem uses InputSystemUIInputModule; NetworkManager.EnableSceneManagement is true.
- Versions: Input System 1.20.1, Netcode for GameObjects 2.13.3, uGUI 2.0.0, OpenXR 1.16.1.
- Existing light prefab and NetworkLightSource.cs remain unchanged.
- No existing plan file or Assets/Plans directory was present when planning started.

## Implementation approach
Two viable face-rendering approaches:
1. Separate child face renderers: simple visual targeting but adds geometry and can produce z-fighting against existing cube faces.
2. A six-submesh cuboid with per-face material slots: slightly more mesh setup but preserves the original wall shape/collider and makes each face independently colorable without overlays. Recommended implementation.

Keep existing local room generation, assign deterministic wall IDs and local-face IDs, and replicate face-color state through one scene-placed room painting NetworkBehaviour. This avoids replacing all generated geometry with network prefabs. Server-owned state must be retained for late joiners; RPC-only broadcast is insufficient.

## Create
- Assets/Scripts/VRWallPainter.cs: owner-only NetworkBehaviour on the VR player; selected color, ray targeting, input subscription lifecycle, server paint request, and UI/interaction suppression.
- Assets/Scripts/VRColorWheel.cs: uGUI pointer/drag color conversion and selected-color event; wheel texture generated once and cleaned up if generated at runtime.
- Assets/Scripts/PaintableWall.cs: stable wall ID, six local face IDs, hit-normal-to-face mapping, per-face renderer updates.
- Assets/Scripts/WallFaceMeshUtility.cs: build a cube mesh with six independently assigned submeshes, correct UVs, normals, winding, and bounds.
- Assets/Scripts/NetworkWallPaintState.cs: server-authoritative retained color state keyed by wall ID and face ID, plus local generated-wall registration and replay.
- Assets/Prefabs/VRColorPalette.prefab: world-space Canvas, disk, marker, brightness slider and swatch.
- Assets/Materials/WallPaint.mat: URP Lit base material compatible with existing wall rendering.
- Assets/Tests/EditMode/WallPaintingTests.cs and suitable test assembly configuration if needed; Play Mode integration tests where supported.

## Modify
- Assets/Scripts/SpawnWalls.cs: explicitly identify/register the four walls with stable IDs, attach PaintableWall, and replace their rendering mesh with six-submesh geometry while preserving transforms and BoxColliders. Do not make the ceiling or floor paintable by default; preserve PCInvisible behavior.
- Assets/Prefabs/XR Origin (XR Rig).prefab: attach/wire VRWallPainter and palette under the left controller, reference right interactor/trigger input, and integrate owner-only visibility/input.
- Assets/Scenes/SampleScene.unity: scene-placed NetworkObject and NetworkWallPaintState on a dedicated object; configure the existing EventSystem for XR UI with exactly one active input module while retaining desktop mouse behavior required by current UI.
- Assets/Scripts/PlayerLocalSetup.cs only if existing serialized component controls cannot handle palette visibility; prefer self-contained owner checks in VRWallPainter and keep changes minimal.

Dependency analysis: AssetDatabase.GetDependencies was used for the scene and VR prefab because a dedicated dependency tool was not available in this planning toolset. Before implementation edits, repeat dependency/dependent impact checks for each modified asset with the available dependency tools or AssetDatabase APIs, including scene references and network prefab lists. Do not alter Packages or Starter Assets source.

# Implementation Steps
1. Verify exact APIs and interaction bindings against installed package code/documentation; inspect prefab dependents, EventSystem behavior, input action ownership, controller ray hit APIs, UI press dispatch timing, and network prefab registration. Confirm mouse support in XRUIInputModule before replacing the current module. Dependencies: none.
2. Implement WallFaceMeshUtility.cs and PaintableWall.cs; define stable local-face ordering (+X, -X, +Y, -Y, +Z, -Z) and wall IDs 0–3. Preserve existing shared material assets; use controlled per-wall material instances or a fixed per-face material set with proper cleanup, never mutate shared assets. Verify outward winding and face-only color isolation. Dependencies: Step 1.
3. Extend SpawnWalls.cs to register four walls after creation and exclude ceiling/floor. Preserve the public SpawnCuboid signature and existing callers; use explicit room registration so arbitrary future cuboids are not paintable automatically. Dependencies: Step 2.
4. Implement retained network room state. Initialize server state for 24 faces using a NetworkList or equivalent serializable retained collection. Subscribe on spawn and replay state when local wall generation is ready; handle either startup order. Clear subscriptions on despawn and manage network collection lifetime. Dependencies: Steps 2–3.
5. Implement VRWallPainter.cs. Gate actions to spawned owning VR players. Route paint requests through the owning player NetworkBehaviour using supported NGO RPCs to the server; validate sender ownership, VR role, wall/face IDs, finite opaque color channels, reach, and plausible hit data against server room geometry. Use server-side ray validation and tracked-pose tolerance appropriate to this project's actual transform authority, not blind trust in client wall IDs. Rate-limit applications; server orders simultaneous edits, latest accepted edit wins. Dependencies: Steps 1 and 4.
6. Implement VRColorWheel.cs and VRColorPalette.prefab. Generate/calculate HSV disk consistently, support pointer press/drag and brightness changes, place marker/swatches, wire selection to the painter. Hide personal palette and disable input on nonowners. Dependencies: Steps 1 and 5.
7. Wire VR prefab and scene. Configure tracked-device raycasting and XR UI input with exactly one active module. Ensure painting checks UI consumption after input dispatch so a shared trigger cannot paint through UI; use a deferred per-frame request gate if needed. Preserve locomotion, teleport, grabbing, network UI, PC camera, and existing light controls. Dependencies: Steps 4–6.
8. Compile, run unit/integration tests, capture and inspect runtime wrist UI, and validate with PC host plus VR client/simulator and late joiner. Fix only observed issues; distinguish automated input-test failures from actual controller failures. Dependencies: Steps 1–7.

# Verification & Testing
- EditMode: HSV samples and boundary handling; hue wrap; brightness=0 yields black, saturation=0 yields grayscale; color alpha stays 1.
- Geometry: six face slots; normals/UVs/bounds correct; exactly one face changes; adjacent wall, reverse side, and edges remain independently colored. Repeat with rotated/scaled cuboids.
- Targeting: ignore ceiling, floor, UI, nonpaintable surfaces and empty space; obey maximum reach; block painting during grab/teleport and while pointer is over palette.
- Ownership: owner palette is visible and functional; PC/remote VR avatars cannot operate another player's painter; no action subscription leaks after reconnect/despawn.
- Network: host and VR see identical accepted colors; initial state applies whether geometry or network state arrives first; a late joiner receives all existing colors; simultaneous edits are ordered by server; invalid IDs/colors/range and unauthorized sender are rejected.
- Material lifecycle: painting does not recolor shared materials or unrelated walls; bounded mesh/material/texture allocation, proper destruction, no per-frame material instantiation.
- UI: wheel can be selected and dragged by actual XR ray; slider works; selection never paints behind the UI; comfortable wrist placement and readable swatch in headset stereo. Capture runtime Game View and obtain hardware confirmation where simulator cannot establish comfort.
- Regression: room dimensions/colliders, PCInvisible ceiling, existing host/client controls, teleport/grab/locomotion, and network light remain operational.
- Compile in the current editor; run tests using Unity Test Runner. Perform PC standalone development build smoke check if build tools and runtime environment are available. Explicitly report any untested hardware or multi-process behavior.

Out of scope: brush textures, decals, undo/history, saving colors across sessions, painting ceiling/floor, persistence services, new networking topology, package upgrades, and changing existing lighting.

---

# Extension: PC-Placed Shared Text Notes

This extension refines the existing plan for the new request. The wall-painting sections above are historical context, not instructions to rebuild or revert that already implemented feature. Preserve the current generated walls, shared cube grabbing, collision protection, and VR painting.

# Project Overview
- Game Title: House Design Together (working project title).
- High-Level Concept: Add collaborative scene annotations to the existing asymmetric house-design prototype. The PC host presses T, clicks a surface, types into a temporary top-right screen editor, and presses Enter to publish a note at that location.
- Players: Existing PC host plus VR clients. User explicitly selected notes shared with everyone and labels facing each viewer.
- Inspiration / Reference Games: No additional reference specified; use familiar click-to-place annotations and a focused text editor.
- Tone / Art Direction: Preserve the simple room and existing UI; use readable neutral panels, high-contrast text, and compact scene labels.
- Target Platform: Current StandaloneWindows64 desktop output and existing XR configuration; no platform or package changes.
- Screen Orientation / Resolution: Responsive landscape desktop UI, reference resolution 1920x1080; anchored top-right with approximately 20 px margins. Scene notes use world-space dimensions and headset stereo rendering.
- Render Pipeline: Existing URP PC_RPAsset; Unity 6000.3.27f2.

# Game Mechanics
## Core Gameplay Loop
1. While connected as the PC host, press T to enter placement mode. T is a press-then-click workflow, not a required held-key chord.
2. Left-click a visible scene surface, ignoring UI and the PCInvisible ceiling. Use the same PC camera and maximum placement range as the current desktop interaction approach, initially 40 m.
3. Store the clicked world position and surface normal. Create a local draft label and show the editor in the top-right corner of the PC screen.
4. Automatically focus the text field. Typed text appears in the editor and updates the PC's local draft label.
5. Press Enter or keypad Enter to publish nonempty text, hide the entire editor, and return to normal interaction. All players then see the authoritative note; late joiners also receive it.
6. Repeat to annotate other areas. Press Escape to cancel placement or discard an unpublished draft.

This supports creative autonomy and shared communication (SDT), with immediate local feedback followed by a clear commit action (MDA). Notes are fixed at the clicked world location, not parented to moving cubes. They persist for the current network session only. Editing/deleting published notes and persistence across launches are outside this extension.

## Controls and Input Methods
- Verified activeInputHandler=1: New Input System 1.20.1. Use InputAction callbacks and explicit enable/disable/dispose lifecycle; no legacy Input polling.
- States: Idle -> Placing -> Editing -> Idle; maintain a separate submitting guard if acknowledgement is asynchronous.
- T arms placement only when not already editing a text field; typing the character T into the note must remain ordinary text input.
- Left mouse places the note only in placement mode. Defer click handling until EventSystem UI dispatch is complete, matching PCObjectGrabber's existing pattern.
- Enter submits a single-line/word-wrapped note; no newline insertion. Ignore submit while an IME composition is active where supported.
- Escape cancels and restores normal control. Empty/whitespace-only submission discards the draft rather than publishing an empty label.
- Placement and text editing must suppress PC cube grabbing. Entering annotation mode clears any pending grab click and releases a PC-held cube through EndPCGrab without releasing another player's VR hold.
- Only the local owning PC host enables annotation inputs/editor. VR clients and remote PC representations never display or operate this editor.
- Keep mouse cursor available while placing/editing and restore its prior state afterward. Verify the existing simulator's T binding does not interfere with PC cursor/input; do not edit Starter Assets or package source.

# UI
## Desktop editor: uGUI + TMP_InputField
Match the current runtime Canvas/XR UI ecosystem. NetworkUI's IMGUI connection menu remains unchanged; annotations appear only after a PC player is network-spawned.

```text
PC screen
+----------------------------------------------------------+
|                                   +--------------------+ |
|                                   | SCENE NOTE         | |
|                                   | [Type your text...]| |
|                                   | [live typed text]  | |
|                                   | Enter: place       | |
|                                   | Esc: cancel        | |
|                                   +--------------------+ |
|                                                          |
|                   Room and shared notes                  |
+----------------------------------------------------------+
```
- Create a dedicated screen-space overlay Canvas, CanvasScaler, GraphicRaycaster, and a compact top-right editor panel (roughly 360x200 reference pixels, shrink to fit narrow windows).
- Use TMP_InputField with an explicit existing LiberationSans SDF font reference, readable fixed font sizes, word wrapping, a placeholder, and a caret/selection highlight. Disable rich text for user-authored content.
- Hide the panel initially and after submission/cancellation. Keep a small temporary placement hint only while placement is armed; hide it when editing ends.
- Reuse the existing EventSystem. Currently XRUIInputModule is enabled and InputSystemUIInputModule is disabled. Verify desktop text entry and focus in the existing module before any change; never add a second active module or duplicate EventSystem.
- Keep the local editor out of remote avatar visibility, exclude it from SimulatorRoleVisibility's canvas tree, and isolate text updates to this dedicated Canvas.

## Scene labels
- User selected camera-facing labels: each peer creates its own local view of the shared record and billboards it toward that peer's active player camera (the owning XR camera for VR).
- Use world-space TextMeshPro mesh text, not a separate Canvas per label. Add a compact noninteractive background if needed for contrast, using shared materials.
- Reuse existing font assets/materials; no generated fonts, atlas rebuilds, new font packages, or per-frame material instantiation. Fixed font size and bounded wrapping area; do not use runtime AutoSize.
- Apply a small surface-normal offset to avoid z-fighting. Use ordinary depth-tested rendering so notes do not become an unintended see-through-walls overlay. Verify readability and billboard orientation from PC and headset views.
- Scene labels have no collider, grab component, painting component, or UI raycast target; they must not steal surface-placement, cube-grab, or wall-paint hits.

# Key Asset & Context
## Current state verified during this planning pass
- Unity 6000.3.27f2; Input System 1.20.1; Netcode for GameObjects 2.13.3; uGUI 2.0.0; XR Interaction Toolkit 3.3.2.
- Assets/Prefabs/Capsule.prefab contains PCObjectGrabber and PlayerLocalSetup with a serialized PC camera reference. The PC camera excludes the PCInvisible layer.
- Assets/Scripts/PCObjectGrabber.cs handles left mouse via InputAction callbacks, defers placement-style clicks past UI dispatch, and controls shared cubes through NetworkGrabbable.
- Assets/Scripts/NetworkGrabbable.cs is now server-authoritative and supports simultaneous PC/VR holders. Do not revert it to exclusive ownership or bypass its release path.
- Assets/Scripts/NetworkWallPaintState.cs demonstrates retained NetworkList state and local replay. Reuse that pattern inside the new PCSceneNoteTool component on Capsule; do not change wall state or add a scene-level service.
- Assets/Scripts/NetwrokUI.cs declares NetworkUI and draws the existing connection chooser using IMGUI; leave it unchanged.
- Assets/Scripts/SimulatorRoleVisibility.cs currently changes only simulator Canvas visibility; it does not disable simulator input. Leave this script and the simulator setup unchanged; report any unresolved input conflict before broadening scope.
- Existing fonts: Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset and LiberationSans SDF - Fallback.asset. Reuse without modifying these assets.
- Scene EventSystem has exactly one enabled module: XRUIInputModule. Preserve XR UI and mouse behavior.
- AssetDatabase.GetDependencies inspected the scene, Capsule prefab, and relevant grab scripts. A dedicated GetDependency tool is unavailable in this planning toolset; before each implementation edit, repeat impact analysis with the available dependency tool or AssetDatabase.GetDependencies and targeted reverse-reference checks. Relevant reverse references include SampleScene and the existing network prefab lists; no new annotation network prefab is required with the selected retained-state approach.

## Minimal-change implementation boundary
User feedback: make minimal changes to the rest of the project. Modify only the existing PC player prefab. Keep all existing source scripts, scene objects, EventSystem configuration, simulator setup, font assets, and networking registration lists unchanged. Do not add a scene-level annotation service.

## Assets to create
- Assets/Scripts/PCSceneNoteTool.cs: one self-contained NetworkBehaviour combining PC input/editor control, a nested serializable/equatable bounded note record, retained server-owned NetworkList state, local label creation/billboarding, and lifecycle cleanup. Put this on the already network-spawned Capsule player; its host-owned note list is replicated to the corresponding remote PC player object on VR clients and replayed for late joiners. Only the local PC host creates the screen editor or handles authoring input; every peer renders local views of committed notes.
- Assets/Prefabs/PCSceneNoteEditor.prefab: PC-only uGUI overlay editor, instantiated locally by PCSceneNoteTool. Reuse existing fonts. Local world-space TextMeshPro note objects are created by the same script, avoiding a separate label prefab or view script.
- Assets/Tests/EditMode/SceneNoteTests.cs: focused note-validation tests only; use the current test arrangement without restructuring project assemblies. Temporary runtime tests may be used and removed if supported.

## Existing assets to modify
- Assets/Prefabs/Capsule.prefab ONLY: add PCSceneNoteTool and assign the existing PC camera, PCObjectGrabber reference, editor prefab, and existing font asset. Reuse its existing NetworkObject; do not change its other components or camera settings.
- Assets/Plans/vr-wrist-color-wheel-wall-painting.md: this planning revision only.

## Existing behavior reused without source changes
- Temporarily disable the local PCObjectGrabber component during placement/editing. Its existing OnDisable drops only the PC hold, clears pending clicks, and disables its input actions. Restore its previous enabled state after leaving note mode and after the mouse button is released, so restoring input cannot synthesize a grab.
- Existing server-authoritative shared cube grabbing, painting, physics, and role setup remain untouched.
- Reuse the existing EventSystem and font assets unchanged. If keyboard input, simulator conflicts, or other integration issues cannot be solved inside the new note script/prefab, report the blocker and ask before changing another existing asset.

# Implementation Steps
1. Reconfirm targeted dependencies and Capsule prefab reverse references; verify XRUIInputModule keyboard support, TMP_InputField submit behavior, and supported NetworkList/fixed-string serialization on the existing replicated PC player object. Dependencies: none.
2. Implement the retained note record/state inside PCSceneNoteTool.cs. Initialize the NetworkList in Awake, subscribe/replay on network spawn on all peers, and clean up on despawn. Only the connected owning PC host may commit notes; use authoritative scene ray-hit data. Validate finite rays/positions, range/layers, nonempty plain text, a 160-character limit plus FixedString512Bytes UTF-8 capacity, a 128-note cap, and 2/sec submission rate. Provide errors rather than silently truncating text. Dependencies: Step 1.
3. Build PCSceneNoteEditor.prefab with the dedicated overlay Canvas, responsive top-right panel, focused TMP_InputField, placeholder, instructions, and validation message. Confirm typing/caret/Enter/Escape work with the existing input module; do not alter the EventSystem. Dependencies: Step 1.
4. Complete PCSceneNoteTool.cs with Idle/Placing/Editing states, event-driven T/click/submit/cancel actions, UI-safe deferred raycast, temporary PC-only draft preview, Enter commit, Escape discard, cursor restoration, and rejected-submit recovery. Create committed world-space TextMeshPro views locally with the existing font, disable rich text/AutoSize, offset from the surface, and face the local PC or XR camera. Notes have no colliders or raycast targets. Dependencies: Steps 2-3.
5. Inside the new script only, temporarily disable/re-enable the referenced local PCObjectGrabber using its existing lifecycle. Preserve the original enabled state, wait for mouse release before restoring it, and never interfere with another player's VR hold. Prevent T from rearming the tool while typing. Verify simulator/keyboard interaction without modifying simulator assets or scripts. Dependencies: Step 4.
6. Add and wire the new component on Capsule.prefab. Do not modify SampleScene, XR Origin, existing scripts, package sources, fonts, or network prefab lists. Rebuild all participating instances with the updated Capsule prefab and script. Dependencies: Steps 2-5.
7. Compile; run focused validation tests; inspect top-right layout across window sizes and camera-facing notes from PC/VR views. Check shared committed notes, late joins, UI focus, cancellation, and grabbing regressions. Report any unavailable runtime/multi-process/headset checks honestly. Dependencies: Steps 1-6.

# Verification & Testing
- Workflow: T -> click surface -> editor appears top-right and gains focus -> type text -> Enter publishes exactly one note and hides the editor. Repeat without stale previous text.
- Input: character T types normally during editing; keypad Enter works; Escape cancels; quick repeated Enter cannot duplicate notes; a mouse press/release in the same frame does not leak to grabbing; IME composition does not prematurely submit where available.
- Placement: clicking UI or empty space creates nothing; invalid/out-of-range hits are rejected; ceiling on PCInvisible is excluded; clicking a shared cube places a stationary note at the current hit, not a parented moving label.
- Text: whitespace-only input creates no empty note; disable rich-text interpretation; handle character and UTF-8 byte limits without silent loss; test ordinary letters, punctuation, line wrapping, long input, and available Unicode font coverage. Missing glyphs must be reported, not 'fixed' by unrelated package/atlas changes.
- UI: panel fully visible at 1920x1080, 1280x720, and resized/narrow windows; caret and typed text readable; focus and cursor restored; only one active EventSystem module; editor hidden on remote VR/PC avatars.
- Networking: all clients see identical committed text and position; late joiners replay existing notes; unfinished drafts remain local; unauthorized creation, invalid data, repeated flood submissions, and note-cap overflow are rejected cleanly.
- Rendering: labels face each local camera, including VR stereo centre-eye orientation; offset avoids z-fighting; depth-tested notes are not shown through walls; notes do not intercept controller/mouse rays; no material duplication per frame.
- Regression: PC mouse grabbing works outside note mode; entering note mode releases the PC hold without releasing a simultaneous VR hold; VR painting, palette, grip, teleport, existing role chooser, and cube-wall collision continue to work.
- Cleanup: reconnect/despawn removes stale UI/view instances, clears draft state and input callbacks, and does not leak NetworkLists, materials, or generated scene objects.

Out of scope for this extension: editing/deleting submitted notes, moving notes after placement, attaching notes to moving objects, VR note authoring, scene saving across launches, note styling tools, new UI/network packages, and changes to existing lighting or grab physics.
