
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
using UnityEngine.XR.Interaction.Toolkit;
[RequireComponent(typeof(NetworkObject))]
public class PCTrellisSpawnerTool : NetworkBehaviour
{
    [Header("Existing Player References")]
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCObjectGrabber _grabber;
    [SerializeField] private NetworkObject _generatedObjectPrefab;

    [Header("Hugging Face Space Settings")]
    [SerializeField] private string _hfSpaceBaseUrl = "https://trellis-community-trellis.hf.space";
    [Tooltip("Paste your Hugging Face Read token (starts with hf_)")]
    [SerializeField] private string _hfToken = "";

    [Header("Generation Settings")]
    [SerializeField] private bool _runPreprocessIfAvailable = false;
    [SerializeField] private int _seed = 0;
    [SerializeField] private string _resolution = "512";
    [SerializeField] private float _ssGuidanceStrength = 7.5f;
    [SerializeField] private int _ssSamplingSteps = 12;
    [SerializeField] private float _slatGuidanceStrength = 3.0f;
    [SerializeField] private int _slatSamplingSteps = 12;
    [SerializeField] private int _meshSimplifyTarget = 100000;
    [SerializeField] private float _meshSimplify = 0.95f;
    [SerializeField] private int _textureSize = 1024;

    [Header("Spawn Settings")]
    [SerializeField] private float _spawnDistanceFromCenter = 2.0f;
    [SerializeField] private float _fallbackSurfaceOffset = 0.2f;

    private const int START_SESSION_FN_INDEX = 4;
    private const int GENERATE_GLB_FN_INDEX = 11;

    private const string API_PREFIX = "/gradio_api";

    private InputAction _uploadAction;
    private bool _isProcessing;
    private bool _grabSuppressed;
    private bool _grabWasEnabled;
    private CursorLockMode _previousCursorLock;
    private bool _previousCursorVisible;

    private string _sessionHash;

    // Persistent Gradio SSE connection.
    private UnityWebRequest _sseRequest;
    private UnityWebRequestAsyncOperation _sseOperation;
    private SseDownloadHandler _sseHandler;
    private string _sseSessionHash;
    private string _ssePendingText = "";

    private bool IsLocalPC =>
        IsSpawned &&
        IsOwner &&
        OwnerClientId != NetworkManager.ServerClientId;

    private void Awake()
    {
        _uploadAction = new InputAction(
            "Upload Image to Trellis",
            InputActionType.Button,
            "<Keyboard>/u"
        );

        _uploadAction.performed += OnUploadTriggered;
    }

    public override void OnNetworkSpawn()
    {
        if (NetworkManager.Singleton != null &&
            NetworkManager.Singleton.CustomMessagingManager != null)
        {
            NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
                "TrellisGlbPayload",
                OnReceiveGlbPayload
            );

            if (IsServer)
            {
                NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(
                    "TrellisSpawnRequest",
                    OnReceiveSpawnRequest
                );
            }
        }

