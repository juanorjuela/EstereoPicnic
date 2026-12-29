using UnityEngine;

/// <summary>
/// Turns any large mushroom prefab into a bouncy trampoline:
/// - Auto-builds a cap trigger collider + kinematic Rigidbody on Awake.
/// - Idle breathing scale (1.0 -> 1.03 every 2s).
/// - Squash & stretch on bounce (Y0.7/XZ1.2 for 0.08s -> Y1.15 -> spring back over 0.35s).
/// - Bounces both the player (with timed-jump & combo) and herd followers.
/// - Emits pooled pollen particles tinted to the mushroom's cap color.
/// </summary>
public class TrampolineMushroom : MonoBehaviour
{
    private const string TriggerChildName = "TrampolineCapTrigger";

    [Header("Bounce Physics")]
    [SerializeField] private float baseBounceMultiplier = 2.75f;
    [SerializeField] private float timedJumpMultiplier = 3.5f;
    [SerializeField] private float timedJumpWindow = 0.14f;
    [SerializeField] private float comboBonusPerBounce = 0.15f;
    [SerializeField] private int maxCombo = 3;
    [SerializeField] private float airControl = 0.75f;
    [SerializeField] private float apexGravityScale = 0.5f;
    [SerializeField] private float apexWindow = 0.20f;
    [SerializeField] private float fallGravityScale = 1.3f;
    [SerializeField] private float animFreezeDuration = 0.05f;

    [Header("Idle Breathing")]
    [SerializeField] private float breathAmplitude = 0.03f;
    [SerializeField] private float breathPeriod = 2.0f;

    [Header("Squash & Stretch")]
    [SerializeField] private float squashDuration = 0.08f;
    [SerializeField] private float springReturnDuration = 0.35f;

    [Header("VFX")]
    [SerializeField] private Color fallbackPollenColor = new Color(1f, 0.72f, 0.25f, 1f);

    private Vector3 _baseScale;
    private float _phaseOffset;
    private Color _capColor;
    private Vector3 _capTopLocalOffset = new Vector3(0f, 1.5f, 0f);

    private bool _animatingBounce;
    private float _bounceAnimTime;

    private void Awake()
    {
        _baseScale = transform.localScale;
        _phaseOffset = Random.Range(0f, Mathf.PI * 2f);
        _capColor = DetectCapColor();
        EnsureCapTrigger();
    }

    private Color DetectCapColor()
    {
        var rend = GetComponentInChildren<Renderer>();
        if (rend != null && rend.sharedMaterial != null)
        {
            if (rend.sharedMaterial.HasProperty("_BaseColor"))
                return rend.sharedMaterial.GetColor("_BaseColor");
            if (rend.sharedMaterial.HasProperty("_Color"))
                return rend.sharedMaterial.color;
        }
        return fallbackPollenColor;
    }

