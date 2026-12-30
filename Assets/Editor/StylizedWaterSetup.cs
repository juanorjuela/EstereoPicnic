using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Creates the stylized lagoon water mesh, material, and scene hierarchy in TEST_JUAN.unity.
/// Leaves WORLD/Plane and Hills_Collection floor colliders intact at Y=0 so the shallow lagoon is walkable.
/// </summary>
public static class StylizedWaterSetup
{
    private const string ScenePath = "Assets/Scenes/TEST_JUAN.unity";
    private const string ShaderName = "Custom/StylizedWater";
    private const string MaterialPath = "Assets/Assets/Materials/StylizedLagoonWater.mat";
    private const string MeshDir = "Assets/Assets/Meshes";
    private const string MeshPath = "Assets/Assets/Meshes/LagoonWaterGrid.asset";

    [MenuItem("Tools/UMD/Apply Stylized Lagoon Water")]
    public static void Apply()
    {
        Shader waterShader = Shader.Find(ShaderName);
        if (waterShader == null)
        {
            Debug.LogError("[StylizedWaterSetup] Shader not found: " + ShaderName);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            return;
        }

        // 1) Create or update StylizedLagoonWater.mat
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            mat = new Material(waterShader);
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }
        else
        {
            mat.shader = waterShader;
        }

        mat.SetColor("_ShallowColor", new Color(0.18f, 0.88f, 0.82f, 0.84f));
        mat.SetColor("_DeepColor", new Color(0.05f, 0.56f, 0.74f, 0.94f));
        mat.SetColor("_CausticColor", new Color(0.76f, 1.0f, 0.97f, 1.0f));
        mat.SetColor("_FoamColor", new Color(0.99f, 0.98f, 0.96f, 1.0f));
        mat.SetColor("_SkyTintColor", new Color(1.0f, 0.74f, 0.60f, 1.0f));
        mat.SetFloat("_MaxDepth", 0.36f);
        mat.SetFloat("_FoamDepth", 0.14f);
        mat.SetFloat("_FoamNoiseScale", 0.65f);
        mat.SetFloat("_FoamNoiseAmp", 0.045f);
        mat.SetFloat("_ShoreWaveFreq", 24.0f);
        mat.SetFloat("_ShoreWaveSpeed", 2.6f);
        mat.SetFloat("_CausticScale", 0.36f);
        mat.SetFloat("_CausticSpeed", 0.32f);
        mat.SetFloat("_CausticStrength", 0.34f);
        mat.SetFloat("_ToonBands", 4f);
        mat.SetFloat("_WaveAmp", 0.025f);
        mat.SetFloat("_WaveFreq", 0.42f);
        mat.SetFloat("_WaveSpeed", 1.35f);
        mat.SetFloat("_FresnelPower", 4.5f);
        mat.SetFloat("_SkyTintStrength", 0.16f);
        mat.SetFloat("_RippleSpeed", 2.6f);
        mat.SetFloat("_RippleLifetime", 1.85f);
        mat.SetFloat("_RippleRingWidth", 0.24f);
        mat.SetFloat("_RippleIntensity", 1.15f);
        EditorUtility.SetDirty(mat);

        // 2) Create or update 64x64 subdivided 520m x 520m grid mesh asset
        if (!Directory.Exists(MeshDir))
            Directory.CreateDirectory(MeshDir);

        Mesh gridMesh = BuildGridMesh(64, 520f);
        Mesh existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (existingMesh == null)
        {
            AssetDatabase.CreateAsset(gridMesh, MeshPath);
            existingMesh = gridMesh;
        }
        else
        {
            EditorUtility.CopySerialized(gridMesh, existingMesh);
            EditorUtility.SetDirty(existingMesh);
        }

        AssetDatabase.SaveAssets();

        // 3) Wire LagoonWaterSystem + LagoonWaterPlane into TEST_JUAN.unity
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        GameObject systemGO = GameObject.Find("LagoonWaterSystem");
        if (systemGO == null)
            systemGO = new GameObject("LagoonWaterSystem");
        systemGO.transform.position = Vector3.zero;

