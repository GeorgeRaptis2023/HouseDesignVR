  │ VR Player Avatar + Meta Quest 3 Body Tracking Added (main)
  │
  │ What changed:
  │
  │ • The PC Architect view now sees a full Humanoid 3D avatar (Smooth_Male_Casual) for the VR player instead of floating controllers (hidden locally in VR so first-
  │ person view & wrist UI stay clear).
  │ • Added Phase 1 (3-point IK) driven by headset + controllers, plus Phase 2 (Meta Quest 3 Inside-Out Body Tracking + Generative Legs) via a lightweight native Unity
  │ OpenXR feature (no extra SDK packages needed).
  │ • Automatically falls back to 3-point IK whenever a Quest 3 isn't connected (e.g., XR Device Simulator or MPPM).
  │ • Fixed Camera Offset height sync so Quest 3 Floor mode and XR Simulator Device mode both stay grounded on PC, and ensured the avatar has 0 colliders so PC
  raycasts
  │ (grabbing, pins, notes, Move VR) are unaffected.
  │ • Added 8 ready-to-use Humanoid character models in Assets/Models/Avatar/ and EditMode tests (16/16 passing).
  │
  │ How to control / customize (on Assets/Prefabs/XR Origin (XR Rig).prefab):
  │
  │ • Swap character outfit: Select any .fbx in Assets/Models/Avatar/ and click Tools → VR Avatar → Assign Selected Humanoid FBX To VR Rig (or drag it into
  │ VRAvatarController → Avatar Prefab).
  │ • Show/hide floating XR controllers on PC: Toggle VRAvatarController → Hide Remote Controllers When Avatar Active.
  │ • Change local VR visibility: Change VRAvatarController → Visibility Mode (default: RemoteOnly).
  │ • Turn Quest 3 body tracking off anytime (even live in Play Mode): Uncheck MetaQuestBodyPoseSource → Enable Quest Body Tracking (reverts instantly to 3-point IK),
  │ or uncheck Use Generative Legs for upper-body only. You can also disable the OpenXR feature globally via Tools → VR Avatar → Disable Quest 3 OpenXR Body Tracking.
  │ • Hand alignment tweaks: Adjust VRAvatarController → Left/Right Hand Rotation Offset if a model's wrists look slightly rotated.
  │
  │ How to test:
  │
  │ • Without a VR headset (MPPM): Enter Play Mode (Main Editor = PC Host, Player 2 = VR Client). In Player 2's Hierarchy, select XR Origin (XR Rig)(Clone) →
  │ MetaQuestBodyPoseSource → check Simulate Without Headset and pick a preset (CrouchInspect, WalkingStepCycle, StandingElbowFlare) to test full-body replication on
  PC.
  │ (Leave unchecked for normal play.)
  │ • With Meta Quest 3 over Quest Link: In the Meta Horizon Link desktop app, set Meta Horizon Link as the active OpenXR runtime (Settings → General) and enable
  │ Developer Runtime Features (Settings → Beta), then connect Link before pressing Play.