        if (IsLocalPC)
        {
            _uploadAction.Enable();
        }
    }

    private void OnReceiveGlbPayload(ulong senderClientId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out ulong networkObjectId);
        reader.ReadValueSafe(out int byteLength);

        byte[] glbBytes = new byte[byteLength];
        reader.ReadBytesSafe(ref glbBytes, byteLength);

        if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(
            networkObjectId,
            out NetworkObject netObj))
        {
            if (netObj.TryGetComponent<NetworkGeneratedModel>(out var modelComponent))
            {
                modelComponent.LoadGlbAsync(glbBytes);
            }
        }
    }

    private void OnUploadTriggered(InputAction.CallbackContext context)
    {
        if (!IsLocalPC || _isProcessing) return;

        if (FurnitureHandleInteractor.PCEditingActive || PCFurnitureMenu.IsOpen)
            return;

        OpenWindowsImagePicker();
    }

    private void OpenWindowsImagePicker()
    {
        SuppressControlsForDialog(true);

        string selectedPath = WindowsFileDialog.OpenImageFile();

        SuppressControlsForDialog(false);

        if (!string.IsNullOrEmpty(selectedPath) && File.Exists(selectedPath))
        {
            StartCoroutine(ProcessImageViaSpaceRoutine(selectedPath));
        }
    }

    private void SuppressControlsForDialog(bool suppress)
    {
        if (suppress)
        {
            _previousCursorLock = Cursor.lockState;
            _previousCursorVisible = Cursor.visible;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (_grabber != null && !_grabSuppressed)
            {
                _grabWasEnabled = _grabber.enabled;
                _grabSuppressed = true;
                _grabber.enabled = false;
            }
        }
        else
        {
            Cursor.lockState = _previousCursorLock;
            Cursor.visible = _previousCursorVisible;

            if (_grabSuppressed && _grabber != null)
            {
                _grabber.enabled = _grabWasEnabled;
                _grabSuppressed = false;
            }
        }
    }

    private void ApplyAuthHeader(UnityWebRequest req)
    {
        if (!string.IsNullOrWhiteSpace(_hfToken))
        {
            req.SetRequestHeader(
                "x-hf-authorization",
                $"Bearer {_hfToken.Trim()}"
            );
        }
    }

    private IEnumerator ProcessImageViaSpaceRoutine(string filePath)
    {
        if (string.IsNullOrWhiteSpace(_hfToken))
        {
            Debug.LogError(
                "[Trellis] Hugging Face token is empty. Paste your hf_... token into the Inspector."
            );

            yield break;
        }

        _isProcessing = true;

        string baseUrl = _hfSpaceBaseUrl.TrimEnd('/');
        string fileName = Path.GetFileName(filePath);

        Debug.Log($"[Trellis] Step 1/5: Uploading {fileName}...");

        byte[] rawBytes;

        try
        {
            rawBytes = File.ReadAllBytes(filePath);
        }
        catch (Exception e)
        {
            Debug.LogError($"[Trellis] Could not read image: {e.Message}");
            _isProcessing = false;
            yield break;
        }

        Texture2D tex = new Texture2D(2, 2);

        byte[] imageBytes = tex.LoadImage(rawBytes)
            ? tex.EncodeToPNG()
            : rawBytes;

        Destroy(tex);

        string outFileName =
            Path.GetFileNameWithoutExtension(fileName) + ".png";

        string uploadedServerPath = null;

        yield return TryUpload(
            baseUrl,
            API_PREFIX + "/upload",
            imageBytes,
            outFileName,
            "image/png",
            p => uploadedServerPath = p
        );

        if (string.IsNullOrEmpty(uploadedServerPath))
        {
            Debug.LogError("[Trellis] Image upload failed.");
            _isProcessing = false;
            yield break;
        }

        Debug.Log($"[Trellis] Uploaded image: {uploadedServerPath}");

        // Use the same session hash for both API calls.
        _sessionHash = Guid.NewGuid().ToString();

        Debug.Log("[Trellis] Step 2/5: Starting Gradio session...");

        string sessionResult = null;

        yield return CallGradioEndpoint(
            baseUrl,
            START_SESSION_FN_INDEX,
            "[]",
            _sessionHash,
            120,
            result => sessionResult = result
        );

        if (string.IsNullOrEmpty(sessionResult))
        {
            Debug.LogError("[Trellis] Could not start Gradio session.");
            CloseSseStream();
            _isProcessing = false;
            yield break;
        }

        Debug.Log("[Trellis] Session started.");

        string imageFileData = MakeGradioFileData(
            uploadedServerPath,
            outFileName
        );

        // TRELLIS generation endpoint: 11 client-visible arguments.
        CultureInfo inv = CultureInfo.InvariantCulture;

        string dataArrayJson =
            "[" +
            imageFileData + "," +
            "[]," +
            "false," +
            _seed.ToString(inv) + "," +
            _ssGuidanceStrength.ToString("0.0###", inv) + "," +
            _ssSamplingSteps.ToString(inv) + "," +
            _slatGuidanceStrength.ToString("0.0###", inv) + "," +
            _slatSamplingSteps.ToString(inv) + "," +
            "\"stochastic\"," +
            _meshSimplify.ToString("0.0###", inv) + "," +
            _textureSize.ToString(inv) +
            "]";

        Debug.Log("[Trellis] Step 3/5: Generating 3D model...");
        Debug.Log($"[Trellis] Using fn_index {GENERATE_GLB_FN_INDEX}.");

        string generationResult = null;

        yield return CallGradioEndpoint(
            baseUrl,
            GENERATE_GLB_FN_INDEX,
            dataArrayJson,
            _sessionHash,
            240,
            result => generationResult = result
        );

        if (string.IsNullOrEmpty(generationResult))
        {
            Debug.LogError("[Trellis] Generation failed.");
            CloseSseStream();
            _isProcessing = false;
            yield break;
        }

        Debug.Log("[Trellis] Generation completed.");

        if (TryExtractGlbUrl(
            generationResult,
            baseUrl,
            API_PREFIX,
            out string glbUrl))
        {
            yield return DownloadAndSpawnGlb(glbUrl);
        }
        else
        {
            Debug.LogError(
                "[Trellis] No GLB file found in generation output:\n" +
                generationResult
            );
        }

        CloseSseStream();
        _isProcessing = false;
    }

    private string MakeGradioFileData(string serverPath, string originalName)
    {
        return "{\"path\":\"" + EscapeJson(serverPath) +
               "\",\"meta\":{\"_type\":\"gradio.FileData\"}," +
               "\"orig_name\":\"" + EscapeJson(originalName) + "\"}";
    }

    private string EscapeJson(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";

        return value.Replace("\\", "\\\\")
                    .Replace("\"", "\\\"")
                    .Replace("\n", "\\n")
                    .Replace("\r", "\\r");
    }

    private IEnumerator CallGradioEndpoint(
        string baseUrl,
        int fnIndex,
        string jsonDataArray,
        string sessionHash,
        int timeoutSeconds,
        Action<string> onComplete)
    {
        string joinUrl = baseUrl + API_PREFIX + "/queue/join";

        string payloadJson =
            "{\"data\":" + jsonDataArray +
            ",\"fn_index\":" + fnIndex +
            ",\"session_hash\":\"" + EscapeJson(sessionHash) + "\"}";

        Debug.Log($"[Trellis] Queue POST: {joinUrl}");
        Debug.Log($"[Trellis] fn_index: {fnIndex}");
        Debug.Log($"[Trellis] Queue payload: {payloadJson}");

        string joinResponse;

        using (UnityWebRequest joinReq =
            new UnityWebRequest(joinUrl, "POST"))
        {
            joinReq.uploadHandler = new UploadHandlerRaw(
                Encoding.UTF8.GetBytes(payloadJson)
            );

            joinReq.downloadHandler = new DownloadHandlerBuffer();

            joinReq.SetRequestHeader("Content-Type", "application/json");
            joinReq.SetRequestHeader("x-gradio-user", "api");

            ApplyAuthHeader(joinReq);

            joinReq.timeout = 60;

            yield return joinReq.SendWebRequest();

            if (joinReq.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError(
                    $"[Trellis] Queue POST failed ({joinReq.responseCode}): " +
                    $"{joinReq.error}\n{joinReq.downloadHandler.text}"
                );

                yield break;
            }

            joinResponse = joinReq.downloadHandler.text;
        }

        Debug.Log($"[Trellis] Queue response: {joinResponse}");

        Match eventMatch = Regex.Match(
            joinResponse,
            "\"event_id\"\\s*:\\s*\"([^\"]+)\""
        );

        if (!eventMatch.Success)
        {
            Debug.LogError(
                "[Trellis] Queue response did not contain event_id:\n" +
                joinResponse
            );

            yield break;
        }

        string eventId = eventMatch.Groups[1].Value;

        Debug.Log($"[Trellis] Event ID: {eventId}");

        if (!IsSseStreamUsable(sessionHash))
        {
            CloseSseStream();

            string streamUrl =
                baseUrl +
                API_PREFIX +
                "/queue/data?session_hash=" +
                UnityWebRequest.EscapeURL(sessionHash);

            Debug.Log($"[Trellis] Opening SSE stream: {streamUrl}");

            _sseHandler = new SseDownloadHandler();

            _sseRequest = new UnityWebRequest(streamUrl, "GET");
            _sseRequest.downloadHandler = _sseHandler;

            _sseRequest.SetRequestHeader(
                "Accept",
                "text/event-stream"
            );

            _sseRequest.SetRequestHeader(
                "Cache-Control",
                "no-cache"
            );

            ApplyAuthHeader(_sseRequest);

            _sseRequest.timeout = 0;

            _sseSessionHash = sessionHash;
            _ssePendingText = "";

            _sseOperation = _sseRequest.SendWebRequest();

            float connectionStart = Time.realtimeSinceStartup;

            while (_sseRequest.responseCode == 0 &&
                   !_sseOperation.isDone &&
                   Time.realtimeSinceStartup - connectionStart < 30f)
            {
                yield return null;
            }

            if (_sseRequest.responseCode != 200)
            {
                Debug.LogError(
                    $"[Trellis] Could not open SSE stream. " +
                    $"HTTP {_sseRequest.responseCode}: {_sseRequest.error}\n" +
                    _sseHandler.ReadNewText()
                );

                CloseSseStream();
                yield break;
            }

            Debug.Log("[Trellis] SSE stream connected.");
        }
        else
        {
            Debug.Log("[Trellis] Reusing existing SSE connection.");
        }

        float startTime = Time.realtimeSinceStartup;

        string completedResult = null;
        bool failed = false;
        bool streamClosed = false;

        while (Time.realtimeSinceStartup - startTime < timeoutSeconds)
        {
            _ssePendingText += _sseHandler.ReadNewText();

            if (TryReadSseMessages(
                ref _ssePendingText,
                eventId,
                out completedResult,
                out failed,
                out streamClosed))
            {
                break;
            }

            if (_sseOperation == null || _sseOperation.isDone)
            {
                _ssePendingText += _sseHandler.ReadNewText();

                TryReadSseMessages(
                    ref _ssePendingText,
                    eventId,
                    out completedResult,
                    out failed,
                    out streamClosed
                );

                break;
            }

            yield return null;
        }

        if (!string.IsNullOrEmpty(completedResult))
        {
            Debug.Log($"[Trellis] Event {eventId} completed.");

            onComplete?.Invoke(completedResult);
        }
        else if (failed)
        {
            Debug.LogError(
                $"[Trellis] Gradio event {eventId} failed."
            );
        }
        else if (streamClosed)
        {
            Debug.LogError(
                "[Trellis] Gradio closed the SSE stream before the event completed."
            );

            CloseSseStream();
        }
        else if (_sseOperation == null || _sseOperation.isDone)
        {
            Debug.LogError(
                $"[Trellis] SSE connection ended unexpectedly: " +
                $"{_sseRequest?.error}"
            );

            CloseSseStream();
        }
        else
        {
            Debug.LogError(
                $"[Trellis] Timed out waiting for event {eventId}."
            );
        }
    }

    private bool IsSseStreamUsable(string sessionHash)
    {
        return _sseRequest != null &&
               _sseOperation != null &&
               _sseHandler != null &&
               !_sseOperation.isDone &&
               _sseRequest.responseCode == 200 &&
               _sseSessionHash == sessionHash;
    }

    private void CloseSseStream()
    {
        if (_sseRequest != null)
        {
            try
            {
                _sseRequest.Abort();
                _sseRequest.Dispose();
            }
            catch (Exception e)
            {
                Debug.LogWarning(
                    $"[Trellis] Error closing SSE stream: {e.Message}"
                );
            }
        }

        _sseRequest = null;
        _sseOperation = null;
        _sseHandler = null;
        _sseSessionHash = null;
        _ssePendingText = "";
    }

    private bool TryReadSseMessages(
        ref string pendingText,
        string expectedEventId,
        out string completedResult,
        out bool failed,
        out bool streamClosed)
    {
        completedResult = null;
        failed = false;
        streamClosed = false;

        if (string.IsNullOrEmpty(pendingText))
            return false;

        pendingText = pendingText.Replace("\r\n", "\n");

        int separatorIndex;

        while ((separatorIndex = pendingText.IndexOf(
            "\n\n",
            StringComparison.Ordinal)) >= 0)
        {
            string eventBlock = pendingText.Substring(
                0,
                separatorIndex
            );

            pendingText = pendingText.Substring(
                separatorIndex + 2
            );

            Match dataMatch = Regex.Match(
                eventBlock,
                @"(?m)^data:\s*(.+)$"
            );

            if (!dataMatch.Success)
                continue;

            string json = dataMatch.Groups[1].Value.Trim();

            Match msgMatch = Regex.Match(
                json,
                "\"msg\"\\s*:\\s*\"([^\"]+)\""
            );

            if (!msgMatch.Success)
                continue;

            string messageType = msgMatch.Groups[1].Value;

            if (messageType == "heartbeat")
                continue;

            if (messageType == "close_stream")
            {
                Debug.Log("[Trellis] Received close_stream.");
                streamClosed = true;
                return true;
            }

            if (json.Contains("Server stopped unexpectedly."))
            {
                Debug.LogError(
                    $"[Trellis] Gradio server stopped: {json}"
                );

                failed = true;
                return true;
            }

            if (messageType == "queue_full")
            {
                Debug.LogError("[Trellis] Gradio queue is full.");
                failed = true;
                return true;
            }

            Match idMatch = Regex.Match(
                json,
                "\"event_id\"\\s*:\\s*\"([^\"]+)\""
            );

            string receivedEventId = idMatch.Success
                ? idMatch.Groups[1].Value
                : null;

            if (receivedEventId != expectedEventId)
                continue;

            Debug.Log($"[Trellis] SSE message: {messageType}");

            if (messageType == "log")
            {
                Debug.Log($"[Trellis] Gradio log: {json}");
                continue;
            }

            if (messageType == "unexpected_error")
            {
                Debug.LogError(
                    $"[Trellis] Server error: {json}"
                );

                failed = true;
                return true;
            }

            if (messageType == "process_completed")
            {
                if (Regex.IsMatch(
                    json,
                    "\"success\"\\s*:\\s*false"))
                {
                    Debug.LogError(
                        $"[Trellis] Generation returned success=false:\n{json}"
                    );

                    failed = true;
                    return true;
                }

                completedResult = json;
                return true;
            }
        }

        return false;
    }

    private bool TryExtractGlbUrl(
        string sseBody,
        string baseUrl,
        string apiPrefix,
        out string glbUrl)
    {
        glbUrl = null;

        Match urlMatch = Regex.Match(
            sseBody,
            "\"url\"\\s*:\\s*\"([^\"]+\\.glb[^\"]*)\""
        );

        if (urlMatch.Success)
        {
            string candidate = urlMatch.Groups[1].Value
                .Replace("\\/", "/");

            if (candidate.StartsWith("https://") ||
                candidate.StartsWith("http://"))
            {
                glbUrl = candidate;
                return true;
            }

            if (candidate.StartsWith("/"))
            {
                glbUrl = baseUrl + candidate;
                return true;
            }

            glbUrl = baseUrl + "/" + candidate;
            return true;
        }

        Match pathMatch = Regex.Match(
            sseBody,
            "\"path\"\\s*:\\s*\"([^\"]+\\.glb)\""
        );

        if (pathMatch.Success)
        {
            string path = pathMatch.Groups[1].Value;

            glbUrl =
                baseUrl +
                apiPrefix +
                "/file=" +
                path;

            return true;
        }

        Match absoluteMatch = Regex.Match(
            sseBody,
            @"https?://[^""\s]+\.glb"
        );

        if (absoluteMatch.Success)
        {
            glbUrl = absoluteMatch.Value;
            return true;
        }

        return false;
    }

    private IEnumerator TryUpload(
        string baseUrl,
        string uploadRoute,
        byte[] imageBytes,
        string fileName,
        string mimeType,
        Action<string> onSuccess)
    {
        WWWForm form = new WWWForm();

        form.AddBinaryData(
            "files",
            imageBytes,
            fileName,
            mimeType
        );

        using UnityWebRequest req = UnityWebRequest.Post(
            baseUrl + uploadRoute,
            form
        );

        ApplyAuthHeader(req);

        req.timeout = 120;

        yield return req.SendWebRequest();

        if (req.result == UnityWebRequest.Result.Success)
        {
            Match match = Regex.Match(
                req.downloadHandler.text,
                "\"([^\"]+)\""
            );

            if (match.Success)
            {
                onSuccess?.Invoke(match.Groups[1].Value);
            }
            else
            {
                Debug.LogError(
                    "[Trellis] Upload response did not contain a file path: " +
                    req.downloadHandler.text
                );
            }
        }
        else
        {
            Debug.LogError(
                $"[Trellis] Upload failed ({req.responseCode}): " +
                $"{req.error}\n{req.downloadHandler.text}"
            );
        }
    }

    private IEnumerator DownloadAndSpawnGlb(string glbUrl)
    {
        Debug.Log("[Trellis] Step 4/5: Downloading GLB...");
        Debug.Log($"[Trellis] GLB URL: {glbUrl}");

        using UnityWebRequest glbReq = UnityWebRequest.Get(glbUrl);

        ApplyAuthHeader(glbReq);

        glbReq.timeout = 120;

        yield return glbReq.SendWebRequest();

        if (glbReq.result != UnityWebRequest.Result.Success)
        {
            Debug.LogError(
                $"[Trellis] Failed to download GLB: " +
                $"{glbReq.error}\n{glbReq.downloadHandler.text}"
            );

            yield break;
        }

        byte[] glbBytes = glbReq.downloadHandler.data;

        if (glbBytes == null || glbBytes.Length == 0)
        {
            Debug.LogError("[Trellis] Downloaded GLB is empty.");
            yield break;
        }

        Debug.Log(
            $"[Trellis] Downloaded {glbBytes.Length} bytes."
        );

        Debug.Log("[Trellis] Step 5/5: Spawning model...");

        SpawnObjectInCenterOfScreen(glbBytes);
    }


    private void OnReceiveSpawnRequest(ulong senderClientId, FastBufferReader reader)
    {
        if (!IsServer || senderClientId != OwnerClientId || OwnerClientId == NetworkManager.ServerClientId)
            return;

        reader.ReadValueSafe(out int byteLength);
        if (byteLength <= 0 || byteLength > 64 * 1024 * 1024)
            return;

        byte[] glbBytes = new byte[byteLength];
        reader.ReadBytesSafe(ref glbBytes, byteLength);
        SpawnObjectInCenterOfScreen(glbBytes);
    }

    private void SpawnObjectInCenterOfScreen(byte[] glbBytes)
    {
        if (_generatedObjectPrefab == null)
        {
            Debug.LogError(
                "[Trellis] Cannot spawn: prefab reference is missing."
            );

            return;
        }

        if (!IsServer)
        {
            if (NetworkManager.Singleton == null || NetworkManager.Singleton.CustomMessagingManager == null ||
                glbBytes == null || glbBytes.Length == 0)
            {
                return;
            }

            int capacity = glbBytes.Length + sizeof(int) + sizeof(int);
            using var writer = new FastBufferWriter(capacity, Unity.Collections.Allocator.Temp);
            writer.WriteValueSafe(glbBytes.Length);
            writer.WriteBytesSafe(glbBytes);

            NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
                "TrellisSpawnRequest",
                NetworkManager.ServerClientId,
                writer,
                NetworkDelivery.ReliableFragmentedSequenced
            );
            return;
        }

        // Fixed position inside the room.
        Vector3 spawnPos = new Vector3(2f, 0.3f, 0f);

        // Face toward the front of the room.
        Quaternion spawnRot = Quaternion.identity;

        NetworkObject instance = Instantiate(
            _generatedObjectPrefab,
            spawnPos,
            spawnRot
        );

        instance.Spawn(true);

        if (instance.TryGetComponent<NetworkGeneratedModel>(
            out var modelComponent))
        {
            modelComponent.InitializeOnServer(glbBytes);
        }
        else
        {
            Debug.LogError(
                "[Trellis] Generated prefab has no NetworkGeneratedModel component."
            );
        }

        Debug.Log($"[Trellis] Model spawned inside room at {spawnPos}.");
    }


    public override void OnNetworkDespawn()
    {
        _uploadAction?.Disable();

        CloseSseStream();

        if (NetworkManager.Singleton != null &&
            NetworkManager.Singleton.CustomMessagingManager != null)
        {
            NetworkManager.Singleton.CustomMessagingManager
                .UnregisterNamedMessageHandler("TrellisGlbPayload");
            NetworkManager.Singleton.CustomMessagingManager
                .UnregisterNamedMessageHandler("TrellisSpawnRequest");
        }
    }

    public override void OnDestroy()
    {
        CloseSseStream();

        _uploadAction?.Dispose();
        base.OnDestroy();
    }
}