        WaterRippleManager rippleMgr = systemGO.GetComponent<WaterRippleManager>();
        if (rippleMgr == null)
            rippleMgr = systemGO.AddComponent<WaterRippleManager>();

        Transform splashTf = systemGO.transform.Find("WaterSplashVFXPool");
        GameObject splashGO = splashTf != null ? splashTf.gameObject : new GameObject("WaterSplashVFXPool");
        splashGO.transform.SetParent(systemGO.transform, false);
        if (splashGO.GetComponent<WaterSplashVFXPool>() == null)
            splashGO.AddComponent<WaterSplashVFXPool>();

        Transform planeTf = systemGO.transform.Find("LagoonWaterPlane");
        GameObject planeGO = planeTf != null ? planeTf.gameObject : new GameObject("LagoonWaterPlane");
        planeGO.transform.SetParent(systemGO.transform, false);
        planeGO.transform.position = new Vector3(0f, 0.36f, 0f);
        planeGO.transform.rotation = Quaternion.identity;
        planeGO.transform.localScale = Vector3.one;
        planeGO.layer = 4; // Built-in Water layer (ignored by groundProbeMask)

        // Ensure no collider on the water surface so floor colliders at Y=0 handle walking cleanly
        foreach (var col in planeGO.GetComponents<Collider>())
            Object.DestroyImmediate(col);

        MeshFilter mf = planeGO.GetComponent<MeshFilter>();
        if (mf == null) mf = planeGO.AddComponent<MeshFilter>();
        mf.sharedMesh = existingMesh;

        MeshRenderer mr = planeGO.GetComponent<MeshRenderer>();
        if (mr == null) mr = planeGO.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

        SerializedObject so = new SerializedObject(rippleMgr);
        so.FindProperty("waterLevel").floatValue = 0.36f;
        so.FindProperty("waterPlaneTransform").objectReferenceValue = planeGO.transform;
        so.FindProperty("planeSnapStep").floatValue = 16f;
        so.FindProperty("waterSpeedMultiplier").floatValue = 0.85f;
        so.FindProperty("inWaterMargin").floatValue = 0.03f;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        Debug.Log("[StylizedWaterSetup] Applied StylizedLagoonWater (Y=0.36, 520m 64x64 grid) to TEST_JUAN.unity.");
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    private static Mesh BuildGridMesh(int segments, float size)
    {
        int vertsPerSide = segments + 1;
        int vertCount = vertsPerSide * vertsPerSide;
        Vector3[] verts = new Vector3[vertCount];
        Vector3[] normals = new Vector3[vertCount];
        Vector2[] uvs = new Vector2[vertCount];

        float half = size * 0.5f;
        float step = size / segments;

        int idx = 0;
        for (int z = 0; z < vertsPerSide; z++)
        {
            for (int x = 0; x < vertsPerSide; x++)
            {
                verts[idx] = new Vector3(-half + x * step, 0f, -half + z * step);
                normals[idx] = Vector3.up;
                uvs[idx] = new Vector2((float)x / segments, (float)z / segments);
                idx++;
            }
        }

        int[] tris = new int[segments * segments * 6];
        int t = 0;
        for (int z = 0; z < segments; z++)
        {
            for (int x = 0; x < segments; x++)
            {
                int i0 = z * vertsPerSide + x;
                int i1 = i0 + 1;
                int i2 = i0 + vertsPerSide;
                int i3 = i2 + 1;

                tris[t++] = i0;
                tris[t++] = i2;
                tris[t++] = i1;

                tris[t++] = i1;
                tris[t++] = i2;
                tris[t++] = i3;
            }
        }

        Mesh m = new Mesh { name = "LagoonWaterGrid" };
        m.vertices = verts;
        m.normals = normals;
        m.uv = uvs;
        m.triangles = tris;
        m.RecalculateBounds();
        return m;
    }
}
