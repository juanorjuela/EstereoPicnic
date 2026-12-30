using UnityEditor;
using UnityEngine;

public static class SetupVfxMaterials
{
    public static void CreateOrUpdate()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            AssetDatabase.CreateFolder("Assets", "Resources");
        if (!AssetDatabase.IsValidFolder("Assets/Resources/VFX"))
            AssetDatabase.CreateFolder("Assets/Resources", "VFX");

        EnsureMaterial("Assets/Resources/VFX/WaterDropletMat.mat", "Custom/SoftRoundParticle", (m) =>
        {
            m.SetColor("_Color", Color.white);
            m.SetFloat("_SoftInner", 0.22f);
        });

        EnsureMaterial("Assets/Resources/VFX/SoftPollenMat.mat", "Custom/SoftRoundParticle", (m) =>
        {
            m.SetColor("_Color", Color.white);
            m.SetFloat("_SoftInner", 0.15f);
        });

        EnsureMaterial("Assets/Resources/VFX/FlowerConfettiMat.mat", "Custom/FlowerConfettiParticle", (m) =>
        {
            m.SetColor("_Color", Color.white);
        });

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[SetupVfxMaterials] Created/updated VFX materials in Assets/Resources/VFX/");
    }

    private static void EnsureMaterial(string path, string shaderName, System.Action<Material> configure)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            Debug.LogError("[SetupVfxMaterials] Shader not found: " + shaderName);
            return;
        }

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            configure?.Invoke(mat);
            AssetDatabase.CreateAsset(mat, path);
        }
        else
        {
            mat.shader = shader;
            configure?.Invoke(mat);
            EditorUtility.SetDirty(mat);
        }
    }
}
