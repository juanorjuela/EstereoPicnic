using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class EnvironmentalAnimSetup
{
    private const string AtlasMatPath = "Assets/Assets/Materials/Reworked/Texture Atlas.mat";
    private const string DaisyMatPath = "Assets/Assets/Materials/Reworked/TextureAtlas_DaisyBob.mat";
    private const string FlowerBunchMatPath = "Assets/Assets/Materials/Reworked/TextureAtlas_FlowerBunchBob.mat";
    private const string ShroomMatPath = "Assets/Assets/Materials/Reworked/TextureAtlas_ShroomSway.mat";
    private const string PinwheelMatPath = "Assets/Assets/Materials/Reworked/TextureAtlas_PinwheelSpin.mat";

    [MenuItem("Tools/Gameplay/Apply Environmental Animations (v4)")]
    public static void ApplyAll()
    {
        try
        {
            var shader = Shader.Find("Custom/UnlitPropAnim");
            if (shader == null)
                throw new Exception("Shader Custom/UnlitPropAnim not found!");

            var atlasMat = AssetDatabase.LoadAssetAtPath<Material>(AtlasMatPath);
            if (atlasMat == null)
                throw new Exception("Texture Atlas.mat not found!");

            Texture baseTex = atlasMat.HasProperty("_BaseMap") ? atlasMat.GetTexture("_BaseMap") : atlasMat.mainTexture;
            Color baseCol = atlasMat.HasProperty("_BaseColor") ? atlasMat.GetColor("_BaseColor") : Color.white;

            // 1) White Daisies (Flower.prefab & Flower_bunch_01..05.prefab)
            var daisyMat = CreateOrUpdateMaterial(DaisyMatPath, shader, baseTex, baseCol, "_ANIM_BOB", 1f, 2.2f, 0.22f, 0.25f, 0f, 11.4f);
            var bunchMat = CreateOrUpdateMaterial(FlowerBunchMatPath, shader, baseTex, baseCol, "_ANIM_BOB", 1f, 2.6f, 0.055f, 0.30f, 0f, 1f);

            AssignMaterialToPrefab("Assets/Assets/Prefabs/Props/Flower.prefab", daisyMat, null);
            string[] bunches = {
                "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_01.prefab",
                "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_02.prefab",
                "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_03.prefab",
                "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_04.prefab",
                "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_05.prefab",
            };
            foreach (var b in bunches)
                AssignMaterialToPrefab(b, bunchMat, null);

            // 2) Thin-stem Mushrooms (Shrooms_01..05.prefab)
            var shroomMat = CreateOrUpdateMaterial(ShroomMatPath, shader, baseTex, baseCol, "_ANIM_SWAY", 2f, 1.65f, 0.38f, 0.28f, 0f, 9.75f);
            for (int i = 1; i <= 5; i++)
                AssignMaterialToPrefab($"Assets/Assets/Prefabs/Props/Shrooms_0{i}.prefab", shroomMat, null);

            // 3) Pinwheels (Pinwheel_01..05.prefab -> ONLY Pinwheel_Blades.*, Pinwheel_Handle stays static!)
            var pinwheelMat = CreateOrUpdateMaterial(PinwheelMatPath, shader, baseTex, baseCol, "_ANIM_SPIN", 3f, 2.8f, 0f, 0.35f, 0f, 1f);
            for (int i = 1; i <= 5; i++)
                AssignMaterialToPrefab($"Assets/Assets/Prefabs/Props/Pinwheel_0{i}.prefab", pinwheelMat, "Pinwheel_Blades");

            EnsureShaderAlwaysIncluded("Custom/UnlitPropAnim");

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[EnvironmentalAnimSetup] Daisies, thin-stem mushrooms, and pinwheel blades configured successfully.");

            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("[EnvironmentalAnimSetup] Exception: " + ex);
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
        }
    }

    private static Material CreateOrUpdateMaterial(
        string path, Shader shader, Texture baseTex, Color baseCol,
        string keyword, float modeVal, float speed, float amplitude, float speedVar, float baseH, float maxH)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else
        {
            mat.shader = shader;
        }

        mat.SetTexture("_BaseMap", baseTex);
        mat.SetColor("_BaseColor", baseCol);
        mat.SetFloat("_Anim", modeVal);
        mat.SetFloat("_AnimSpeed", speed);
        mat.SetFloat("_AnimAmplitude", amplitude);
        mat.SetFloat("_SpeedVariation", speedVar);
        mat.SetFloat("_BaseHeight", baseH);
        mat.SetFloat("_MaxHeight", maxH);
        mat.enableInstancing = true;

        mat.DisableKeyword("_ANIM_NONE");
        mat.DisableKeyword("_ANIM_BOB");
        mat.DisableKeyword("_ANIM_SWAY");
        mat.DisableKeyword("_ANIM_SPIN");
        mat.EnableKeyword(keyword);

        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static void AssignMaterialToPrefab(string prefabPath, Material mat, string nameContainsFilter)
    {
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        if (root == null)
        {
            Debug.LogWarning("[EnvironmentalAnimSetup] Missing prefab: " + prefabPath);
            return;
        }

        int changed = 0;
        var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        foreach (var mr in renderers)
        {
            if (!string.IsNullOrEmpty(nameContainsFilter) && !mr.gameObject.name.Contains(nameContainsFilter))
                continue;

            var mats = mr.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                mats[i] = mat;
            mr.sharedMaterials = mats;
            changed++;
        }

        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        Debug.Log($"[EnvironmentalAnimSetup] Updated {prefabPath} (renderers={changed}, filter={nameContainsFilter ?? "ALL"})");
    }

    private static void EnsureShaderAlwaysIncluded(string shaderName)
    {
        var shader = Shader.Find(shaderName);
        if (shader == null) return;

        var graphicsSettings = AssetDatabase.LoadAssetAtPath<GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
        if (graphicsSettings == null) return;

        var so = new SerializedObject(graphicsSettings);
        var prop = so.FindProperty("m_AlwaysIncludedShaders");
        if (prop == null) return;

        for (int i = 0; i < prop.arraySize; i++)
        {
            if (prop.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                return;
        }

        int idx = prop.arraySize;
        prop.InsertArrayElementAtIndex(idx);
        prop.GetArrayElementAtIndex(idx).objectReferenceValue = shader;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(graphicsSettings);
    }
}

