using UnityEngine;
using System;
using System.Collections.Generic;

public class FurniturePaletteState : Unity.Netcode.NetworkBehaviour
{
    public const int MaximumSelection=7;
    [SerializeField] private FurnitureCatalog _catalog;
    [SerializeField] private int _maximumFurniture=64;
    public struct Snapshot : Unity.Netcode.INetworkSerializable, IEquatable<Snapshot>
    {
        public uint Batch;
        public Unity.Collections.FixedString64Bytes CatalogVersion;
        public Unity.Collections.FixedList512Bytes<Unity.Collections.FixedString64Bytes> Items;
        public void NetworkSerialize<T>(Unity.Netcode.BufferSerializer<T> serializer) where T:Unity.Netcode.IReaderWriter
        {
            serializer.SerializeValue(ref Batch);serializer.SerializeValue(ref CatalogVersion);
            byte count=(byte)Items.Length;serializer.SerializeValue(ref count);
            if(count>MaximumSelection)throw new InvalidOperationException("Invalid furniture shortlist length");
            if(serializer.IsReader)Items.Clear();
            for(int i=0;i<count;i++) { var id=serializer.IsReader?default(Unity.Collections.FixedString64Bytes):Items[i];serializer.SerializeValue(ref id);if(serializer.IsReader)Items.Add(id); }
        }
        public bool Equals(Snapshot other)
        {
            if(Batch!=other.Batch || !CatalogVersion.Equals(other.CatalogVersion) || Items.Length!=other.Items.Length)return false;
            for(int i=0;i<Items.Length;i++)if(!Items[i].Equals(other.Items[i]))return false;return true;
        }
        public bool Contains(string id){for(int i=0;i<Items.Length;i++)if(Items[i].ToString()==id)return true;return false;}
    }
    private readonly Unity.Netcode.NetworkVariable<Snapshot> _snapshot=new Unity.Netcode.NetworkVariable<Snapshot>();
    private int _spawned;
    public static FurniturePaletteState Instance {get;private set;}
    public event Action Changed;
    public Snapshot Current=>_snapshot.Value;
    public FurnitureCatalog Catalog=>_catalog;
    public override void OnNetworkSpawn(){Instance=this;_snapshot.OnValueChanged+=OnChanged;Changed?.Invoke();}
    private void OnChanged(Snapshot before,Snapshot after){Changed?.Invoke();}
    public bool Publish(IReadOnlyList<string> ids,out string error)
    {
        error="";
        if(!IsSpawned || !IsClient || IsServer){error="Only the PC client can publish.";return false;}
        if(ids.Count<1 || ids.Count>MaximumSelection){error="Select 1–7 furniture items.";return false;}
        var next=new Snapshot{Batch=Current.Batch+1,CatalogVersion=new Unity.Collections.FixedString64Bytes(_catalog.Version)};
        foreach(var id in ids){if(next.Contains(id) || !_catalog.TryGet(id,out _)){error="Invalid or duplicate furniture item.";return false;}next.Items.Add(new Unity.Collections.FixedString64Bytes(id));}
        PublishPaletteRpc(next);return true;
    }
    [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server,InvokePermission=Unity.Netcode.RpcInvokePermission.Everyone)]
    private void PublishPaletteRpc(Snapshot requested,Unity.Netcode.RpcParams rpc=default)
    {
        if(!IsSpawned || !IsServer || rpc.Receive.SenderClientId==Unity.Netcode.NetworkManager.ServerClientId)return;
        if(requested.Items.Length<1 || requested.Items.Length>MaximumSelection || _catalog==null)return;
        if(requested.CatalogVersion.ToString()!=_catalog.Version)return;
        var next=new Snapshot{Batch=Current.Batch+1,CatalogVersion=new Unity.Collections.FixedString64Bytes(_catalog.Version)};
        for(int i=0;i<requested.Items.Length;i++)
        {
            string id=requested.Items[i].ToString();
            if(next.Contains(id) || !_catalog.TryGet(id,out _))return;
            next.Items.Add(new Unity.Collections.FixedString64Bytes(id));
        }
        _snapshot.Value=next;
    }
    public bool CanSpawn(string id,uint batch,string version,out FurnitureCatalog.Entry entry,out string error)
    {
        entry=null;error="";
        if(!IsServer || batch!=Current.Batch){error="The PC selection changed.";return false;}
        if(version!=_catalog.Version){error="Furniture catalog mismatch. Rebuild both instances.";return false;}
        if(!Current.Contains(id)){error="This item has already been placed.";return false;}
        if(_spawned>=_maximumFurniture){error="Session furniture limit reached.";return false;}
        if(!_catalog.TryGet(id,out entry)){error="Unknown furniture item.";return false;}return true;
    }
    public bool Consume(string id,uint batch)
    {
        if(!IsServer || Current.Batch!=batch || !Current.Contains(id))return false;
        var next=Current;
        for(int i=0;i<next.Items.Length;i++)if(next.Items[i].ToString()==id){next.Items.RemoveAt(i);break;}
        _spawned++;_snapshot.Value=next;return true;
    }
    public override void OnNetworkDespawn(){_snapshot.OnValueChanged-=OnChanged;if(Instance==this)Instance=null;Changed?.Invoke();}
    public override void OnDestroy(){if(Instance==this)Instance=null;base.OnDestroy();}
}
