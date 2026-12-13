using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.AppUI.TextMateLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class PCFurnitureMenu : NetworkBehaviour
{
    #region 1. Ρυθμίσεις & References (Inspector)

    [Header("Core References")]
    [SerializeField] private FurniturePaletteState _palette;
    [SerializeField] private GameObject _menuPrefab;
    [SerializeField] private FurnitureCardView _cardPrefab;
    [SerializeField] private PCObjectGrabber _grabber;
    [SerializeField] private PCKeyboardOrbit _orbit;
    [SerializeField] private PCSceneNoteTool _notes;

    [Header("Catalogue Styling")]
    [SerializeField] private TMP_FontAsset _titleFont;
    [SerializeField] private TMP_FontAsset _uiFont;
    [SerializeField] private string _catalogueTitle = "CATALOGUE";
    [SerializeField] private int _columns = 4;
    [SerializeField] private float _cardHeight = 205f;
    [SerializeField] private bool _showCategoryTabs = true;
    [SerializeField] private bool _formatDisplayNames = true;

    // Παλέτα χρωμάτων UI (τραβάει από το UITheme.cs)
    private static readonly Color ModalBgColor = UITheme.ModalBg;
    private static readonly Color ModalBorderColor = UITheme.ModalBorder;
    private static readonly Color AccentColor = UITheme.PrincetonOrange;
    private static readonly Color TabActiveColor = UITheme.SunflowerGold;

    private static readonly Color CardBgNormal = UITheme.CardBgNormal;
    private static readonly Color CardBgSelected = UITheme.CardBgSelected;
    private static readonly Color CardBorderNormal = UITheme.CardBorderNormal;
    private static readonly Color CardTextNormal = UITheme.CardTextNormal;
    private static readonly Color CardTextSelected = UITheme.CardTextSelected;

    private static readonly Color SearchBgColor = UITheme.SurfaceLight;
    private static readonly Color TabNormalBg = UITheme.SurfaceLight;
    private static readonly Color TextPrimary = UITheme.TextPrimary;
    private static readonly Color TextMuted = UITheme.TextMuted;
    private static readonly Color StatusWarning = UITheme.StatusWarning;

    private sealed class CardItem
    {
        public FurnitureCatalog.Entry Entry;
        public string DisplayNameFormatted;
        public GameObject Root;
        public Image BorderImage;
        public Image FillImage;
        public TextMeshProUGUI Label;
        public GameObject SelectedBadge;
    }

    private sealed class CategoryTab
    {
        public string Category;
        public Image Background;
        public TextMeshProUGUI Label;
    }

    private InputAction _toggle, _submit, _cancel, _mouse;
    private readonly List<string> _selected = new List<string>();
    private readonly Dictionary<string, CardItem> _cards = new Dictionary<string, CardItem>();
    private readonly List<CardItem> _cardOrder = new List<CardItem>();
    private readonly List<CategoryTab> _categoryTabs = new List<CategoryTab>();

    private GameObject _menu;
    private GridLayoutGroup _grid;
    private ScrollRect _scroll;
    private RectTransform _scrollRectTf;
    private TMP_InputField _searchInput;
    private GameObject _clearSearchBtn;
    private TextMeshProUGUI _titleLabel;
    private GameObject _pinNoteBar;
    private TMP_InputField _pinNoteInput;
    private TextMeshProUGUI _sendLabel;
    private GameObject _pingPinBtn;
    private GameObject _deletePinBtn;
    private PCPinPopover _pinPopover;
    private Image _selectionPillBg;
    private TextMeshProUGUI _selectionLabel;
    private TextMeshProUGUI _statusLabel;
    private TextMeshProUGUI _emptyResultsLabel;
    private uint? _targetPinId;

    private Texture2D _modalTex, _cardTex, _pillTex, _vignetteTex;
    private Sprite _modalSprite, _cardSprite, _pillSprite, _vignetteSprite;

    private string _activeCategory;
    private string _searchQuery = string.Empty;
    private float _statusClearTime;

    private bool _togglePending, _submitPending, _open, _suppressed, _mouseHeld, _grabEnabled, _orbitEnabled;
    private CursorLockMode _cursorLock;
    private bool _cursorVisible;
    private float _scrollVelocity;

    public static bool IsOpen { get; private set; }
    private bool LocalPC => IsSpawned && IsOwner && OwnerClientId != Unity.Netcode.NetworkManager.ServerClientId;

    #endregion

    #region 2. Input & Lifecycle (Πλήκτρα & Κύκλος Ζωής)

    private void Awake()
    {
        _toggle = new InputAction("Furniture menu", InputActionType.Button, "<Keyboard>/s");
        _submit = new InputAction("Send furniture", InputActionType.Button, "<Keyboard>/enter");
        _submit.AddBinding("<Keyboard>/numpadEnter");
        _cancel = new InputAction("Cancel furniture menu", InputActionType.Button, "<Keyboard>/escape");
        _mouse = new InputAction("Menu mouse held", InputActionType.Button, "<Mouse>/leftButton");

        _toggle.performed += TogglePressed;
        _submit.performed += SubmitPressed;
        _cancel.performed += CancelPressed;
        _mouse.performed += MousePressed;
        _mouse.canceled += MouseReleased;
    }

    public override void OnNetworkSpawn()
    {
        if (LocalPC && isActiveAndEnabled) EnableActions();
    }

    private void OnEnable()
    {
        if (LocalPC && _toggle != null) EnableActions();
    }

    private void EnableActions()
    {
        _toggle.Enable();
        _submit.Enable();
        _cancel.Enable();
        _mouse.Enable();
    }

    private void TogglePressed(InputAction.CallbackContext c)
    {
        if (PCPinPopover.IsOpen) return;
        if (_open && IsTypingInTextField()) return;
        _togglePending = true;
    }

    private void SubmitPressed(InputAction.CallbackContext c)
    {
        if (!_open) return;
        if (IsTypingInTextField())
        {
            ClearUiSelection();
            if (_selected.Count == 0) return;
        }
        _submitPending = true;
        ClearUiSelection();
    }

    private void CancelPressed(InputAction.CallbackContext c)
    {
        if (_open) Close();
    }

    private void MousePressed(InputAction.CallbackContext c) => _mouseHeld = true;
    private void MouseReleased(InputAction.CallbackContext c) => _mouseHeld = false;
    private bool IsTypingInTextField() =>
        (_searchInput != null && _searchInput.isFocused) ||
        (_pinNoteInput != null && _pinNoteInput.isFocused);

    private bool Busy()
    {
        if (FurnitureHandleInteractor.PCEditingActive ||
            PCPinPopover.IsOpen ||
            (_notes != null && _notes.Mode != PCSceneNoteTool.ToolMode.Idle) ||
            ScenePinTool.PCPlacementActive ||
            PCVRRelocator.PCPlacementActive)
        {
            return true;
        }

        var es = EventSystem.current;
        return es != null &&
               es.currentSelectedGameObject != null &&
               es.currentSelectedGameObject.GetComponent<TMP_InputField>() != null;
    }

    private void LateUpdate()
    {
        if (!LocalPC) return;
        if (!_open && !PCPinPopover.IsOpen) Restore();

        if (_togglePending)
        {
            _togglePending = false;
            if (_open) Close();
            else Open();
        }

        if (!_open) return;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (_statusClearTime > 0f && Time.unscaledTime >= _statusClearTime)
        {
            SetStatusMessage(string.Empty);
        }

        UpdateGridCellSize();
        HandleSmoothInertiaScroll();

        if (_open && _targetPinId.HasValue &&
            (SharedScenePins.Instance == null || !SharedScenePins.Instance.TryGetPin(_targetPinId.Value, out _)))
        {
            Close();
            return;
        }

        if (_submitPending)
        {
            _submitPending = false;
            if (_targetPinId.HasValue)
            {
                string noteText = _pinNoteInput != null ? _pinNoteInput.text : string.Empty;
                string pinError = "Shared pins unavailable.";
                if (SharedScenePins.Instance != null &&
                    SharedScenePins.Instance.AssignPinContent(_targetPinId.Value, _selected, noteText, out pinError))
                {
                    SoundEffectsManager.PlaySendToVR();
                    Close(playSound: false);
                }
                else
                {
                    SoundEffectsManager.PlayError();
                    SetStatusMessage(string.IsNullOrEmpty(pinError) ? "Select at least 1 item to send." : pinError, 3f);
                }
            }
            else if (_palette.Publish(_selected, out string error))
            {
                SoundEffectsManager.PlaySendToVR();
                Close(playSound: false);
            }
            else
            {
                SoundEffectsManager.PlayError();
                SetStatusMessage(string.IsNullOrEmpty(error) ? "Select at least 1 item to send." : error, 3f);
            }
        }
    }

    #endregion

    #region 3. Λογική Καταλόγου (Open, Close, Επιλογές, Φίλτρα)

    public bool OpenPinPopover(uint pinId, Vector3 pinWorldPos, Camera pcCamera)
    {
        if (!LocalPC || _open || Busy() || _palette == null || !_palette.IsSpawned) return false;
        if (_pinPopover == null)
        {
            var go = new GameObject("PCPinPopoverHost");
            go.transform.SetParent(transform, false);
            _pinPopover = go.AddComponent<PCPinPopover>();
            _pinPopover.Configure(_uiFont, OnPopoverAssignPrefabs, OnPopoverClosed);
        }

        if (!_pinPopover.Open(pinId, pinWorldPos, pcCamera)) return false;

        SoundEffectsManager.PlayMenuOpen();
        _cursorLock = Cursor.lockState;
        _cursorVisible = Cursor.visible;
        if (!_suppressed)
        {
            _suppressed = true;
            _grabEnabled = _grabber != null && _grabber.enabled;
            _orbitEnabled = _orbit != null && _orbit.enabled;
            if (_grabber != null) _grabber.enabled = false;
            if (_orbit != null) _orbit.enabled = false;
        }
        return true;
    }

    private void OnPopoverAssignPrefabs(uint pinId)
    {
        OpenForPin(pinId);
    }

    private void OnPopoverClosed()
    {
        Cursor.lockState = _cursorLock;
        Cursor.visible = _cursorVisible;
    }

    public bool OpenForPin(uint pinId)
    {
        if (!LocalPC || _open || Busy() || _palette == null || !_palette.IsSpawned) return false;
        if (SharedScenePins.Instance == null || !SharedScenePins.Instance.TryGetPin(pinId, out var pinRecord)) return false;
        OpenInternal(pinId, pinRecord);
        return true;
    }

    private void Open()
    {
        if (Busy() || _palette == null || !_palette.IsSpawned) return;
        OpenInternal(null, default);
    }

    private void OpenInternal(uint? targetPinId, SharedScenePins.PinRecord pinRecord)
    {
        if (_menu == null) BuildMenuUI();

        _targetPinId = targetPinId;
        bool isPinMode = _targetPinId.HasValue;

        _selected.Clear();
        if (isPinMode)
        {
            for (int i = 0; i < pinRecord.PrefabIds.Length; i++)
            {
                _selected.Add(pinRecord.PrefabIds[i].ToString());
            }
        }
        else
        {
            foreach (var id in _palette.Current.Items) _selected.Add(id.ToString());
        }
        foreach (var pair in _cards) ApplyCardVisual(pair.Value, _selected.Contains(pair.Key));

        if (_titleLabel != null)
        {
            _titleLabel.text = isPinMode ? "PIN CATALOGUE" : _catalogueTitle;
        }
        if (_pinNoteBar != null) _pinNoteBar.SetActive(isPinMode);
        if (_pinNoteInput != null)
        {
            _pinNoteInput.SetTextWithoutNotify(isPinMode ? pinRecord.NoteText.ToString() : string.Empty);
        }
        if (_scrollRectTf != null)
        {
            _scrollRectTf.offsetMin = new Vector2(24f, isPinMode ? 80f : 22f);
        }
        if (_sendLabel != null)
        {
            _sendLabel.text = isPinMode
                ? $"Send to Pin  :  <color={UITheme.HexGold}><b>Enter</b></color>"
                : $"Send to VR  :  <color={UITheme.HexGold}><b>Enter</b></color>";
        }
        if (_pingPinBtn != null) _pingPinBtn.SetActive(isPinMode);
        if (_deletePinBtn != null) _deletePinBtn.SetActive(isPinMode);

        SharedScenePins.Instance?.SetPCSelectedPin(_targetPinId);

        _searchQuery = string.Empty;
        _activeCategory = null;
        if (_searchInput != null) _searchInput.SetTextWithoutNotify(string.Empty);
        if (_clearSearchBtn != null) _clearSearchBtn.SetActive(false);
        UpdateCategoryTabVisuals();
        ApplyFilters();

        _open = true;
        IsOpen = true;
        _menu.SetActive(true);
        SoundEffectsManager.PlayMenuOpen();
        if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;

        _cursorLock = Cursor.lockState;
        _cursorVisible = Cursor.visible;

        if (!_suppressed)
        {
            _suppressed = true;
            _grabEnabled = _grabber != null && _grabber.enabled;
            _orbitEnabled = _orbit != null && _orbit.enabled;
            if (_grabber != null) _grabber.enabled = false;
            if (_orbit != null) _orbit.enabled = false;
        }

        UpdateSelectionVisuals();
        SetStatusMessage(string.Empty);
    }

    private void Close(bool playSound = true)
    {
        bool wasOpen = _open;
        _open = false;
        _submitPending = false;
        _togglePending = false;
        _targetPinId = null;
        SharedScenePins.Instance?.SetPCSelectedPin(null);
        if (_menu != null) _menu.SetActive(false);
        if (wasOpen && playSound) SoundEffectsManager.PlayMenuClose();
        Cursor.lockState = _cursorLock;
        Cursor.visible = _cursorVisible;
        ClearUiSelection();
    }

    private void Restore()
    {
        if (!_suppressed || _mouseHeld) return;
        if (_grabber != null) _grabber.enabled = _grabEnabled;
        if (_orbit != null) _orbit.enabled = _orbitEnabled;
        _suppressed = false;
        IsOpen = false;
    }

    private void ToggleItem(string id)
    {
        if (!_selected.Contains(id))
        {
            if (_selected.Count >= 7)
            {
                SoundEffectsManager.PlayError();
                SetStatusMessage("Maximum 7 items selected.", 2.5f);
                ClearUiSelection();
                return;
            }
            _selected.Add(id);
            ApplyCardVisual(_cards[id], true);
            SoundEffectsManager.PlayCardToggle(true);
        }
        else
        {
            _selected.Remove(id);
            ApplyCardVisual(_cards[id], false);
            SoundEffectsManager.PlayCardToggle(false);
        }

        UpdateSelectionVisuals();
        SetStatusMessage(string.Empty);
        ClearUiSelection();
    }

    private void UpdateSelectionVisuals()
    {
        if (_selectionLabel == null) return;

        int count = _selected.Count;
        const int max = 7;

        if (_selectionPillBg != null)
        {
            if (count == 0)
                _selectionPillBg.color = UITheme.SelEmptyBg;
            else if (count >= max)
                _selectionPillBg.color = UITheme.SelMaxBg;
            else
                _selectionPillBg.color = UITheme.SunflowerGold;
        }

        if (count == 0)
        {
            _selectionLabel.color = TextPrimary;
            _selectionLabel.text = "Selected  0 / 7";
        }
        else if (count >= max)
        {
            _selectionLabel.color = UITheme.TextPrimary;
            _selectionLabel.text = "<b>Selected  7 / 7</b>";
        }
        else
        {
            _selectionLabel.color = UITheme.TextOnAccent;
            _selectionLabel.text = $"<b>Selected  {count} / 7</b>";
        }
    }

    private void SetStatusMessage(string msg, float autoClearSeconds = 0f)
    {
        if (_statusLabel == null) return;
        _statusLabel.text = msg;
        _statusClearTime = autoClearSeconds > 0f ? Time.unscaledTime + autoClearSeconds : 0f;
    }

    private void OnSearchChanged(string value)
    {
        _searchQuery = value != null ? value.Trim() : string.Empty;
        if (_clearSearchBtn != null) _clearSearchBtn.SetActive(!string.IsNullOrEmpty(_searchQuery));
        SoundEffectsManager.PlayTyping();
        ApplyFilters();
    }

    private void SelectCategory(string category)
    {
        _activeCategory = category;
        SoundEffectsManager.PlayUIClick();
        UpdateCategoryTabVisuals();
        ApplyFilters();
        ClearUiSelection();
    }

    private void UpdateCategoryTabVisuals()
    {
        foreach (var tab in _categoryTabs)
        {
            bool active = tab.Category == _activeCategory;
            tab.Background.color = active ? TabActiveColor : TabNormalBg;
            tab.Label.color = active ? UITheme.TextOnAccent : TextMuted;
        }
    }

    private void ApplyFilters()
    {
        int visibleCount = 0;
        bool hasQuery = !string.IsNullOrEmpty(_searchQuery);

        foreach (var card in _cardOrder)
        {
            bool catMatch = string.IsNullOrEmpty(_activeCategory) ||
                            string.Equals(card.Entry.Category, _activeCategory, StringComparison.OrdinalIgnoreCase);

            bool queryMatch = !hasQuery ||
                              ContainsIgnoreCase(card.Entry.DisplayName, _searchQuery) ||
                              ContainsIgnoreCase(card.DisplayNameFormatted, _searchQuery) ||
                              ContainsIgnoreCase(card.Entry.Category, _searchQuery);

            bool show = catMatch && queryMatch;
            if (card.Root.activeSelf != show) card.Root.SetActive(show);
            if (show) visibleCount++;
        }

        if (_emptyResultsLabel != null) _emptyResultsLabel.gameObject.SetActive(visibleCount == 0);
        if (_scroll != null)
        {
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_scroll.content);
        }
        if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;
    }

    private void UpdateGridCellSize()
    {
        if (_scroll == null || _grid == null) return;
        float width = _scroll.viewport.rect.width;
        if (width <= 1f) return;

        int cols = Mathf.Clamp(_columns, 2, 6);
        float paddingH = _grid.padding.left + _grid.padding.right;
        float spacingH = _grid.spacing.x * (cols - 1);
        float cellW = Mathf.Floor((width - paddingH - spacingH) / cols);
        var targetSize = new Vector2(Mathf.Max(120f, cellW), _cardHeight);

        if (_grid.constraintCount != cols || _grid.cellSize != targetSize)
        {
            _grid.constraintCount = cols;
            _grid.cellSize = targetSize;
        }
    }

    private void HandleSmoothInertiaScroll()
    {
        if (_scroll == null || Mouse.current == null) return;

        float scrollableHeight = _scroll.content.rect.height - _scroll.viewport.rect.height;
        if (scrollableHeight <= 1f) { _scrollVelocity = 0f; return; }

        float wheelY = Mouse.current.scroll.ReadValue().y;
        if (!Mathf.Approximately(wheelY, 0f))
        {
            float notches = Mathf.Abs(wheelY) > 10f ? wheelY / 120f : wheelY;
            _scrollVelocity += notches * 950f;
        }

        if (Mathf.Abs(_scrollVelocity) > 0.5f)
        {
            float dt = Time.unscaledDeltaTime;
            float nextPos = _scroll.verticalNormalizedPosition + (_scrollVelocity * dt / scrollableHeight);
            _scroll.verticalNormalizedPosition = Mathf.Clamp01(nextPos);
            _scrollVelocity *= Mathf.Exp(-10f * dt);
        }
        else
        {
            _scrollVelocity = 0f;
        }
    }

    #endregion

    #region 4. Κατασκευή UI (Procedural Layout)

    private void BuildMenuUI()
    {
        EnsureSprites();

        _menu = new GameObject("FurnitureCatalogueUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = _menu.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;

        var scaler = _menu.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // Vignette background
        var backdrop = CreateImage("VignetteBackdrop", _menu.transform, _vignetteSprite, Color.white, Image.Type.Simple, raycastTarget: true);
        StretchFull(backdrop.rectTransform);

        // Κεντρικό πλαίσιο
        var modalBorder = CreateImage("CatalogueModalBorder", _menu.transform, _modalSprite, ModalBorderColor, Image.Type.Sliced, raycastTarget: true);
        var modalRect = modalBorder.rectTransform;
        modalRect.anchorMin = new Vector2(0.09f, 0.11f);
        modalRect.anchorMax = new Vector2(0.91f, 0.91f);
        modalRect.offsetMin = Vector2.zero;
        modalRect.offsetMax = Vector2.zero;

        var modalBg = CreateImage("CatalogueModal", modalBorder.transform, _modalSprite, ModalBgColor, Image.Type.Sliced, raycastTarget: false);
        StretchFull(modalBg.rectTransform, 2f);

        // Header
        var header = new GameObject("Header", typeof(RectTransform));
        header.transform.SetParent(modalBg.transform, false);
        var headerRect = header.GetComponent<RectTransform>();
        headerRect.anchorMin = new Vector2(0f, 1f);
        headerRect.anchorMax = new Vector2(1f, 1f);
        headerRect.pivot = new Vector2(0.5f, 1f);
        headerRect.anchoredPosition = Vector2.zero;
        headerRect.sizeDelta = new Vector2(0f, 96f);

        // Selected Counter Pill (Αριστερά)
        _selectionPillBg = CreateImage("SelectedPill", header.transform, _pillSprite, UITheme.SelEmptyBg, Image.Type.Sliced, raycastTarget: false);
        var selPillRect = _selectionPillBg.rectTransform;
        selPillRect.anchorMin = selPillRect.anchorMax = new Vector2(0f, 0.5f);
        selPillRect.pivot = new Vector2(0f, 0.5f);
        selPillRect.anchoredPosition = new Vector2(36f, -4f);
        selPillRect.sizeDelta = new Vector2(210f, 44f);

        _selectionLabel = CreateLabel("SelectedLabel", _selectionPillBg.transform, "Selected  0 / 7", 19f, FontStyles.Normal, TextPrimary, TextAlignmentOptions.Center);
        StretchFull(_selectionLabel.rectTransform);

        // Τίτλος CATALOGUE (Κέντρο)
        TMP_FontAsset chosenTitleFont = _titleFont != null ? _titleFont : _uiFont;
        _titleLabel = CreateLabel("Title", header.transform, _catalogueTitle, 42f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center, chosenTitleFont);
        _titleLabel.characterSpacing = 5f;
        var titleRect = _titleLabel.rectTransform;
        titleRect.anchorMin = titleRect.anchorMax = new Vector2(0.5f, 0.5f);
        titleRect.pivot = new Vector2(0.5f, 0.5f);
        titleRect.anchoredPosition = new Vector2(0f, -4f);
        titleRect.sizeDelta = new Vector2(640f, 58f);

        // Search Box (Δεξιά)
        BuildSearchBox(header.transform);

        // Category Tabs
        var uniqueCategories = CollectCategories();
        bool showTabs = _showCategoryTabs && uniqueCategories.Count > 1;
        float gridTopInset = 104f;

        if (showTabs)
        {
            BuildCategoryBar(modalBg.transform, uniqueCategories);
            gridTopInset = 152f;
        }

        // Διαχωριστική γραμμή
        var divider = CreateImage("HeaderDivider", modalBg.transform, null, UITheme.Divider, Image.Type.Simple, raycastTarget: false);
        var divRect = divider.rectTransform;
        divRect.anchorMin = new Vector2(0f, 1f);
        divRect.anchorMax = new Vector2(1f, 1f);
        divRect.pivot = new Vector2(0.5f, 1f);
        divRect.offsetMin = new Vector2(34f, -gridTopInset + 2.5f);
        divRect.offsetMax = new Vector2(-46f, -gridTopInset + 4f);

        // Grid επίπλων & inline pin note bar
        BuildScrollGrid(modalBg.transform, gridTopInset);
        BuildPinNoteBar(modalBg.transform);

        _cards.Clear();
        _cardOrder.Clear();
        foreach (var entry in _palette.Catalog.Entries)
        {
            var card = CreateFurnitureCard(entry, _scroll.content);
            _cards[entry.Id] = card;
            _cardOrder.Add(card);
        }

        BuildOutsideFooter(_menu.transform);
    }

    private void BuildSearchBox(Transform header)
    {
        var searchGo = CreateImage("SearchBox", header, _pillSprite, SearchBgColor, Image.Type.Sliced, raycastTarget: true);
        var searchRect = searchGo.rectTransform;
        searchRect.anchorMin = searchRect.anchorMax = new Vector2(1f, 0.5f);
        searchRect.pivot = new Vector2(1f, 0.5f);
        searchRect.anchoredPosition = new Vector2(-36f, -4f);
        searchRect.sizeDelta = new Vector2(280f, 44f);

        var textArea = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        textArea.transform.SetParent(searchGo.transform, false);
        var areaRect = textArea.GetComponent<RectTransform>();
        areaRect.anchorMin = Vector2.zero;
        areaRect.anchorMax = Vector2.one;
        areaRect.offsetMin = new Vector2(16f, 4f);
        areaRect.offsetMax = new Vector2(-38f, -4f);

        var placeholder = CreateLabel("Placeholder", textArea.transform, "Search", 16f, FontStyles.Italic, TextMuted, TextAlignmentOptions.MidlineLeft);
        StretchFull(placeholder.rectTransform);

        var inputText = CreateLabel("Text", textArea.transform, string.Empty, 16f, FontStyles.Normal, TextPrimary, TextAlignmentOptions.MidlineLeft);
        StretchFull(inputText.rectTransform);

        _searchInput = searchGo.gameObject.AddComponent<TMP_InputField>();
        _searchInput.textViewport = areaRect;
        _searchInput.textComponent = inputText;
        _searchInput.placeholder = placeholder;
        _searchInput.caretColor = AccentColor;
        _searchInput.customCaretColor = true;
        _searchInput.selectionColor = new Color(0.85f, 0.61f, 0.32f, 0.35f);
        _searchInput.lineType = TMP_InputField.LineType.SingleLine;
        _searchInput.onValueChanged.AddListener(OnSearchChanged);

        var clearGo = CreateImage("ClearSearch", searchGo.transform, null, Color.clear, Image.Type.Simple, raycastTarget: true);
        var clearRect = clearGo.rectTransform;
        clearRect.anchorMin = clearRect.anchorMax = new Vector2(1f, 0.5f);
        clearRect.pivot = new Vector2(1f, 0.5f);
        clearRect.anchoredPosition = new Vector2(-8f, 0f);
        clearRect.sizeDelta = new Vector2(28f, 28f);

        var clearLabel = CreateLabel("X", clearGo.transform, "×", 22f, FontStyles.Bold, TextMuted, TextAlignmentOptions.Center);
        StretchFull(clearLabel.rectTransform);

        var clearBtn = clearGo.gameObject.AddComponent<Button>();
        clearBtn.targetGraphic = clearLabel;
        clearBtn.onClick.AddListener(() =>
        {
            SoundEffectsManager.PlayUIClick();
            _searchInput.SetTextWithoutNotify(string.Empty);
            _searchQuery = string.Empty;
            if (_clearSearchBtn != null) _clearSearchBtn.SetActive(false);
            ApplyFilters();
            ClearUiSelection();
        });

        _clearSearchBtn = clearGo.gameObject;
        _clearSearchBtn.SetActive(false);
    }

    private List<string> CollectCategories()
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _palette.Catalog.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Category)) continue;
            string cat = entry.Category.Trim();
            if (seen.Add(cat)) list.Add(cat);
        }
        return list;
    }

    private void BuildCategoryBar(Transform parent, List<string> categories)
    {
        _categoryTabs.Clear();
        var bar = new GameObject("CategoryBar", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        bar.transform.SetParent(parent, false);
        var barRect = bar.GetComponent<RectTransform>();
        barRect.anchorMin = new Vector2(0f, 1f);
        barRect.anchorMax = new Vector2(1f, 1f);
        barRect.pivot = new Vector2(0.5f, 1f);
        barRect.anchoredPosition = new Vector2(0f, -96f);
        barRect.sizeDelta = new Vector2(-72f, 40f);

        var layout = bar.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = false;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        CreateCategoryTab(bar.transform, "All", null);
        foreach (var cat in categories) CreateCategoryTab(bar.transform, FormatName(cat), cat);
    }

    private void CreateCategoryTab(Transform parent, string labelText, string categoryValue)
    {
        var img = CreateImage("Tab_" + labelText, parent, _pillSprite, TabNormalBg, Image.Type.Sliced, raycastTarget: true);
        float width = Mathf.Clamp(labelText.Length * 11f + 38f, 76f, 190f);
        img.rectTransform.sizeDelta = new Vector2(width, 34f);

        var label = CreateLabel("Label", img.transform, labelText, 14.5f, FontStyles.Bold, TextMuted, TextAlignmentOptions.Center);
        StretchFull(label.rectTransform);

        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(() => SelectCategory(categoryValue));

        _categoryTabs.Add(new CategoryTab { Category = categoryValue, Background = img, Label = label });
    }

    private void BuildScrollGrid(Transform modalBg, float topInset)
    {
        var scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect));
        scrollGo.transform.SetParent(modalBg, false);
        _scrollRectTf = scrollGo.GetComponent<RectTransform>();
        _scrollRectTf.anchorMin = Vector2.zero;
        _scrollRectTf.anchorMax = Vector2.one;
        _scrollRectTf.offsetMin = new Vector2(24f, 22f);
        _scrollRectTf.offsetMax = new Vector2(-36f, -topInset);

        var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
        viewport.transform.SetParent(scrollGo.transform, false);
        var vpImg = viewport.GetComponent<Image>();
        vpImg.color = Color.clear;
        vpImg.raycastTarget = true;
        var vpRect = viewport.GetComponent<RectTransform>();
        StretchFull(vpRect);

        var content = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(viewport.transform, false);
        var contentRect = content.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = Vector2.zero;

        _grid = content.GetComponent<GridLayoutGroup>();
        _grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        _grid.constraintCount = Mathf.Clamp(_columns, 2, 6);
        _grid.spacing = new Vector2(18f, 18f);
        _grid.padding = new RectOffset(10, 10, 10, 14);
        _grid.startAxis = GridLayoutGroup.Axis.Horizontal;
        _grid.childAlignment = TextAnchor.UpperLeft;

        var fitter = content.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var sbTrack = CreateImage("Scrollbar", modalBg, _pillSprite, new Color(1f, 1f, 1f, 0.14f), Image.Type.Sliced, raycastTarget: true);
        var sbTrackRect = sbTrack.rectTransform;
        sbTrackRect.anchorMin = new Vector2(1f, 0f);
        sbTrackRect.anchorMax = new Vector2(1f, 1f);
        sbTrackRect.pivot = new Vector2(1f, 0.5f);
        sbTrackRect.offsetMin = new Vector2(-22f, 28f);
        sbTrackRect.offsetMax = new Vector2(-14f, -topInset - 6f);

        var slidingArea = new GameObject("SlidingArea", typeof(RectTransform));
        slidingArea.transform.SetParent(sbTrack.transform, false);
        StretchFull(slidingArea.GetComponent<RectTransform>());

        var handle = CreateImage("Handle", slidingArea.transform, _pillSprite, new Color(1f, 1f, 1f, 0.92f), Image.Type.Sliced, raycastTarget: true);
        StretchFull(handle.rectTransform);

        var scrollbar = sbTrack.gameObject.AddComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.handleRect = handle.rectTransform;
        scrollbar.targetGraphic = handle;

        _scroll = scrollGo.GetComponent<ScrollRect>();
        _scroll.viewport = vpRect;
        _scroll.content = contentRect;
        _scroll.horizontal = false;
        _scroll.vertical = true;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.scrollSensitivity = 0f;
        _scroll.verticalScrollbar = scrollbar;
        _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        _emptyResultsLabel = CreateLabel("EmptyResults", viewport.transform, "No matching furniture found", 20f, FontStyles.Italic, TextMuted, TextAlignmentOptions.Center);
        StretchFull(_emptyResultsLabel.rectTransform);
        _emptyResultsLabel.gameObject.SetActive(false);
    }

    private void BuildPinNoteBar(Transform modalBg)
    {
        var bar = CreateImage("PinNoteBar", modalBg, _pillSprite, SearchBgColor, Image.Type.Sliced, raycastTarget: true);
        var barRect = bar.rectTransform;
        barRect.anchorMin = new Vector2(0f, 0f);
        barRect.anchorMax = new Vector2(1f, 0f);
        barRect.pivot = new Vector2(0.5f, 0f);
        barRect.offsetMin = new Vector2(34f, 18f);
        barRect.offsetMax = new Vector2(-34f, 64f);

        var tagLabel = CreateLabel("PinNoteTag", bar.transform, "NOTE", 13.5f, FontStyles.Bold, TabActiveColor, TextAlignmentOptions.MidlineLeft);
        var tagRect = tagLabel.rectTransform;
        tagRect.anchorMin = new Vector2(0f, 0f);
        tagRect.anchorMax = new Vector2(0f, 1f);
        tagRect.pivot = new Vector2(0f, 0.5f);
        tagRect.anchoredPosition = new Vector2(18f, 0f);
        tagRect.sizeDelta = new Vector2(56f, 0f);

        var textArea = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        textArea.transform.SetParent(bar.transform, false);
        var areaRect = textArea.GetComponent<RectTransform>();
        areaRect.anchorMin = Vector2.zero;
        areaRect.anchorMax = Vector2.one;
        areaRect.offsetMin = new Vector2(78f, 4f);
        areaRect.offsetMax = new Vector2(-18f, -4f);

        var placeholder = CreateLabel("Placeholder", textArea.transform, "Add an optional note for VR (max 120 chars)...", 15.5f, FontStyles.Italic, TextMuted, TextAlignmentOptions.MidlineLeft);
        StretchFull(placeholder.rectTransform);

        var inputText = CreateLabel("Text", textArea.transform, string.Empty, 16f, FontStyles.Normal, TextPrimary, TextAlignmentOptions.MidlineLeft);
        StretchFull(inputText.rectTransform);

        _pinNoteInput = bar.gameObject.AddComponent<TMP_InputField>();
        _pinNoteInput.textViewport = areaRect;
        _pinNoteInput.textComponent = inputText;
        _pinNoteInput.placeholder = placeholder;
        _pinNoteInput.caretColor = AccentColor;
        _pinNoteInput.customCaretColor = true;
        _pinNoteInput.selectionColor = new Color(0.85f, 0.61f, 0.32f, 0.35f);
        _pinNoteInput.lineType = TMP_InputField.LineType.SingleLine;
        _pinNoteInput.characterLimit = SharedScenePins.MaxNoteCharacters;
        _pinNoteInput.onValueChanged.AddListener(_ => SoundEffectsManager.PlayTyping());

        _pinNoteBar = bar.gameObject;
        _pinNoteBar.SetActive(false);
    }

    private CardItem CreateFurnitureCard(FurnitureCatalog.Entry entry, Transform parent)
    {
        var borderImg = CreateImage("Card_" + entry.Id, parent, _cardSprite, CardBorderNormal, Image.Type.Sliced, raycastTarget: true);
        var fillImg = CreateImage("Fill", borderImg.transform, _cardSprite, CardBgNormal, Image.Type.Sliced, raycastTarget: false);
        StretchFull(fillImg.rectTransform, 3.5f);

        var iconImg = CreateImage("Icon", fillImg.transform, entry.Icon, Color.white, Image.Type.Simple, raycastTarget: false);
        iconImg.preserveAspect = true;
        var iconRect = iconImg.rectTransform;
        iconRect.anchorMin = new Vector2(0.08f, 0.26f);
        iconRect.anchorMax = new Vector2(0.92f, 0.92f);
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;

        string formatted = _formatDisplayNames ? FormatName(entry.DisplayName) : entry.DisplayName;
        var label = CreateLabel("Label", fillImg.transform, formatted, 16.5f, FontStyles.Bold, CardTextNormal, TextAlignmentOptions.Center);
        label.overflowMode = TextOverflowModes.Ellipsis;
        var labelRect = label.rectTransform;
        labelRect.anchorMin = new Vector2(0.05f, 0.04f);
        labelRect.anchorMax = new Vector2(0.95f, 0.25f);
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;

        var badge = CreateImage("SelectedBadge", fillImg.transform, _pillSprite, AccentColor, Image.Type.Sliced, raycastTarget: false);
        var badgeRect = badge.rectTransform;
        badgeRect.anchorMin = badgeRect.anchorMax = new Vector2(1f, 1f);
        badgeRect.pivot = new Vector2(1f, 1f);
        badgeRect.anchoredPosition = new Vector2(-10f, -10f);
        badgeRect.sizeDelta = new Vector2(26f, 26f);

        var checkText = CreateLabel("Check", badge.transform, "✓", 15f, FontStyles.Bold, UITheme.TextOnAccent, TextAlignmentOptions.Center);
        StretchFull(checkText.rectTransform);
        badge.gameObject.SetActive(false);

        var btn = borderImg.gameObject.AddComponent<Button>();
        btn.targetGraphic = fillImg;
        var colors = btn.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(0.96f, 0.97f, 1f, 1f);
        colors.pressedColor = new Color(0.88f, 0.90f, 0.95f, 1f);
        colors.fadeDuration = 0.06f;
        btn.colors = colors;

        string capturedId = entry.Id;
        btn.onClick.AddListener(() => ToggleItem(capturedId));

        return new CardItem
        {
            Entry = entry,
            DisplayNameFormatted = formatted,
            Root = borderImg.gameObject,
            BorderImage = borderImg,
            FillImage = fillImg,
            Label = label,
            SelectedBadge = badge.gameObject
        };
    }

    private void ApplyCardVisual(CardItem card, bool selected)
    {
        if (card == null) return;
        card.BorderImage.color = selected ? AccentColor : CardBorderNormal;
        card.FillImage.color = selected ? CardBgSelected : CardBgNormal;
        card.Label.color = selected ? CardTextSelected : CardTextNormal;
        if (card.SelectedBadge != null) card.SelectedBadge.SetActive(selected);
    }

    private void BuildOutsideFooter(Transform root)
    {
        // Το κάτω αριστερό "Esc / S : Exit" πλέον γίνεται morph από το HotkeyBar του NetworkUI.
        _statusLabel = CreateLabel("Status", root, string.Empty, 16f, FontStyles.Bold, StatusWarning, TextAlignmentOptions.Center);
        var statusRect = _statusLabel.rectTransform;
        statusRect.anchorMin = statusRect.anchorMax = new Vector2(0.5f, 0f);
        statusRect.pivot = new Vector2(0.5f, 0f);
        statusRect.anchoredPosition = new Vector2(0f, 24f);
        statusRect.sizeDelta = new Vector2(600f, 32f);

        var sendBtnGo = CreateImage("SendHint", root, _pillSprite, UITheme.HudPillBg, Image.Type.Sliced, raycastTarget: true);
        var sendRect = sendBtnGo.rectTransform;
        sendRect.anchorMin = sendRect.anchorMax = new Vector2(1f, 0f);
        sendRect.pivot = new Vector2(1f, 0f);
        sendRect.anchoredPosition = new Vector2(-20f, 20f);
        sendRect.sizeDelta = new Vector2(226f, 38f);

        _sendLabel = CreateLabel("Label", sendBtnGo.transform, $"Send to VR  :  <color={UITheme.HexGold}><b>Enter</b></color>", 14.5f, FontStyles.Normal, TextPrimary, TextAlignmentOptions.Center);
        StretchFull(_sendLabel.rectTransform);

        var sendBtn = sendBtnGo.gameObject.AddComponent<Button>();
        sendBtn.targetGraphic = sendBtnGo;
        sendBtn.onClick.AddListener(() => { if (_open) _submitPending = true; });

        // Pin-mode Ping VR button
        var pingBtnGo = CreateImage("PingPinBtn", root, _pillSprite, UITheme.HudPillBg, Image.Type.Sliced, raycastTarget: true);
        var pingRect = pingBtnGo.rectTransform;
        pingRect.anchorMin = pingRect.anchorMax = new Vector2(1f, 0f);
        pingRect.pivot = new Vector2(1f, 0f);
        pingRect.anchoredPosition = new Vector2(-258f, 20f);
        pingRect.sizeDelta = new Vector2(132f, 38f);

        var pingLabel = CreateLabel("Label", pingBtnGo.transform, $"<color={UITheme.HexGold}><b>Ping VR</b></color>", 14.5f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center);
        StretchFull(pingLabel.rectTransform);

        var pingBtn = pingBtnGo.gameObject.AddComponent<Button>();
        pingBtn.targetGraphic = pingBtnGo;
        pingBtn.onClick.AddListener(() =>
        {
            if (_open && _targetPinId.HasValue && SharedScenePins.Instance != null &&
                SharedScenePins.Instance.PingPin(_targetPinId.Value))
            {
                SoundEffectsManager.PlayUIClick();
                SetStatusMessage("Pinged VR!", 2f);
            }
            ClearUiSelection();
        });
        _pingPinBtn = pingBtnGo.gameObject;
        _pingPinBtn.SetActive(false);

        // Pin-mode Delete Pin button
        var deleteBtnGo = CreateImage("DeletePinBtn", root, _pillSprite, UITheme.Hex(0x8C1D1D, 0.90f), Image.Type.Sliced, raycastTarget: true);
        var deleteRect = deleteBtnGo.rectTransform;
        deleteRect.anchorMin = deleteRect.anchorMax = new Vector2(1f, 0f);
        deleteRect.pivot = new Vector2(1f, 0f);
        deleteRect.anchoredPosition = new Vector2(-402f, 20f);
        deleteRect.sizeDelta = new Vector2(132f, 38f);

        var deleteLabel = CreateLabel("Label", deleteBtnGo.transform, "Delete Pin", 14.5f, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center);
        StretchFull(deleteLabel.rectTransform);

        var deleteBtn = deleteBtnGo.gameObject.AddComponent<Button>();
        deleteBtn.targetGraphic = deleteBtnGo;
        deleteBtn.onClick.AddListener(() =>
        {
            if (_open && _targetPinId.HasValue && SharedScenePins.Instance != null)
            {
                SharedScenePins.Instance.DeletePin(_targetPinId.Value);
                SoundEffectsManager.PlayUIClick();
                Close(playSound: false);
            }
        });
        _deletePinBtn = deleteBtnGo.gameObject;
        _deletePinBtn.SetActive(false);
    }

    #endregion

    #region 5. Βοηθητικά & Procedural Textures

    private void EnsureSprites()
    {
        if (_modalSprite == null) _modalSprite = CreateRoundedSprite(64, 12, out _modalTex);
        if (_cardSprite == null) _cardSprite = CreateRoundedSprite(64, 8, out _cardTex);
        if (_pillSprite == null) _pillSprite = CreateRoundedSprite(64, 10, out _pillTex);
        if (_vignetteSprite == null) _vignetteSprite = CreateVignetteSprite(128, 128, out _vignetteTex);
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

    private TextMeshProUGUI CreateLabel(string name, Transform parent, string text, float size, FontStyles style, Color color, TextAlignmentOptions align, TMP_FontAsset overrideFont = null)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var label = go.AddComponent<TextMeshProUGUI>();
        if (overrideFont != null) label.font = overrideFont;
        else if (_uiFont != null) label.font = _uiFont;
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

    private static void ClearUiSelection()
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    private static bool ContainsIgnoreCase(string source, string query)
    {
        return !string.IsNullOrEmpty(source) && source.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string FormatName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw;
        var sb = new StringBuilder(raw.Length + 6);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == '_' || c == '-') { sb.Append(' '); continue; }
            if (i > 0)
            {
                char prev = raw[i - 1];
                if ((char.IsUpper(c) && char.IsLower(prev)) || (char.IsDigit(c) && char.IsLetter(prev)))
                    sb.Append(' ');
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static Sprite CreateRoundedSprite(int size, int radius, out Texture2D texture)
    {
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "CatalogueRoundedRect",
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
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(r + 0.5f - dist);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect,
            new Vector4(radius + 1f, radius + 1f, radius + 1f, radius + 1f));
    }

    private static Sprite CreateVignetteSprite(int width, int height, out Texture2D texture)
    {
        texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "CatalogueVignette",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        Color32 tint = UITheme.VignetteTint;

        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            float ny = (y / (float)(height - 1)) * 2f - 1f;
            for (int x = 0; x < width; x++)
            {
                float nx = (x / (float)(width - 1)) * 2f - 1f;
                float dist = Mathf.Clamp01(Mathf.Sqrt(nx * nx + ny * ny) / 1.4142f);
                float alpha = Mathf.Lerp(0.68f, 0.97f, Mathf.Pow(dist, 1.35f));
                pixels[y * width + x] = new Color32(tint.r, tint.g, tint.b, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
    }

    private void OnDisable()
    {
        if (_pinPopover != null) _pinPopover.Close();
        if (_open) Close(playSound: false);
        _mouseHeld = false;
        Restore();
        _toggle?.Disable();
        _submit?.Disable();
        _cancel?.Disable();
        _mouse?.Disable();
    }

    public override void OnNetworkDespawn()
    {
        if (_pinPopover != null) _pinPopover.Close();
        if (_open) Close(playSound: false);
        _mouseHeld = false;
        Restore();
        _toggle?.Disable();
        _submit?.Disable();
        _cancel?.Disable();
        _mouse?.Disable();
        if (_pinPopover != null) Destroy(_pinPopover.gameObject);
        _pinPopover = null;
        if (_menu != null) Destroy(_menu);
        _menu = null;
        _cards.Clear();
        _cardOrder.Clear();
        _categoryTabs.Clear();
    }

    public override void OnDestroy()
    {
        if (_pinPopover != null) Destroy(_pinPopover.gameObject);
        if (_menu != null) Destroy(_menu);
        if (_modalSprite != null) Destroy(_modalSprite);
        if (_modalTex != null) Destroy(_modalTex);
        if (_cardSprite != null) Destroy(_cardSprite);
        if (_cardTex != null) Destroy(_cardTex);
        if (_pillSprite != null) Destroy(_pillSprite);
        if (_pillTex != null) Destroy(_pillTex);
        if (_vignetteSprite != null) Destroy(_vignetteSprite);
        if (_vignetteTex != null) Destroy(_vignetteTex);
        _toggle?.Dispose();
        _submit?.Dispose();
        _cancel?.Dispose();
        _mouse?.Dispose();
        base.OnDestroy();
    }

    #endregion
}