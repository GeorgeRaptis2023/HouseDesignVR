# HouseDesignVR — Meta Quest 3 Build & Run Guide

This guide explains how to build, deploy, and run **HouseDesignVR** with a **Meta Quest 3** (VR Host) and a **Windows PC** (PC Architect Client).

---

## Which Option Should We Use?

| | **Option 1: Standalone Quest 3 (`.apk`) + PC (`.exe` / Editor)** | **Option 2: PC VR via Quest Link / Air Link** |
|---|---|---|
| **Best for** | Final demos, presentations, wireless play with 1 PC | Fastest day-to-day testing during development |
| **What you build** | 1 Android `.apk` (for Quest 3) + 1 Windows `.exe` (or run PC in Unity Editor) | No `.apk` needed — run straight from Unity Editor or Windows `.exe` |
| **Setup time** | ~10 min one-time Android OpenXR + Developer Mode setup | Ready now (Windows OpenXR is already configured for Quest 3) |
| **Quest 3 cable?** | Only to install the `.apk` (fully wireless afterward) | Needs Quest Link cable or fast 5 GHz Wi-Fi (Air Link) |
| **PC GPU load** | Low (Quest 3 renders VR on its own chip; PC only renders the desktop view) | High if 1 PC runs both VR and PC windows at once |

---

## Option 2 (Fastest): PC VR via Meta Quest Link / Air Link

With Option 2, **nothing is installed on the Quest 3**. The game runs on Windows and streams to the Quest 3 like a VR display.

Your Unity project is **already configured** for Quest 3 on Windows Standalone (`OpenXR`, `Meta Quest Touch Plus Controller Profile`, `Oculus Touch Controller Profile` fallback, `Meta Quest Body Tracking`, `AutoXR` startup mode, automatic `XR Device Simulator` disabling when a real headset or `pc`-tagged MPPM player runs, and automatic OpenXR isolation for the `pc`-tagged MPPM player).

### 1. Connect the Quest 3 to Windows
1. Install and open the free **Meta Quest Link** app on Windows.
2. In Meta Quest Link → **Settings → General**:
   - Set **Meta Quest Link** as the active **OpenXR Runtime**.
   - Turn **Unknown Sources** **ON** (required so Unity Editor Play Mode can stream to the headset).
3. Put on the Quest 3, connect via **USB-C cable** (or ensure both are on the same fast 5 GHz Wi-Fi for **Air Link**), open **Quick Settings** (click the clock on the dock) → **Link** → select your PC → **Launch** (wait until you see the Quest Link PC VR dashboard before pressing Play in Unity).

### 2. Run VR + PC

#### Setup A: Same PC using Unity Editor (Quickest for Dev)
1. Open `Assets/Scenes/SampleScene.unity` in Unity `6000.3.27f2` (make sure the PC has internet access for Unity Relay).
2. In Unity, open **Window → Multiplayer → Multiplayer Play Mode**.
3. Enable **Player 2**, click **Add Tags to Player**, and add the tag **`pc`**.
4. Leave the **Main Editor** untagged (`NetworkUI → Startup Menu Mode` is already set to `AutoXR`).
5. Press **Play** in Unity:
   - **Main Editor** initializes OpenXR on Meta Quest Link, automatically disables `XR Device Simulator`, and opens in **VR Host** mode inside the Quest 3.
   - **Player 2** (tagged `pc`) automatically skips OpenXR initialization (via `MppmDisableXrForPcTag`) and disables `XR Device Simulator`, opening cleanly in **PC Client** mode on your monitor.
6. Put on the Quest 3, point a Touch Plus controller at **PLAY**, and pull the trigger. Within ~1 second, the `RELAY JOIN CODE...` box in **Player 2** auto-fills over local UDP (`47777`) — click **PLAY** on the monitor to join!

#### Setup B: Same PC using Two `.exe` Builds (No Unity Editor Needed)
> **Important:** Outside the Unity Editor, the `pc` tag does not exist. Do **not** run the same VR-enabled `.exe` twice on one PC, because both instances will fight over Quest Link / OpenXR.

