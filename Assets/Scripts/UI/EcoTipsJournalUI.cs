using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Slide-in left journal ("Cuaderno de tips sostenibles") that collects every eco tip
/// shown by friends in order of discovery.
/// - ScreenSpaceOverlay Canvas (always above EdgeDetection outlines & speech bubbles).
/// - Toggle button in top-left corner respecting SafeArea (touch/mouse + Tab/T on desktop).
/// - Pulses & shows "Nuevo" badge when a new tip arrives while closed.
/// - Blocks player movement/jump while open so scrolling/tapping never moves the player.
/// </summary>
public class EcoTipsJournalUI : MonoBehaviour
{
    public static EcoTipsJournalUI Instance { get; private set; }

    private const float ReferenceWidth = 1920f;
    private const float ReferenceHeight = 1080f;

    [Header("Data")]
    [SerializeField] private List<string> collectedTips = new List<string>();
    [SerializeField] private TMP_FontAsset fontAsset;

    [Header("Layout & Animation")]
    [SerializeField] private float panelWidth = 460f;
    [SerializeField] private float slideDuration = 0.28f;
    [SerializeField] private float topMargin = 20f;
    [SerializeField] private float leftMargin = 20f;

    [Header("Style")]
    [SerializeField] private Color panelBgColor = new Color(1f, 1f, 1f, 0.97f);
    [SerializeField] private Color borderColor = new Color(0.08f, 0.10f, 0.12f, 1f);
    [SerializeField] private Color titleColor = new Color(0.08f, 0.10f, 0.12f, 1f);
    [SerializeField] private Color bodyTextColor = new Color(0.14f, 0.17f, 0.20f, 1f);
    [SerializeField] private Color cardBgColor = new Color(0.95f, 0.97f, 0.94f, 1f);
    [SerializeField] private Color badgeColor = new Color(0.18f, 0.72f, 0.38f, 1f);

    private static Sprite _roundedRectSprite;

    private Canvas _canvas;
    private RectTransform _safeAreaRoot;
    private RectTransform _drawerRect;
    private CanvasGroup _drawerGroup;
    private RectTransform _contentRect;
    private ScrollRect _scrollRect;
    private Button _toggleButton;
    private TextMeshProUGUI _toggleButtonLabel;
    private GameObject _newBadgeGo;
    private TextMeshProUGUI _emptyStateText;
    private RectTransform _toggleButtonRect;

    private bool _isOpen;
    private bool _hasUnread;
    private float _slideT;
    private float _pulseTimer;
    private Rect _lastSafeArea;
    private Vector2Int _lastScreenSize;
    private readonly HashSet<string> _tipSet = new HashSet<string>();

    public IReadOnlyList<string> CollectedTips => collectedTips;
    public bool IsOpen => _isOpen;

    public static EcoTipsJournalUI GetOrCreate()
    {
        if (Instance != null)
            return Instance;

        Instance = FindFirstObjectByType<EcoTipsJournalUI>();
        if (Instance != null)
            return Instance;

        var go = new GameObject("EcoTipsJournalUI");
        Instance = go.AddComponent<EcoTipsJournalUI>();
        return Instance;
    }

    public static void RegisterTip(string tip)
    {
        if (string.IsNullOrWhiteSpace(tip))
            return;

        GetOrCreate().AddTip(tip);
    }

