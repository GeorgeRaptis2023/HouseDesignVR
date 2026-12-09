using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

/// <summary>
/// Lightweight native Unity <see cref="OpenXRFeature"/> that queries Meta Quest 3 Inside-Out Body Tracking
/// (<c>XR_FB_body_tracking</c> + <c>XR_META_body_tracking_fidelity</c>) and optional Generative Legs
/// (<c>XR_META_body_tracking_full_body</c>) directly through the active OpenXR runtime (Quest Link on Windows
/// or Standalone Android).
/// <para>
/// Marked <c>Required = false</c> so the project still launches cleanly without a Quest 3 (XR Device Simulator,
/// non-Meta headsets, or MPPM clones).
/// </para>
/// </summary>
#if UNITY_EDITOR
[UnityEditor.XR.OpenXR.Features.OpenXRFeature(
    UiName = "Meta Quest Body Tracking",
    BuildTargetGroups = new[] { UnityEditor.BuildTargetGroup.Standalone, UnityEditor.BuildTargetGroup.Android },
    Company = "HouseDesignVR",
    Desc = "Reads Meta Quest 3 Inside-Out Body Tracking (XR_FB_body_tracking) and Generative Legs (XR_META_body_tracking_full_body) over Quest Link and Android.",
    OpenxrExtensionStrings = "XR_FB_body_tracking XR_META_body_tracking_full_body XR_META_body_tracking_fidelity XR_KHR_win32_convert_performance_counter_time XR_KHR_convert_timespec_time",
    Version = "1.0.0",
    FeatureId = FeatureId,
    Required = false)]
#endif
public class MetaQuestBodyTrackingFeature : OpenXRFeature
{
    public const string FeatureId = "com.housedesignvr.openxr.metaquestbodytracking";

    private const string ExtBodyTracking = "XR_FB_body_tracking";
    private const string ExtFullBody = "XR_META_body_tracking_full_body";
    private const string ExtFidelity = "XR_META_body_tracking_fidelity";
    private const string ExtWin32Time = "XR_KHR_win32_convert_performance_counter_time";

    private const uint XrTypeBodyTrackerCreateInfoFB = 1000076001;
    private const uint XrTypeBodyJointsLocateInfoFB = 1000076002;
    private const uint XrTypeBodyJointLocationsFB = 1000076005;

    private const int XrBodyJointSetDefaultFB = 0;
    private const int XrBodyJointSetFullBodyMeta = 1000274000;
    private const int XrBodyTrackingFidelityHighMeta = 2;

    private const ulong XrSpaceLocationOrientationValidBit = 0x1;
    private const ulong XrSpaceLocationPositionValidBit = 0x2;

    [Header("Quest 3 Tracking Options")]
    [SerializeField, Tooltip("Requests XR_META_body_tracking_full_body (84 joints with Generative Legs) when supported by the runtime.")]
    private bool _requestFullBody = true;

    [SerializeField, Tooltip("Requests HIGH fidelity (Quest 3 Inside-Out camera body tracking) when supported.")]
    private bool _requestHighFidelity = true;

    public static MetaQuestBodyTrackingFeature Instance { get; private set; }

    public bool IsBodyTrackingSupported => _bodyTrackingSupported;
    public bool IsFullBodyActive => _usingFullBody;
    public bool IsHighFidelityRequested => _highFidelityApplied;
    public bool IsTrackerReady => _bodyTracker != 0 && _session != 0;
    public bool HasActiveFrame => _lastLocateActive;
    public float LastConfidence => _lastConfidence;
    public int TrackedJointCount => _lastTrackedJointCount;
    public string StatusMessage => _statusMessage;

    private ulong _xrInstance;
    private ulong _session;
    private ulong _appSpace;
    private ulong _bodyTracker;

    private bool _bodyTrackingSupported;
    private bool _fullBodySupported;
    private bool _fidelitySupported;
    private bool _win32TimeSupported;
    private bool _usingFullBody;
    private bool _highFidelityApplied;

    private int _jointCapacity;
    private IntPtr _nativeJointBuffer = IntPtr.Zero;
    private XrBodyJointLocationFB[] _managedJoints;
    private Pose[] _unityJointPoses;
    private bool[] _jointValid;
    private int _lastSampleFrame = -1;
    private bool _lastLocateActive;
    private float _lastConfidence;
    private int _lastTrackedJointCount;
    private string _statusMessage = "Not initialized (no OpenXR session)";

