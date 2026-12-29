using System;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem.OnScreen;
using UnityEngine.UI;

public static class WebGLSetupScript
{
    private const string ScenePath = "Assets/Scenes/TEST_JUAN.unity";
    private const string EdgeShaderPath = "Assets/Shaders/EdgeDetection.shader";
    private const string FontPath = "Assets/TextMesh Pro/Fonts/EaseFullRounded-Bold SDF.asset";
    private const string TouchCanvasName = "TouchControlsCanvas";

    [MenuItem("Tools/WebGL/Setup P0 Responsive")]
    public static void SetupAll()
    {
        try
        {
            ApplyPlayerAndGraphicsSettings();
            SetupScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[WebGLSetupScript] SetupAll completed successfully.");
        }
        catch (Exception ex)
        {
            Debug.LogError("[WebGLSetupScript] SetupAll failed: " + ex);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            throw;
        }
    }

    public static void ApplyPlayerAndGraphicsSettings()
    {
        PlayerSettings.WebGL.template = "PROJECT:UnMundoDistinto";
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
        PlayerSettings.WebGL.decompressionFallback = false;
        PlayerSettings.WebGL.initialMemorySize = 64;
        PlayerSettings.WebGL.maximumMemorySize = 1024;
        PlayerSettings.WebGL.memoryGrowthMode = WebGLMemoryGrowthMode.Geometric;
        PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
        PlayerSettings.WebGL.dataCaching = true;
#if UNITY_WEBGL
        UnityEditor.WebGL.UserBuildSettings.codeOptimization = UnityEditor.WebGL.WasmCodeOptimization.RuntimeSpeed;
#endif
        var graphicsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
        if (graphicsAssets != null && graphicsAssets.Length > 0)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(EdgeShaderPath) ?? Shader.Find("Hidden/EdgeDetection");
            if (shader != null)
            {
                var so = new SerializedObject(graphicsAssets[0]);
                var prop = so.FindProperty("m_AlwaysIncludedShaders");
                bool exists = false;
                for (int i = 0; i < prop.arraySize; i++)
                    if (prop.GetArrayElementAtIndex(i).objectReferenceValue == shader) { exists = true; break; }
                if (!exists)
                {
                    int idx = prop.arraySize;
                    prop.InsertArrayElementAtIndex(idx);
                    prop.GetArrayElementAtIndex(idx).objectReferenceValue = shader;
                    so.ApplyModifiedProperties();
                    Debug.Log("[WebGLSetupScript] Added Hidden/EdgeDetection to Always Included Shaders.");
                }
            }
        }
    }

    private static void SetupScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var friendUI = UnityEngine.Object.FindAnyObjectByType<FriendCounterUI>(FindObjectsInactive.Include);
        Canvas mainCanvas = friendUI != null ? friendUI.GetComponentInParent<Canvas>(true) : null;
        if (mainCanvas == null)
        {
            foreach (var c in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include))
                if (c.renderMode == RenderMode.ScreenSpaceOverlay && c.gameObject.name != TouchCanvasName) { mainCanvas = c; break; }
        }
        if (mainCanvas != null)
        {
            var scaler = mainCanvas.GetComponent<CanvasScaler>() ?? mainCanvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            EditorUtility.SetDirty(scaler);

            Transform safeTf = mainCanvas.transform.Find("SafeArea");
            RectTransform safeRt;
            if (safeTf == null)
            {
                var safeGo = new GameObject("SafeArea", typeof(RectTransform), typeof(SafeAreaFitter));
                safeRt = safeGo.GetComponent<RectTransform>();
                safeRt.SetParent(mainCanvas.transform, false);
            }
            else
            {
                safeRt = safeTf.GetComponent<RectTransform>();
                if (safeTf.GetComponent<SafeAreaFitter>() == null) safeTf.gameObject.AddComponent<SafeAreaFitter>();
            }
            StretchFull(safeRt);

            if (friendUI != null)
            {
                Transform counterRoot = friendUI.transform;
                if (counterRoot == mainCanvas.transform)
                {
                    var soUi = new SerializedObject(friendUI);
                    var textObj = soUi.FindProperty("counterText")?.objectReferenceValue as Component;
                    if (textObj != null) counterRoot = textObj.transform;
                    else
                    {
                        var childTmp = mainCanvas.GetComponentInChildren<TextMeshProUGUI>(true);
                        if (childTmp != null) counterRoot = childTmp.transform;
                    }
                }
                while (counterRoot.parent != null && counterRoot.parent != mainCanvas.transform && counterRoot.parent != safeRt)
                    counterRoot = counterRoot.parent;
                if (counterRoot != safeRt && counterRoot != mainCanvas.transform)
                {
                    counterRoot.SetParent(safeRt, false);
                    var rt = counterRoot.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
                        rt.anchoredPosition = new Vector2(-40f, -32f);
                        rt.sizeDelta = new Vector2(460f, 100f);
                        EditorUtility.SetDirty(rt);
                    }
                    var tmp = counterRoot.GetComponentInChildren<TextMeshProUGUI>(true);
                    if (tmp != null)
                    {
                        var tmpRt = tmp.GetComponent<RectTransform>();
                        if (tmpRt != null && tmpRt != rt) { StretchFull(tmpRt); EditorUtility.SetDirty(tmpRt); }
                        tmp.alignment = TextAlignmentOptions.MidlineRight;
                        tmp.enableAutoSizing = true;
                        tmp.fontSizeMin = 28f;
                        tmp.fontSizeMax = 64f;
                        EditorUtility.SetDirty(tmp);
                    }
                    Debug.Log("[WebGLSetupScript] Anchored counter '" + counterRoot.name + "' top-right under SafeArea.");
                }
            }
        }
        SetupTouchCanvas(scene);
    }

    private static void SetupTouchCanvas(UnityEngine.SceneManagement.Scene scene)
    {
        var existingTouch = GameObject.Find(TouchCanvasName);
        if (existingTouch != null) UnityEngine.Object.DestroyImmediate(existingTouch);

        var touchGo = new GameObject(TouchCanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(TouchControlsVisibility));
        var touchCanvas = touchGo.GetComponent<Canvas>();
        touchCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        touchCanvas.sortingOrder = 10;

        var touchScaler = touchGo.GetComponent<CanvasScaler>();
        touchScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        touchScaler.referenceResolution = new Vector2(1920f, 1080f);
        touchScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        touchScaler.matchWidthOrHeight = 0.5f;

        var rootGo = new GameObject("TouchControlsRoot", typeof(RectTransform), typeof(SafeAreaFitter));
        var rootRt = rootGo.GetComponent<RectTransform>();
        rootRt.SetParent(touchGo.transform, false);
        StretchFull(rootRt);

        var vis = touchGo.GetComponent<TouchControlsVisibility>();
        vis.SetControlsRoot(rootGo);
        EditorUtility.SetDirty(vis);

        Sprite knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath) ?? TMP_Settings.defaultFontAsset;

        var joyBase = new GameObject("JoystickBase", typeof(RectTransform), typeof(Image));
        var joyBaseRt = joyBase.GetComponent<RectTransform>();
        joyBaseRt.SetParent(rootRt, false);
        joyBaseRt.anchorMin = joyBaseRt.anchorMax = joyBaseRt.pivot = Vector2.zero;
        joyBaseRt.anchoredPosition = new Vector2(72f, 72f);
        joyBaseRt.sizeDelta = new Vector2(220f, 220f);
        var jbImg = joyBase.GetComponent<Image>();
        jbImg.sprite = knob;
        jbImg.color = new Color(0.08f, 0.12f, 0.18f, 0.42f);
        jbImg.raycastTarget = false;

        var joyHandle = new GameObject("JoystickHandle", typeof(RectTransform), typeof(Image), typeof(OnScreenStick));
        var jhRt = joyHandle.GetComponent<RectTransform>();
        jhRt.SetParent(joyBaseRt, false);
        jhRt.anchorMin = jhRt.anchorMax = jhRt.pivot = new Vector2(0.5f, 0.5f);
        jhRt.anchoredPosition = Vector2.zero;
        jhRt.sizeDelta = new Vector2(118f, 118f);
        var jhImg = joyHandle.GetComponent<Image>();
        jhImg.sprite = knob;
        jhImg.color = new Color(1f, 1f, 1f, 0.78f);
        var stick = joyHandle.GetComponent<OnScreenStick>();
        stick.controlPath = "<Gamepad>/leftStick";
        stick.movementRange = 75f;

        CreateButton(rootRt, "JumpButton", "SALTAR", "<Gamepad>/buttonSouth", new Vector2(-72f, 72f), new Vector2(156f, 156f), new Color(0.31f, 0.82f, 0.65f, 0.75f), knob, font);
        CreateButton(rootRt, "SprintButton", "CORRER", "<Gamepad>/leftStickPress", new Vector2(-72f, 256f), new Vector2(132f, 132f), new Color(1f, 0.82f, 0.40f, 0.72f), knob, font);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[WebGLSetupScript] Saved scene: " + scene.path);
    }

    private static void CreateButton(RectTransform parent, string name, string label, string path, Vector2 pos, Vector2 size, Color col, Sprite spr, TMP_FontAsset font)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(OnScreenButton));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.sprite = spr;
        img.color = col;
        go.GetComponent<OnScreenButton>().controlPath = path;

        var tGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        var tRt = tGo.GetComponent<RectTransform>();
        tRt.SetParent(rt, false);
        StretchFull(tRt);
        var tmp = tGo.GetComponent<TextMeshProUGUI>();
        tmp.text = label;
        tmp.font = font;
        tmp.color = new Color(0.05f, 0.08f, 0.12f, 0.95f);
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 18f;
        tmp.fontSizeMax = 30f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.raycastTarget = false;
    }

    private static void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
