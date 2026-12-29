using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class GameplayMechanicsSetup
{
    private const string ScenePath = "Assets/Scenes/TEST_JUAN.unity";
    private const string LocomotionControllerPath = "Assets/Assets/MAIN_CHARACTER_THREE.controller";

    private static readonly string[] MushroomPrefabPaths =
    {
        "Assets/Assets/Prefabs/Props/Mushroom_Large_01.prefab",
        "Assets/Assets/Prefabs/Props/Mushroom_Large_02.prefab",
        "Assets/Assets/Prefabs/Props/Mushroom_Large_03 (1).prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Mushroom_Large_01.prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Mushroom_Large_02.prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Mushroom_Large_03.prefab",
    };

    private static readonly string[] FlowerPrefabPaths =
    {
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower.prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_01.prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_02.prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_03.prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_04.prefab",
        "Assets/Assets/Prefabs/Props/Correct Prefabs/Flower_bunch_05.prefab",
    };

    private static readonly string[] NpcPrefabPaths =
    {
        "Assets/Assets/Prefabs/Characters/NPC_1.prefab",
        "Assets/Assets/Prefabs/Characters/NPC_2.prefab",
        "Assets/Assets/Prefabs/Characters/NPC_3.prefab",
        "Assets/Assets/Prefabs/Characters/NPC_4.prefab",
        "Assets/Assets/Prefabs/Characters/NPC_5.prefab",
    };

    [MenuItem("Tools/Gameplay/Setup Mechanics (Herd + Trampoline + Bloom)")]
    public static void ApplyAll()
    {
        try
        {
            WireMushroomPrefabs();
            VerifyAndOptimizeNpcPrefabs();
            WireScene();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[GameplayMechanicsSetup] Completed successfully.");

            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }
        catch (Exception ex)
        {
            Debug.LogError("[GameplayMechanicsSetup] Exception: " + ex);
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
            throw;
        }
    }

    private static void WireMushroomPrefabs()
    {
        int wired = 0;
        foreach (string path in MushroomPrefabPaths)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            {
                Debug.LogWarning("[GameplayMechanicsSetup] Mushroom prefab not found: " + path);
                continue;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (root.GetComponent<TrampolineMushroom>() == null)
                {
                    root.AddComponent<TrampolineMushroom>();
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
                wired++;
                Debug.Log("[GameplayMechanicsSetup] Wired TrampolineMushroom on: " + path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
        Debug.Log($"[GameplayMechanicsSetup] Total mushroom prefabs wired: {wired}");
    }

    private static void VerifyAndOptimizeNpcPrefabs()
    {
        foreach (string path in NpcPrefabPaths)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                continue;

            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var anims = root.GetComponentsInChildren<Animator>(true);
                bool modified = false;
                foreach (var a in anims)
                {
                    bool isHuman = a.avatar != null && a.avatar.isHuman;
                    Debug.Log($"[GameplayMechanicsSetup] NPC {path} Animator '{a.gameObject.name}': avatar={(a.avatar != null ? a.avatar.name : "null")}, isHuman={isHuman}, controller={(a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : "null")}");
                    if (a.cullingMode != AnimatorCullingMode.CullUpdateTransforms)
                    {
                        a.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                        modified = true;
                    }
                }
                if (modified)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }

    private static void WireScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        // 1) FriendManager host object
        var fm = UnityEngine.Object.FindFirstObjectByType<FriendManager>();
        GameObject host = fm != null ? fm.gameObject : new GameObject("FriendManager");
        if (fm == null)
            host.AddComponent<FriendManager>();

        // 2) FriendHerdManager
        var herd = host.GetComponent<FriendHerdManager>();
        if (herd == null)
            herd = host.AddComponent<FriendHerdManager>();

        var locoCtrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(LocomotionControllerPath);
        if (locoCtrl != null)
        {
            var soHerd = new SerializedObject(herd);
            soHerd.FindProperty("followerLocomotionController").objectReferenceValue = locoCtrl;
            soHerd.ApplyModifiedPropertiesWithoutUndo();
        }

        // 3) FlowerBloomManager
        var bloom = host.GetComponent<FlowerBloomManager>();
        if (bloom == null)
            bloom = host.AddComponent<FlowerBloomManager>();

        var loadedFlowers = new List<GameObject>();
        foreach (string fPath in FlowerPrefabPaths)
        {
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(fPath);
            if (pf != null)
                loadedFlowers.Add(pf);
        }

        var soBloom = new SerializedObject(bloom);
        var arrProp = soBloom.FindProperty("flowerPrefabs");
        arrProp.arraySize = loadedFlowers.Count;
        for (int i = 0; i < loadedFlowers.Count; i++)
        {
            arrProp.GetArrayElementAtIndex(i).objectReferenceValue = loadedFlowers[i];
        }
        soBloom.ApplyModifiedPropertiesWithoutUndo();
        Debug.Log($"[GameplayMechanicsSetup] Assigned {loadedFlowers.Count} flower prefabs to FlowerBloomManager.");

        // 4) PollenVFXPool
        if (host.GetComponent<PollenVFXPool>() == null)
            host.AddComponent<PollenVFXPool>();

        // 5) FriendCounterUI displayFormat -> "Amigos {0}/{1}"
        var counterUi = UnityEngine.Object.FindFirstObjectByType<FriendCounterUI>();
        if (counterUi != null)
        {
            var soUi = new SerializedObject(counterUi);
            soUi.FindProperty("displayFormat").stringValue = "Amigos {0}/{1}";
            soUi.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(counterUi);
            Debug.Log("[GameplayMechanicsSetup] Updated FriendCounterUI displayFormat to 'Amigos {0}/{1}'.");
        }

        // 6) Verify player jumpHeight untouched (10.8)
        var player = UnityEngine.Object.FindFirstObjectByType<PLAYER_CONTROLLER>();
        if (player != null)
        {
            var soPlayer = new SerializedObject(player);
            float jh = soPlayer.FindProperty("jumpHeight").floatValue;
            float gm = soPlayer.FindProperty("gravityMultiplier").floatValue;
            Debug.Log($"[GameplayMechanicsSetup] Verified PLAYER_CONTROLLER: jumpHeight={jh}, gravityMultiplier={gm}");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }
}