    private XrGetInstanceProcAddrDelegate _getProcAddr;
    private XrCreateBodyTrackerFBDelegate _xrCreateBodyTrackerFB;
    private XrDestroyBodyTrackerFBDelegate _xrDestroyBodyTrackerFB;
    private XrLocateBodyJointsFBDelegate _xrLocateBodyJointsFB;
    private XrRequestBodyTrackingFidelityMETADelegate _xrRequestBodyTrackingFidelityMETA;
    private XrConvertWin32PerfCounterToTimeKHRDelegate _xrConvertWin32Time;

    [StructLayout(LayoutKind.Sequential)]
    private struct XrVector3f
    {
        public float x, y, z;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XrQuaternionf
    {
        public float x, y, z, w;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XrPosef
    {
        public XrQuaternionf orientation;
        public XrVector3f position;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XrBodyTrackerCreateInfoFB
    {
        public uint type;
        public IntPtr next;
        public int bodyJointSet;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XrBodyJointsLocateInfoFB
    {
        public uint type;
        public IntPtr next;
        public ulong baseSpace;
        public long time;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XrBodyJointLocationFB
    {
        public ulong locationFlags;
        public XrPosef pose;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XrBodyJointLocationsFB
    {
        public uint type;
        public IntPtr next;
        public uint isActive;
        public float confidence;
        public uint jointCount;
        public IntPtr jointLocations;
        public uint skeletonChangedCount;
        public long time;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int XrGetInstanceProcAddrDelegate(ulong instance, [MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr function);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int XrCreateBodyTrackerFBDelegate(ulong session, ref XrBodyTrackerCreateInfoFB createInfo, out ulong bodyTracker);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int XrDestroyBodyTrackerFBDelegate(ulong bodyTracker);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int XrLocateBodyJointsFBDelegate(ulong bodyTracker, ref XrBodyJointsLocateInfoFB locateInfo, ref XrBodyJointLocationsFB locations);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int XrRequestBodyTrackingFidelityMETADelegate(ulong bodyTracker, int fidelity);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int XrConvertWin32PerfCounterToTimeKHRDelegate(ulong instance, ref long performanceCounter, out long time);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [DllImport("kernel32.dll")]
    private static extern bool QueryPerformanceCounter(out long lpPerformanceCount);
#endif

    protected override void OnEnable()
    {
        base.OnEnable();
        Instance = this;
    }

    protected override void OnDisable()
    {
        if (Instance == this) Instance = null;
        ReleaseTrackerAndBuffers();
        base.OnDisable();
    }

    protected override bool OnInstanceCreate(ulong xrInstance)
    {
        Instance = this;
        _xrInstance = xrInstance;
        _bodyTrackingSupported = OpenXRRuntime.IsExtensionEnabled(ExtBodyTracking);
        _fullBodySupported = OpenXRRuntime.IsExtensionEnabled(ExtFullBody);
        _fidelitySupported = OpenXRRuntime.IsExtensionEnabled(ExtFidelity);
        _win32TimeSupported = OpenXRRuntime.IsExtensionEnabled(ExtWin32Time);

        if (!_bodyTrackingSupported)
        {
            _statusMessage = "XR_FB_body_tracking not enabled by active OpenXR runtime (check Meta Horizon Link -> Developer Runtime Features).";
            return true; // Non-required: let OpenXR run normally and fall back to Phase 1 3-point IK.
        }

        IntPtr procPtr = xrGetInstanceProcAddr;
        if (procPtr == IntPtr.Zero)
        {
            _bodyTrackingSupported = false;
            _statusMessage = "xrGetInstanceProcAddr unavailable.";
            return true;
        }

        _getProcAddr = Marshal.GetDelegateForFunctionPointer<XrGetInstanceProcAddrDelegate>(procPtr);
        _xrCreateBodyTrackerFB = LoadExtensionFunction<XrCreateBodyTrackerFBDelegate>("xrCreateBodyTrackerFB");
        _xrDestroyBodyTrackerFB = LoadExtensionFunction<XrDestroyBodyTrackerFBDelegate>("xrDestroyBodyTrackerFB");
        _xrLocateBodyJointsFB = LoadExtensionFunction<XrLocateBodyJointsFBDelegate>("xrLocateBodyJointsFB");

        if (_fidelitySupported)
        {
            _xrRequestBodyTrackingFidelityMETA = LoadExtensionFunction<XrRequestBodyTrackingFidelityMETADelegate>("xrRequestBodyTrackingFidelityMETA");
        }

        if (_win32TimeSupported)
        {
            _xrConvertWin32Time = LoadExtensionFunction<XrConvertWin32PerfCounterToTimeKHRDelegate>("xrConvertWin32PerformanceCounterToTimeKHR");
        }

        if (_xrCreateBodyTrackerFB == null || _xrDestroyBodyTrackerFB == null || _xrLocateBodyJointsFB == null)
        {
            _bodyTrackingSupported = false;
            _statusMessage = "Failed to resolve XR_FB_body_tracking function pointers.";
            return true;
        }

        _statusMessage = _fullBodySupported
            ? "OpenXR body tracking ready (Full Body + IOBT supported)."
            : "OpenXR body tracking ready (Upper Body supported).";
        return true;
    }

    protected override void OnSessionCreate(ulong xrSession)
    {
        _session = xrSession;
        _appSpace = GetCurrentAppSpace();
        TryCreateTracker();
    }

    protected override void OnAppSpaceChange(ulong xrSpace)
    {
        _appSpace = xrSpace;
    }

    protected override void OnSessionDestroy(ulong xrSession)
    {
        ReleaseTrackerAndBuffers();
        _session = 0;
        _appSpace = 0;
    }

    protected override void OnInstanceDestroy(ulong xrInstance)
    {
        ReleaseTrackerAndBuffers();
        _xrInstance = 0;
        _bodyTrackingSupported = false;
        _statusMessage = "OpenXR instance destroyed.";
    }

    /// <summary>
    /// Refreshes joint locations for the current frame (at most once per Unity frame) and returns
    /// whether the OpenXR runtime reported an active body tracking pose.
    /// </summary>
    public bool TryGetLatestJoints(out Pose[] unityPoses, out bool[] validFlags, out bool isFullBody)
    {
        unityPoses = _unityJointPoses;
        validFlags = _jointValid;
        isFullBody = _usingFullBody;

        if (!IsTrackerReady || _nativeJointBuffer == IntPtr.Zero)
        {
            return false;
        }

        if (_lastSampleFrame == Time.frameCount)
        {
            return _lastLocateActive;
        }

        _lastSampleFrame = Time.frameCount;
        _lastLocateActive = false;
        _lastTrackedJointCount = 0;

        ulong baseSpace = _appSpace != 0 ? _appSpace : GetCurrentAppSpace();
        if (baseSpace == 0 || !TryGetCurrentXrTime(out long xrTime))
        {
            return false;
        }

        var locateInfo = new XrBodyJointsLocateInfoFB
        {
            type = XrTypeBodyJointsLocateInfoFB,
            next = IntPtr.Zero,
            baseSpace = baseSpace,
            time = xrTime
        };

        var locations = new XrBodyJointLocationsFB
        {
            type = XrTypeBodyJointLocationsFB,
            next = IntPtr.Zero,
            isActive = 0,
            confidence = 0f,
            jointCount = (uint)_jointCapacity,
            jointLocations = _nativeJointBuffer,
            skeletonChangedCount = 0,
            time = 0
        };

        int result = _xrLocateBodyJointsFB(_bodyTracker, ref locateInfo, ref locations);
        if (result < 0)
        {
            _statusMessage = $"xrLocateBodyJointsFB returned error {result}.";
            return false;
        }

        _lastConfidence = locations.confidence;
        if (locations.isActive == 0)
        {
            _statusMessage = "Body tracker created, waiting for active Quest 3 body tracking frame.";
            return false;
        }

        int stride = Marshal.SizeOf<XrBodyJointLocationFB>();
        int validCount = 0;
        for (int i = 0; i < _jointCapacity; i++)
        {
            IntPtr elemPtr = IntPtr.Add(_nativeJointBuffer, i * stride);
            XrBodyJointLocationFB loc = Marshal.PtrToStructure<XrBodyJointLocationFB>(elemPtr);
            _managedJoints[i] = loc;

            bool posValid = (loc.locationFlags & XrSpaceLocationPositionValidBit) != 0;
            bool rotValid = (loc.locationFlags & XrSpaceLocationOrientationValidBit) != 0;
            if (posValid && rotValid)
            {
                _unityJointPoses[i] = OpenXRBodyMath.ToUnityPose(
                    loc.pose.position.x,
                    loc.pose.position.y,
                    loc.pose.position.z,
                    loc.pose.orientation.x,
                    loc.pose.orientation.y,
                    loc.pose.orientation.z,
                    loc.pose.orientation.w);
                _jointValid[i] = true;
                validCount++;
            }
            else
            {
                _jointValid[i] = false;
            }
        }

        _lastTrackedJointCount = validCount;
        _lastLocateActive = validCount > 0;
        if (_lastLocateActive)
        {
            _statusMessage = _usingFullBody
                ? $"Active: Full Body ({validCount}/{_jointCapacity} joints, conf {_lastConfidence:F2})"
                : $"Active: Upper Body ({validCount}/{_jointCapacity} joints, conf {_lastConfidence:F2})";
        }

        return _lastLocateActive;
    }

    private void TryCreateTracker()
    {
        ReleaseTrackerAndBuffers();
        if (!_bodyTrackingSupported || _session == 0 || _xrCreateBodyTrackerFB == null) return;

        bool wantFullBody = _requestFullBody && _fullBodySupported;
        var createInfo = new XrBodyTrackerCreateInfoFB
        {
            type = XrTypeBodyTrackerCreateInfoFB,
            next = IntPtr.Zero,
            bodyJointSet = wantFullBody ? XrBodyJointSetFullBodyMeta : XrBodyJointSetDefaultFB
        };

        int res = _xrCreateBodyTrackerFB(_session, ref createInfo, out ulong tracker);
        if (res < 0 && wantFullBody)
        {
            // Fall back to standard upper-body joint set if runtime rejects full-body set.
            wantFullBody = false;
            createInfo.bodyJointSet = XrBodyJointSetDefaultFB;
            res = _xrCreateBodyTrackerFB(_session, ref createInfo, out tracker);
        }

        if (res < 0 || tracker == 0)
        {
            _statusMessage = $"xrCreateBodyTrackerFB failed ({res}). Falling back to 3-point IK.";
            return;
        }

        _bodyTracker = tracker;
        _usingFullBody = wantFullBody;
        _jointCapacity = wantFullBody ? OpenXRBodyMath.FullBodyJointCount : OpenXRBodyMath.UpperBodyJointCount;

        int stride = Marshal.SizeOf<XrBodyJointLocationFB>();
        _nativeJointBuffer = Marshal.AllocHGlobal(stride * _jointCapacity);
        _managedJoints = new XrBodyJointLocationFB[_jointCapacity];
        _unityJointPoses = new Pose[_jointCapacity];
        _jointValid = new bool[_jointCapacity];

        if (_requestHighFidelity && _xrRequestBodyTrackingFidelityMETA != null)
        {
            int fidRes = _xrRequestBodyTrackingFidelityMETA(_bodyTracker, XrBodyTrackingFidelityHighMeta);
            _highFidelityApplied = fidRes >= 0;
        }

        _statusMessage = _usingFullBody
            ? $"Tracker created: Full Body ({_jointCapacity} joints, HighFidelity={_highFidelityApplied})."
            : $"Tracker created: Upper Body ({_jointCapacity} joints, HighFidelity={_highFidelityApplied}).";
    }

    private void ReleaseTrackerAndBuffers()
    {
        if (_bodyTracker != 0 && _xrDestroyBodyTrackerFB != null)
        {
            try { _xrDestroyBodyTrackerFB(_bodyTracker); }
            catch { }
        }
        _bodyTracker = 0;

        if (_nativeJointBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_nativeJointBuffer);
            _nativeJointBuffer = IntPtr.Zero;
        }

        _managedJoints = null;
        _unityJointPoses = null;
        _jointValid = null;
        _jointCapacity = 0;
        _usingFullBody = false;
        _highFidelityApplied = false;
        _lastLocateActive = false;
        _lastTrackedJointCount = 0;
        _lastSampleFrame = -1;
    }

    private bool TryGetCurrentXrTime(out long xrTime)
    {
        xrTime = 0;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (_xrConvertWin32Time != null && _xrInstance != 0 && QueryPerformanceCounter(out long qpc))
        {
            int res = _xrConvertWin32Time(_xrInstance, ref qpc, out xrTime);
            return res >= 0 && xrTime > 0;
        }
#endif
        return false;
    }

    private T LoadExtensionFunction<T>(string functionName) where T : Delegate
    {
        if (_getProcAddr == null || _xrInstance == 0) return null;
        int res = _getProcAddr(_xrInstance, functionName, out IntPtr fnPtr);
        if (res < 0 || fnPtr == IntPtr.Zero) return null;
        return Marshal.GetDelegateForFunctionPointer<T>(fnPtr);
    }
}
