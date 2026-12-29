using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class PolishPassSetup
{
    private const string ScenePath = "Assets/Scenes/TEST_JUAN.unity";
    private const string SkyTexturePath = "Assets/Assets/Textures/CIELO.png";
    private const string SkyMaterialPath = "Assets/Skybox/CylindricalSky_CIELO.mat";
    private const string CloudMaterialPath = "Assets/Assets/Materials/CloudLayer_Instanced.mat";
    private const string BlurProfilePath = "Assets/Settings/BackgroundBlurVolumeProfile.asset";
    private const string FontPath = "Assets/TextMesh Pro/Fonts/EaseFullRounded-Bold SDF.asset";

    private static readonly string[] YellowMushroomPrefabs =
    {
        "Assets/Assets/Prefabs/Props/Mushroom_Large_03 (1).prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Mushroom_Large_03.prefab"
    };

    private static readonly string[] CloudModelPaths =
    {
        "Assets/Assets/Models/Cloud_01.fbx",
        "Assets/Assets/Models/Cloud_02.fbx",
        "Assets/Assets/Models/Cloud_03.fbx",
        "Assets/Assets/Models/Cloud_04.fbx",
        "Assets/Assets/Models/Cloud_05.fbx",
        "Assets/Assets/Models/Cloud_06.fbx"
    };

    [MenuItem("Tools/Gameplay/Apply Polish Pass (v3)")]
    public static void ApplyAll()
    {
        try
        {
            FixYellowGiantMushrooms();
            Material skyMat = SetupCylindricalSkyboxMaterial();
            Material cloudMat = SetupCloudInstancedMaterial();
            Mesh[] cloudMeshes = LoadCloudMeshes();
            VolumeProfile blurProfile = SetupBackgroundBlurProfile();
            UpdateRendererEdgeFade();
            EnsureShaderAlwaysIncluded("Custom/CylindricalSky");
            EnsureShaderAlwaysIncluded("Custom/CartoonCloud3D");
            WireScene(skyMat, cloudMat, cloudMeshes, blurProfile);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[PolishPassSetup] All 7 items configured successfully.");

            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("[PolishPassSetup] Exception: " + ex);
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
            throw;
        }
    }

    private static void FixYellowGiantMushrooms()
    {
        foreach (string path in YellowMushroomPrefabs)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                Debug.LogWarning("[PolishPassSetup] Missing mushroom prefab: " + path);
                continue;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var tramps = root.GetComponentsInChildren<TrampolineMushroom>(true);
                foreach (var t in tramps)
                {
                    UnityEngine.Object.DestroyImmediate(t);
                    Debug.Log("[PolishPassSetup] Removed TrampolineMushroom from: " + path);
                }

                // Remove any leftover trampoline trigger child
                Transform trig = root.transform.Find("TrampolineCapTrigger");
                if (trig != null)
                    UnityEngine.Object.DestroyImmediate(trig.gameObject);

                // Fix any negative BoxCollider sizes (e.g. Mushroom_Large_03 had size.y = -46.6)
                var boxes = root.GetComponentsInChildren<BoxCollider>(true);
                if (boxes.Length > 0)
                {
                    foreach (var box in boxes)
                    {
                        Vector3 s = box.size;
                        box.size = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
                        box.isTrigger = false;
                        box.enabled = true;
                        Debug.Log($"[PolishPassSetup] Fixed BoxCollider on {path}: center={box.center} size={box.size}");
                    }
                }
                else
                {
                    // Base prefab Mushroom_Large_03 (1) had no colliders: add a solid cap BoxCollider
                    var rend = root.GetComponentInChildren<MeshRenderer>();
                    if (rend != null)
                    {
                        var mf = rend.GetComponent<MeshFilter>();
                        Bounds lb = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one * 10f);
                        var capBox = rend.gameObject.AddComponent<BoxCollider>();
                        capBox.isTrigger = false;
                        // In FBX local space (Z-up before -90 X rotation), cap is near max.z
                        capBox.center = new Vector3(lb.center.x, lb.center.y, lb.max.z - lb.size.z * 0.08f);
                        capBox.size = new Vector3(lb.size.x * 0.92f, lb.size.y * 0.92f, Mathf.Max(1.5f, lb.size.z * 0.10f));
                        Debug.Log($"[PolishPassSetup] Added solid cap BoxCollider to {path}: center={capBox.center} size={capBox.size}");
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }

    private static Material SetupCylindricalSkyboxMaterial()
    {
        // Configure CIELO.png wrap mode: Repeat horizontally, Clamp vertically
        var importer = AssetImporter.GetAtPath(SkyTexturePath) as TextureImporter;
        if (importer != null)
        {
            bool changed = false;
            if (importer.wrapModeU != TextureWrapMode.Repeat) { importer.wrapModeU = TextureWrapMode.Repeat; changed = true; }
            if (importer.wrapModeV != TextureWrapMode.Clamp) { importer.wrapModeV = TextureWrapMode.Clamp; changed = true; }
            if (importer.maxTextureSize > 2048) { importer.maxTextureSize = 2048; changed = true; }
            if (changed) importer.SaveAndReimport();
        }

        Shader shader = Shader.Find("Custom/CylindricalSky");
        if (shader == null)
            throw new Exception("Shader Custom/CylindricalSky not found!");

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(SkyMaterialPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, SkyMaterialPath);
        }
        else
        {
            mat.shader = shader;
        }

        Texture2D skyTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SkyTexturePath);
        if (skyTex != null)
            mat.SetTexture("_MainTex", skyTex);

        mat.SetColor("_ZenithColor", new Color(0.52f, 0.28f, 0.58f, 1f));
        mat.SetColor("_HorizonColor", new Color(0.96f, 0.66f, 0.36f, 1f));
        mat.SetColor("_NadirColor", new Color(0.85f, 0.54f, 0.34f, 1f));
        mat.SetFloat("_TexOpacity", 1.0f);
        mat.SetFloat("_TexExposure", 1.05f);
        mat.SetFloat("_TexVMin", -0.05f);
        mat.SetFloat("_TexVMax", 0.58f);
        mat.SetFloat("_ZenithBlendStart", 0.45f);
        mat.SetFloat("_ZenithBlendEnd", 0.88f);
        mat.SetFloat("_NadirBlendStart", -0.02f);
        mat.SetFloat("_NadirBlendEnd", -0.30f);
        mat.SetFloat("_RotationSpeed", 0.0015f);
        mat.SetColor("_SunColor", new Color(1.0f, 0.95f, 0.80f, 1f));
        mat.SetFloat("_SunIntensity", 0.32f);
        mat.SetFloat("_SunFocus", 14.0f);

        EditorUtility.SetDirty(mat);
        Debug.Log("[PolishPassSetup] Skybox material ready: " + SkyMaterialPath);
        return mat;
    }

    private static Material SetupCloudInstancedMaterial()
    {
        Shader shader = Shader.Find("Custom/CartoonCloud3D");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(CloudMaterialPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, CloudMaterialPath);
        }
        else
        {
            mat.shader = shader;
        }

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", new Color(0.98f, 0.985f, 1.0f, 1f));
        if (mat.HasProperty("_SpecColor"))
            mat.SetColor("_SpecColor", new Color(0.15f, 0.15f, 0.18f, 1f));
        if (mat.HasProperty("_Smoothness"))
            mat.SetFloat("_Smoothness", 0.05f);

        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        Debug.Log("[PolishPassSetup] Cloud instanced material ready: " + CloudMaterialPath);
        return mat;
    }

    private static Mesh[] LoadCloudMeshes()
    {
        var list = new List<Mesh>();
        foreach (string path in CloudModelPaths)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(path);
            foreach (var a in assets)
            {
                if (a is Mesh m)
                {
                    list.Add(m);
                    break;
                }
            }
        }
        Debug.Log("[PolishPassSetup] Loaded cloud meshes: " + list.Count);
        return list.ToArray();
    }

    private static VolumeProfile SetupBackgroundBlurProfile()
    {
        VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(BlurProfilePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, BlurProfilePath);
        }

        if (!profile.TryGet(out DepthOfField dof))
        {
            dof = profile.Add<DepthOfField>(true);
        }

        dof.active = true;
        dof.mode.overrideState = true;
        dof.mode.value = DepthOfFieldMode.Gaussian;
        dof.gaussianStart.overrideState = true;
        dof.gaussianStart.value = 55f;
        dof.gaussianEnd.overrideState = true;
        dof.gaussianEnd.value = 160f;
        dof.gaussianMaxRadius.overrideState = true;
        dof.gaussianMaxRadius.value = 0.65f;
        dof.highQualitySampling.overrideState = true;
        dof.highQualitySampling.value = false;

        EditorUtility.SetDirty(profile);
        Debug.Log("[PolishPassSetup] BackgroundBlurVolumeProfile ready: " + BlurProfilePath);
        return profile;
    }

    private static void UpdateRendererEdgeFade()
    {
        string[] rendererPaths = { "Assets/Settings/Mobile_Renderer.asset", "Assets/Settings/PC_Renderer.asset" };
        foreach (string rp in rendererPaths)
        {
            var rendererData = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rp);
            if (rendererData == null) continue;

            foreach (var f in rendererData.rendererFeatures)
            {
                if (f is EdgeDetectionFeature ed)
                {
                    ed.settings.fadeStart = 18f;
                    ed.settings.fadeEnd = 85f;
                    ed.settings.minDistanceIntensity = 0.08f;
                    ed.settings.enableBackgroundBlur = true;
                    ed.settings.blurStart = 50f;
                    ed.settings.blurEnd = 150f;
                    ed.settings.blurRadius = 1.8f;
                    ed.settings.blurStrength = 0.65f;
                    EditorUtility.SetDirty(ed);
                    EditorUtility.SetDirty(rendererData);
                    Debug.Log($"[PolishPassSetup] Updated EdgeDetectionFeature on {rp}: fadeStart=18, fadeEnd=85, min=0.08");
                }
            }
        }
    }

    private static void EnsureShaderAlwaysIncluded(string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null) return;

        var graphicsSettings = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
        if (graphicsSettings == null) return;

        var so = new SerializedObject(graphicsSettings);
        var arr = so.FindProperty("m_AlwaysIncludedShaders");
        if (arr == null || !arr.isArray) return;

        for (int i = 0; i < arr.arraySize; i++)
        {
            if (arr.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                return;
        }

        int idx = arr.arraySize;
        arr.InsertArrayElementAtIndex(idx);
        arr.GetArrayElementAtIndex(idx).objectReferenceValue = shader;
        so.ApplyModifiedPropertiesWithoutUndo();
        Debug.Log("[PolishPassSetup] Added shader to AlwaysIncludedShaders: " + shaderName);
    }

    private static void WireScene(Material skyMat, Material cloudMat, Mesh[] cloudMeshes, VolumeProfile blurProfile)
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        // 1. Skybox
        RenderSettings.skybox = skyMat;
        var oldSky = GameObject.Find("CustomSkybox");
        if (oldSky != null)
            oldSky.SetActive(false);

        // 2. CloudLayerManager
        var cloudMgr = UnityEngine.Object.FindFirstObjectByType<CloudLayerManager>();
        if (cloudMgr == null)
        {
            var go = new GameObject("CloudLayerManager");
            cloudMgr = go.AddComponent<CloudLayerManager>();
        }
        var cloudSo = new SerializedObject(cloudMgr);
        var meshesProp = cloudSo.FindProperty("cloudMeshes");
        meshesProp.arraySize = cloudMeshes.Length;
        for (int i = 0; i < cloudMeshes.Length; i++)
            meshesProp.GetArrayElementAtIndex(i).objectReferenceValue = cloudMeshes[i];
        cloudSo.FindProperty("cloudMaterial").objectReferenceValue = cloudMat;
        cloudSo.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(cloudMgr);

        // 3. EcoTipsJournalUI
        var journal = UnityEngine.Object.FindFirstObjectByType<EcoTipsJournalUI>();
        if (journal == null)
        {
            var go = new GameObject("EcoTipsJournalUI");
            journal = go.AddComponent<EcoTipsJournalUI>();
        }
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font != null)
        {
            var jSo = new SerializedObject(journal);
            jSo.FindProperty("fontAsset").objectReferenceValue = font;
            jSo.ApplyModifiedPropertiesWithoutUndo();
        }
        EditorUtility.SetDirty(journal);

        // 4. Background Blur Global Volume + Controller
        var blurCtrl = UnityEngine.Object.FindFirstObjectByType<BackgroundBlurController>();
        GameObject volGo = blurCtrl != null ? blurCtrl.gameObject : GameObject.Find("BackgroundBlurVolume");
        if (volGo == null)
            volGo = new GameObject("BackgroundBlurVolume");

        var vol = volGo.GetComponent<Volume>();
        if (vol == null)
            vol = volGo.AddComponent<Volume>();
        vol.isGlobal = true;
        vol.priority = 1f;
        vol.weight = 1f;
        vol.sharedProfile = blurProfile;

        if (blurCtrl == null)
            blurCtrl = volGo.AddComponent<BackgroundBlurController>();
        var bSo = new SerializedObject(blurCtrl);
        bSo.FindProperty("globalVolume").objectReferenceValue = vol;
        bSo.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(volGo);

        // 5. Enable Post Processing on Main Camera
        var cam = Camera.main;
        if (cam == null)
            cam = UnityEngine.Object.FindFirstObjectByType<Camera>();
        if (cam != null)
        {
            var camData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (camData == null)
                camData = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;
            EditorUtility.SetDirty(camData);
            Debug.Log("[PolishPassSetup] Enabled renderPostProcessing on camera: " + cam.name);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[PolishPassSetup] Saved scene: " + ScenePath);
    }
}
