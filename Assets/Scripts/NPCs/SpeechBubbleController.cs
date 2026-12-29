using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Controls a screen-space overlay speech bubble that tracks an NPC anchor in world space.
/// Rendered in ScreenSpaceOverlay so it always draws above URP EdgeDetection outlines.
/// </summary>
public class SpeechBubbleController : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private TextMeshProUGUI messageText;
    [SerializeField] private Canvas bubbleCanvas;

    [Header("Follow Settings")]
    [Tooltip("Offset above the anchor, in world units.")]
    [SerializeField] private Vector3 worldOffset = new Vector3(0f, 2f, 0f);

    private const float ReferenceWidth = 1920f;
    private const float ReferenceHeight = 1080f;
    private const float MaxBubbleWidth = 640f;
    private const float MinBubbleWidth = 220f;
    private const float MinBubbleHeight = 76f;
    private const float MaxBubbleHeight = 320f;
    private const float HorizontalPadding = 28f;
    private const float VerticalPadding = 18f;
    private const float ScreenMarginX = 24f;
    private const float ScreenMarginBottom = 32f;
    private const float ScreenMarginTop = 24f;
    private const float TailOverlap = 3f;

    private static Sprite cachedBubbleSprite;
    private static Sprite cachedTailSprite;

    private Transform targetAnchor;
    private Camera mainCamera;
    private RectTransform canvasRect;
    private RectTransform bubbleContainer;
    private string currentMessage = string.Empty;
    private float lastCanvasWidth = -1f;
    private bool overlayConfigured;

    private void Awake()
    {
        ResolveUiReferencesIfNeeded();
        ConfigureOverlayBubbleIfNeeded();
    }

    public void Initialize(Transform anchor, string message)
    {
        ResolveUiReferencesIfNeeded();
        ConfigureOverlayBubbleIfNeeded();

        targetAnchor = anchor;
        currentMessage = message ?? string.Empty;
        mainCamera = Camera.main;

        if (messageText != null)
        {
            messageText.text = currentMessage;
        }

        UpdateBubbleSize();
        UpdateScreenPosition();
    }

    /// <summary>
    /// Fills missing serialized refs (e.g. duplicate script on child, or broken prefab wiring).
    /// </summary>
    private void ResolveUiReferencesIfNeeded()
    {
        if (bubbleCanvas == null)
            bubbleCanvas = GetComponentInChildren<Canvas>(true);

        if (messageText == null)
            messageText = GetComponentInChildren<TextMeshProUGUI>(true);
    }

    private void ConfigureOverlayBubbleIfNeeded()
    {
        if (overlayConfigured || bubbleCanvas == null)
            return;

        overlayConfigured = true;

        // Render after URP camera passes and EdgeDetectionFeature.
        bubbleCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        bubbleCanvas.worldCamera = null;
        bubbleCanvas.overrideSorting = true;
        bubbleCanvas.sortingOrder = 50;

        CanvasScaler scaler = bubbleCanvas.GetComponent<CanvasScaler>();
        if (scaler == null)
            scaler = bubbleCanvas.gameObject.AddComponent<CanvasScaler>();

        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        canvasRect = bubbleCanvas.GetComponent<RectTransform>();

        Transform existingContainer = bubbleCanvas.transform.Find("BubbleContainer");
        if (existingContainer != null)
        {
            bubbleContainer = existingContainer as RectTransform;
        }
        else
        {
            GameObject containerGo = new GameObject("BubbleContainer", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            containerGo.layer = bubbleCanvas.gameObject.layer;
            containerGo.transform.SetParent(bubbleCanvas.transform, false);

            bubbleContainer = containerGo.GetComponent<RectTransform>();
            bubbleContainer.anchorMin = new Vector2(0.5f, 0.5f);
            bubbleContainer.anchorMax = new Vector2(0.5f, 0.5f);
            bubbleContainer.pivot = new Vector2(0.5f, 0f);
            bubbleContainer.localScale = Vector3.one;
            bubbleContainer.localRotation = Quaternion.identity;

            Image bgImage = containerGo.GetComponent<Image>();
            bgImage.sprite = GetOrCreateBubbleSprite();
            bgImage.type = Image.Type.Sliced;
            bgImage.color = Color.white;
            bgImage.raycastTarget = false;

            GameObject tailGo = new GameObject("BubbleTail", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            tailGo.layer = bubbleCanvas.gameObject.layer;
            tailGo.transform.SetParent(containerGo.transform, false);

            RectTransform tailRect = tailGo.GetComponent<RectTransform>();
            tailRect.anchorMin = new Vector2(0.5f, 0f);
            tailRect.anchorMax = new Vector2(0.5f, 0f);
            tailRect.pivot = new Vector2(0.5f, 1f);
            tailRect.sizeDelta = new Vector2(28f, 18f);
            tailRect.anchoredPosition = new Vector2(0f, TailOverlap);
            tailRect.localScale = Vector3.one;
            tailRect.localRotation = Quaternion.identity;

            Image tailImage = tailGo.GetComponent<Image>();
            tailImage.sprite = GetOrCreateTailSprite();
            tailImage.color = Color.white;
            tailImage.raycastTarget = false;
        }

        if (messageText != null && bubbleContainer != null)
        {
            messageText.transform.SetParent(bubbleContainer, false);
            RectTransform textRect = messageText.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.pivot = new Vector2(0.5f, 0.5f);
            textRect.offsetMin = new Vector2(HorizontalPadding, VerticalPadding);
            textRect.offsetMax = new Vector2(-HorizontalPadding, -VerticalPadding);
            textRect.localScale = Vector3.one;
            textRect.localRotation = Quaternion.identity;

            messageText.color = new Color32(28, 28, 32, 255);
            messageText.enableAutoSizing = true;
            messageText.fontSizeMin = 20f;
            messageText.fontSizeMax = 30f;
            messageText.fontSize = 30f;
            messageText.alignment = TextAlignmentOptions.Center;
            messageText.textWrappingMode = TextWrappingModes.Normal;
            messageText.overflowMode = TextOverflowModes.Overflow;
            messageText.raycastTarget = false;
        }
    }

    private void LateUpdate()
    {
        if (targetAnchor == null)
        {
            Destroy(gameObject);
            return;
        }

        if (mainCamera == null)
        {
            mainCamera = Camera.main;
        }

        if (canvasRect != null && Mathf.Abs(canvasRect.rect.width - lastCanvasWidth) > 1f)
        {
            UpdateBubbleSize();
        }

        UpdateScreenPosition();
    }

    private void UpdateBubbleSize()
    {
        if (bubbleContainer == null || messageText == null || canvasRect == null)
            return;

        float availableWidth = canvasRect.rect.width > 100f
            ? Mathf.Min(MaxBubbleWidth, canvasRect.rect.width - (ScreenMarginX * 2f))
            : MaxBubbleWidth;

        availableWidth = Mathf.Max(MinBubbleWidth, availableWidth);
        lastCanvasWidth = canvasRect.rect.width;

        float maxTextWidth = Mathf.Max(120f, availableWidth - (HorizontalPadding * 2f));
        Vector2 preferred = messageText.GetPreferredValues(currentMessage, maxTextWidth, 0f);

        float width = Mathf.Clamp(preferred.x + (HorizontalPadding * 2f), MinBubbleWidth, availableWidth);
        float height = Mathf.Clamp(preferred.y + (VerticalPadding * 2f), MinBubbleHeight, MaxBubbleHeight);
        bubbleContainer.sizeDelta = new Vector2(width, height);
    }

    private void UpdateScreenPosition()
    {
        if (bubbleContainer == null || canvasRect == null || targetAnchor == null || mainCamera == null)
            return;

        Vector3 worldPos = targetAnchor.position + worldOffset;
        Vector3 screenPos = mainCamera.WorldToScreenPoint(worldPos);

        if (screenPos.z <= 0f)
        {
            if (bubbleContainer.gameObject.activeSelf)
                bubbleContainer.gameObject.SetActive(false);
            return;
        }

        if (!bubbleContainer.gameObject.activeSelf)
            bubbleContainer.gameObject.SetActive(true);

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect,
                new Vector2(screenPos.x, screenPos.y),
                null,
                out Vector2 localPoint))
        {
            return;
        }

        Rect cr = canvasRect.rect;
        float halfW = bubbleContainer.sizeDelta.x * 0.5f;
        float h = bubbleContainer.sizeDelta.y;

        float minX = cr.xMin + halfW + ScreenMarginX;
        float maxX = cr.xMax - halfW - ScreenMarginX;
        float minY = cr.yMin + ScreenMarginBottom;
        float maxY = cr.yMax - h - ScreenMarginTop;

        if (minX <= maxX)
            localPoint.x = Mathf.Clamp(localPoint.x, minX, maxX);
        else
            localPoint.x = 0f;

        if (minY <= maxY)
            localPoint.y = Mathf.Clamp(localPoint.y, minY, maxY);
        else
            localPoint.y = cr.yMin + ScreenMarginBottom;

        bubbleContainer.anchoredPosition = localPoint;
    }

    public void Hide()
    {
        Destroy(gameObject);
    }

    private static Sprite GetOrCreateBubbleSprite()
    {
        if (cachedBubbleSprite != null)
            return cachedBubbleSprite;

        const int size = 64;
        const float radius = 18f;
        const float borderThickness = 3.5f;

        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color fill = new Color(1f, 1f, 0.99f, 0.96f);
        Color outline = new Color(0.10f, 0.10f, 0.12f, 1f);
        Color clear = new Color(0f, 0f, 0f, 0f);

        float half = size * 0.5f;
        float innerHalf = half - radius - 1f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = Mathf.Abs((x + 0.5f) - half) - innerHalf;
                float py = Mathf.Abs((y + 0.5f) - half) - innerHalf;
                float dx = Mathf.Max(px, 0f);
                float dy = Mathf.Max(py, 0f);
                float dist = Mathf.Sqrt(dx * dx + dy * dy) + Mathf.Min(Mathf.Max(px, py), 0f) - radius;

                Color c;
                if (dist > 1f)
                {
                    c = clear;
                }
                else if (dist > 0f)
                {
                    c = new Color(outline.r, outline.g, outline.b, 1f - dist);
                }
                else if (dist > -borderThickness)
                {
                    c = outline;
                }
                else if (dist > -(borderThickness + 1f))
                {
                    float t = (-dist - borderThickness);
                    c = Color.Lerp(outline, fill, t);
                }
                else
                {
                    c = fill;
                }

                tex.SetPixel(x, y, c);
            }
        }

        tex.Apply();
        cachedBubbleSprite = Sprite.Create(
            tex,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(22f, 22f, 22f, 22f)
        );
        return cachedBubbleSprite;
    }

    private static Sprite GetOrCreateTailSprite()
    {
        if (cachedTailSprite != null)
            return cachedTailSprite;

        const int w = 32;
        const int h = 20;
        const float borderThickness = 3.5f;

        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color fill = new Color(1f, 1f, 0.99f, 0.96f);
        Color outline = new Color(0.10f, 0.10f, 0.12f, 1f);
        Color clear = new Color(0f, 0f, 0f, 0f);

        float halfW = w * 0.5f;

        // Downward-pointing triangle: base at top (y = h - 1), tip at bottom center (x = halfW, y = 1).
        for (int y = 0; y < h; y++)
        {
            float t = Mathf.Clamp01((y - 1f) / (h - 2f)); // 0 at tip, 1 at top base
            float allowedHalfWidth = t * (halfW - 2f);

            for (int x = 0; x < w; x++)
            {
                float distFromCenter = Mathf.Abs((x + 0.5f) - halfW);
                // Distance outside the sloped edge (perpendicular approximation)
                float edgeDist = (distFromCenter - allowedHalfWidth) * 0.78f;

                Color c;
                if (y < 1 || edgeDist > 1f)
                {
                    c = clear;
                }
                else if (edgeDist > 0f)
                {
                    c = new Color(outline.r, outline.g, outline.b, 1f - edgeDist);
                }
                else if (edgeDist > -borderThickness)
                {
                    c = outline;
                }
                else if (edgeDist > -(borderThickness + 1f))
                {
                    float blend = (-edgeDist - borderThickness);
                    c = Color.Lerp(outline, fill, blend);
                }
                else
                {
                    c = fill;
                }

                tex.SetPixel(x, y, c);
            }
        }

        tex.Apply();
        cachedTailSprite = Sprite.Create(
            tex,
            new Rect(0, 0, w, h),
            new Vector2(0.5f, 1f),
            100f
        );
        return cachedTailSprite;
    }
}