Make two quick Windows builds instead:
1. **VR build (`HouseDesignVR_VR.exe`)**:
   - Confirm **Edit → Project Settings → XR Plug-in Management → Windows tab → OpenXR** is **checked**.
   - Open **File → Build Profiles → Windows → Build** and save as `HouseDesignVR_VR.exe`.
2. **PC build (`HouseDesignVR_PC.exe`)**:
   - **Uncheck** **OpenXR** on the Windows tab of **XR Plug-in Management**.
   - Open **File → Build Profiles → Windows → Build** and save into a separate folder as `HouseDesignVR_PC.exe`.
   - *(Re-check OpenXR afterward if you keep developing VR in the Editor.)*
3. Launch `HouseDesignVR_VR.exe` (goes to Quest 3) and `HouseDesignVR_PC.exe` (stays on your monitor).
   - `Run in Background` is already enabled in Project Settings, so VR keeps running smoothly while the PC user uses the mouse and keyboard in the PC window.

#### Setup C: Two Separate Windows PCs
- Build **one** Windows `.exe` (with OpenXR checked).
- **PC 1 (with Quest 3 connected via Link)**: launches the `.exe` → detects Quest 3 → enters **VR Host** mode.
- **PC 2 (no VR headset connected)**: launches the same `.exe` → no headset found → automatically enters **PC Client** mode.

---

## Option 1 (Best for Demos): Standalone Meta Quest 3 (`.apk`) + PC (`.exe` / Editor)

A Quest 3 runs Android. Installing the game onto the Quest 3 works just like installing an Android app from your PC, and once installed it runs **completely wirelessly** without needing Meta Quest Link.

### Step 1 — Enable Developer Mode on Quest 3 (One-Time)
1. Create a free developer organization at `developer.oculus.com` (takes ~2 minutes, no cost).
2. Open the **Meta Horizon** app on your phone → **Devices** → select your **Quest 3** → **Headset Settings** → **Developer Mode** → turn **ON**.
3. Plug the Quest 3 into your PC with a USB-C data cable.
4. Put on the headset and click **Always allow from this computer** on the **"Allow USB debugging?"** popup.

### Step 2 — Enable Android OpenXR in Unity (One-Time)
> **Current project state:** Android Build Support, IL2CPP, ARM64, Linear color space, New Input System, and Unity Cloud (Relay) are already set up, **but OpenXR is currently unchecked on the Android tab**. Enable it once before building:

1. Open **Edit → Project Settings → XR Plug-in Management**, click the **Android** tab:
   - Check **Initialize XR on Startup**.
   - Check **OpenXR**.
2. Go to **XR Plug-in Management → OpenXR** (**Android** tab):
   - Under **Enabled Interaction Profiles**, click **`+`** and add **Meta Quest Touch Plus Controller Profile** *(Quest 3 controllers)*.
   - Under **OpenXR Feature Groups / Features**, check:
     - **Meta Quest Support**
     - **Meta Quest Body Tracking** *(optional, for Quest full-body avatar tracking)*
3. Go to **XR Plug-in Management → Project Validation** (**Android** tab) and click **Fix All** to resolve any remaining Android/Quest warnings (for example, Minimum API Level).
4. *(Optional)* In **Edit → Project Settings → Player → Android → Other Settings**, change **Package Name** from the template ID to something clean like `com.HouseDesignVR.App`.
5. Confirm `NetworkUI → Startup Menu Mode` in `SampleScene` is set to **`AutoXR`**.

### Step 3 — Send & Launch the `.apk` on Quest 3

#### Way A: Directly from Unity (Easiest)
1. Keep the Quest 3 plugged in via USB-C.
2. Open **File → Build Profiles**, select **Android**, and click **Switch Profile**.
3. Next to **Run Device**, click **Refresh** and select **Oculus Quest 3**.
4. Click **Build and Run** and choose a save location (e.g., `Builds/Android/HouseDesignVR.apk`).
5. Unity compiles the `.apk`, copies it over USB onto the Quest 3, and **launches the game automatically inside the headset**.
6. You can now unplug the USB cable — the game stays installed on the Quest 3.