    private void EnsureCapTrigger()
    {
        if (transform.Find(TriggerChildName) != null)
            return;

        // Calculate combined world bounds of renderers to place trigger accurately on the mushroom cap
        var renderers = GetComponentsInChildren<Renderer>();
        Bounds bounds = new Bounds(transform.position + Vector3.up, Vector3.one * 2f);
        bool hasBounds = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (!hasBounds)
            {
                bounds = renderers[i].bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderers[i].bounds);
            }
        }

        Vector3 capWorldCenter = new Vector3(bounds.center.x, bounds.max.y - bounds.size.y * 0.18f, bounds.center.z);
        _capTopLocalOffset = transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z));

        var triggerGo = new GameObject(TriggerChildName);
        triggerGo.transform.SetParent(transform, false);
        triggerGo.transform.position = capWorldCenter;
        triggerGo.transform.rotation = transform.rotation;

        // Size trigger in local space to match the mushroom cap footprint
        Vector3 lossy = transform.lossyScale;
        float invX = Mathf.Abs(lossy.x) > 0.001f ? 1f / Mathf.Abs(lossy.x) : 1f;
        float invY = Mathf.Abs(lossy.y) > 0.001f ? 1f / Mathf.Abs(lossy.y) : 1f;
        float invZ = Mathf.Abs(lossy.z) > 0.001f ? 1f / Mathf.Abs(lossy.z) : 1f;

        var box = triggerGo.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(
            Mathf.Max(0.8f, bounds.size.x * 0.92f * invX),
            Mathf.Max(0.5f, bounds.size.y * 0.42f * invY),
            Mathf.Max(0.8f, bounds.size.z * 0.92f * invZ)
        );

        var rb = triggerGo.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;

        var relay = triggerGo.AddComponent<TrampolineTriggerRelay>();
        relay.Init(this);
    }

    internal void HandleTriggerEnter(Collider other)
    {
        if (other == null)
            return;

        var player = other.GetComponentInParent<PLAYER_CONTROLLER>();
        if (player != null)
        {
            // Bounce if descending, grounded, or stepping onto cap (avoid re-triggering while shooting up)
            if (player.VerticalVelocity <= 4.5f)
            {
                bool bounced = player.TryTrampolineBounce(
                    baseBounceMultiplier,
                    timedJumpMultiplier,
                    timedJumpWindow,
                    comboBonusPerBounce,
                    maxCombo,
                    airControl,
                    apexGravityScale,
                    apexWindow,
                    fallGravityScale,
                    animFreezeDuration
                );

                if (bounced)
                {
                    TriggerMushroomFeedback();
                }
            }
            return;
        }

        var follower = other.GetComponentInParent<FriendHerdFollower>();
        if (follower != null)
        {
            follower.TriggerTrampolineBounce(baseBounceMultiplier);
            TriggerMushroomFeedback();
        }
    }

    private void TriggerMushroomFeedback()
    {
        _animatingBounce = true;
        _bounceAnimTime = 0f;

        Vector3 pollenPos = transform.TransformPoint(_capTopLocalOffset);
        PollenVFXPool.GetOrCreate().EmitPollen(pollenPos, _capColor);
    }

    private void Update()
    {
        if (_animatingBounce)
        {
            _bounceAnimTime += Time.deltaTime;
            float totalDur = squashDuration + springReturnDuration;
            if (_bounceAnimTime <= squashDuration)
            {
                float t = _bounceAnimTime / Mathf.Max(0.01f, squashDuration);
                float sy = Mathf.Lerp(1f, 0.7f, t);
                float sxz = Mathf.Lerp(1f, 1.2f, t);
                transform.localScale = new Vector3(_baseScale.x * sxz, _baseScale.y * sy, _baseScale.z * sxz);
            }
            else if (_bounceAnimTime <= totalDur)
            {
                float t = (_bounceAnimTime - squashDuration) / Mathf.Max(0.01f, springReturnDuration);
                // Overshoot to Y=1.15 early then damped spring back to 1.0
                float damp = Mathf.Exp(-5.5f * t);
                float wave = Mathf.Sin(t * Mathf.PI * 2.5f);
                float sy = 1f + damp * wave * 0.22f;
                float sxz = 1f - damp * wave * 0.12f;
                transform.localScale = new Vector3(_baseScale.x * sxz, _baseScale.y * sy, _baseScale.z * sxz);
            }
            else
            {
                _animatingBounce = false;
                transform.localScale = _baseScale;
            }
            return;
        }

        // Subtle idle breathing: 1.0 -> 1.03 every 2s
        float breath = 1f + (0.5f + 0.5f * Mathf.Sin((Time.time * (Mathf.PI * 2f / Mathf.Max(0.2f, breathPeriod))) + _phaseOffset)) * breathAmplitude;
        transform.localScale = new Vector3(
            _baseScale.x * breath,
            _baseScale.y * (1f + (breath - 1f) * 1.15f),
            _baseScale.z * breath
        );
    }
}

/// <summary>
/// Relays trigger events from the mushroom cap child collider to TrampolineMushroom.
/// </summary>
public class TrampolineTriggerRelay : MonoBehaviour
{
    private TrampolineMushroom _owner;

    public void Init(TrampolineMushroom owner)
    {
        _owner = owner;
    }

    private void OnTriggerEnter(Collider other)
    {
        _owner?.HandleTriggerEnter(other);
    }
}
