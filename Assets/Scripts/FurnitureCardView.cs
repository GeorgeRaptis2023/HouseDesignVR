using UnityEngine;

public class FurnitureCardView : MonoBehaviour
{
    [SerializeField] private UnityEngine.UI.Toggle _toggle;
    [SerializeField] private UnityEngine.UI.Image _icon, _background;
    [SerializeField] private TMPro.TMP_Text _label;
    private System.Action<bool> _changed;
    private void Awake(){_toggle.onValueChanged.AddListener(OnToggle);}
    public void Bind(FurnitureCatalog.Entry entry,System.Action<bool> changed){_label.text=entry.DisplayName;_icon.sprite=entry.Icon;_changed=changed;SetSelected(false);}
    private void OnToggle(bool selected){_changed?.Invoke(selected);}
    public void SetSelected(bool selected)
    {
        _toggle.SetIsOnWithoutNotify(selected);
        _background.color=selected?new Color(0.12f,0.25f,0.40f):new Color(0.91f,0.93f,0.96f);
        _label.color=selected?Color.white:Color.black;
    }
    private void OnDestroy(){if(_toggle!=null)_toggle.onValueChanged.RemoveListener(OnToggle);}
}
