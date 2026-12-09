using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Network bridge for VR player body poses on <c>XR Origin (XR Rig)</c>.
/// <para>
/// Phase 1: Reuses the rig's existing Owner-authoritative NetworkTransforms (Root, Main Camera,
/// Left/Right Controller Network Pose) and syncs <c>Camera Offset</c>'s local Y so Floor tracking
/// (Quest 3) and Device tracking (XR Simulator) match floor height on the PC Host.
/// </para>
/// <para>
/// Phase 2: Streams compact tracked upper-body and Generative Legs joints (<see cref="VRBodyNetFrame"/>)
/// at ~25 Hz when a higher-priority source (such as <see cref="MetaQuestBodyPoseSource"/>) is active,
/// and smoothly interpolates them on the PC Host. Automatically drops to zero extra traffic when
/// falling back to Phase 1 3-point IK.
/// </para>
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public class VRBodyNetworkSync : NetworkBehaviour
{
    [Header("Rig References")]
    [SerializeField] private Transform _cameraOffset;
    [SerializeField] private ThreePointXRBodyPoseSource _fallbackSource;

    [Header("Phase 2 Body Joint Replication")]
    [SerializeField, Range(5f, 60f)] private float _bodySyncRateHz = 25f;
    [SerializeField, Range(4f, 40f)] private float _remoteInterpolationSpeed = 18f;

    private readonly NetworkVariable<float> _cameraOffsetY = new NetworkVariable<float>(
        1.36144f,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<byte> _activeFidelity = new NetworkVariable<byte>(
        (byte)VRBodyPoseFidelity.ThreePoint,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private readonly NetworkVariable<VRBodyNetFrame> _trackedBodyFrame = new NetworkVariable<VRBodyNetFrame>(
        default,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Owner);

    private readonly List<IVRBodyPoseSource> _poseSources = new List<IVRBodyPoseSource>();

    private double _nextBodySendTime;
    private VRBodyNetFrame _lastSentFrame;
    private VRBodyNetFrame _interpolatedRemoteFrame;
    private bool _hasRemoteFrame;
    private VRBodyPoseSnapshot _latestOwnerSnapshot;
    private bool _hasOwnerSnapshot;

    public VRBodyPoseFidelity ActiveFidelity => (VRBodyPoseFidelity)_activeFidelity.Value;

    public void ConfigureReferences(Transform cameraOffset, ThreePointXRBodyPoseSource fallbackSource)
    {
        _cameraOffset = cameraOffset;
        _fallbackSource = fallbackSource;
    }

    private void Awake()
    {
        ResolveReferences();
        RefreshPoseSources();
    }

    public void RefreshPoseSources()
    {
        _poseSources.Clear();
        GetComponentsInChildren(true, _poseSources);
        _poseSources.Sort((a, b) => b.Priority.CompareTo(a.Priority));
    }

    public override void OnNetworkSpawn()
    {
        ResolveReferences();
        RefreshPoseSources();
        _hasRemoteFrame = false;
        _hasOwnerSnapshot = false;

        if (IsOwner)
        {
            PushOwnerCameraOffsetY(force: true);
            _trackedBodyFrame.Value = default;
            _lastSentFrame = default;
            _activeFidelity.Value = (byte)VRBodyPoseFidelity.ThreePoint;
        }
        else
        {
            _cameraOffsetY.OnValueChanged += OnCameraOffsetYChanged;
            _trackedBodyFrame.OnValueChanged += OnTrackedBodyFrameChanged;
            ApplyRemoteCameraOffsetY(_cameraOffsetY.Value);

            if (_trackedBodyFrame.Value.IsTracked)
            {
                _interpolatedRemoteFrame = _trackedBodyFrame.Value;
                _hasRemoteFrame = true;
            }
        }
    }

    public override void OnNetworkDespawn()
    {
        if (!IsOwner)
        {
            _cameraOffsetY.OnValueChanged -= OnCameraOffsetYChanged;
            _trackedBodyFrame.OnValueChanged -= OnTrackedBodyFrameChanged;
        }
        _hasRemoteFrame = false;
        _hasOwnerSnapshot = false;
    }

    private void LateUpdate()
    {
        if (!IsSpawned) return;

        if (IsOwner)
        {
            PushOwnerCameraOffsetY(force: false);
            SampleAndPushOwnerBodyFrame();
        }
        else
        {
            UpdateRemoteBodyInterpolation(Time.deltaTime);
        }
    }

    /// <summary>
    /// Produces the current rig-root-local body snapshot for either the local VR owner or remote PC Host.
    /// </summary>
    public bool TryGetCurrentPose(out VRBodyPoseSnapshot snapshot)
    {
        // Local VR owner (or offline/non-spawned test): query highest-priority local source directly.
        if (!IsSpawned || IsOwner)
        {
            if (_hasOwnerSnapshot && IsSpawned)
            {
                snapshot = _latestOwnerSnapshot;
                return true;
            }
            return SampleBestLocalSource(out snapshot);
        }

        // Remote peer (PC Host): read already-interpolated Head/Hands from NetworkTransforms,
        // then merge the smoothly interpolated Quest 3 upper/full-body joints when active.
        if (_fallbackSource == null || !_fallbackSource.TrySamplePose(transform, out snapshot))
        {
            snapshot = default;
            return false;
        }

        if (_hasRemoteFrame && _interpolatedRemoteFrame.IsTracked)
        {
            _interpolatedRemoteFrame.MergeIntoSnapshot(ref snapshot);
        }

        return true;
    }

    private bool SampleBestLocalSource(out VRBodyPoseSnapshot snapshot)
    {
        for (int i = 0; i < _poseSources.Count; i++)
        {
            var source = _poseSources[i];
            if (source != null && source.IsAvailable && source.TrySamplePose(transform, out snapshot))
            {
                return true;
            }
        }

        if (_fallbackSource != null && _fallbackSource.TrySamplePose(transform, out snapshot))
        {
            return true;
        }

        snapshot = default;
        return false;
    }

    private void SampleAndPushOwnerBodyFrame()
    {
        if (!SampleBestLocalSource(out VRBodyPoseSnapshot snapshot))
        {
            _hasOwnerSnapshot = false;
            return;
        }

        _latestOwnerSnapshot = snapshot;
        _hasOwnerSnapshot = true;

        byte fidelityByte = (byte)snapshot.Fidelity;
        if (_activeFidelity.Value != fidelityByte)
        {
            _activeFidelity.Value = fidelityByte;
        }

        VRBodyNetFrame candidate = VRBodyNetFrame.FromSnapshot(in snapshot);

        // Immediately notify remote peers if body tracking turned off or switched fidelity.
        bool fidelityChanged = candidate.Fidelity != _lastSentFrame.Fidelity;
        double now = Time.unscaledTimeAsDouble;

        if (!fidelityChanged && now < _nextBodySendTime)
        {
            return;
        }

        if (fidelityChanged || candidate.IsSignificantlyDifferentFrom(in _lastSentFrame))
        {
            _trackedBodyFrame.Value = candidate;
            _lastSentFrame = candidate;
            _nextBodySendTime = now + (1.0 / Mathf.Max(5f, _bodySyncRateHz));
        }
    }

    private void UpdateRemoteBodyInterpolation(float deltaTime)
    {
        VRBodyNetFrame target = _trackedBodyFrame.Value;
        if (!target.IsTracked)
        {
            _hasRemoteFrame = false;
            _interpolatedRemoteFrame = default;
            return;
        }

        if (!_hasRemoteFrame || _interpolatedRemoteFrame.Fidelity != target.Fidelity)
        {
            _interpolatedRemoteFrame = target;
            _hasRemoteFrame = true;
            return;
        }

        float t = deltaTime > 0f
            ? 1f - Mathf.Exp(-Mathf.Max(1f, _remoteInterpolationSpeed) * deltaTime)
            : 1f;
        _interpolatedRemoteFrame = VRBodyNetFrame.Lerp(in _interpolatedRemoteFrame, in target, t);
    }

    private void ResolveReferences()
    {
        if (_cameraOffset == null)
        {
            foreach (Transform child in GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "Camera Offset")
                {
                    _cameraOffset = child;
                    break;
                }
            }
        }

        if (_fallbackSource == null)
        {
            _fallbackSource = GetComponent<ThreePointXRBodyPoseSource>();
        }
    }

    private void PushOwnerCameraOffsetY(bool force)
    {
        if (_cameraOffset == null) return;
        float y = _cameraOffset.localPosition.y;
        if (float.IsNaN(y) || float.IsInfinity(y)) return;

        if (force || Mathf.Abs(_cameraOffsetY.Value - y) > 0.002f)
        {
            _cameraOffsetY.Value = y;
        }
    }

    private void OnCameraOffsetYChanged(float previousValue, float newValue)
    {
        ApplyRemoteCameraOffsetY(newValue);
    }

    private void OnTrackedBodyFrameChanged(VRBodyNetFrame previousValue, VRBodyNetFrame newValue)
    {
        if (!newValue.IsTracked)
        {
            _hasRemoteFrame = false;
            _interpolatedRemoteFrame = default;
        }
        else if (!_hasRemoteFrame)
        {
            _interpolatedRemoteFrame = newValue;
            _hasRemoteFrame = true;
        }
    }

    private void ApplyRemoteCameraOffsetY(float y)
    {
        if (_cameraOffset == null || float.IsNaN(y) || float.IsInfinity(y)) return;
        Vector3 localPos = _cameraOffset.localPosition;
        if (Mathf.Abs(localPos.y - y) > 0.0001f)
        {
            localPos.y = y;
            _cameraOffset.localPosition = localPos;
        }
    }
}
