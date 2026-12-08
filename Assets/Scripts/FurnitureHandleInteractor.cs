using UnityEngine;

public class FurnitureHandleInteractor : Unity.Netcode.NetworkBehaviour
{
    [SerializeField] private Camera _camera;
    [SerializeField] private PCObjectGrabber _pcGrabber;
    [SerializeField] private PCSceneNoteTool _notes;
    [SerializeField] private Transform _rightHand;
    [SerializeField] private UnityEngine.XR.Interaction.Toolkit.Interactors.NearFarInteractor _rightInteractor;
    [SerializeField] private TMPro.TMP_FontAsset _font;
    private UnityEngine.InputSystem.InputAction _toggle,_click,_pointer,_grip,_cancel;
    private bool _togglePending,_pcActive,_mouseHeld,_gripHeld,_grabSuppressed,_grabWasEnabled,_rightWasEnabled,_rightSuppressed;
    private int _pressFrame=-1;
    private int _pcRayMask;
    private NetworkFurnitureCustomizer _held;
    private int _index;
    private Plane _plane;
    private Vector3 _offset,_originAtGrab;
    private double _nextSend,_requestedAt;
    private CursorLockMode _previousLock;
    private bool _previousVisible;
    private GameObject _hintRoot;
    public static bool PCEditingActive {get;private set;}
    private bool Local=>IsSpawned&&IsOwner;
    private bool PC=>OwnerClientId==Unity.Netcode.NetworkManager.ServerClientId;
    private void Awake()
    {
        int hiddenLayer=LayerMask.NameToLayer("PCInvisible");
        _pcRayMask=hiddenLayer<0?~0:~(1<<hiddenLayer);
        _toggle=new UnityEngine.InputSystem.InputAction("Edit furniture",UnityEngine.InputSystem.InputActionType.Button,"<Keyboard>/x");
        _click=new UnityEngine.InputSystem.InputAction("Furniture handles mouse",UnityEngine.InputSystem.InputActionType.Button,"<Mouse>/leftButton");
        _pointer=new UnityEngine.InputSystem.InputAction("Furniture handles pointer",UnityEngine.InputSystem.InputActionType.Value,"<Mouse>/position");
        _grip=new UnityEngine.InputSystem.InputAction("Furniture handle grip",UnityEngine.InputSystem.InputActionType.Button,"<XRController>{RightHand}/{GripButton}");
        _cancel=new UnityEngine.InputSystem.InputAction("Close furniture editing",UnityEngine.InputSystem.InputActionType.Button,"<Keyboard>/escape");
        _toggle.performed+=Toggle;_click.performed+=Press;_grip.performed+=Press;_click.canceled+=Release;_grip.canceled+=Release;_cancel.performed+=Cancel;
    }
    public override void OnNetworkSpawn(){if(Local&&isActiveAndEnabled)EnableInput();}
    private void OnEnable(){if(Local&&_toggle!=null)EnableInput();}
    private void EnableInput(){if(PC){_toggle.Enable();_click.Enable();_pointer.Enable();_cancel.Enable();}else _grip.Enable();}
    private void Toggle(UnityEngine.InputSystem.InputAction.CallbackContext c){_togglePending=true;}
    private void Press(UnityEngine.InputSystem.InputAction.CallbackContext c){if(PC)_mouseHeld=true;else _gripHeld=true;if((PC&&_pcActive)||(!PC&&FurnitureEditSession.Instance!=null&&FurnitureEditSession.Instance.SelectedObject!=null))_pressFrame=Time.frameCount;}
    private void Release(UnityEngine.InputSystem.InputAction.CallbackContext c){if(PC)_mouseHeld=false;else _gripHeld=false;Drop();}
    private void Cancel(UnityEngine.InputSystem.InputAction.CallbackContext c){if(_pcActive)Close();}
    private bool Busy()
    {
        if(PCFurnitureMenu.IsOpen||ScenePinTool.PCPlacementActive||PCVRRelocator.PCPlacementActive||(_notes!=null&&_notes.Mode!=PCSceneNoteTool.ToolMode.Idle))return true;
        var es=UnityEngine.EventSystems.EventSystem.current;return es!=null&&es.currentSelectedGameObject!=null&&es.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>()!=null;
    }
    private void Open()
    {
        if(Busy()||FurnitureEditSession.Instance==null)return;
        _previousLock=Cursor.lockState;_previousVisible=Cursor.visible;
        _pcActive=true;PCEditingActive=true;
        if(_pcGrabber!=null&&!_grabSuppressed){_grabWasEnabled=_pcGrabber.enabled;_grabSuppressed=true;_pcGrabber.enabled=false;}
        if(_hintRoot==null&&_font!=null)
        {
            _hintRoot=new GameObject("FurnitureEditHint",typeof(RectTransform),typeof(Canvas),typeof(UnityEngine.UI.CanvasScaler));_hintRoot.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
            var scaler=_hintRoot.GetComponent<UnityEngine.UI.CanvasScaler>();scaler.uiScaleMode=UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(1920,1080);scaler.matchWidthOrHeight=0.5f;
            var go=new GameObject("Hint",typeof(RectTransform));go.transform.SetParent(_hintRoot.transform,false);var text=go.AddComponent<TMPro.TextMeshProUGUI>();text.font=_font;text.fontSize=18;text.color=new Color(0.08f,0.12f,0.18f);text.raycastTarget=false;text.alignment=TMPro.TextAlignmentOptions.Center;text.text="EDIT: click furniture. Blue handles: PC / orange: VR. X or Esc: close";
            var rect=text.rectTransform;rect.anchorMin=rect.anchorMax=new Vector2(0.5f,1);rect.pivot=new Vector2(0.5f,1);rect.anchoredPosition=new Vector2(0,-20);rect.sizeDelta=new Vector2(1100,40);
        }
        if(_hintRoot!=null)_hintRoot.SetActive(true);
    }
    private void Close(){if(_pcActive){Cursor.lockState=_previousLock;Cursor.visible=_previousVisible;}Drop();_pcActive=false;PCEditingActive=_grabSuppressed;_pressFrame=-1;_togglePending=false;if(FurnitureEditSession.Instance!=null)FurnitureEditSession.Instance.Select(null);if(_hintRoot!=null)_hintRoot.SetActive(false);}
    private void Restore()
    {
        if(_grabSuppressed&&!_mouseHeld){if(_pcGrabber!=null)_pcGrabber.enabled=_grabWasEnabled;_grabSuppressed=false;if(!_pcActive)PCEditingActive=false;}
    }
    private Ray CurrentRay()
    {
        if(PC)return _camera.ScreenPointToRay(_pointer.ReadValue<Vector2>());
        var origin=_rightInteractor!=null&&_rightInteractor.curveOrigin!=null?_rightInteractor.curveOrigin:_rightHand;return new Ray(origin.position,origin.forward);
    }
    private void Drop()
    {
        if(_held!=null&&_held.IsSpawned)_held.RequestHandle(_index,false,new Ray(Vector3.zero,Vector3.forward));_held=null;
        if(_rightSuppressed){if(_rightInteractor!=null)_rightInteractor.enabled=_rightWasEnabled;_rightSuppressed=false;}
    }
    private void LateUpdate()
    {
        if(!Local)return;
        if(PC&&!_pcActive)Restore();
        if(_togglePending){_togglePending=false;if(_pcActive)Close();else Open();}
        if(PC&&_pcActive){Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
        if(_held!=null)
        {
            if(!_held.IsEditing||(PC?!_mouseHeld:!_gripHeld)){Drop();return;}
            if(!_held.OwnsHandle(_index)){if(Time.unscaledTimeAsDouble-_requestedAt>2)Drop();return;}
            if(Time.unscaledTimeAsDouble<_nextSend)return;_nextSend=Time.unscaledTimeAsDouble+0.05f;
            Vector3 target;if(PC){Ray ray=CurrentRay();if(!_plane.Raycast(ray,out float distance))return;target=ray.GetPoint(distance)+_offset;}else target=_rightHand.position+_rightHand.rotation*_offset;
            target+=_held.HandleOrigin-_originAtGrab;
            _held.MoveHandle(_index,target);return;
        }
        if(_pressFrame<0||Time.frameCount<=_pressFrame)return;_pressFrame=-1;
        if(PC&&(UnityEngine.EventSystems.EventSystem.current!=null&&UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()))return;
        if(!PC&&(_rightInteractor==null||_rightInteractor.hasSelection||(_rightInteractor.TryGetCurrentUIRaycastResult(out var ui)&&ui.gameObject!=null)))return;
        Ray pick=CurrentRay();if(!Physics.Raycast(pick,out var hit,PC?40:8,PC?_pcRayMask:~0,QueryTriggerInteraction.Collide))return;
        var handle=hit.collider.GetComponent<FurnitureControlHandle>();
        if(handle!=null)
        {
            if(handle.IsPC!=PC)return;var target=handle.Furniture.GetComponent<NetworkFurnitureCustomizer>();if(!target.IsEditing)return;
            _held=target;_index=handle.Index;_requestedAt=Time.unscaledTimeAsDouble;_nextSend=0;target.RequestHandle(_index,true,pick);
            _originAtGrab=target.HandleOrigin;
            Vector3 point=target.HandlePosition(_index);
            if(PC){_plane=new Plane(Vector3.up,point);_offset=_plane.Raycast(pick,out float distance)?point-pick.GetPoint(distance):Vector3.zero;}
            else{_offset=Quaternion.Inverse(_rightHand.rotation)*(point-_rightHand.position);_rightWasEnabled=_rightInteractor.enabled;_rightSuppressed=true;_rightInteractor.enabled=false;}
        }
        else if(PC){var furniture=hit.collider.GetComponentInParent<NetworkFurnitureCustomizer>();if(furniture!=null)FurnitureEditSession.Instance.Select(furniture.gameObject);}
    }
    private void OnApplicationFocus(bool focused){if(!focused&&Local){Drop();if(PC&&_pcActive)Close();}}
    private void OnDisable(){if(PC&&_pcActive)Close();Drop();_mouseHeld=false;Restore();_toggle?.Disable();_click?.Disable();_pointer?.Disable();_grip?.Disable();_cancel?.Disable();}
    public override void OnNetworkDespawn(){if(PC&&_pcActive)Close();Drop();_mouseHeld=false;Restore();_toggle.Disable();_click.Disable();_pointer.Disable();_grip.Disable();_cancel.Disable();if(_hintRoot!=null)Destroy(_hintRoot);_hintRoot=null;}
    public override void OnDestroy(){if(_hintRoot!=null)Destroy(_hintRoot);_toggle?.Dispose();_click?.Dispose();_pointer?.Dispose();_grip?.Dispose();_cancel?.Dispose();base.OnDestroy();}
}
