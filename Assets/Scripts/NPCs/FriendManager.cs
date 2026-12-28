using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Central manager for the minimal friend system.
/// Only tracks total collected count and notifies the UI.
/// </summary>
public class FriendManager : MonoBehaviour
{
    public static FriendManager Instance { get; private set; }

    [Header("Events")]
    public UnityEvent<int> OnFriendCountChanged;

    [Header("State")]
    public int TotalFriendsCollected { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        OnFriendCountChanged ??= new UnityEvent<int>();
        OnFriendCountChanged.Invoke(TotalFriendsCollected);
    }

    /// <summary>
    /// Called once per NPC the first time it is collected.
    /// </summary>
    public void RegisterFriendCollected()
    {
        TotalFriendsCollected++;
        OnFriendCountChanged.Invoke(TotalFriendsCollected);
    }
}

