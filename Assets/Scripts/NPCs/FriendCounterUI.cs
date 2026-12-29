using System.Collections;
using UnityEngine;
using TMPro;

/// <summary>
/// Updates the friend counter HUD ("Amigos N/TOTAL") based on FriendManager events,
/// with a scale pop animation (1.4 -> 1.0 over 0.3s) when a friend joins.
/// </summary>
public class FriendCounterUI : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI counterText;

    [Tooltip("Use {0} for collected count and optional {1} for total friends in scene.")]
    [SerializeField] private string displayFormat = "Amigos {0}/{1}";

    [Header("Pop Animation")]
    [SerializeField] private float popScale = 1.4f;
    [SerializeField] private float popDuration = 0.3f;

    private bool _subscribed;
    private int _lastDisplayedCount = -1;
    private Vector3 _baseScale = Vector3.one;
    private Coroutine _popCoroutine;

    private void Awake()
    {
        if (counterText != null)
            _baseScale = counterText.rectTransform.localScale;
        else
            _baseScale = transform.localScale;
    }

    private void OnEnable()
    {
        TrySubscribe();
        if (!_subscribed && FriendManager.Instance == null)
            StartCoroutine(SubscribeWhenManagerReady());
    }

    private void OnDisable()
    {
        Unsubscribe();
    }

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

        int total = FriendManager.Instance != null ? FriendManager.Instance.TotalFriendsInScene : count;

        if (string.IsNullOrEmpty(displayFormat) || !displayFormat.Contains("{0}"))
            counterText.text = count.ToString();
        else if (displayFormat.Contains("{1}"))
            counterText.text = string.Format(displayFormat, count, total);
        else
            counterText.text = string.Format(displayFormat, count);

        if (_lastDisplayedCount >= 0 && count > _lastDisplayedCount)
        {
            TriggerPop();
        }
        _lastDisplayedCount = count;
    }

    private void TriggerPop()
    {
        if (!isActiveAndEnabled)
            return;

        if (_popCoroutine != null)
            StopCoroutine(_popCoroutine);

        _popCoroutine = StartCoroutine(PopRoutine());
    }

    private IEnumerator PopRoutine()
    {
        Transform target = counterText != null ? counterText.rectTransform : transform;
        float elapsed = 0f;
        float dur = Mathf.Max(0.05f, popDuration);
        while (elapsed < dur)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / dur);
            // Smooth ease-out from popScale to 1.0
            float eased = 1f - (1f - t) * (1f - t);
            float s = Mathf.Lerp(popScale, 1f, eased);
            target.localScale = _baseScale * s;
            yield return null;
        }
        target.localScale = _baseScale;
        _popCoroutine = null;
    }
}