#### Way B: Sending a Pre-Built `.apk` to a Teammate (No Unity Needed)
Once someone builds `HouseDesignVR.apk`, any teammate can install it onto a USB-connected Quest 3 (with Developer Mode ON) using any of these:
- **Meta Quest Developer Hub (MQDH)** *(free Meta desktop app)*: drag and drop `HouseDesignVR.apk` onto the connected Quest 3.
- **SideQuest** *(free desktop app)*: click **Install APK from folder** and choose `HouseDesignVR.apk`.
- **Command line (`adb`)**:
  ```powershell
  adb install -r HouseDesignVR.apk
  ```

#### How to Reopen the Game Later Inside Quest 3
Because the app wasn't downloaded from the Meta Store, it lives in **Unknown Sources**:
1. Put on the Quest 3 and open the **App Library** (grid icon on the bottom dock).
2. Click the **Filter / Search** dropdown in the top-right corner.
3. Select **Unknown Sources** → click **HouseDesignVR**.

### Step 4 — Run the PC Architect Side
On the Windows PC (no VR headset connected):
- **Quick dev option**: Press **Play** in the Unity Editor (switch back to Windows profile if needed).
- **Standalone demo option**: Open **File → Build Profiles → Windows → Build** to create `HouseDesignVR.exe` and double-click it.

---

## Connecting VR & PC Together

1. Connect both the **Quest 3** and the **Windows PC** to the **same Wi-Fi / LAN** (and both need internet access for Unity Relay).
2. On the **Quest 3 (VR Host)**, point at **PLAY** and pull the trigger:
   - The headset creates a Unity Relay room, displays the 6-character Join Code on the VR HUD, and broadcasts the code over local UDP (port `47777`) once per second while waiting for the PC.
3. On the **Windows PC (PC Client)**:
   - The `RELAY JOIN CODE...` box **silently fills automatically** as soon as the UDP broadcast arrives.
   - Just click **PLAY** to join the room!
   - Once the PC connects, the Quest 3 pauses UDP broadcasting (and resumes automatically if the PC disconnects).
4. **Manual fallback**: If the two devices are on different networks (or a network blocks UDP broadcasts), simply read the 6-character code from the VR HUD, type it into the PC box, and click **PLAY**.

---

## Troubleshooting Checklist

- **PC input box doesn't auto-fill on Wi-Fi**:
  - **Windows Defender Firewall**: On first launch on Windows, allow access on **Private networks** when prompted (or allow inbound UDP port `47777`).
  - **Guest / University Wi-Fi**: Many public/campus Wi-Fi networks enable *AP/Client Isolation*, which blocks UDP packets between devices. Use a personal router or phone Wi-Fi hotspot — or type the 6-character code manually (Unity Relay works across any internet connection).
  - **Input box isn't empty or is focused**: Auto-fill intentionally skips filling if text is already in the box or if your cursor is clicked inside it. Clear the box and click outside it to receive the next beacon.
- **Quest 3 controllers don't point or click / headset doesn't track**:
  - Make sure **Meta Quest Touch Plus Controller Profile** (and **Oculus Touch Controller Profile**) are enabled under **XR Plug-in Management → OpenXR** for the **active build tab** (Android for `.apk`, Windows for Link).
  - Verify `AutoDisableSimulatorOnRealXR` is attached to `XR Device Simulator` (or disable `XR Device Simulator` manually in the Hierarchy) — an active simulator removes real HMDs from Unity's Input System.
  - Make sure **Meta Quest Link** is set as the active **OpenXR Runtime**, **Unknown Sources** is **ON**, and **Quest Link** is launched inside the headset *before* pressing Play in Unity.
- **Game boots into the wrong role (VR vs PC)**:
  - Check `NetworkUI` in `SampleScene` and make sure **Startup Menu Mode** is set to **`AutoXR`** before building.
- **Audio playing from both apps on 1-PC Option 2**:
  - Route VR audio to the Quest 3 headset audio device in Meta Quest Link settings, or use Option 1 so Quest 3 handles its own audio independently.
