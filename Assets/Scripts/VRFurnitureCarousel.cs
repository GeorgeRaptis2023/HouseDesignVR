using UnityEngine;
using System.Collections.Generic;

public class VRFurnitureCarousel : Unity.Netcode.NetworkBehaviour
{
    [SerializeField] private FurnitureCatalog _catalog;
    [SerializeField] private Transform _rightHand;
    [SerializeField] private Camera _camera;
    [SerializeField] private UnityEngine.XR.Interaction.Toolkit.Interactors.NearFarInteractor _rightInteractor;
    [SerializeField] private UnityEngine.XR.Interaction.Toolkit.Interactors.XRRayInteractor _teleportInteractor;
    [SerializeField] private ScenePinTool _pinTool;
    [SerializeField] private Behaviour[] _modalControls;
    [SerializeField] private TMPro.TMP_FontAsset _font;
    [SerializeField] private UnityEngine.Material _validMaterial,_invalidMaterial;// red when invalid placement
    [SerializeField] private float _minimumRadius=0.22f,_previewRatio=0.125f,_reach=8f,_trackingTolerance=12f;
    private UnityEngine.InputSystem.InputAction _toggle,_trigger,_scroll;
    private FurniturePaletteState _palette;
    private readonly List<string> _ids=new List<string>();
    private readonly List<GameObject> _minis=new List<GameObject>();
    private readonly List<bool> _controlStates=new List<bool>();
    private readonly Collider[] _overlaps=new Collider[128];
    private GameObject _circle,_ghost,_labelRoot;
    private TMPro.TextMeshPro _label;
    private int _index,_triggerFrame=-1,_restoreFrame;
    private bool _togglePending,_open,_placing,_waiting,_controlsSuppressed;
    private bool _rightActive,_teleportActive;
    private Vector2 _stick;
    private double _nextScroll,_waitDeadline,_nextServerSpawn;
    private uint _batch,_nonce,_lastServerNonce;
    private string _chosen;
    private float _radius;
    private bool LocalVR=>IsSpawned && IsOwner && OwnerClientId==Unity.Netcode.NetworkManager.ServerClientId;

