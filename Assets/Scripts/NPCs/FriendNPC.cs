using UnityEngine;

/// <summary>
/// NPC interaction:
/// - Show a random eco tip when player enters trigger.
/// - Increment global friend counter once per NPC and join the player's herd ("rebaño").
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

    [Header("Herd")]
    [Tooltip("Automatically hide the speech bubble after this many seconds once the friend joins the herd.")]
    [SerializeField] private float joinedBubbleDuration = 3.5f;

    private SpeechBubbleController activeBubble;
    private bool hasBeenCounted;
    private bool hasShownBubble;
    private float bubbleAutoHideTimer = -1f;

    public bool HasBeenCollected => hasBeenCounted;

    private void Awake()
    {
        if (speechBubbleAnchor == null)
        {
            speechBubbleAnchor = transform;
        }

        EnsureTriggerPhysicsSetup();

        // Enable Animator culling on NPCs for mobile WebGL performance
        var anim = GetComponentInChildren<Animator>();
        if (anim != null)
        {
            anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        }
    }

    private void Update()
    {
        if (bubbleAutoHideTimer > 0f)
        {
            bubbleAutoHideTimer -= Time.deltaTime;
            if (bubbleAutoHideTimer <= 0f && activeBubble != null)
            {
                activeBubble.Hide();
                activeBubble = null;
            }
        }
    }

    public void NotifyTriggerEnter(Collider other)
    {
        if (!IsPlayer(other))
            return;

        if (!hasBeenCounted)
        {
            hasBeenCounted = true;
            ShowSpeechBubble();
            bubbleAutoHideTimer = joinedBubbleDuration;

            if (FriendManager.Instance != null)
            {
                FriendManager.Instance.RegisterFriendCollected();
            }

            FriendHerdManager.GetOrCreate().AddFriendToHerd(this);
        }

    }

    public void NotifyTriggerExit(Collider other)
    {
        if (!IsPlayer(other))
            return;

        // If still waiting to join or player walks away, hide bubble
        if (!hasBeenCounted && activeBubble != null)
        {
            activeBubble.Hide();
            activeBubble = null;
            bubbleAutoHideTimer = -1f;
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

    private void EnsureTriggerPhysicsSetup()
    {
        Collider triggerCol = FindTriggerColliderOnThisObject();
        if (triggerCol == null)
            return;

        bool hasCharacterController = GetComponent<CharacterController>() != null;

        if (hasCharacterController)
        {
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
        Collider[] cols = GetComponents<Collider>();
        for (int i = 0; i < cols.Length; i++)
        {
            if (cols[i] is CharacterController)
                continue;

            if (cols[i].isTrigger)
                return cols[i];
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
        if (hasShownBubble)
            return;

        hasShownBubble = true;

        string tip = ecoTipsDatabase != null
            ? ecoTipsDatabase.GetNextUncollectedTip(EcoTipsJournalUI.HasTip)
            : string.Empty;

        if (!string.IsNullOrEmpty(tip))
        {
            EcoTipsJournalUI.RegisterTip(tip);
        }

        if (speechBubblePrefab == null || ecoTipsDatabase == null)
            return;

        if (activeBubble != null)
        {
            activeBubble.Hide();
        }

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

        return other.GetComponentInParent<PLAYER_CONTROLLER>() != null || other.CompareTag("Player");
    }
}
