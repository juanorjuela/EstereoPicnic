using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(RectTransform))]
public class SafeAreaFitter : MonoBehaviour
{
    private RectTransform _rectTransform;
    private Rect _lastSafeArea = Rect.zero;
    private Vector2Int _lastScreenSize = Vector2Int.zero;

    private void Awake() { _rectTransform = GetComponent<RectTransform>(); ApplySafeArea(); }
    private void OnEnable() { if (_rectTransform == null) _rectTransform = GetComponent<RectTransform>(); ApplySafeArea(); }

    private void Update()
    {
        if (Screen.safeArea != _lastSafeArea || Screen.width != _lastScreenSize.x || Screen.height != _lastScreenSize.y)
            ApplySafeArea();
    }

    public void ApplySafeArea()
    {
        if (_rectTransform == null || Screen.width <= 0 || Screen.height <= 0) return;
        Rect safe = Screen.safeArea;
        _lastSafeArea = safe;
        _lastScreenSize = new Vector2Int(Screen.width, Screen.height);
        Vector2 min = new Vector2(Mathf.Clamp01(safe.x / Screen.width), Mathf.Clamp01(safe.y / Screen.height));
        Vector2 max = new Vector2(Mathf.Clamp01((safe.x + safe.width) / Screen.width), Mathf.Clamp01((safe.y + safe.height) / Screen.height));
        _rectTransform.anchorMin = min;
        _rectTransform.anchorMax = max;
        _rectTransform.offsetMin = Vector2.zero;
        _rectTransform.offsetMax = Vector2.zero;
    }
}