    public static bool HasTip(string tip)
    {
        if (Instance == null || string.IsNullOrWhiteSpace(tip))
            return false;

        return Instance._tipSet.Contains(tip.Trim());
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (fontAsset == null)
        {
            fontAsset = FindProjectFont();
        }

        BuildUI();
        RebuildTipList();
        ApplyDrawerPosition(0f);
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            PLAYER_CONTROLLER.InputBlocked = false;
            Instance = null;
        }
    }

    private void Update()
    {
        // SafeArea update on orientation/resize change
        if (Screen.safeArea != _lastSafeArea || Screen.width != _lastScreenSize.x || Screen.height != _lastScreenSize.y)
        {
            ApplySafeArea();
        }

        // Desktop shortcut: Tab or T
        var kb = Keyboard.current;
        if (kb != null && (kb.tabKey.wasPressedThisFrame || kb.tKey.wasPressedThisFrame))
        {
            Toggle();
        }

        // Smooth drawer slide animation
        float targetT = _isOpen ? 1f : 0f;
        if (!Mathf.Approximately(_slideT, targetT))
        {
            float speed = 1f / Mathf.Max(0.05f, slideDuration);
            _slideT = Mathf.MoveTowards(_slideT, targetT, Time.unscaledDeltaTime * speed);
            float eased = EaseOutCubic(_slideT);
            ApplyDrawerPosition(eased);
        }

        // Pulse toggle button when new tip arrives
        if (_pulseTimer > 0f && _toggleButtonRect != null)
        {
            _pulseTimer -= Time.unscaledDeltaTime;
            float s = 1f + Mathf.Sin(Mathf.Clamp01(_pulseTimer / 0.6f) * Mathf.PI) * 0.22f;
            _toggleButtonRect.localScale = new Vector3(s, s, 1f);
            if (_pulseTimer <= 0f)
                _toggleButtonRect.localScale = Vector3.one;
        }
    }

    public void AddTip(string tip)
    {
        string clean = tip.Trim();
        if (string.IsNullOrEmpty(clean))
            return;

        if (_tipSet.Contains(clean))
            return;

        _tipSet.Add(clean);
        collectedTips.Add(clean);
        CreateTipCard(collectedTips.Count, clean);
        UpdateEmptyState();
        UpdateToggleLabel();

        if (!_isOpen)
        {
            _hasUnread = true;
            if (_newBadgeGo != null)
                _newBadgeGo.SetActive(true);
            _pulseTimer = 0.6f;
        }
    }

    public void Toggle()
    {
        SetOpen(!_isOpen);
    }

    public void SetOpen(bool open)
    {
        if (_isOpen == open)
            return;

        _isOpen = open;
        PLAYER_CONTROLLER.InputBlocked = _isOpen;

        if (_isOpen)
        {
            _hasUnread = false;
            if (_newBadgeGo != null)
                _newBadgeGo.SetActive(false);
            if (_drawerGroup != null)
            {
                _drawerGroup.blocksRaycasts = true;
                _drawerGroup.interactable = true;
            }
            if (_scrollRect != null)
            {
                Canvas.ForceUpdateCanvases();
                _scrollRect.verticalNormalizedPosition = 1f;
            }
        }
        else
        {
            if (_drawerGroup != null)
            {
                _drawerGroup.blocksRaycasts = false;
                _drawerGroup.interactable = false;
            }
        }
    }

    private void ApplyDrawerPosition(float eased)
    {
        if (_drawerRect == null)
            return;

        float width = _drawerRect.sizeDelta.x;
        float x = Mathf.Lerp(-width - 40f, 0f, eased);
        _drawerRect.anchoredPosition = new Vector2(x, 0f);

        if (_drawerGroup != null)
        {
            _drawerGroup.alpha = Mathf.Clamp01(eased * 1.4f);
            bool interactive = _isOpen && eased > 0.1f;
            _drawerGroup.blocksRaycasts = interactive;
            _drawerGroup.interactable = interactive;
        }
    }

    private void BuildUI()
    {
        // Root Canvas (ScreenSpaceOverlay, above speech bubbles & touch controls)
        _canvas = gameObject.GetComponent<Canvas>();
        if (_canvas == null)
            _canvas = gameObject.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 120;

        var scaler = gameObject.GetComponent<CanvasScaler>();
        if (scaler == null)
            scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        if (gameObject.GetComponent<GraphicRaycaster>() == null)
            gameObject.AddComponent<GraphicRaycaster>();

        Sprite rounded = GetRoundedRectSprite();

        // SafeArea container
        var safeGo = new GameObject("SafeArea", typeof(RectTransform));
        safeGo.transform.SetParent(transform, false);
        _safeAreaRoot = safeGo.GetComponent<RectTransform>();
        _safeAreaRoot.anchorMin = Vector2.zero;
        _safeAreaRoot.anchorMax = Vector2.one;
        _safeAreaRoot.offsetMin = Vector2.zero;
        _safeAreaRoot.offsetMax = Vector2.zero;
        ApplySafeArea();

        // Top-left toggle button ("Tips")
        var btnGo = new GameObject("TipsToggleButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(_safeAreaRoot, false);
        _toggleButtonRect = btnGo.GetComponent<RectTransform>();
        _toggleButtonRect.anchorMin = new Vector2(0f, 1f);
        _toggleButtonRect.anchorMax = new Vector2(0f, 1f);
        _toggleButtonRect.pivot = new Vector2(0f, 1f);
        _toggleButtonRect.anchoredPosition = new Vector2(leftMargin, -topMargin);
        _toggleButtonRect.sizeDelta = new Vector2(156f, 64f);

        var btnBorderImg = btnGo.GetComponent<Image>();
        btnBorderImg.sprite = rounded;
        btnBorderImg.type = Image.Type.Sliced;
        btnBorderImg.color = borderColor;

        var btnInnerGo = new GameObject("Inner", typeof(RectTransform), typeof(Image));
        btnInnerGo.transform.SetParent(btnGo.transform, false);
        var btnInnerRect = btnInnerGo.GetComponent<RectTransform>();
        btnInnerRect.anchorMin = Vector2.zero;
        btnInnerRect.anchorMax = Vector2.one;
        btnInnerRect.offsetMin = new Vector2(4f, 4f);
        btnInnerRect.offsetMax = new Vector2(-4f, -4f);
        var btnInnerImg = btnInnerGo.GetComponent<Image>();
        btnInnerImg.sprite = rounded;
        btnInnerImg.type = Image.Type.Sliced;
        btnInnerImg.color = panelBgColor;

        var btnLabelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        btnLabelGo.transform.SetParent(btnInnerGo.transform, false);
        var btnLabelRect = btnLabelGo.GetComponent<RectTransform>();
        btnLabelRect.anchorMin = Vector2.zero;
        btnLabelRect.anchorMax = Vector2.one;
        btnLabelRect.offsetMin = new Vector2(10f, 4f);
        btnLabelRect.offsetMax = new Vector2(-10f, -4f);
        _toggleButtonLabel = btnLabelGo.GetComponent<TextMeshProUGUI>();
        ApplyFont(_toggleButtonLabel, 28f, titleColor, TextAlignmentOptions.Center);
        _toggleButtonLabel.text = "Tips (0)";

        // "Nuevo" badge on top-right of toggle button
        _newBadgeGo = new GameObject("NewBadge", typeof(RectTransform), typeof(Image));
        _newBadgeGo.transform.SetParent(btnGo.transform, false);
        var badgeRect = _newBadgeGo.GetComponent<RectTransform>();
        badgeRect.anchorMin = new Vector2(1f, 1f);
        badgeRect.anchorMax = new Vector2(1f, 1f);
        badgeRect.pivot = new Vector2(0.5f, 0.5f);
        badgeRect.anchoredPosition = new Vector2(-4f, -4f);
        badgeRect.sizeDelta = new Vector2(78f, 28f);
        var badgeImg = _newBadgeGo.GetComponent<Image>();
        badgeImg.sprite = rounded;
        badgeImg.type = Image.Type.Sliced;
        badgeImg.color = badgeColor;

        var badgeTextGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        badgeTextGo.transform.SetParent(_newBadgeGo.transform, false);
        var badgeTextRect = badgeTextGo.GetComponent<RectTransform>();
        badgeTextRect.anchorMin = Vector2.zero;
        badgeTextRect.anchorMax = Vector2.one;
        badgeTextRect.offsetMin = Vector2.zero;
        badgeTextRect.offsetMax = Vector2.zero;
        var badgeTmp = badgeTextGo.GetComponent<TextMeshProUGUI>();
        ApplyFont(badgeTmp, 16f, Color.white, TextAlignmentOptions.Center);
        badgeTmp.text = "Nuevo";
        _newBadgeGo.SetActive(false);

        _toggleButton = btnGo.GetComponent<Button>();
        _toggleButton.targetGraphic = btnInnerImg;
        _toggleButton.onClick.AddListener(Toggle);

        // Slide-in Drawer Panel (left side, full height inside SafeArea)
        var drawerGo = new GameObject("JournalDrawer", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
        drawerGo.transform.SetParent(_safeAreaRoot, false);
        _drawerRect = drawerGo.GetComponent<RectTransform>();
        _drawerRect.anchorMin = new Vector2(0f, 0f);
        _drawerRect.anchorMax = new Vector2(0f, 1f);
        _drawerRect.pivot = new Vector2(0f, 0.5f);
        _drawerRect.sizeDelta = new Vector2(panelWidth, -32f);
        _drawerRect.anchoredPosition = new Vector2(-panelWidth - 40f, 0f);

        var drawerBorderImg = drawerGo.GetComponent<Image>();
        drawerBorderImg.sprite = rounded;
        drawerBorderImg.type = Image.Type.Sliced;
        drawerBorderImg.color = borderColor;

        _drawerGroup = drawerGo.GetComponent<CanvasGroup>();
        _drawerGroup.alpha = 0f;
        _drawerGroup.blocksRaycasts = false;
        _drawerGroup.interactable = false;

        // Drawer white interior
        var innerGo = new GameObject("DrawerInner", typeof(RectTransform), typeof(Image));
        innerGo.transform.SetParent(drawerGo.transform, false);
        var innerRect = innerGo.GetComponent<RectTransform>();
        innerRect.anchorMin = Vector2.zero;
        innerRect.anchorMax = Vector2.one;
        innerRect.offsetMin = new Vector2(5f, 5f);
        innerRect.offsetMax = new Vector2(-5f, -5f);
        var innerImg = innerGo.GetComponent<Image>();
        innerImg.sprite = rounded;
        innerImg.type = Image.Type.Sliced;
        innerImg.color = panelBgColor;

        // Header bar
        var headerGo = new GameObject("Header", typeof(RectTransform));
        headerGo.transform.SetParent(innerGo.transform, false);
        var headerRect = headerGo.GetComponent<RectTransform>();
        headerRect.anchorMin = new Vector2(0f, 1f);
        headerRect.anchorMax = new Vector2(1f, 1f);
        headerRect.pivot = new Vector2(0.5f, 1f);
        headerRect.offsetMin = new Vector2(20f, -92f);
        headerRect.offsetMax = new Vector2(-20f, -14f);

        var titleGo = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
        titleGo.transform.SetParent(headerGo.transform, false);
        var titleRect = titleGo.GetComponent<RectTransform>();
        titleRect.anchorMin = new Vector2(0f, 0f);
        titleRect.anchorMax = new Vector2(1f, 1f);
        titleRect.offsetMin = Vector2.zero;
        titleRect.offsetMax = new Vector2(-62f, 0f);
        var titleTmp = titleGo.GetComponent<TextMeshProUGUI>();
        ApplyFont(titleTmp, 28f, titleColor, TextAlignmentOptions.MidlineLeft);
        titleTmp.textWrappingMode = TextWrappingModes.Normal;
        titleTmp.text = "Cuaderno de tips sostenibles";

        // Close X button
        var closeGo = new GameObject("CloseButton", typeof(RectTransform), typeof(Image), typeof(Button));
        closeGo.transform.SetParent(headerGo.transform, false);
        var closeRect = closeGo.GetComponent<RectTransform>();
        closeRect.anchorMin = new Vector2(1f, 0.5f);
        closeRect.anchorMax = new Vector2(1f, 0.5f);
        closeRect.pivot = new Vector2(1f, 0.5f);
        closeRect.sizeDelta = new Vector2(50f, 50f);
        closeRect.anchoredPosition = Vector2.zero;
        var closeImg = closeGo.GetComponent<Image>();
        closeImg.sprite = rounded;
        closeImg.type = Image.Type.Sliced;
        closeImg.color = borderColor;

        var closeTxtGo = new GameObject("X", typeof(RectTransform), typeof(TextMeshProUGUI));
        closeTxtGo.transform.SetParent(closeGo.transform, false);
        var closeTxtRect = closeTxtGo.GetComponent<RectTransform>();
        closeTxtRect.anchorMin = Vector2.zero;
        closeTxtRect.anchorMax = Vector2.one;
        closeTxtRect.offsetMin = Vector2.zero;
        closeTxtRect.offsetMax = Vector2.zero;
        var closeTmp = closeTxtGo.GetComponent<TextMeshProUGUI>();
        ApplyFont(closeTmp, 28f, Color.white, TextAlignmentOptions.Center);
        closeTmp.text = "X";

        var closeBtn = closeGo.GetComponent<Button>();
        closeBtn.onClick.AddListener(() => SetOpen(false));

        // Divider line
        var divGo = new GameObject("Divider", typeof(RectTransform), typeof(Image));
        divGo.transform.SetParent(innerGo.transform, false);
        var divRect = divGo.GetComponent<RectTransform>();
        divRect.anchorMin = new Vector2(0f, 1f);
        divRect.anchorMax = new Vector2(1f, 1f);
        divRect.pivot = new Vector2(0.5f, 1f);
        divRect.offsetMin = new Vector2(20f, -98f);
        divRect.offsetMax = new Vector2(-20f, -95f);
        divGo.GetComponent<Image>().color = new Color(0.08f, 0.10f, 0.12f, 0.2f);

        // ScrollView area
        var scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect));
        scrollGo.transform.SetParent(innerGo.transform, false);
        var scrollRectTf = scrollGo.GetComponent<RectTransform>();
        scrollRectTf.anchorMin = new Vector2(0f, 0f);
        scrollRectTf.anchorMax = new Vector2(1f, 1f);
        scrollRectTf.offsetMin = new Vector2(16f, 18f);
        scrollRectTf.offsetMax = new Vector2(-14f, -106f);

        // Viewport with RectMask2D
        var vpGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D), typeof(Image));
        vpGo.transform.SetParent(scrollGo.transform, false);
        var vpRect = vpGo.GetComponent<RectTransform>();
        vpRect.anchorMin = Vector2.zero;
        vpRect.anchorMax = Vector2.one;
        vpRect.offsetMin = Vector2.zero;
        vpRect.offsetMax = new Vector2(-20f, 0f);
        vpGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);

        // Content container
        var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentGo.transform.SetParent(vpGo.transform, false);
        _contentRect = contentGo.GetComponent<RectTransform>();
        _contentRect.anchorMin = new Vector2(0f, 1f);
        _contentRect.anchorMax = new Vector2(1f, 1f);
        _contentRect.pivot = new Vector2(0.5f, 1f);
        _contentRect.offsetMin = Vector2.zero;
        _contentRect.offsetMax = Vector2.zero;

        var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 12f;
        vlg.padding = new RectOffset(4, 6, 4, 12);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = contentGo.GetComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Vertical Scrollbar
        var sbGo = new GameObject("Scrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
        sbGo.transform.SetParent(scrollGo.transform, false);
        var sbRect = sbGo.GetComponent<RectTransform>();
        sbRect.anchorMin = new Vector2(1f, 0f);
        sbRect.anchorMax = new Vector2(1f, 1f);
        sbRect.pivot = new Vector2(1f, 0.5f);
        sbRect.sizeDelta = new Vector2(12f, 0f);
        sbRect.anchoredPosition = Vector2.zero;
        var sbBgImg = sbGo.GetComponent<Image>();
        sbBgImg.sprite = rounded;
        sbBgImg.type = Image.Type.Sliced;
        sbBgImg.color = new Color(0.08f, 0.10f, 0.12f, 0.12f);

        var slidingGo = new GameObject("SlidingArea", typeof(RectTransform));
        slidingGo.transform.SetParent(sbGo.transform, false);
        var slidingRect = slidingGo.GetComponent<RectTransform>();
        slidingRect.anchorMin = Vector2.zero;
        slidingRect.anchorMax = Vector2.one;
        slidingRect.offsetMin = new Vector2(2f, 2f);
        slidingRect.offsetMax = new Vector2(-2f, -2f);

        var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handleGo.transform.SetParent(slidingGo.transform, false);
        var handleRect = handleGo.GetComponent<RectTransform>();
        handleRect.anchorMin = Vector2.zero;
        handleRect.anchorMax = Vector2.one;
        handleRect.offsetMin = Vector2.zero;
        handleRect.offsetMax = Vector2.zero;
        var handleImg = handleGo.GetComponent<Image>();
        handleImg.sprite = rounded;
        handleImg.type = Image.Type.Sliced;
        handleImg.color = new Color(0.08f, 0.10f, 0.12f, 0.45f);

        var scrollbar = sbGo.GetComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.handleRect = handleRect;
        scrollbar.targetGraphic = handleImg;

        _scrollRect = scrollGo.GetComponent<ScrollRect>();
        _scrollRect.content = _contentRect;
        _scrollRect.viewport = vpRect;
        _scrollRect.horizontal = false;
        _scrollRect.vertical = true;
        _scrollRect.movementType = ScrollRect.MovementType.Clamped;
        _scrollRect.scrollSensitivity = 30f;
        _scrollRect.verticalScrollbar = scrollbar;
        _scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;

        // Empty state message
        var emptyGo = new GameObject("EmptyState", typeof(RectTransform), typeof(TextMeshProUGUI));
        emptyGo.transform.SetParent(vpGo.transform, false);
        var emptyRect = emptyGo.GetComponent<RectTransform>();
        emptyRect.anchorMin = new Vector2(0.08f, 0.35f);
        emptyRect.anchorMax = new Vector2(0.92f, 0.75f);
        emptyRect.offsetMin = Vector2.zero;
        emptyRect.offsetMax = Vector2.zero;
        _emptyStateText = emptyGo.GetComponent<TextMeshProUGUI>();
        ApplyFont(_emptyStateText, 24f, new Color(0.35f, 0.40f, 0.45f, 1f), TextAlignmentOptions.Center);
        _emptyStateText.textWrappingMode = TextWrappingModes.Normal;
        _emptyStateText.text = "Ac\u00e9rcate a tus amigos para coleccionar tips sostenibles.";
    }

    private void RebuildTipList()
    {
        _tipSet.Clear();
        if (_contentRect != null)
        {
            for (int i = _contentRect.childCount - 1; i >= 0; i--)
                Destroy(_contentRect.GetChild(i).gameObject);
        }

        for (int i = 0; i < collectedTips.Count; i++)
        {
            string clean = collectedTips[i]?.Trim();
            if (string.IsNullOrEmpty(clean) || _tipSet.Contains(clean))
                continue;
            _tipSet.Add(clean);
            CreateTipCard(i + 1, clean);
        }

        UpdateEmptyState();
        UpdateToggleLabel();
    }

    private void CreateTipCard(int index, string tip)
    {
        if (_contentRect == null)
            return;

        Sprite rounded = GetRoundedRectSprite();

        var cardGo = new GameObject("Tip_" + index, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
        cardGo.transform.SetParent(_contentRect, false);
        var cardImg = cardGo.GetComponent<Image>();
        cardImg.sprite = rounded;
        cardImg.type = Image.Type.Sliced;
        cardImg.color = cardBgColor;

        var layout = cardGo.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(16, 16, 12, 12);
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        var txtGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        txtGo.transform.SetParent(cardGo.transform, false);
        var tmp = txtGo.GetComponent<TextMeshProUGUI>();
        ApplyFont(tmp, 22f, bodyTextColor, TextAlignmentOptions.TopLeft);
        tmp.textWrappingMode = TextWrappingModes.Normal;
        tmp.text = $"<b>{index}.</b>  {tip}";
    }

    private void UpdateEmptyState()
    {
        if (_emptyStateText != null)
            _emptyStateText.gameObject.SetActive(collectedTips.Count == 0);
    }

    private void UpdateToggleLabel()
    {
        if (_toggleButtonLabel != null)
            _toggleButtonLabel.text = $"Tips ({collectedTips.Count})";
    }

    private void ApplySafeArea()
    {
        if (_safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0)
            return;

        Rect safe = Screen.safeArea;
        _lastSafeArea = safe;
        _lastScreenSize = new Vector2Int(Screen.width, Screen.height);

        Vector2 anchorMin = safe.position;
        Vector2 anchorMax = safe.position + safe.size;
        anchorMin.x /= Screen.width;
        anchorMin.y /= Screen.height;
        anchorMax.x /= Screen.width;
        anchorMax.y /= Screen.height;

        _safeAreaRoot.anchorMin = anchorMin;
        _safeAreaRoot.anchorMax = anchorMax;
        _safeAreaRoot.offsetMin = Vector2.zero;
        _safeAreaRoot.offsetMax = Vector2.zero;
    }

    private void ApplyFont(TextMeshProUGUI tmp, float size, Color color, TextAlignmentOptions align)
    {
        if (fontAsset != null)
            tmp.font = fontAsset;
        tmp.fontSize = size;
        tmp.color = color;
        tmp.alignment = align;
        tmp.raycastTarget = false;
    }

    private static TMP_FontAsset FindProjectFont()
    {
        var all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].name.Contains("EaseFullRounded"))
                return all[i];
        }
        return TMP_Settings.defaultFontAsset;
    }

    private static float EaseOutCubic(float t)
    {
        float f = 1f - Mathf.Clamp01(t);
        return 1f - f * f * f;
    }

    private static Sprite GetRoundedRectSprite()
    {
        if (_roundedRectSprite != null)
            return _roundedRectSprite;

        const int size = 64;
        const int radius = 16;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0f, Mathf.Max(radius - x - 0.5f, x - (size - 1 - radius) + 0.5f));
                float dy = Mathf.Max(0f, Mathf.Max(radius - y - 0.5f, y - (size - 1 - radius) + 0.5f));
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(radius - dist + 0.5f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();

        _roundedRectSprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(radius, radius, radius, radius)
        );
        return _roundedRectSprite;
    }
}

