using System.Collections;
using UnityEngine;
using TMPro;

/// <summary>
/// Updates the top-left friend counter HUD based on FriendManager events.
/// </summary>
public class FriendCounterUI : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI counterText;

    [Tooltip("Optional. Use {0} for the number. Example: \"Amigos = {0}\". Leave empty to show only the number.")]
    [SerializeField] private string displayFormat = "Amigos = {0}";

    private bool _subscribed;

    private void OnEnable()
    {
        // Instance may still be null here if FriendManager.Awake has not run yet.
        TrySubscribe();
        if (!_subscribed && FriendManager.Instance == null)
            StartCoroutine(SubscribeWhenManagerReady());
    }

    private void OnDisable()
    {
        Unsubscribe();
    }

    /// <summary>
    /// IEnumerator Start runs as a coroutine: guarantees we run after frame 0 when all Awakes have finished.
    /// </summary>
    private IEnumerator Start()
    {
        yield return null;
        TrySubscribe();
        if (!_subscribed)
            yield return StartCoroutine(SubscribeWhenManagerReady());
    }

    private IEnumerator SubscribeWhenManagerReady()
    {
        int safety = 0;
        while (FriendManager.Instance == null && safety < 300)
        {
            safety++;
            yield return null;
        }

        if (FriendManager.Instance == null)
        {
            Debug.LogWarning("[FriendCounterUI] FriendManager.Instance was never found. Counter will not update.");
            yield break;
        }

        TrySubscribe();
    }

    private void TrySubscribe()
    {
        if (FriendManager.Instance == null || counterText == null)
            return;

        var ev = FriendManager.Instance.OnFriendCountChanged;
        if (ev == null)
            return;

        ev.RemoveListener(HandleFriendCountChanged);
        ev.AddListener(HandleFriendCountChanged);
        _subscribed = true;
        HandleFriendCountChanged(FriendManager.Instance.TotalFriendsCollected);
    }

    private void Unsubscribe()
    {
        if (FriendManager.Instance != null && FriendManager.Instance.OnFriendCountChanged != null)
            FriendManager.Instance.OnFriendCountChanged.RemoveListener(HandleFriendCountChanged);
        _subscribed = false;
    }

    private void HandleFriendCountChanged(int count)
    {
        if (counterText == null)
            return;

        if (string.IsNullOrEmpty(displayFormat) || displayFormat.Contains("{0}") == false)
            counterText.text = count.ToString();
        else
            counterText.text = string.Format(displayFormat, count);
    }
}

