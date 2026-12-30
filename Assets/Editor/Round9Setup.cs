using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class Round9Setup
{
    private const string PuntoPrefabPath = "Assets/Assets/Prefabs/Props/puntoecologico_1.prefab";
    private const string ScenePath = "Assets/Scenes/TEST_JUAN.unity";
    private const string HillColliderChildName = "HillWalkCollider";

    [MenuItem("Tools/Round9/Apply Ecological Bin Smooth Hill Collider")]
    public static void ApplyBins()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PuntoPrefabPath);
        if (root == null)
        {
            Debug.LogError("[Round9Setup] Could not load " + PuntoPrefabPath);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            return;
        }

        // Remove any sharp vertical BoxCollider or accidental TrampolineMushroom on puntoecologico_1
        int removedBoxes = 0;
        var boxes = root.GetComponentsInChildren<BoxCollider>(true);
        for (int i = 0; i < boxes.Length; i++)
        {
            Object.DestroyImmediate(boxes[i]);
            removedBoxes++;
        }

        var tramps = root.GetComponentsInChildren<TrampolineMushroom>(true);
        for (int i = 0; i < tramps.Length; i++)
        {
            Object.DestroyImmediate(tramps[i]);
        }

        // Add or update smooth gently-sloped dome collider (< 29.5 deg max slope, below CharacterController 30 deg slopeLimit)
        // Top of dome = -5.05 + 5.40 = +0.35m (exact top of the 0.70m bin mesh), zero vertical step or bounce.
        Transform hillColTr = root.transform.Find(HillColliderChildName);
        if (hillColTr == null)
        {
            var go = new GameObject(HillColliderChildName);
            go.transform.SetParent(root.transform, false);
            hillColTr = go.transform;
        }
        hillColTr.localPosition = Vector3.zero;
        hillColTr.localRotation = Quaternion.identity;
        hillColTr.localScale = Vector3.one;

        var sphere = hillColTr.GetComponent<SphereCollider>();
        if (sphere == null)
            sphere = hillColTr.gameObject.AddComponent<SphereCollider>();
        sphere.isTrigger = false;
        sphere.radius = 5.4f;
        sphere.center = new Vector3(0f, -5.05f, 0f);
        sphere.sharedMaterial = null;

        PrefabUtility.SaveAsPrefabAsset(root, PuntoPrefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        AssetDatabase.SaveAssets();

        Debug.Log($"[Round9Setup] Updated {PuntoPrefabPath}: removed {removedBoxes} BoxCollider(s), added smooth hill SphereCollider (r=5.4, centerY=-5.05, topY=+0.35, maxSlope<29.5deg).");
    }

    [MenuItem("Tools/Round9/Wire Cinematic Attract Camera in TEST_JUAN")]
    public static void ApplyAttractMode()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var existing = Object.FindFirstObjectByType<CinematicAttractCamera>(FindObjectsInactive.Include);
        GameObject mgrGo;
        if (existing != null)
        {
            mgrGo = existing.gameObject;
            mgrGo.name = "CinematicAttractManager";
        }
        else
        {
            mgrGo = new GameObject("CinematicAttractManager");
            existing = mgrGo.AddComponent<CinematicAttractCamera>();
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[Round9Setup] Wired CinematicAttractManager in " + ScenePath);
    }
}
