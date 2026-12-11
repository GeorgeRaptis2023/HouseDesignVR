using Unity.Netcode;
using UnityEngine;

public class PlayerLocalSetup : NetworkBehaviour
{
    [Tooltip("The camera attached to this player prefab")]
    public Camera playerCamera;

    [Tooltip("AudioListeners and Movement scripts that should only run for the local owner")]
    public Behaviour[] componentsToDisable;

    [Tooltip("Controller meshes/visuals hidden on remote views when the body avatar is active")]
    public GameObject[] remoteControllerVisuals;

    public override void OnNetworkSpawn()
    {
        if (IsOwner)
        {
            GameObject lobbyRig = GameObject.Find("LobbyXROrigin");
            if (lobbyRig != null)
            {
                lobbyRig.SetActive(false);
            }

            GameObject defaultCamera = GameObject.Find("Main Camera");
            if (defaultCamera != null && (playerCamera == null || defaultCamera != playerCamera.gameObject))
            {
                defaultCamera.SetActive(false);
            }
        }
        else
        {
            if (playerCamera != null)
            {
                playerCamera.gameObject.SetActive(false);
            }

            foreach (var component in componentsToDisable)
            {
                if (component != null)
                {
                    component.enabled = false;
                }
            }
        }
    }

    public void SetRemoteControllersVisible(bool visible)
    {
        if (remoteControllerVisuals == null) return;
        foreach (var visual in remoteControllerVisuals)
        {
            if (visual != null)
            {
                visual.SetActive(visible);
            }
        }
    }
}