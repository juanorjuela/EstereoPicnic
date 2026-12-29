using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Pooled ScreenSpaceOverlay "+1" popup that spawns at an NPC's world position
/// and flies smoothly toward the FriendCounterUI HUD element.
/// </summary>
public class FloatingPlusOneUI : MonoBehaviour
{
    private const int PoolSize = 12;

    private static FloatingPlusOneUI _instance;

    [Header("Motion")]
    [SerializeField] private float flightDuration = 0.65f;
    [SerializeField] private float arcHeight = 90f;
    [SerializeField] private Vector3 worldStartOffset = new Vector3(0f, 2.2f, 0f);
    [SerializeField] private Color textColor = new Color(1f, 0.92f, 0.25f, 1f);
    [SerializeField] private Color outlineColor = new Color(0.12f, 0.12f, 0.16f, 1f);

    private Canvas _canvas;
    private RectTransform _canvasRect;
    private RectTransform _counterTarget;
    private Camera _mainCamera;

    private struct ActivePopup
    {
        public RectTransform Rect;
        public TextMeshProUGUI Label;
        public Vector2 StartPos;
        public Vector2 EndPos;
        public float Elapsed;
        public bool Active;
    }

    private ActivePopup[] _pool;

    public static FloatingPlusOneUI GetOrCreate()
    {
        if (_instance != null)
            return _instance;

        _instance = FindFirstObjectByType<FloatingPlusOneUI>();
        if (_instance != null)
            return _instance;

        var go = new GameObject("FloatingPlusOneUI");
        _instance = go.AddComponent<FloatingPlusOneUI>();
        return _instance;
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;
        BuildOverlayCanvas();
        BuildPool();
    }

    private void BuildOverlayCanvas()
    {
        _canvas = gameObject.GetComponent<Canvas>();
        if (_canvas == null)
            _canvas = gameObject.AddComponent<Canvas>();

        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.overrideSorting = true;
        _canvas.sortingOrder = 60;

        var scaler = gameObject.GetComponent<CanvasScaler>();
        if (scaler == null)
            scaler = gameObject.AddComponent<CanvasScaler>();

        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        _canvasRect = _canvas.GetComponent<RectTransform>();
    }

    private void BuildPool()
    {
        _pool = new ActivePopup[PoolSize];
        for (int i = 0; i < PoolSize; i++)
        {
            var itemGo = new GameObject("PlusOne_" + i, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            itemGo.transform.SetParent(_canvas.transform, false);

            var rect = itemGo.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(160f, 80f);

            var label = itemGo.GetComponent<TextMeshProUGUI>();
            label.text = "+1";
            label.fontSize = 52f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.color = textColor;
            label.outlineWidth = 0.28f;
            label.outlineColor = outlineColor;
            label.raycastTarget = false;

            itemGo.SetActive(false);

            _pool[i] = new ActivePopup
            {
                Rect = rect,
                Label = label,
                Active = false
            };
        }
    }

    public void SpawnAtWorldPosition(Vector3 worldPos, string text = "+1")
    {
        if (_pool == null)
            BuildPool();

        if (_mainCamera == null)
            _mainCamera = Camera.main;

        if (_counterTarget == null)
        {
            var counterUi = FindFirstObjectByType<FriendCounterUI>();
            if (counterUi != null)
                _counterTarget = counterUi.GetComponent<RectTransform>();
        }

        int idx = -1;
        for (int i = 0; i < _pool.Length; i++)
        {
            if (!_pool[i].Active)
            {
                idx = i;
                break;
            }
        }
        if (idx < 0)
            idx = 0;

        Vector2 startLocal = Vector2.zero;
        if (_mainCamera != null && _canvasRect != null)
        {
            Vector3 screenPt = _mainCamera.WorldToScreenPoint(worldPos + worldStartOffset);
            if (screenPt.z < 0f)
                screenPt = new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 1f);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screenPt, null, out startLocal);
        }

        Vector2 endLocal = new Vector2(_canvasRect != null ? _canvasRect.rect.width * 0.38f : 700f,
                                       _canvasRect != null ? _canvasRect.rect.height * 0.42f : 440f);
        if (_counterTarget != null && _canvasRect != null)
        {
            Vector3 targetScreen = RectTransformUtility.WorldToScreenPoint(null, _counterTarget.position);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, targetScreen, null, out endLocal);
        }

        ref ActivePopup p = ref _pool[idx];
        p.Active = true;
        p.Elapsed = 0f;
        p.StartPos = startLocal;
        p.EndPos = endLocal;
        p.Label.text = text;
        p.Label.color = textColor;
        p.Rect.anchoredPosition = startLocal;
        p.Rect.localScale = Vector3.one * 0.6f;
        p.Rect.gameObject.SetActive(true);
    }

    private void Update()
    {
        if (_pool == null)
            return;

        float dt = Time.deltaTime;
        for (int i = 0; i < _pool.Length; i++)
        {
            if (!_pool[i].Active)
                continue;

            ref ActivePopup p = ref _pool[i];
            p.Elapsed += dt;
            float t = Mathf.Clamp01(p.Elapsed / Mathf.Max(0.05f, flightDuration));

            // Ease in-out cubic for smooth flight to counter
            float ease = t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) * 0.5f;
            Vector2 pos = Vector2.Lerp(p.StartPos, p.EndPos, ease);
            pos.y += Mathf.Sin(t * Mathf.PI) * arcHeight;
            p.Rect.anchoredPosition = pos;

            // Pop up then shrink into counter
            float scale = t < 0.25f
                ? Mathf.Lerp(0.6f, 1.35f, t / 0.25f)
                : Mathf.Lerp(1.35f, 0.75f, (t - 0.25f) / 0.75f);
            p.Rect.localScale = Vector3.one * scale;

            Color c = textColor;
            c.a = t > 0.8f ? Mathf.Lerp(1f, 0f, (t - 0.8f) / 0.2f) : 1f;
            p.Label.color = c;

            if (t >= 1f)
            {
                p.Active = false;
                p.Rect.gameObject.SetActive(false);
            }
        }
    }
}