public class SseDownloadHandler : DownloadHandlerScript
{
    private readonly object _lock = new object();
    private readonly StringBuilder _received = new StringBuilder();

    public SseDownloadHandler() : base(new byte[8192])
    {
    }

    protected override bool ReceiveData(
        byte[] data,
        int dataLength)
    {
        if (data == null || dataLength <= 0)
            return true;

        lock (_lock)
        {
            _received.Append(
                Encoding.UTF8.GetString(data, 0, dataLength)
            );
        }

        return true;
    }

    public string ReadNewText()
    {
        lock (_lock)
        {
            if (_received.Length == 0)
                return "";

            string result = _received.ToString();
            _received.Length = 0;

            return result;
        }
    }

    protected override byte[] GetData()
    {
        return null;
    }

    protected override string GetText()
    {
        return "";
    }
}

public static class WindowsFileDialog
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public string lpstrFilter;
        public string lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public string lpstrFile;
        public int nMaxFile;
        public string lpstrFileTitle;
        public int nMaxFileTitle;
        public string lpstrInitialDir;
        public string lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public string lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int flagsEx;
    }

    [DllImport(
        "comdlg32.dll",
        SetLastError = true,
        CharSet = CharSet.Auto
    )]
    private static extern bool GetOpenFileName(
        ref OpenFileName ofn
    );

    public static string OpenImageFile()
    {
#if UNITY_EDITOR
        return UnityEditor.EditorUtility.OpenFilePanel(
            "Select Image for TRELLIS",
            "",
            "png,jpg,jpeg"
        );

#elif UNITY_STANDALONE_WIN
        var ofn = new OpenFileName();

        ofn.lStructSize = Marshal.SizeOf(ofn);

        ofn.lpstrFilter =
            "Image Files (*.png;*.jpg;*.jpeg)\0" +
            "*.png;*.jpg;*.jpeg\0" +
            "All Files (*.*)\0*.*\0";

        ofn.lpstrFile = new string(new char[256]);
        ofn.nMaxFile = ofn.lpstrFile.Length;

        ofn.lpstrFileTitle = new string(new char[64]);
        ofn.nMaxFileTitle = ofn.lpstrFileTitle.Length;

        ofn.lpstrTitle =
            "Select an Image to Generate 3D Object";

        ofn.Flags =
            0x00080000 |
            0x00001000 |
            0x00000800 |
            0x00000008;

        return GetOpenFileName(ref ofn)
            ? ofn.lpstrFile
            : null;

#else
        Debug.LogWarning(
            "Native file dialog is only configured for Windows."
        );

        return null;
#endif
    }
}
