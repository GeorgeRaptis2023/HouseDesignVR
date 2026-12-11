using System.Threading.Tasks;
using GLTFast;
using Unity.Netcode;
using UnityEngine;

public class NetworkGeneratedModel : NetworkBehaviour
{
    private byte[] _glbData;
    private bool _isLoaded;

    // Called on the Server immediately after instantiating, before/after Spawn()
    public void InitializeOnServer(byte[] glbBytes)
    {
        _glbData = glbBytes;
        LoadGlbAsync(glbBytes);
    }

    public override void OnNetworkSpawn()
    {
        // If we are a remote client (e.g., the VR player) and don't have the data yet, ask the server
        if (!IsServer && !_isLoaded)
        {
            RequestModelDataRpc(NetworkManager.Singleton.LocalClientId);
        }
    }


    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestModelDataRpc(ulong requestingClientId)
    {
        if (_glbData == null || _glbData.Length == 0) return;

        int capacity = _glbData.Length
            + sizeof(ulong)
            + sizeof(int)
            + sizeof(int);

        using var writer = new FastBufferWriter(
            capacity,
            Unity.Collections.Allocator.Temp
        );

        writer.WriteValueSafe(NetworkObjectId);
        writer.WriteValueSafe(_glbData.Length);
        writer.WriteBytesSafe(_glbData);

        NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
            "TrellisGlbPayload",
            requestingClientId,
            writer,
            NetworkDelivery.ReliableFragmentedSequenced
        );
    }


    public async void LoadGlbAsync(byte[] data)
    {
        if (_isLoaded || data == null || data.Length == 0) return;
        _isLoaded = true;

        var gltf = new GltfImport();
        bool success = await gltf.LoadGltfBinary(data);

        if (success)
        {
            // Instantiate the 3D model as a child of this networked container
            await gltf.InstantiateMainSceneAsync(transform);
            FitColliderToChildren();
        }
        else
        {
            Debug.LogError("[Trellis] Failed to parse GLB binary data.");
        }
    }

    private void FitColliderToChildren()
    {
        var renderers = GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return;

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
        {
            bounds.Encapsulate(renderers[i].bounds);
        }

        if (TryGetComponent<BoxCollider>(out var box))
        {
            box.center = transform.InverseTransformPoint(bounds.center);
            Vector3 localSize = transform.InverseTransformVector(bounds.size);
            box.size = new Vector3(
                Mathf.Abs(localSize.x),
                Mathf.Abs(localSize.y),
                Mathf.Abs(localSize.z)
            );
        }
    }
}