using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Compact floating PC popover opened when left-clicking a spatial pin.
/// Immediately prompts PC to type a note (displayed in italics above the prefab count),
/// and provides quick actions to open Pin Catalogue (Assign Prefabs), Ping VR, or Delete Pin.
/// </summary>
public class PCPinPopover : MonoBehaviour
{
    public static bool IsOpen { get; private set; }

    private TMP_FontAsset _uiFont;
    private Action<uint> _onAssignPrefabs;
    private Action _onClosed;

    private Canvas _canvas;
    private RectTransform _canvasRect;
    private RectTransform _cardRect;
    private TextMeshProUGUI _subtitleLabel;
    private TMP_InputField _noteInput;
    private TextMeshProUGUI _statusLabel;

    private Texture2D _roundedTex;
    private Sprite _roundedSprite;

    private InputAction _escapeAction;
    private InputAction _submitAction;

    private uint _pinId;
    private string _initialNote = string.Empty;
    private bool _open;
    private bool _focusNextFrame;
    private bool _submitPending;
    private bool _cancelPending;
    private float _statusClearTime;

    public void Configure(TMP_FontAsset uiFont, Action<uint> onAssignPrefabs, Action onClosed)
    {
        _uiFont = uiFont;
        _onAssignPrefabs = onAssignPrefabs;
        _onClosed = onClosed;
    }

    private void Awake()
    {
        _escapeAction = new InputAction("Close Pin Popover", InputActionType.Button, "<Keyboard>/escape");
        _submitAction = new InputAction("Save Pin Note", InputActionType.Button, "<Keyboard>/enter");
        _submitAction.AddBinding("<Keyboard>/numpadEnter");

        _escapeAction.performed += OnEscape;
        _submitAction.performed += OnSubmitKey;
    }

    private void OnEscape(InputAction.CallbackContext ctx)
    {
        if (_open) _cancelPending = true;
    }

    private void OnSubmitKey(InputAction.CallbackContext ctx)
    {
        if (_open) _submitPending = true;
    }

    public bool Open(uint pinId, Vector3 worldPos, Camera pcCamera)
    {
        if (SharedScenePins.Instance == null || !SharedScenePins.Instance.TryGetPin(pinId, out var pin))
        {
            return false;
        }

        if (_canvas == null) BuildUI();

        _pinId = pinId;
        _initialNote = pin.NoteText.ToString();
        _open = true;
        IsOpen = true;
        _submitPending = false;
        _cancelPending = false;
        _focusNextFrame = true;

        var catalog = FurniturePaletteState.Instance != null ? FurniturePaletteState.Instance.Catalog : null;
        int count = SharedScenePins.GetPinPrefabCount(pin, catalog);
        if (_subtitleLabel != null)
        {
            _subtitleLabel.text = count > 0
                ? $"<color={UITheme.HexGold}>{count} {(count == 1 ? "item" : "items")}</color>"
                : "No prefabs";
        }

        if (_noteInput != null)
        {
            _noteInput.SetTextWithoutNotify(_initialNote);
        }
        SetStatus(string.Empty);

        PositionCardNearWorldPoint(worldPos, pcCamera);
        _canvas.gameObject.SetActive(true);
        _escapeAction.Enable();
        _submitAction.Enable();

        SharedScenePins.Instance.SetPCSelectedPin(pinId);
        SoundEffectsManager.PlayPinReclick(worldPos);
        return true;
    }

    public void Close(bool keepSelection = false)
    {
        if (!_open) return;
        _open = false;
        IsOpen = false;
        _focusNextFrame = false;
        _submitPending = false;
        _cancelPending = false;

        _escapeAction?.Disable();
        _submitAction?.Disable();

        if (_noteInput != null) _noteInput.DeactivateInputField();
        if (EventSystem.current != null && _noteInput != null &&
            EventSystem.current.currentSelectedGameObject == _noteInput.gameObject)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }
        if (_canvas != null) _canvas.gameObject.SetActive(false);

