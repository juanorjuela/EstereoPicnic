using System.Collections;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Central manager for the friend system.
/// Tracks collected friends and total friends in the scene, notifying the UI.
/// </summary>
public class FriendManager : MonoBehaviour
{
    public static FriendManager Instance { get; private set; }

    [Header("Events")]
    public UnityEvent<int> OnFriendCountChanged;

    [Header("State")]
    [SerializeField] private int fallbackTotalFriends = 12;

    public int TotalFriendsCollected { get; private set; }
    public int TotalFriendsInScene { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        TotalFriendsInScene = Mathf.Max(1, fallbackTotalFriends);
    }

    private IEnumerator Start()
    {
        OnFriendCountChanged ??= new UnityEvent<int>();
        // Wait one frame so WorldTiler finishes spawning initial tiles before counting scene NPCs.
        yield return null;
        RefreshSceneFriendTotal();
        OnFriendCountChanged.Invoke(TotalFriendsCollected);
    }

    public void RefreshSceneFriendTotal()
    {
        var npcs = FindObjectsByType<FriendNPC>(FindObjectsSortMode.None);
        int detected = npcs != null ? npcs.Length : 0;
        if (detected > 0)
        {
            TotalFriendsInScene = Mathf.Max(detected, TotalFriendsCollected);
        }
        else
        {
            TotalFriendsInScene = Mathf.Max(fallbackTotalFriends, TotalFriendsCollected);
        }
    }

    /// <summary>
    /// Called once per NPC the first time it is collected.
    /// </summary>
    public void RegisterFriendCollected()
    {
        TotalFriendsCollected++;
        if (TotalFriendsCollected > TotalFriendsInScene)
            TotalFriendsInScene = TotalFriendsCollected;

        OnFriendCountChanged?.Invoke(TotalFriendsCollected);
    }
}
