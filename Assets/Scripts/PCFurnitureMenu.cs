using UnityEngine;
using System.Collections.Generic;

public class PCFurnitureMenu : Unity.Netcode.NetworkBehaviour
{
    [SerializeField] private FurniturePaletteState _palette;
    [SerializeField] private GameObject _menuPrefab;
    [SerializeField] private FurnitureCardView _cardPrefab;
    [SerializeField] private PCObjectGrabber _grabber;
    [SerializeField] private PCKeyboardOrbit _orbit;
    [SerializeField] private PCSceneNoteTool _notes;
    private UnityEngine.InputSystem.InputAction _toggle,_submit,_cancel,_mouse;
    private readonly List<string> _selected=new List<string>();
    private readonly Dictionary<string,FurnitureCardView> _cards=new Dictionary<string,FurnitureCardView>();
    private GameObject _menu;
    private UnityEngine.UI.GridLayoutGroup _grid;
    private UnityEngine.UI.ScrollRect _scroll;
    private TMPro.TMP_Text _status,_selection;
    private bool _togglePending,_submitPending,_open,_suppressed,_mouseHeld,_grabEnabled,_orbitEnabled;
    private CursorLockMode _cursorLock;
    private bool _cursorVisible;
    public static bool IsOpen {get;private set;}
    private bool LocalPC=>IsSpawned && IsOwner && IsHost;
    private void Awake()
    {
        _toggle=new UnityEngine.InputSystem.InputAction("Furniture menu",UnityEngine.InputSystem.InputActionType.Button,"<Keyboard>/s");
        _submit=new UnityEngine.InputSystem.InputAction("Send furniture",UnityEngine.InputSystem.InputActionType.Button,"<Keyboard>/enter");
        UnityEngine.InputSystem.InputActionSetupExtensions.AddBinding(_submit,"<Keyboard>/numpadEnter");
        _cancel=new UnityEngine.InputSystem.InputAction("Cancel furniture menu",UnityEngine.InputSystem.InputActionType.Button,"<Keyboard>/escape");
        _mouse=new UnityEngine.InputSystem.InputAction("Menu mouse held",UnityEngine.InputSystem.InputActionType.Button,"<Mouse>/leftButton");
        _toggle.performed+=TogglePressed;_submit.performed+=SubmitPressed;_cancel.performed+=CancelPressed;_mouse.performed+=MousePressed;_mouse.canceled+=MouseReleased;
    }
    public override void OnNetworkSpawn(){if(LocalPC && isActiveAndEnabled)EnableActions();}
    private void OnEnable(){if(LocalPC && _toggle!=null)EnableActions();}
    private void EnableActions(){_toggle.Enable();_submit.Enable();_cancel.Enable();_mouse.Enable();}
    private void TogglePressed(UnityEngine.InputSystem.InputAction.CallbackContext c){_togglePending=true;}
    private void SubmitPressed(UnityEngine.InputSystem.InputAction.CallbackContext c)
    {if(_open){_submitPending=true;if(UnityEngine.EventSystems.EventSystem.current!=null)UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);}}
    private void CancelPressed(UnityEngine.InputSystem.InputAction.CallbackContext c){if(_open)Close();}
    private void MousePressed(UnityEngine.InputSystem.InputAction.CallbackContext c){_mouseHeld=true;}
    private void MouseReleased(UnityEngine.InputSystem.InputAction.CallbackContext c){_mouseHeld=false;}
    private bool Busy()
    {
        if(FurnitureHandleInteractor.PCEditingActive || (_notes!=null && _notes.Mode!=PCSceneNoteTool.ToolMode.Idle) || ScenePinTool.PCPlacementActive || PCVRRelocator.PCPlacementActive)return true;
        var es=UnityEngine.EventSystems.EventSystem.current;
        return es!=null && es.currentSelectedGameObject!=null && es.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>()!=null;
    }
    private void Open()
    {
        if(Busy() || _palette==null || !_palette.IsSpawned)return;
        if(_menu==null)
        {
            _menu=Instantiate(_menuPrefab);_scroll=_menu.GetComponentInChildren<UnityEngine.UI.ScrollRect>(true);_grid=_scroll.content.GetComponent<UnityEngine.UI.GridLayoutGroup>();
            foreach(var t in _menu.GetComponentsInChildren<TMPro.TMP_Text>(true)){if(t.name=="Status")_status=t;if(t.name=="Selection")_selection=t;}
            foreach(var entry in _palette.Catalog.Entries)
            {
                var item=entry;var card=Instantiate(_cardPrefab,_scroll.content);_cards.Add(item.Id,card);card.Bind(item,value=>Choose(item.Id,value));
            }
        }
        _selected.Clear();foreach(var id in _palette.Current.Items)_selected.Add(id.ToString());
        foreach(var pair in _cards)pair.Value.SetSelected(_selected.Contains(pair.Key));
        _open=true;IsOpen=true;_menu.SetActive(true);_cursorLock=Cursor.lockState;_cursorVisible=Cursor.visible;
        if(!_suppressed){_suppressed=true;_grabEnabled=_grabber!=null && _grabber.enabled;_orbitEnabled=_orbit!=null && _orbit.enabled;if(_grabber!=null)_grabber.enabled=false;if(_orbit!=null)_orbit.enabled=false;}
        UpdateSelection();if(_status!=null)_status.text="Choose 1–7 items. Enter sends them to every VR player.";
    }
    private void Choose(string id,bool selected)
    {
        if(selected && !_selected.Contains(id))
        {
            if(_selected.Count>=7){_cards[id].SetSelected(false);if(_status!=null)_status.text="Maximum seven selected items.";return;}_selected.Add(id);
        }
        else if(!selected)_selected.Remove(id);
        _cards[id].SetSelected(selected);UpdateSelection();
        if(UnityEngine.EventSystems.EventSystem.current!=null)UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
    }
    private void UpdateSelection()
    {
        var names=new List<string>();foreach(var id in _selected)if(_palette.Catalog.TryGet(id,out var entry))names.Add(entry.DisplayName);
        if(_selection!=null)_selection.text="Selected "+_selected.Count+" / 7: "+string.Join(", ",names);
    }
    private void Close()
    {
        _open=false;_submitPending=false;_togglePending=false;if(_menu!=null)_menu.SetActive(false);
        Cursor.lockState=_cursorLock;Cursor.visible=_cursorVisible;
        if(UnityEngine.EventSystems.EventSystem.current!=null)UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
    }
    private void Restore()
    {
        if(!_suppressed || _mouseHeld)return;
        if(_grabber!=null)_grabber.enabled=_grabEnabled;if(_orbit!=null)_orbit.enabled=_orbitEnabled;_suppressed=false;IsOpen=false;
    }
    private void LateUpdate()
    {
        if(!LocalPC)return;
        if(!_open)Restore();
        if(_togglePending){_togglePending=false;if(_open)Close();else Open();}
        if(!_open)return;
        Cursor.lockState=CursorLockMode.None;Cursor.visible=true;
        float width=_scroll.viewport.rect.width;int columns=Mathf.Clamp(Mathf.FloorToInt(width/190f),2,6);
        var size=new Vector2((width-24f-(columns-1)*12f)/columns,150f);
        if(_grid.constraintCount!=columns || _grid.cellSize!=size){_grid.constraintCount=columns;_grid.cellSize=size;}
        if(_submitPending){_submitPending=false;if(_palette.Publish(_selected,out string error))Close();else if(_status!=null)_status.text=error;}
    }
    private void OnDisable(){if(_open)Close();_mouseHeld=false;Restore();_toggle?.Disable();_submit?.Disable();_cancel?.Disable();_mouse?.Disable();}
    public override void OnNetworkDespawn(){if(_open)Close();_mouseHeld=false;Restore();_toggle.Disable();_submit.Disable();_cancel.Disable();_mouse.Disable();if(_menu!=null)Destroy(_menu);_menu=null;_cards.Clear();}
    public override void OnDestroy(){if(_menu!=null)Destroy(_menu);_toggle?.Dispose();_submit?.Dispose();_cancel?.Dispose();_mouse?.Dispose();base.OnDestroy();}
}