        if (!keepSelection)
        {
            SharedScenePins.Instance?.SetPCSelectedPin(null);
            _onClosed?.Invoke();
        }
    }

    private void LateUpdate()
    {
        if (!_open) return;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (SharedScenePins.Instance == null || !SharedScenePins.Instance.TryGetPin(_pinId, out _))
        {
            Close();
            return;
        }

        if (_focusNextFrame && _noteInput != null)
        {
            _focusNextFrame = false;
            _noteInput.Select();
            _noteInput.ActivateInputField();
            _noteInput.caretPosition = _noteInput.text.Length;
        }

        if (_statusClearTime > 0f && Time.unscaledTime >= _statusClearTime)
        {
            SetStatus(string.Empty);
        }

        if (_cancelPending)
        {
            _cancelPending = false;
            Close();
            return;
        }

        if (_submitPending)
        {
            _submitPending = false;
            SaveNoteAndClose();
        }
    }

    private void SaveNoteAndClose()
    {
        string text = _noteInput != null ? _noteInput.text : string.Empty;
        string error = "Pin no longer exists.";
        if (SharedScenePins.Instance != null && SharedScenePins.Instance.UpdatePinNote(_pinId, text, out error))
        {
            SoundEffectsManager.PlayUIClick();
            Close();
        }
        else
        {
            SetStatus(error, 2.5f);
            _noteInput?.ActivateInputField();
        }
    }

    private void OpenPrefabsCatalogue()
    {
        uint pinId = _pinId;
        string currentNote = _noteInput != null ? _noteInput.text : string.Empty;
        if (currentNote != _initialNote && SharedScenePins.Instance != null)
        {
            SharedScenePins.Instance.UpdatePinNote(pinId, currentNote, out _);
        }
        SoundEffectsManager.PlayUIClick();
        Close(keepSelection: true);
        _onAssignPrefabs?.Invoke(pinId);
    }

    private void PingCurrentPin()
    {
        if (SharedScenePins.Instance != null && SharedScenePins.Instance.PingPin(_pinId))
        {
            Vector3 pinPos = SharedScenePins.Instance.TryGetPin(_pinId, out var p) ? p.Position : Vector3.zero;
            SoundEffectsManager.PlayPinPing(pinPos);
            SetStatus("Pinged VR!", 1.8f);
        }
        _noteInput?.ActivateInputField();
    }

    private void DeleteCurrentPin()
    {
        if (SharedScenePins.Instance != null)
        {
            Vector3 pinPos = SharedScenePins.Instance.TryGetPin(_pinId, out var p) ? p.Position : Vector3.zero;
            SharedScenePins.Instance.DeletePin(_pinId);
            SoundEffectsManager.PlayPinDelete(pinPos);
        }
        Close();
    }

    private void SetStatus(string msg, float autoClearSeconds = 0f)
    {
        if (_statusLabel == null) return;
        _statusLabel.text = msg ?? string.Empty;
        _statusClearTime = autoClearSeconds > 0f ? Time.unscaledTime + autoClearSeconds : 0f;
    }

    private void PositionCardNearWorldPoint(Vector3 worldPos, Camera pcCamera)
    {
        if (_cardRect == null || _canvasRect == null) return;

        Vector2 refSize = _canvasRect.rect.size;
        if (refSize.x <= 1f || refSize.y <= 1f) refSize = new Vector2(1920f, 1080f);

        Vector2 desired = Vector2.zero;
        if (pcCamera != null && Screen.width > 0 && Screen.height > 0)
        {
            Vector3 screen = pcCamera.WorldToScreenPoint(worldPos + Vector3.up * 0.45f);
            if (screen.z > 0f)
            {
                float nx = screen.x / Screen.width - 0.5f;
                float ny = screen.y / Screen.height - 0.5f;
                desired = new Vector2(nx * refSize.x, ny * refSize.y + 115f);
            }
        }

        Vector2 halfCard = _cardRect.sizeDelta * 0.5f;
        float maxX = Mathf.Max(0f, refSize.x * 0.5f - halfCard.x - 24f);
        float maxY = Mathf.Max(0f, refSize.y * 0.5f - halfCard.y - 24f);
        desired.x = Mathf.Clamp(desired.x, -maxX, maxX);
        desired.y = Mathf.Clamp(desired.y, -maxY, maxY);
        _cardRect.anchoredPosition = desired;
    }

    private void BuildUI()
    {
        _roundedSprite = CreateRoundedSprite(64, 10, out _roundedTex);

        var root = new GameObject("PCPinPopoverUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        _canvas = root.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 65;

        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        _canvasRect = root.GetComponent<RectTransform>();

        // Transparent click-outside backdrop to dismiss cleanly.
        var backdrop = CreateImage("Backdrop", root.transform, null, new Color(0f, 0f, 0f, 0.01f), Image.Type.Simple, raycastTarget: true);
        StretchFull(backdrop.rectTransform);
        var backdropBtn = backdrop.gameObject.AddComponent<Button>();
        backdropBtn.transition = Selectable.Transition.None;
        backdropBtn.onClick.AddListener(() => Close());

        // Compact Popover Card
        var border = CreateImage("PinPopoverBorder", root.transform, _roundedSprite, UITheme.ModalBorder, Image.Type.Sliced, raycastTarget: true);
        _cardRect = border.rectTransform;
        _cardRect.anchorMin = _cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        _cardRect.pivot = new Vector2(0.5f, 0.5f);
        _cardRect.sizeDelta = new Vector2(430f, 198f);

        var bg = CreateImage("PinPopoverBg", border.transform, _roundedSprite, UITheme.ModalBg, Image.Type.Sliced, raycastTarget: false);
        StretchFull(bg.rectTransform, 2f);

        // Header Row
        var title = CreateLabel("Title", bg.transform, "PIN", 17f, FontStyles.Bold, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
        title.characterSpacing = 2.5f;
        var titleRect = title.rectTransform;
        titleRect.anchorMin = titleRect.anchorMax = new Vector2(0f, 1f);
        titleRect.pivot = new Vector2(0f, 1f);
        titleRect.anchoredPosition = new Vector2(20f, -14f);
        titleRect.sizeDelta = new Vector2(140f, 28f);

        _subtitleLabel = CreateLabel("Subtitle", bg.transform, "No prefabs", 14f, FontStyles.Bold, UITheme.TextMuted, TextAlignmentOptions.MidlineRight);
        var subRect = _subtitleLabel.rectTransform;
        subRect.anchorMin = subRect.anchorMax = new Vector2(1f, 1f);
        subRect.pivot = new Vector2(1f, 1f);
        subRect.anchoredPosition = new Vector2(-20f, -14f);
        subRect.sizeDelta = new Vector2(180f, 28f);

        // Note Input Field
        var inputBg = CreateImage("NoteInputBox", bg.transform, _roundedSprite, UITheme.SurfaceLight, Image.Type.Sliced, raycastTarget: true);
        var inputRect = inputBg.rectTransform;
        inputRect.anchorMin = new Vector2(0f, 1f);
        inputRect.anchorMax = new Vector2(1f, 1f);
        inputRect.pivot = new Vector2(0.5f, 1f);
        inputRect.offsetMin = new Vector2(18f, -94f);
        inputRect.offsetMax = new Vector2(-18f, -50f);

        var textArea = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        textArea.transform.SetParent(inputBg.transform, false);
        var areaRect = textArea.GetComponent<RectTransform>();
        areaRect.anchorMin = Vector2.zero;
        areaRect.anchorMax = Vector2.one;
        areaRect.offsetMin = new Vector2(14f, 4f);
        areaRect.offsetMax = new Vector2(-14f, -4f);

        var placeholder = CreateLabel("Placeholder", textArea.transform, "Type note above pin... (Enter to save)", 14.5f, FontStyles.Italic, UITheme.TextMuted, TextAlignmentOptions.MidlineLeft);
        StretchFull(placeholder.rectTransform);

        var inputText = CreateLabel("Text", textArea.transform, string.Empty, 15.5f, FontStyles.Italic, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
        StretchFull(inputText.rectTransform);

        _noteInput = inputBg.gameObject.AddComponent<TMP_InputField>();
        _noteInput.textViewport = areaRect;
        _noteInput.textComponent = inputText;
        _noteInput.placeholder = placeholder;
        _noteInput.caretColor = UITheme.PrincetonOrange;
        _noteInput.customCaretColor = true;
        _noteInput.selectionColor = new Color(0.85f, 0.61f, 0.32f, 0.35f);
        _noteInput.lineType = TMP_InputField.LineType.SingleLine;
        _noteInput.characterLimit = SharedScenePins.MaxNoteCharacters;
        _noteInput.onSubmit.AddListener(_ => { if (_open) _submitPending = true; });
        _noteInput.onValueChanged.AddListener(_ => SoundEffectsManager.PlayTyping());

        // Status line
        _statusLabel = CreateLabel("Status", bg.transform, string.Empty, 13f, FontStyles.Bold, UITheme.StatusWarning, TextAlignmentOptions.MidlineLeft);
        var statusRect = _statusLabel.rectTransform;
        statusRect.anchorMin = new Vector2(0f, 0f);
        statusRect.anchorMax = new Vector2(1f, 0f);
        statusRect.pivot = new Vector2(0.5f, 0f);
        statusRect.offsetMin = new Vector2(20f, 64f);
        statusRect.offsetMax = new Vector2(-20f, 88f);

        // Bottom Action Bar
        var row = new GameObject("ActionRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        row.transform.SetParent(bg.transform, false);
        var rowRect = row.GetComponent<RectTransform>();
        rowRect.anchorMin = new Vector2(0f, 0f);
        rowRect.anchorMax = new Vector2(1f, 0f);
        rowRect.pivot = new Vector2(0.5f, 0f);
        rowRect.offsetMin = new Vector2(18f, 16f);
        rowRect.offsetMax = new Vector2(-18f, 56f);

        var layout = row.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;

        CreateActionButton(row.transform, "SaveBtn", "Save", UITheme.SunflowerGold, UITheme.TextOnAccent, SaveNoteAndClose);
        CreateActionButton(row.transform, "PrefabsBtn", "Prefabs", UITheme.SurfaceLight, UITheme.TextPrimary, OpenPrefabsCatalogue);
        CreateActionButton(row.transform, "PingBtn", "Ping VR", UITheme.SurfaceLight, UITheme.SunflowerGold, PingCurrentPin);
        CreateActionButton(row.transform, "DeleteBtn", "Delete", UITheme.Hex(0x8C1D1D, 0.92f), UITheme.TextPrimary, DeleteCurrentPin);

        root.SetActive(false);
    }

    private void CreateActionButton(Transform parent, string name, string text, Color bgColor, Color textColor, UnityEngine.Events.UnityAction onClick)
    {
        var img = CreateImage(name, parent, _roundedSprite, bgColor, Image.Type.Sliced, raycastTarget: true);
        var lbl = CreateLabel("Label", img.transform, text, 14f, FontStyles.Bold, textColor, TextAlignmentOptions.Center);
        StretchFull(lbl.rectTransform);
        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(onClick);
    }

    private static Image CreateImage(string name, Transform parent, Sprite sprite, Color color, Image.Type type, bool raycastTarget)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.type = type;
        img.raycastTarget = raycastTarget;
        return img;
    }

    private TextMeshProUGUI CreateLabel(string name, Transform parent, string text, float size, FontStyles style, Color color, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var label = go.AddComponent<TextMeshProUGUI>();
        if (_uiFont != null) label.font = _uiFont;
        else if (TMP_Settings.defaultFontAsset != null) label.font = TMP_Settings.defaultFontAsset;
        label.text = text;
        label.fontSize = size;
        label.fontStyle = style;
        label.color = color;
        label.alignment = align;
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        return label;
    }

    private static void StretchFull(RectTransform rect, float padding = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding, padding);
        rect.offsetMax = new Vector2(-padding, -padding);
    }

    private static Sprite CreateRoundedSprite(int size, int radius, out Texture2D texture)
    {
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "PinPopoverRounded",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        var pixels = new Color32[size * size];
        float r = radius;
        float max = size - 1f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(r - x, 0f, x - (max - r));
                float dy = Mathf.Max(r - y, 0f, y - (max - r));
                float alpha = Mathf.Clamp01(r + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect,
            new Vector4(radius + 1f, radius + 1f, radius + 1f, radius + 1f));
    }

    private void OnDisable()
    {
        if (_open) Close();
    }

    private void OnDestroy()
    {
        if (_open) Close();
        _escapeAction?.Dispose();
        _submitAction?.Dispose();
        if (_canvas != null) Destroy(_canvas.gameObject);
        if (_roundedSprite != null) Destroy(_roundedSprite);
        if (_roundedTex != null) Destroy(_roundedTex);
    }
}
