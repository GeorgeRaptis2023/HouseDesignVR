using System;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.XR.Management;

/// <summary>
/// Prevents Multiplayer Play Mode (MPPM) virtual players tagged "pc" from initializing
/// OpenXR / Meta Quest Link on startup, so the Main Editor keeps exclusive control of
/// the Quest 3 headset while Player 2 runs cleanly as the desktop PC Architect client.
/// Mutates InitManagerOnStart in memory only (never dirties or saves project assets).
/// </summary>
[InitializeOnLoad]
public static class MppmDisableXrForPcTag
{
    private const string PcTag = "pc";
    private static bool _logged;

    static MppmDisableXrForPcTag()
    {
        ApplyIfPcTagged();
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredPlayMode)
        {
            ApplyIfPcTagged();
        }
    }

    private static void ApplyIfPcTagged()
    {
        if (!HasMultiplayerPlayModeTag(PcTag))
            return;

        bool changed = false;

        if (EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) &&
            perTarget != null)
        {
            XRGeneralSettings standalone = perTarget.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            if (standalone != null)
            {
                changed |= DisableAutoXrInMemory(standalone);
            }
        }

        if (XRGeneralSettings.Instance != null)
        {
            changed |= DisableAutoXrInMemory(XRGeneralSettings.Instance);
        }

        if (changed && !_logged)
        {
            _logged = true;
            Debug.Log("[MPPM] Detected 'pc' tag — disabled automatic XR/OpenXR startup in this virtual player so Main Editor keeps exclusive Quest Link control.");
        }
    }

    private static bool DisableAutoXrInMemory(XRGeneralSettings settings)
    {
        bool changed = false;
        if (settings.InitManagerOnStart)
        {
            settings.InitManagerOnStart = false;
            changed = true;
        }

        if (settings.Manager != null && settings.Manager.activeLoader != null)
        {
            settings.Manager.DeinitializeLoader();
            changed = true;
        }

        return changed;
    }

    private static bool HasMultiplayerPlayModeTag(string targetTag)
    {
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

        return false;
    }
}
