using UnityEngine;
using System;
using System.Collections.Generic;
using System.Text;

[RequireComponent(typeof(Unity.Netcode.NetworkObject))]
public class PCSceneNoteTool : Unity.Netcode.NetworkBehaviour
{
    public const int MaxCharacters = 160;
    public const int MaxNotes = 128;
    [Header("Existing player references")]
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCObjectGrabber _grabber;
    [SerializeField] private GameObject _editorPrefab;
    [SerializeField] private TMPro.TMP_FontAsset _font;
    [Header("Annotations")]
    [SerializeField] private float _maxPlacementDistance = 40f;
    [SerializeField] private float _surfaceOffset = 0.08f;
    [SerializeField] private float _submitInterval = 0.5f;
    [SerializeField] private Vector2 _labelSize = new Vector2(2.4f, 0.9f);
    [SerializeField] private float _labelFontSize = 3.5f;

    public struct NoteRecord : Unity.Netcode.INetworkSerializable, IEquatable<NoteRecord>
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Unity.Collections.FixedString512Bytes Text;
        public void NetworkSerialize<T>(Unity.Netcode.BufferSerializer<T> serializer) where T : Unity.Netcode.IReaderWriter
        {
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Normal);
            serializer.SerializeValue(ref Text);
        }
        public bool Equals(NoteRecord other) => Position.Equals(other.Position) && Normal.Equals(other.Normal) && Text.Equals(other.Text);
    }

    public enum ToolMode { Idle, Placing, Editing }
    private Unity.Netcode.NetworkList<NoteRecord> _notes;
    private readonly List<TMPro.TextMeshPro> _views = new List<TMPro.TextMeshPro>();
    private UnityEngine.InputSystem.InputAction _arm, _click, _pointer, _submit, _cancel;
    private UnityEngine.InputSystem.Keyboard _keyboard;
    private GameObject _editor;
    private GameObject _panel;
    private RectTransform _panelRect, _canvasRect;
    private TMPro.TMP_InputField _input;
    private TMPro.TMP_Text _hint, _status;
    private GameObject _viewRoot;
    private TMPro.TextMeshPro _draft;
    private UnityEngine.Mesh _backgroundMesh;
    private UnityEngine.Material _backgroundMaterial;
    private Camera _viewerCamera;
    private Vector3 _draftPosition, _draftNormal;
    private int _placeFrame = -1;
    private Vector2 _clickPosition;
    private bool _armPending, _submitPending, _cancelPending;
    private bool _grabSuppressed, _grabWasEnabled;
    private bool _mouseDown;
    private CursorLockMode _previousCursorLock;
    private bool _previousCursorVisible;
    private int _compositionLength;
    private double _nextSubmitTime;
    private int _placementMask;
    public ToolMode Mode { get; private set; }
    public int NoteCount => _notes == null ? 0 : _notes.Count;
    private bool IsLocalPC => IsSpawned && IsOwner && OwnerClientId == Unity.Netcode.NetworkManager.ServerClientId;

    private void Awake()
    {
        _notes = new Unity.Netcode.NetworkList<NoteRecord>();
        _arm = new UnityEngine.InputSystem.InputAction("Place scene note", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/t");
        _click = new UnityEngine.InputSystem.InputAction("Choose note position", UnityEngine.InputSystem.InputActionType.Button, "<Mouse>/leftButton");
        _pointer = new UnityEngine.InputSystem.InputAction("Note pointer", UnityEngine.InputSystem.InputActionType.Value, "<Mouse>/position");
        _submit = new UnityEngine.InputSystem.InputAction("Publish note", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/enter");
        UnityEngine.InputSystem.InputActionSetupExtensions.AddBinding(_submit, "<Keyboard>/numpadEnter");
        _cancel = new UnityEngine.InputSystem.InputAction("Cancel note", UnityEngine.InputSystem.InputActionType.Button, "<Keyboard>/escape");
        _arm.performed += OnArm;
        _click.performed += OnClick;
        _click.canceled += OnMouseReleased;
        _submit.performed += OnSubmitKey;
        _cancel.performed += OnCancel;
        int ceilingLayer = LayerMask.NameToLayer("PCInvisible");
        _placementMask = ceilingLayer < 0 ? ~0 : ~(1 << ceilingLayer);
    }

    public override void OnNetworkSpawn()
    {
        _notes.OnListChanged += OnNotesChanged;
        ReplayNotes();
        if (IsLocalPC && isActiveAndEnabled) EnableAuthoring();
    }

    private void EnableAuthoring()
    {
        if (_editor == null)
        {
            if (_editorPrefab == null || _playerCamera == null || _font == null)
            { Debug.LogError("Scene notes require editor, camera, and font references.", this); return; }
            _editor = Instantiate(_editorPrefab);
            _input = _editor.GetComponentInChildren<TMPro.TMP_InputField>(true);
            _panel = _input.transform.parent.gameObject;
            _panelRect = _panel.GetComponent<RectTransform>();
            _canvasRect = _editor.GetComponent<RectTransform>();
            foreach (var text in _editor.GetComponentsInChildren<TMPro.TMP_Text>(true))
            {
                if (text.name == "PlacementHint") _hint = text;
                if (text.name == "StatusMessage") _status = text;
            }
            _input.onValueChanged.AddListener(OnTextChanged);
            _input.onSubmit.AddListener(OnInputSubmit);
            _panel.SetActive(false);
            if (_hint != null) _hint.gameObject.SetActive(false);
        }
        _keyboard = UnityEngine.InputSystem.Keyboard.current;
        if (_keyboard != null) { _keyboard.onIMECompositionChange -= OnComposition; _keyboard.onIMECompositionChange += OnComposition; }
        _arm.Enable(); _click.Enable(); _pointer.Enable(); _submit.Enable(); _cancel.Enable();
    }

    private void OnEnable() { if (IsLocalPC && _arm != null) EnableAuthoring(); }
    private void OnArm(UnityEngine.InputSystem.InputAction.CallbackContext context) { if (Mode == ToolMode.Idle) _armPending = true; }
    private void OnClick(UnityEngine.InputSystem.InputAction.CallbackContext context)
    {
        _mouseDown = true;
        if (Mode == ToolMode.Placing) { _placeFrame = Time.frameCount; _clickPosition = _pointer.ReadValue<Vector2>(); }
    }
    private void OnMouseReleased(UnityEngine.InputSystem.InputAction.CallbackContext context) { _mouseDown = false; }
    private void OnSubmitKey(UnityEngine.InputSystem.InputAction.CallbackContext context) { if (Mode == ToolMode.Editing && _compositionLength == 0) _submitPending = true; }
    private void OnCancel(UnityEngine.InputSystem.InputAction.CallbackContext context) { if (Mode != ToolMode.Idle) _cancelPending = true; }
    private void OnComposition(UnityEngine.InputSystem.LowLevel.IMECompositionString composition) { _compositionLength = composition.ToString().Length; }
    private void OnInputSubmit(string text) { if (Mode == ToolMode.Editing && _compositionLength == 0) _submitPending = true; }

    private bool PointerOverUI() => UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
    private bool AnotherTextFieldFocused()
    {
        var system = UnityEngine.EventSystems.EventSystem.current;
        return system != null && system.currentSelectedGameObject != null &&
            system.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null;
    }

    private void LateUpdate()
    {
        if (!IsLocalPC || _editor == null) return;
        if (_grabSuppressed && Mode == ToolMode.Idle && !_mouseDown) RestoreGrab();
        if (_cancelPending) { _cancelPending = false; FinishEditing(); return; }
        if (_armPending)
        {
            _armPending = false;
            if (Mode == ToolMode.Idle && !FurnitureHandleInteractor.PCEditingActive && !PCFurnitureMenu.IsOpen && !ScenePinTool.PCPlacementActive && !PCVRRelocator.PCPlacementActive && !AnotherTextFieldFocused()) BeginPlacement();
        }
        if (Mode != ToolMode.Idle) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        if (_placeFrame >= 0 && PointerOverUI()) _placeFrame = -1;
        if (_placeFrame >= 0 && Time.frameCount > _placeFrame)
        {
            _placeFrame = -1;
            if (Mode == ToolMode.Placing && !PointerOverUI())
            {
                Ray ray = _playerCamera.ScreenPointToRay(_clickPosition);
                if (Physics.Raycast(ray, out var hit, _maxPlacementDistance, _placementMask, QueryTriggerInteraction.Ignore))
                {
                    _draftPosition = hit.point;
                    _draftNormal = hit.normal;
                    _draft = CreateView(new NoteRecord { Position = hit.point, Normal = hit.normal });
                    Mode = ToolMode.Editing;
                    if (_hint != null) _hint.gameObject.SetActive(false);
                    _input.SetTextWithoutNotify("");
                    SetStatus("");
                    _panel.SetActive(true);
                    _input.ActivateInputField();
                }
                else if (_hint != null) _hint.text = "Click to place a note or use Esc";
            }
        }
        if (_submitPending)
        {
            _submitPending = false;
            if (Mode == ToolMode.Editing && _compositionLength == 0)
            {
                if (string.IsNullOrWhiteSpace(_input.text)) FinishEditing();
                else if (TryCommitNote(_draftPosition, _draftNormal, _input.text, out string error)) FinishEditing();
                else { SetStatus(error); _input.ActivateInputField(); }
            }
        }
        if (_panelRect != null && _canvasRect != null && _panel.activeSelf)
        {
            Vector2 size = new Vector2(Mathf.Min(360f, Mathf.Max(160f, _canvasRect.rect.width - 40f)), 200f);
            if (_panelRect.sizeDelta != size) _panelRect.sizeDelta = size;
        }
    }

    private void BeginPlacement()
    {
        _previousCursorLock = Cursor.lockState;
        _previousCursorVisible = Cursor.visible;
        if (_grabber != null && !_grabSuppressed)
        {
            _grabWasEnabled = _grabber.enabled;
            _grabSuppressed = true;
            _grabber.enabled = false; // Existing OnDisable safely clears and drops only the PC hold.
        }
        Mode = ToolMode.Placing;
        if (_hint != null) { _hint.text = "Click to place a note or use Esc"; _hint.gameObject.SetActive(true); }
    }

    private void OnTextChanged(string text)
    {
        if (_draft != null) UpdateViewText(_draft, text);
        if (_status != null) _status.text = "";
    }
    private void SetStatus(string error) { if (_status != null) _status.text = error; }

    public static bool TryValidateText(string input, out string clean, out string error)
    {
        var builder = new StringBuilder(input == null ? 0 : input.Length);
        if (input != null) foreach (char c in input) builder.Append(char.IsControl(c) ? ' ' : c);
        clean = builder.ToString().Trim();
        error = "";
        if (string.IsNullOrWhiteSpace(clean)) { error = "Write a note first."; return false; }
        if (clean.Length > MaxCharacters) { error = "Maximum 160 characters."; return false; }
        if (Encoding.UTF8.GetByteCount(clean) > new Unity.Collections.FixedString512Bytes().Capacity)
        { error = "Shorten the note."; return false; }
        return true;
    }

    private bool TryCommitNote(Vector3 position, Vector3 normal, string text, out string error)
    {
        error = "Only the connected PC host can publish notes.";
        if (!IsLocalPC || !IsServer) return false;
        if (!TryValidateText(text, out string clean, out error)) return false;
        if (!NetworkWallPaintState.IsFinite(position) || !NetworkWallPaintState.IsFinite(normal) ||
            normal.sqrMagnitude < 0.9f || normal.sqrMagnitude > 1.1f ||
            Vector3.Distance(position, _playerCamera.transform.position) > _maxPlacementDistance)
        { error = "The selected position is no longer in range."; return false; }
        if (_notes.Count >= MaxNotes) { error = "This session already has 128 notes."; return false; }
        if (Time.unscaledTimeAsDouble < _nextSubmitTime) { error = "Please wait a moment before placing another note."; return false; }
        // The click raycast ran on the host itself: its captured hit point is authoritative.
        // Keeping that point also keeps notes stationary if the clicked cube subsequently moves.
        _notes.Add(new NoteRecord { Position = position, Normal = normal.normalized, Text = new Unity.Collections.FixedString512Bytes(clean) });
        _nextSubmitTime = Time.unscaledTimeAsDouble + _submitInterval;
        error = "";
        return true;
    }

    private void FinishEditing()
    {
        Mode = ToolMode.Idle;
        _armPending = _submitPending = _cancelPending = false;
        _placeFrame = -1;
        if (_draft != null) Destroy(_draft.transform.parent.gameObject);
        _draft = null;
        if (_input != null) { _input.DeactivateInputField(); _input.SetTextWithoutNotify(""); }
        if (_panel != null) _panel.SetActive(false);
        if (_hint != null) _hint.gameObject.SetActive(false);
        if (UnityEngine.EventSystems.EventSystem.current != null && _input != null &&
            UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject == _input.gameObject)
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
        Cursor.lockState = _previousCursorLock;
        Cursor.visible = _previousCursorVisible;
        if (!_mouseDown) RestoreGrab();
    }

    private void RestoreGrab()
    {
        if (!_grabSuppressed) return;
        if (_grabber != null) _grabber.enabled = _grabWasEnabled;
        _grabSuppressed = false;
    }

    private void OnNotesChanged(Unity.Netcode.NetworkListEvent<NoteRecord> change) { ReplayNotes(); }
    private void ReplayNotes()
    {
        if (_font == null) return;
        while (_views.Count < _notes.Count) _views.Add(CreateView(_notes[_views.Count]));
    }

    private TMPro.TextMeshPro CreateView(NoteRecord note)
    {
        if (_viewRoot == null) _viewRoot = new GameObject("SharedSceneNotes");
        if (_backgroundMesh == null)
        {
            _backgroundMesh = new UnityEngine.Mesh { name = "SceneNoteBackground" };
            _backgroundMesh.vertices = new[] { new Vector3(-0.5f,-0.5f,0), new Vector3(-0.5f,0.5f,0), new Vector3(0.5f,0.5f,0), new Vector3(0.5f,-0.5f,0) };
            _backgroundMesh.triangles = new[] { 0,1,2,0,2,3 };
            _backgroundMesh.RecalculateNormals(); _backgroundMesh.RecalculateBounds();
            _backgroundMaterial = new UnityEngine.Material(Shader.Find("Universal Render Pipeline/Unlit"));
            _backgroundMaterial.SetColor("_BaseColor", Color.white);
        }
        var root = new GameObject("SceneNote");
        root.transform.SetParent(_viewRoot.transform, false);
        root.transform.position = note.Position + note.Normal * _surfaceOffset;
        Vector3 facing = -note.Normal.normalized;
        Vector3 up = Mathf.Abs(Vector3.Dot(facing, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up;
        root.transform.rotation = Quaternion.LookRotation(facing, up);
        var background = new GameObject("Background", typeof(MeshFilter), typeof(MeshRenderer));
        background.transform.SetParent(root.transform, false);
        background.transform.localPosition = new Vector3(0,0,0.01f);
        background.transform.localScale = new Vector3(_labelSize.x,_labelSize.y,1);
        background.GetComponent<MeshFilter>().sharedMesh = _backgroundMesh;
        var renderer = background.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = _backgroundMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        var textObject = new GameObject("Text", typeof(RectTransform));
        textObject.transform.SetParent(root.transform, false);
        var text = textObject.AddComponent<TMPro.TextMeshPro>();
        text.font = _font; text.fontSize = _labelFontSize; text.enableAutoSizing = false;
        text.richText = false; text.text = note.Text.ToString(); text.color = Color.black;
        text.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
        text.textWrappingMode = TMPro.TextWrappingModes.Normal;
        text.overflowMode = TMPro.TextOverflowModes.Overflow;
        text.rectTransform.sizeDelta = _labelSize;
        text.margin = new Vector4(0.08f,0.04f,0.08f,0.04f);
        text.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        UpdateViewText(text, note.Text.ToString());
        return text;
    }

    private void UpdateViewText(TMPro.TextMeshPro text, string value)
    {
        text.text = value;
        float height = Mathf.Max(_labelSize.y, text.GetPreferredValues(value, _labelSize.x - 0.16f, Mathf.Infinity).y + 0.08f);
        text.rectTransform.sizeDelta = new Vector2(_labelSize.x, height);
        text.transform.parent.GetChild(0).localScale = new Vector3(_labelSize.x, height, 1);
    }

    private void BillboardViews()
    {
        if (_viewerCamera == null || !_viewerCamera.isActiveAndEnabled)
        {
            _viewerCamera = null;
            if (IsSpawned && NetworkManager.LocalClient != null && NetworkManager.LocalClient.PlayerObject != null)
            {
                var setup = NetworkManager.LocalClient.PlayerObject.GetComponent<PlayerLocalSetup>();
                if (setup != null) _viewerCamera = setup.playerCamera;
            }
        }
        if (_viewerCamera == null || !_viewerCamera.isActiveAndEnabled) return;
        foreach (var text in _views) FaceCamera(text);
        if (_draft != null) FaceCamera(_draft);
    }
    private void FaceCamera(TMPro.TextMeshPro text)
    {
        if (text == null) return;
        var root = text.transform.parent;
        Vector3 direction = root.position - _viewerCamera.transform.position;
        if (direction.sqrMagnitude > 0.0001f) root.rotation = Quaternion.LookRotation(direction, _viewerCamera.transform.up);
    }

    private void OnApplicationFocus(bool focused) { if (!focused && IsLocalPC && Mode != ToolMode.Idle) FinishEditing(); }
    private void OnDisable()
    {
        if (Mode != ToolMode.Idle) FinishEditing();
        RestoreGrab();
        _arm?.Disable(); _click?.Disable(); _pointer?.Disable(); _submit?.Disable(); _cancel?.Disable();
        if (_keyboard != null) _keyboard.onIMECompositionChange -= OnComposition;
    }
    public override void OnNetworkDespawn()
    {
        _notes.OnListChanged -= OnNotesChanged;
        if (Mode != ToolMode.Idle) FinishEditing();
        RestoreGrab();
        if (_editor != null) Destroy(_editor);
        _editor = null;
        if (_viewRoot != null) Destroy(_viewRoot);
        _viewRoot = null; _views.Clear(); _viewerCamera = null;
        _arm.Disable(); _click.Disable(); _pointer.Disable(); _submit.Disable(); _cancel.Disable();
        if (_keyboard != null) _keyboard.onIMECompositionChange -= OnComposition;
    }
    public override void OnDestroy()
    {
        _notes?.Dispose();
        _arm?.Dispose(); _click?.Dispose(); _pointer?.Dispose(); _submit?.Dispose(); _cancel?.Dispose();
        if (_editor != null) Destroy(_editor);
        if (_viewRoot != null) Destroy(_viewRoot);
        if (_backgroundMesh != null) Destroy(_backgroundMesh);
        if (_backgroundMaterial != null) Destroy(_backgroundMaterial);
        base.OnDestroy();
    }
}
