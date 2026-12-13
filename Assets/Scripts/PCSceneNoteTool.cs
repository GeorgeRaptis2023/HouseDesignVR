using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;

[RequireComponent(typeof(NetworkObject))]
public class PCSceneNoteTool : NetworkBehaviour
{
    #region 1. Constants, Structs & Inspector Fields

    public const int MaxCharacters = 160;
    public const int MaxNotes = 128;

    [Header("Existing Player References")]
    [SerializeField] private Camera _playerCamera;
    [SerializeField] private PCObjectGrabber _grabber;
    [SerializeField] private GameObject _editorPrefab;
    [SerializeField] private TMP_FontAsset _font;

    [Header("Annotations")]
    [SerializeField] private float _maxPlacementDistance = 40f;
    [SerializeField] private float _surfaceOffset = 0.08f;
    [SerializeField] private float _submitInterval = 0.5f;
    [SerializeField] private Vector2 _labelSize = new Vector2(2.4f, 0.9f);
    [SerializeField] private float _labelFontSize = 3.5f;

    public struct NoteRecord : INetworkSerializable, IEquatable<NoteRecord>
    {
        public Vector3 Position;
        public Vector3 Normal;
        public FixedString512Bytes Text;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Normal);
            serializer.SerializeValue(ref Text);
        }

        public bool Equals(NoteRecord other) =>
            Position.Equals(other.Position) &&
            Normal.Equals(other.Normal) &&
            Text.Equals(other.Text);
    }

    public enum ToolMode { Idle, Placing, Editing }

    private NetworkList<NoteRecord> _notes;
    private readonly List<TextMeshPro> _views = new List<TextMeshPro>();

    private InputAction _arm, _click, _pointer, _submit, _cancel;
    private Keyboard _keyboard;

    private GameObject _editor;
    private GameObject _panel;
    private RectTransform _panelRect, _canvasRect;
    private TMP_InputField _input;
    private TMP_Text _hint, _status;

    private GameObject _viewRoot;
    private TextMeshPro _draft;
    private Mesh _backgroundMesh;
    private Material _backgroundMaterial;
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
    private double _nextServerSubmitTime;
    private int _placementMask;

    public ToolMode Mode { get; private set; }
    public static bool PCPlacementActive { get; private set; }
    public int NoteCount => _notes == null ? 0 : _notes.Count;
    private bool IsLocalPC => IsSpawned && IsOwner && OwnerClientId != NetworkManager.ServerClientId;

    #endregion

    #region 2. Lifecycle & Input Setup

    private void Awake()
    {
        _notes = new NetworkList<NoteRecord>();

        _arm = new InputAction("Place scene note", InputActionType.Button, "<Keyboard>/t");
        _click = new InputAction("Choose note position", InputActionType.Button, "<Mouse>/leftButton");
        _pointer = new InputAction("Note pointer", InputActionType.Value, "<Mouse>/position");
        _submit = new InputAction("Publish note", InputActionType.Button, "<Keyboard>/enter");
        _submit.AddBinding("<Keyboard>/numpadEnter");
        _cancel = new InputAction("Cancel note", InputActionType.Button, "<Keyboard>/escape");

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

    private void OnEnable()
    {
        if (IsLocalPC && _arm != null) EnableAuthoring();
    }

    private void EnableAuthoring()
    {
        if (_editor == null)
        {
            if (_editorPrefab == null || _playerCamera == null || _font == null)
            {
                Debug.LogError("Scene notes require editor, camera, and font references.", this);
                return;
            }

            _editor = Instantiate(_editorPrefab);
            _input = _editor.GetComponentInChildren<TMP_InputField>(true);
            _panel = _input.transform.parent.gameObject;
            _panelRect = _panel.GetComponent<RectTransform>();
            _canvasRect = _editor.GetComponent<RectTransform>();

            foreach (var text in _editor.GetComponentsInChildren<TMP_Text>(true))
            {
                if (text.name == "PlacementHint") _hint = text;
                if (text.name == "StatusMessage") _status = text;
            }

            _input.onValueChanged.AddListener(OnTextChanged);
            _input.onSubmit.AddListener(OnInputSubmit);
            _panel.SetActive(false);

            if (_hint != null) _hint.gameObject.SetActive(false);
        }

        _keyboard = Keyboard.current;
        if (_keyboard != null)
        {
            _keyboard.onIMECompositionChange -= OnComposition;
            _keyboard.onIMECompositionChange += OnComposition;
        }

        _arm.Enable();
        _click.Enable();
        _pointer.Enable();
        _submit.Enable();
        _cancel.Enable();
    }

    private void OnArm(InputAction.CallbackContext context)
    {
        if (Mode == ToolMode.Idle) _armPending = true;
        else if (Mode == ToolMode.Placing) _cancelPending = true;
    }

    private void OnClick(InputAction.CallbackContext context)
    {
        _mouseDown = true;
        if (Mode == ToolMode.Placing)
        {
            _placeFrame = Time.frameCount;
            _clickPosition = _pointer.ReadValue<Vector2>();
        }
    }

    private void OnMouseReleased(InputAction.CallbackContext context) => _mouseDown = false;

    private void OnSubmitKey(InputAction.CallbackContext context)
    {
        if (Mode == ToolMode.Editing && _compositionLength == 0) _submitPending = true;
    }

    private void OnCancel(InputAction.CallbackContext context)
    {
        if (Mode != ToolMode.Idle) _cancelPending = true;
    }

    private void OnComposition(IMECompositionString composition) =>
        _compositionLength = composition.ToString().Length;

    private void OnInputSubmit(string text)
    {
        if (Mode == ToolMode.Editing && _compositionLength == 0) _submitPending = true;
    }

    #endregion

    #region 3. Placement & Editing Loop

    private void LateUpdate()
    {
        if (!IsLocalPC || _editor == null) return;

        if (_grabSuppressed && Mode == ToolMode.Idle && !_mouseDown) RestoreGrab();

        if (_cancelPending)
        {
            _cancelPending = false;
            FinishEditing(playCancelSound: true);
            return;
        }

        if (_armPending)
        {
            _armPending = false;
            bool canStart = Mode == ToolMode.Idle &&
                            !FurnitureHandleInteractor.PCEditingActive &&
                            !PCFurnitureMenu.IsOpen &&
                            !ScenePinTool.PCPlacementActive &&
                            !PCVRRelocator.PCPlacementActive &&
                            !AnotherTextFieldFocused();
            if (canStart) BeginPlacement();
        }

        if (Mode != ToolMode.Idle)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        if (_placeFrame >= 0 && PointerOverUI()) _placeFrame = -1;

        if (_placeFrame >= 0 && Time.frameCount > _placeFrame)
        {
            _placeFrame = -1;
            if (Mode == ToolMode.Placing && !PointerOverUI())
            {
                TrySelectNotePosition();
            }
        }

        if (_submitPending)
        {
            _submitPending = false;
            if (Mode == ToolMode.Editing && _compositionLength == 0)
            {
                if (string.IsNullOrWhiteSpace(_input.text))
                    FinishEditing(playCancelSound: true);
                else if (TryCommitNote(_draftPosition, _draftNormal, _input.text, out string error))
                    FinishEditing(playCancelSound: false);
                else
                {
                    SoundEffectsManager.PlayError();
                    SetStatus(error);
                    _input.ActivateInputField();
                }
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
        PCPlacementActive = true;

        if (_grabber != null && !_grabSuppressed)
        {
            _grabWasEnabled = _grabber.enabled;
            _grabSuppressed = true;
            _grabber.enabled = false;
        }

        Mode = ToolMode.Placing;
        SoundEffectsManager.PlayModeToggle(true);
        NetworkUI.ShowModeHint($"<color={UITheme.HexGold}><b>NOTE</b></color>  •  Click a surface to place a note  (<color={UITheme.HexGold}><b>T / Esc</b></color> cancel)");
    }

    private void TrySelectNotePosition()
    {
        Ray ray = _playerCamera.ScreenPointToRay(_clickPosition);
        if (Physics.Raycast(ray, out var hit, _maxPlacementDistance, _placementMask, QueryTriggerInteraction.Ignore))
        {
            _draftPosition = hit.point;
            _draftNormal = hit.normal;
            _draft = CreateView(new NoteRecord { Position = hit.point, Normal = hit.normal });
            Mode = ToolMode.Editing;
            SoundEffectsManager.PlayUIClick();

            NetworkUI.ShowModeHint($"<color={UITheme.HexGold}><b>NOTE</b></color>  •  Type note & press <color={UITheme.HexGold}><b>Enter</b></color>  (<color={UITheme.HexGold}><b>Esc</b></color> cancel)");

            _input.SetTextWithoutNotify(string.Empty);
            SetStatus(string.Empty);
            _panel.SetActive(true);
            _input.ActivateInputField();
        }
        else
        {
            SoundEffectsManager.PlayError();
            NetworkUI.ShowModeHint($"<color={UITheme.HexGold}><b>NOTE</b></color>  •  Click a surface to place a note  (<color={UITheme.HexGold}><b>T / Esc</b></color> cancel)");
        }
    }

    private void FinishEditing(bool playCancelSound = false)
    {
        bool wasActive = Mode != ToolMode.Idle;
        Mode = ToolMode.Idle;
        PCPlacementActive = false;
        _armPending = _submitPending = _cancelPending = false;
        _placeFrame = -1;

        if (_draft != null) Destroy(_draft.transform.parent.gameObject);
        _draft = null;

        if (_input != null)
        {
            _input.DeactivateInputField();
            _input.SetTextWithoutNotify(string.Empty);
        }

        if (_panel != null) _panel.SetActive(false);
        if (_hint != null) _hint.gameObject.SetActive(false);
        if (wasActive)
        {
            if (playCancelSound) SoundEffectsManager.PlayModeToggle(false);
            NetworkUI.HideModeHint();
        }

        if (EventSystem.current != null && _input != null &&
            EventSystem.current.currentSelectedGameObject == _input.gameObject)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }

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

    private void OnTextChanged(string text)
    {
        if (_draft != null) UpdateViewText(_draft, text);
        if (_status != null) _status.text = string.Empty;
        SoundEffectsManager.PlayTyping();
    }

    private void SetStatus(string error)
    {
        if (_status != null) _status.text = error;
    }

    private static bool PointerOverUI() =>
        EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    private static bool AnotherTextFieldFocused()
    {
        var system = EventSystem.current;
        return system != null &&
               system.currentSelectedGameObject != null &&
               system.currentSelectedGameObject.GetComponent<TMP_InputField>() != null;
    }

    #endregion

    #region 4. Validation & Network Sync

    public static bool TryValidateText(string input, out string clean, out string error)
    {
        var builder = new StringBuilder(input == null ? 0 : input.Length);
        if (input != null)
        {
            foreach (char c in input)
                builder.Append(char.IsControl(c) ? ' ' : c);
        }

        clean = builder.ToString().Trim();
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(clean))
        {
            error = "Write a note first.";
            return false;
        }
        if (clean.Length > MaxCharacters)
        {
            error = "Maximum 160 characters.";
            return false;
        }
        if (Encoding.UTF8.GetByteCount(clean) > new FixedString512Bytes().Capacity)
        {
            error = "Shorten the note.";
            return false;
        }

        return true;
    }

    private bool TryCommitNote(Vector3 position, Vector3 normal, string text, out string error)
    {
        error = "Only the connected PC client can publish notes.";
        if (!IsLocalPC) return false;
        if (!TryValidateText(text, out string clean, out error)) return false;

        if (!NetworkWallPaintState.IsFinite(position) || !NetworkWallPaintState.IsFinite(normal) ||
            normal.sqrMagnitude < 0.9f || normal.sqrMagnitude > 1.1f ||
            Vector3.Distance(position, _playerCamera.transform.position) > _maxPlacementDistance)
        {
            error = "The selected position is no longer in range.";
            return false;
        }

        if (_notes.Count >= MaxNotes)
        {
            error = "This session already has 128 notes.";
            return false;
        }

        if (Time.unscaledTimeAsDouble < _nextSubmitTime)
        {
            error = "Please wait a moment before placing another note.";
            return false;
        }

        _nextSubmitTime = Time.unscaledTimeAsDouble + _submitInterval;
        if (IsServer)
        {
            _notes.Add(new NoteRecord
            {
                Position = position,
                Normal = normal.normalized,
                Text = new FixedString512Bytes(clean)
            });
        }
        else
        {
            CommitNoteRpc(position, normal.normalized, new FixedString512Bytes(clean));
        }

        error = string.Empty;
        return true;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void CommitNoteRpc(Vector3 position, Vector3 normal, FixedString512Bytes text, RpcParams rpc = default)
    {
        if (!IsSpawned || !IsServer) return;
        if (rpc.Receive.SenderClientId != OwnerClientId || OwnerClientId == NetworkManager.ServerClientId) return;
        if (!TryValidateText(text.ToString(), out string clean, out _)) return;
        if (!NetworkWallPaintState.IsFinite(position) || !NetworkWallPaintState.IsFinite(normal) ||
            normal.sqrMagnitude < 0.9f || normal.sqrMagnitude > 1.1f) return;
        if (_notes.Count >= MaxNotes || Time.unscaledTimeAsDouble < _nextServerSubmitTime) return;

        _nextServerSubmitTime = Time.unscaledTimeAsDouble + _submitInterval;
        _notes.Add(new NoteRecord
        {
            Position = position,
            Normal = normal.normalized,
            Text = new FixedString512Bytes(clean)
        });
    }

    private void OnNotesChanged(NetworkListEvent<NoteRecord> change)
    {
        ReplayNotes();
        if (change.Type == NetworkListEvent<NoteRecord>.EventType.Add)
        {
            SoundEffectsManager.PlayNotePublished(change.Value.Position);
        }
    }

    private void ReplayNotes()
    {
        if (_font == null) return;
        while (_views.Count < _notes.Count)
            _views.Add(CreateView(_notes[_views.Count]));
    }

    #endregion

    #region 5. 3D Note Views & Billboarding

    private TextMeshPro CreateView(NoteRecord note)
    {
        if (_viewRoot == null) _viewRoot = new GameObject("SharedSceneNotes");

        if (_backgroundMesh == null)
        {
            _backgroundMesh = new Mesh { name = "SceneNoteBackground" };
            _backgroundMesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f)
            };
            _backgroundMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _backgroundMesh.RecalculateNormals();
            _backgroundMesh.RecalculateBounds();

            _backgroundMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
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
        background.transform.localPosition = new Vector3(0f, 0f, 0.01f);
        background.transform.localScale = new Vector3(_labelSize.x, _labelSize.y, 1f);
        background.GetComponent<MeshFilter>().sharedMesh = _backgroundMesh;

        var renderer = background.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = _backgroundMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var textObject = new GameObject("Text", typeof(RectTransform));
        textObject.transform.SetParent(root.transform, false);

        var text = textObject.AddComponent<TextMeshPro>();
        text.font = _font;
        text.fontSize = _labelFontSize;
        text.enableAutoSizing = false;
        text.richText = false;
        text.text = note.Text.ToString();
        text.color = Color.black;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        text.rectTransform.sizeDelta = _labelSize;
        text.margin = new Vector4(0.08f, 0.04f, 0.08f, 0.04f);
        text.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

        UpdateViewText(text, note.Text.ToString());
        return text;
    }

    private void UpdateViewText(TextMeshPro text, string value)
    {
        text.text = value;
        float height = Mathf.Max(_labelSize.y, text.GetPreferredValues(value, _labelSize.x - 0.16f, Mathf.Infinity).y + 0.08f);
        text.rectTransform.sizeDelta = new Vector2(_labelSize.x, height);
        text.transform.parent.GetChild(0).localScale = new Vector3(_labelSize.x, height, 1f);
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

    private void FaceCamera(TextMeshPro text)
    {
        if (text == null) return;
        var root = text.transform.parent;
        Vector3 direction = root.position - _viewerCamera.transform.position;
        if (direction.sqrMagnitude > 0.0001f)
            root.rotation = Quaternion.LookRotation(direction, _viewerCamera.transform.up);
    }

    #endregion

    #region 6. Cleanup & Despawn

    private void OnApplicationFocus(bool focused)
    {
        if (!focused && IsLocalPC && Mode != ToolMode.Idle) FinishEditing(playCancelSound: false);
    }

    private void OnDisable()
    {
        if (Mode != ToolMode.Idle) FinishEditing(playCancelSound: false);
        RestoreGrab();
        _arm?.Disable();
        _click?.Disable();
        _pointer?.Disable();
        _submit?.Disable();
        _cancel?.Disable();
        if (_keyboard != null) _keyboard.onIMECompositionChange -= OnComposition;
    }

    public override void OnNetworkDespawn()
    {
        _notes.OnListChanged -= OnNotesChanged;
        if (Mode != ToolMode.Idle) FinishEditing(playCancelSound: false);
        RestoreGrab();

        if (_editor != null) Destroy(_editor);
        _editor = null;
        if (_viewRoot != null) Destroy(_viewRoot);
        _viewRoot = null;
        _views.Clear();
        _viewerCamera = null;

        _arm?.Disable();
        _click?.Disable();
        _pointer?.Disable();
        _submit?.Disable();
        _cancel?.Disable();
        if (_keyboard != null) _keyboard.onIMECompositionChange -= OnComposition;
    }

    public override void OnDestroy()
    {
        _notes?.Dispose();
        _arm?.Dispose();
        _click?.Dispose();
        _pointer?.Dispose();
        _submit?.Dispose();
        _cancel?.Dispose();

        if (_editor != null) Destroy(_editor);
        if (_viewRoot != null) Destroy(_viewRoot);
        if (_backgroundMesh != null) Destroy(_backgroundMesh);
        if (_backgroundMaterial != null) Destroy(_backgroundMaterial);
        base.OnDestroy();
    }

    #endregion
}