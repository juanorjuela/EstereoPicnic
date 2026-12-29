using UnityEngine;
using UnityEngine.InputSystem;

public class TouchControlsVisibility : MonoBehaviour
{
    [SerializeField] private GameObject controlsRoot;
    private bool _visible;
    public bool IsVisible => _visible;

    private void Start()
    {
        bool hasTouch = Touchscreen.current != null;
        bool isMobile = Application.isMobilePlatform;
        bool show = isMobile && hasTouch;
        SetVisible(show);
        Debug.Log($"[TouchControlsVisibility] initialVisible={show} isMobile={isMobile} hasTouchscreen={hasTouch}");
    }

    private void Update()
    {
        if (_visible) return;
        var ts = Touchscreen.current;
        if (ts == null) return;
        if (ts.primaryTouch.press.isPressed) { SetVisible(true); Debug.Log("[TouchControlsVisibility] Shown after first touch."); return; }
        var touches = ts.touches;
        for (int i = 0; i < touches.Count; i++)
        {
            if (touches[i].press.isPressed) { SetVisible(true); Debug.Log("[TouchControlsVisibility] Shown after first touch."); return; }
        }
    }

    public void SetControlsRoot(GameObject root) => controlsRoot = root;

    private void SetVisible(bool visible)
    {
        _visible = visible;
        if (controlsRoot != null) controlsRoot.SetActive(visible);
    }
}
