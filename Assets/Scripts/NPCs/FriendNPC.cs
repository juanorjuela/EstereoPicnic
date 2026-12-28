using UnityEngine;

/// <summary>
/// Minimal NPC interaction:
/// - Show a random eco tip when player enters trigger.
/// - Increment global friend counter once per NPC.
/// - Hide speech bubble when player exits trigger.
/// </summary>
public class FriendNPC : MonoBehaviour
{
    private const string ProximityChildName = "FriendProximityTrigger";

    [Header("References")]
    [SerializeField] private Transform speechBubbleAnchor;

    [Header("Data")]
    [SerializeField] private EcoTipsDatabase ecoTipsDatabase;

    [Header("Speech Bubble")]
    [SerializeField] private SpeechBubbleController speechBubblePrefab;

    [Header("Detection")]
    [Tooltip("If true, only objects tagged 'Player' can trigger this NPC.")]
    [SerializeField] private bool requirePlayerTag = false;

    private SpeechBubbleController activeBubble;
    private bool hasBeenCounted;

    private void Awake()
    {
        if (speechBubbleAnchor == null)
        {
            speechBubbleAnchor = transform;
        }

        // Unity 3D triggers: at least one colliding object must have a Rigidbody.
        // CharacterController does NOT count. Static trigger + CharacterController player = no callbacks.
        // Also: do not add Rigidbody on same GameObject as CharacterController (bad combo).
        EnsureTriggerPhysicsSetup();
    }

    /// <summary>
    /// Called by <see cref="FriendNPCTriggerRelay"/> on a child, or by Unity on this object if setup allows it.
    /// </summary>
    public void NotifyTriggerEnter(Collider other)
    {
        if (!IsPlayer(other))
            return;

        ShowSpeechBubble();

        if (!hasBeenCounted)
        {
            hasBeenCounted = true;
            if (FriendManager.Instance != null)
            {
                FriendManager.Instance.RegisterFriendCollected();
            }
        }
    }

    /// <summary>
    /// Called by <see cref="FriendNPCTriggerRelay"/> on a child, or by Unity on this object if setup allows it.
    /// </summary>
    public void NotifyTriggerExit(Collider other)
    {
        if (!IsPlayer(other))
            return;

        if (activeBubble != null)
        {
            activeBubble.Hide();
            activeBubble = null;
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        NotifyTriggerEnter(other);
    }

    private void OnTriggerExit(Collider other)
    {
        NotifyTriggerExit(other);
    }

    /// <summary>
    /// Ensures trigger messages are delivered when the player uses CharacterController only.
    /// </summary>
    private void EnsureTriggerPhysicsSetup()
    {
        Collider triggerCol = FindTriggerColliderOnThisObject();
        if (triggerCol == null)
            return;

        bool hasCharacterController = GetComponent<CharacterController>() != null;

        if (hasCharacterController)
        {
            // Move trigger to child with kinematic Rigidbody; disable original trigger on parent.
            if (transform.Find(ProximityChildName) != null)
                return;

            triggerCol.enabled = false;

            GameObject childGo = new GameObject(ProximityChildName);
            childGo.transform.SetParent(transform, false);
            childGo.transform.localPosition = Vector3.zero;
            childGo.transform.localRotation = Quaternion.identity;
            childGo.transform.localScale = Vector3.one;

            CopyColliderToGameObject(triggerCol, childGo);

            var rb = childGo.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;

            childGo.AddComponent<FriendNPCTriggerRelay>();
        }
        else if (GetComponent<Rigidbody>() == null)
        {
            var rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
        }
    }

    private Collider FindTriggerColliderOnThisObject()
    {
        foreach (var c in GetComponents<Collider>())
        {
            if (c != null && c.isTrigger)
                return c;
        }

        return null;
    }

    private static void CopyColliderToGameObject(Collider source, GameObject target)
    {
        switch (source)
        {
            case SphereCollider sphere:
            {
                var d = target.AddComponent<SphereCollider>();
                d.isTrigger = true;
                d.center = sphere.center;
                d.radius = sphere.radius;
                break;
            }
            case CapsuleCollider cap:
            {
                var d = target.AddComponent<CapsuleCollider>();
                d.isTrigger = true;
                d.center = cap.center;
                d.radius = cap.radius;
                d.height = cap.height;
                d.direction = cap.direction;
                break;
            }
            case BoxCollider box:
            {
                var d = target.AddComponent<BoxCollider>();
                d.isTrigger = true;
                d.center = box.center;
                d.size = box.size;
                break;
            }
            default:
                Debug.LogWarning("[FriendNPC] Unsupported trigger collider type: " + source.GetType().Name);
                break;
        }
    }

    private void ShowSpeechBubble()
    {
        if (speechBubblePrefab == null || ecoTipsDatabase == null)
            return;

        // Destroy old bubble if still active.
        if (activeBubble != null)
        {
            activeBubble.Hide();
        }

        string tip = ecoTipsDatabase.GetRandomTip();
        if (string.IsNullOrEmpty(tip))
            tip = "(Add tips to your EcoTipsDatabase asset.)";

        SpeechBubbleController bubbleInstance = Instantiate(
            speechBubblePrefab,
            speechBubbleAnchor.position,
            Quaternion.identity
        );

        bubbleInstance.Initialize(speechBubbleAnchor, tip);
        activeBubble = bubbleInstance;
    }

    private bool IsPlayer(Collider other)
    {
        if (other == null)
            return false;

        if (requirePlayerTag)
            return other.CompareTag("Player");

        // Robust detection for this project:
        // If tag is not configured, still allow trigger by checking PLAYER_CONTROLLER.
        return other.GetComponentInParent<PLAYER_CONTROLLER>() != null || other.CompareTag("Player");
    }
}