    private void Awake()
    {
        _previewRatio *= 0.5f;
        _toggle=new UnityEngine.InputSystem.InputAction("Furniture circle",UnityEngine.InputSystem.InputActionType.Button,"<XRController>{LeftHand}/{MenuButton}");
        _trigger=new UnityEngine.InputSystem.InputAction("Choose furniture",UnityEngine.InputSystem.InputActionType.Button,"<XRController>{RightHand}/{TriggerButton}");
        _scroll=new UnityEngine.InputSystem.InputAction("Scroll furniture",UnityEngine.InputSystem.InputActionType.Value,"<XRController>{RightHand}/primary2DAxis");
        _toggle.performed+=OnToggle;_trigger.performed+=OnTrigger;_scroll.performed+=OnScroll;_scroll.canceled+=OnScroll;
    }
    public override void OnNetworkSpawn(){if(LocalVR && isActiveAndEnabled)EnableInput();}
    private void OnEnable(){if(LocalVR && _toggle!=null)EnableInput();}
    private void EnableInput(){_toggle.Enable();_trigger.Enable();_scroll.Enable();}
    private void OnToggle(UnityEngine.InputSystem.InputAction.CallbackContext c){_togglePending=true;}
    private void OnTrigger(UnityEngine.InputSystem.InputAction.CallbackContext c){if(_open)_triggerFrame=Time.frameCount;}
    private void OnScroll(UnityEngine.InputSystem.InputAction.CallbackContext c){_stick=c.ReadValue<Vector2>();}
    private void Show(string value)
    {
        // Carousel text labels are intentionally disabled.
    }
    private void AttachPalette()
    {
        if(_palette==FurniturePaletteState.Instance)return;
        if(_palette!=null)_palette.Changed-=Refresh;
        _palette=FurniturePaletteState.Instance;if(_palette!=null){_palette.Changed+=Refresh;Refresh();}
    }
    private void Refresh()
    {
        if(!_open || _palette==null)return;
        if(_placing)
        {
            if(_waiting)return;
            if(_palette.Current.Batch==_batch && _palette.Current.Contains(_chosen))return;
            if(_ghost!=null){_ghost.SetActive(false);Destroy(_ghost);}_ghost=null;_placing=false;
        }
        ClearMinis();_ids.Clear();foreach(var id in _palette.Current.Items)_ids.Add(id.ToString());
        if(_ids.Count==0){Close();return;}
        _index=Mathf.Clamp(_index,0,_ids.Count-1);_circle=new GameObject("LocalFurnitureCircle");
        float diameter=0;
        foreach(var id in _ids)if(_catalog.TryGet(id,out var item))
        {
            var mini=Instantiate(item.PreviewPrefab,_circle.transform);mini.transform.localScale=item.Scale*_previewRatio;_minis.Add(mini);
            var size=Vector3.Scale(item.Bounds.size,item.Scale)*_previewRatio;diameter=Mathf.Max(diameter,Mathf.Max(size.x,size.z));
        }
        _radius=Mathf.Max(_minimumRadius,_ids.Count>1?diameter/(2f*Mathf.Sin(Mathf.PI/_ids.Count))+0.01f:_minimumRadius);
        _radius = _radius / 2.5f;
        Highlight();
    }
    private void ClearMinis(){if(_circle!=null){_circle.SetActive(false);Destroy(_circle);}_circle=null;_minis.Clear();}
    private void Highlight()
    {
        for(int i=0;i<_minis.Count;i++)foreach(var renderer in _minis[i].GetComponentsInChildren<Renderer>())
        {if(i==_index){var block=new MaterialPropertyBlock();block.SetColor("_BaseColor",new Color(1f,0.8f,0.3f));renderer.SetPropertyBlock(block);}else renderer.SetPropertyBlock(null);}
        if(_ids.Count>0 && _catalog.TryGet(_ids[_index],out var item))Show(item.DisplayName+"  "+(_index+1)+" / "+_ids.Count+"\nTrigger: choose   Menu: close");
    }
    private void Open()
    {
        if(_palette==null || !_palette.IsSpawned || _palette.Current.Items.Length==0){Show("Waiting for PC furniture selection");return;}
        if(_palette.Current.CatalogVersion.ToString()!=_catalog.Version){Show("Catalog mismatch: rebuild both players");return;}
        if(_rightInteractor==null || _rightInteractor.hasSelection || (_pinTool!=null && _pinTool.IsPlacing) || (_teleportInteractor!=null && _teleportInteractor.isActiveAndEnabled))return;
        _rightActive=_rightInteractor.gameObject.activeSelf;_teleportActive=_teleportInteractor!=null && _teleportInteractor.gameObject.activeSelf;
        _controlStates.Clear();foreach(var c in _modalControls){_controlStates.Add(c!=null && c.enabled);if(c!=null)c.enabled=false;}
        _controlsSuppressed=true;_open=true;Refresh();
    }
    private void Close()
    {
        _open=_placing=_waiting=false;_triggerFrame=-1;ClearMinis();if(_ghost!=null){_ghost.SetActive(false);Destroy(_ghost);}_ghost=null;
        if(_labelRoot!=null)_labelRoot.SetActive(false);_restoreFrame=Time.frameCount+1;
    }
    private void RestoreControls()
    {
        if(!_controlsSuppressed)return;
        for(int i=0;i<_modalControls.Length;i++)if(_modalControls[i]!=null)_modalControls[i].enabled=_controlStates[i];
        if(_rightInteractor!=null)_rightInteractor.gameObject.SetActive(_rightActive);if(_teleportInteractor!=null)_teleportInteractor.gameObject.SetActive(_teleportActive);
        _controlsSuppressed=false;
    }
    private void Choose()
    {
        if(_ids.Count==0 || !_catalog.TryGet(_ids[_index],out var item))return;
        _chosen=item.Id;_batch=_palette.Current.Batch;_placing=true;ClearMinis();_ghost=Instantiate(item.PreviewPrefab);_ghost.transform.localScale=item.Scale;
        Show(item.DisplayName+"\nAim at floor. Trigger: place   Menu: cancel");
    }
    private void TintGhost(bool valid)
    {
        foreach(var renderer in _ghost.GetComponentsInChildren<Renderer>())
        {var materials=renderer.sharedMaterials;for(int i=0;i<materials.Length;i++)materials[i]=valid?_validMaterial:_invalidMaterial;renderer.sharedMaterials=materials;}
    }
    private void LateUpdate()
    {
        if(!LocalVR)return;
        AttachPalette();
        if(!_open && Time.frameCount>=_restoreFrame)RestoreControls();
        if(_togglePending){_togglePending=false;if(_open)Close();else Open();}
        if(_labelRoot!=null && _labelRoot.activeSelf && _rightHand!=null)
        {
            _labelRoot.transform.position=_rightHand.position+Vector3.up*0.08f;
            if(_camera!=null)_labelRoot.transform.rotation=Quaternion.LookRotation(_labelRoot.transform.position-_camera.transform.position,Vector3.up);
        }
        if(!_open)return;
        if(_waiting){if(Time.unscaledTimeAsDouble>_waitDeadline){_waiting=false;Close();Show("Placement response timed out.");}return;}
        if(!_placing)
        {
            if(Mathf.Abs(_stick.x)<0.25f)_nextScroll=0;
            else if(Mathf.Abs(_stick.x)>0.65f && Time.unscaledTimeAsDouble>=_nextScroll){_index=(_index+(_stick.x>0?1:_ids.Count-1))%_ids.Count;_nextScroll=Time.unscaledTimeAsDouble+0.3f;Highlight();}
            float yaw=_rightHand.eulerAngles.y;Quaternion orientation=Quaternion.Euler(0,yaw,0);
            for(int i=0;i<_minis.Count;i++)if(_catalog.TryGet(_ids[i],out var item))
            {float angle=(i-_index)*Mathf.PI*2/_minis.Count;Vector3 offset=new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle))*_radius;_minis[i].transform.rotation=orientation;_minis[i].transform.position=_rightHand.position+Vector3.up*0.05f+orientation*offset-orientation*Vector3.Scale(item.Bounds.center,item.Scale)*_previewRatio;}
            if(_triggerFrame>=0 && Time.frameCount>_triggerFrame){_triggerFrame=-1;Choose();}return;
        }
        if(!_catalog.TryGet(_chosen,out var entry)){Close();return;}
        var origin=_rightInteractor.curveOrigin!=null?_rightInteractor.curveOrigin:_rightHand;
        Ray ray=new Ray(origin.position,origin.forward);float heading=_rightHand.eulerAngles.y;
        bool valid=FurniturePlacementUtility.TryPose(entry,ray,heading,_reach,_overlaps,out var position,out var rotation,out string error);
        _ghost.SetActive(valid || !string.IsNullOrEmpty(error));
        if(valid)_ghost.transform.SetPositionAndRotation(position,rotation);else _ghost.transform.position=ray.GetPoint(Mathf.Min(2f,_reach));
        TintGhost(valid);
        if(_triggerFrame>=0 && Time.frameCount>_triggerFrame)
        {
            _triggerFrame=-1;
            if(!valid){Show(error);return;}
            _waiting=true;_waitDeadline=Time.unscaledTimeAsDouble+5;_nonce++;
            SpawnFurnitureRpc(new Unity.Collections.FixedString64Bytes(_chosen),_batch,new Unity.Collections.FixedString64Bytes(_catalog.Version),_nonce,ray.origin,ray.direction,heading);
        }
    }
    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server,RequireOwnership=true)]
    private void SpawnFurnitureRpc(Unity.Collections.FixedString64Bytes id,uint batch,Unity.Collections.FixedString64Bytes version,uint nonce,Vector3 origin,Vector3 direction,float yaw,Unity.Netcode.RpcParams rpc=default)
    {
        if(rpc.Receive.SenderClientId!=OwnerClientId || OwnerClientId!=Unity.Netcode.NetworkManager.ServerClientId || !NetworkObject.IsPlayerObject)return;
        if(nonce<=_lastServerNonce){ReplyRpc(nonce,false,new Unity.Collections.FixedString128Bytes("Duplicate request."));return;}_lastServerNonce=nonce;
        var state=FurniturePaletteState.Instance;
        if(state==null){ReplyRpc(nonce,false,new Unity.Collections.FixedString128Bytes("PC palette unavailable."));return;}
        if(!state.CanSpawn(id.ToString(),batch,version.ToString(),out var entry,out string error)){ReplyRpc(nonce,false,new Unity.Collections.FixedString128Bytes(error));return;}
        if(Time.unscaledTimeAsDouble<_nextServerSpawn|| !NetworkWallPaintState.IsFinite(origin) || Vector3.Distance(origin,transform.position)>_trackingTolerance){ReplyRpc(nonce,false,new Unity.Collections.FixedString128Bytes("Request out of range or too fast."));return;}
        _nextServerSpawn=Time.unscaledTimeAsDouble+0.5f;
        if(!FurniturePlacementUtility.TryPose(entry,new Ray(origin,direction),yaw,_reach,_overlaps,out var position,out var rotation,out error)){ReplyRpc(nonce,false,new Unity.Collections.FixedString128Bytes(error));return;}
        GameObject spawned=null;
        try
        {
            spawned=Instantiate(entry.SpawnPrefab,position,rotation);spawned.GetComponent<Unity.Netcode.NetworkObject>().Spawn();
            if(!state.Consume(id.ToString(),batch)){spawned.GetComponent<Unity.Netcode.NetworkObject>().Despawn();ReplyRpc(nonce,false,new Unity.Collections.FixedString128Bytes("Item no longer available."));return;}
            ReplyRpc(nonce,true,default);
        }
        catch(System.Exception e){if(spawned!=null){spawned.SetActive(false);Destroy(spawned);}Debug.LogException(e);ReplyRpc(nonce,false,new Unity.Collections.FixedString128Bytes("Furniture spawn failed."));}
    }
    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Owner)]
    private void ReplyRpc(uint nonce,bool success,Unity.Collections.FixedString128Bytes message,Unity.Netcode.RpcParams rpc=default)
    {
        if(rpc.Receive.SenderClientId!=Unity.Netcode.NetworkManager.ServerClientId || nonce!=_nonce)return;
        _waiting=false;if(success)Close();else if(_palette==null || !_palette.Current.Contains(_chosen)){Close();Show(message.ToString());}else Show(message.ToString());
    }
    private void OnDisable(){Close();RestoreControls();_toggle?.Disable();_trigger?.Disable();_scroll?.Disable();}
    public override void OnNetworkDespawn(){Close();RestoreControls();if(_palette!=null)_palette.Changed-=Refresh;_palette=null;_toggle.Disable();_trigger.Disable();_scroll.Disable();if(_labelRoot!=null)Destroy(_labelRoot);_labelRoot=null;_label=null;}
    public override void OnDestroy(){if(_palette!=null)_palette.Changed-=Refresh;ClearMinis();if(_ghost!=null)Destroy(_ghost);if(_labelRoot!=null)Destroy(_labelRoot);_toggle?.Dispose();_trigger?.Dispose();_scroll?.Dispose();base.OnDestroy();}
}
