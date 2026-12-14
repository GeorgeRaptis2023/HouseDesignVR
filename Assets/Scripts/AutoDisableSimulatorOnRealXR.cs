using System;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Runs before XRI's SimulatedDeviceLifecycleManager (execution order -29995) and disables
/// the XR Device Simulator GameObject whenever:
/// 1) A real XR headset (e.g., Meta Quest 3 via Quest Link or standalone) is active, so the
///    simulator's m_RemoveOtherHMDDevices setting cannot strip the real HMD from InputSystem;
/// 2) This Editor instance is an MPPM virtual player tagged "pc"; or
/// 3) NetworkUI is not in ForceStartupXRRig mode (i.e., running as desktop PC Client).
///
/// Desktop developers testing VR without a headset can still switch NetworkUI's Startup Menu Mode
/// to ForceStartupXRRig to use the XR Device Simulator normally.
/// </summary>
[DefaultExecutionOrder(-30000)]
public class AutoDisableSimulatorOnRealXR : MonoBehaviour
{
    private void Awake()
    {
        if (ShouldDisableSimulator(out string reason))
        {
            Debug.Log($"[XR] Disabling XR Device Simulator ({reason}).");
            gameObject.SetActive(false);
        }
    }

    private static bool ShouldDisableSimulator(out string reason)
    {
        if (XRSettings.isDeviceActive)
        {
            reason = $"real XR device active ({XRSettings.loadedDeviceName})";
            return true;
        }

        if (HasMultiplayerPlayModeTag("pc"))
        {
            reason = "MPPM 'pc' tag detected";
            return true;
        }

#if !UNITY_EDITOR
        reason = "standalone player build";
        return true;
#else
        var networkUi = FindFirstObjectByType<NetworkUI>();
        if (networkUi != null && networkUi.StartupMode != NetworkUI.StartupMenuMode.ForceStartupXRRig)
        {
            reason = $"NetworkUI StartupMode is {networkUi.StartupMode} without an active headset";
            return true;
        }

        reason = null;
        return false;
#endif
    }

    private static bool HasMultiplayerPlayModeTag(string targetTag)
    {
#if UNITY_EDITOR
        try
        {
            var tags = Unity.Multiplayer.PlayMode.CurrentPlayer.Tags;
            if (tags != null)
            {
                foreach (string tag in tags)
                {
                    if (string.Equals(tag, targetTag, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
            // Multiplayer Play Mode unavailable or not active.
        }
#endif
        return false;
    }
}
