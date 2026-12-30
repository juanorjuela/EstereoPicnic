using UnityEngine;

/// <summary>
/// Manages the stylized shallow lagoon water plane (snapped around the player to tile seamlessly
/// with WorldTiler) and drives shader-based concentric water ripples + pooled splash bursts
/// with global rate limiting for mobile performance.
/// </summary>
public class WaterRippleManager : MonoBehaviour
{
    public const int MaxRipples = 24;

    private static readonly int WaterRipplesId = Shader.PropertyToID("_WaterRipples");
    private static readonly int WaterRippleCountId = Shader.PropertyToID("_WaterRippleCount");
    private static readonly int WaterRippleTimeId = Shader.PropertyToID("_WaterRippleTime");

    public static WaterRippleManager Instance { get; private set; }

    [Header("Lagoon Water Plane")]
    [Tooltip("Water surface world Y height (floor is at Y=0; 0.36m is ankle-to-shin deep).")]
    [SerializeField] private float waterLevel = 0.36f;
    [Tooltip("Transform of the water surface mesh that follows the player in snapped XZ increments.")]
    [SerializeField] private Transform waterPlaneTransform;
    [Tooltip("Grid snap step (meters) when recentering the water plane under the player.")]
    [SerializeField] private float planeSnapStep = 16f;

    [Header("Water Physics / Feel")]
    [Tooltip("Horizontal movement speed multiplier when wading/running in the shallow lagoon.")]
    [Range(0.5f, 1.0f)]
    [SerializeField] private float waterSpeedMultiplier = 0.85f;
    [Tooltip("Feet Y must be at or below (waterLevel - margin) while grounded to count as in water.")]
    [SerializeField] private float inWaterMargin = 0.03f;

    [Header("Performance Budgets")]
    [Tooltip("Maximum friend ripples spawned per second on desktop.")]
    [SerializeField] private float maxFriendRipplesPerSecDesktop = 12f;
    [Tooltip("Maximum friend ripples spawned per second on mobile.")]
    [SerializeField] private float maxFriendRipplesPerSecMobile = 6f;
    [Tooltip("Maximum friend splash bursts per second on desktop.")]
    [SerializeField] private float maxFriendSplashesPerSecDesktop = 14f;
    [Tooltip("Maximum friend splash bursts per second on mobile.")]
    [SerializeField] private float maxFriendSplashesPerSecMobile = 7f;

    private readonly Vector4[] _ripples = new Vector4[MaxRipples];
    private int _nextRippleIndex;
    private int _activeRippleCount;

    private Transform _player;
    private float _nextAllowedFriendRippleTime;
    private float _nextAllowedFriendSplashTime;

    public float WaterLevel => waterLevel;
    public float WaterSpeedMultiplier => waterSpeedMultiplier;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void EnsureInstance()
    {
        if (Instance != null || FindFirstObjectByType<WaterRippleManager>() != null)
            return;

        var go = new GameObject("LagoonWaterSystem");
        go.AddComponent<WaterRippleManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        for (int i = 0; i < MaxRipples; i++)
            _ripples[i] = Vector4.zero;

        Shader.SetGlobalVectorArray(WaterRipplesId, _ripples);
        Shader.SetGlobalInt(WaterRippleCountId, 0);
        Shader.SetGlobalFloat(WaterRippleTimeId, Time.time);
    }

    private void Start()
    {
        FindPlayer();
        EnsureWaterPlanePosition();
        WaterSplashVFXPool.GetOrCreate();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            Shader.SetGlobalInt(WaterRippleCountId, 0);
        }
    }

    private void FindPlayer()
    {
        if (_player != null) return;
        var pc = FindFirstObjectByType<PLAYER_CONTROLLER>();
        if (pc != null)
            _player = pc.transform;
    }

    private void LateUpdate()
    {
        if (_player == null)
            FindPlayer();

        EnsureWaterPlanePosition();
        Shader.SetGlobalFloat(WaterRippleTimeId, Time.time);
    }

    private void EnsureWaterPlanePosition()
    {
        if (waterPlaneTransform == null)
            return;

        float targetX = 0f;
        float targetZ = 0f;
        if (_player != null)
        {
            float step = Mathf.Max(1f, planeSnapStep);
            targetX = Mathf.Round(_player.position.x / step) * step;
            targetZ = Mathf.Round(_player.position.z / step) * step;
        }

        Vector3 p = waterPlaneTransform.position;
        if (Mathf.Abs(p.x - targetX) > 0.01f || Mathf.Abs(p.z - targetZ) > 0.01f || Mathf.Abs(p.y - waterLevel) > 0.001f)
        {
            waterPlaneTransform.position = new Vector3(targetX, waterLevel, targetZ);
        }
    }

    public bool IsInWater(Vector3 feetWorldPos, bool isGrounded)
    {
        return isGrounded && feetWorldPos.y <= (waterLevel - inWaterMargin);
    }

    public bool IsFeetAtWaterHeight(Vector3 feetWorldPos)
    {
        return feetWorldPos.y <= (waterLevel + 0.08f);
    }

    public void SpawnRipple(Vector3 worldPos, float strength = 1.0f, bool isPlayer = false)
    {
        float now = Time.time;
        if (!isPlayer)
        {
            if (now < _nextAllowedFriendRippleTime)
                return;

            float rate = Application.isMobilePlatform ? maxFriendRipplesPerSecMobile : maxFriendRipplesPerSecDesktop;
            _nextAllowedFriendRippleTime = now + (1f / Mathf.Max(1f, rate));
        }

        _ripples[_nextRippleIndex] = new Vector4(worldPos.x, worldPos.z, now, Mathf.Clamp(strength, 0.25f, 1.8f));
        _nextRippleIndex = (_nextRippleIndex + 1) % MaxRipples;
        if (_activeRippleCount < MaxRipples)
            _activeRippleCount++;

        Shader.SetGlobalVectorArray(WaterRipplesId, _ripples);
        Shader.SetGlobalInt(WaterRippleCountId, _activeRippleCount);
        Shader.SetGlobalFloat(WaterRippleTimeId, now);
    }

    public void EmitSplash(Vector3 worldPos, float intensity = 1.0f, bool isLanding = false, bool isPlayer = false, bool isRunning = true)
    {
        float now = Time.time;
        if (!isPlayer)
        {
            if (now < _nextAllowedFriendSplashTime)
                return;

            float rate = Application.isMobilePlatform ? maxFriendSplashesPerSecMobile : maxFriendSplashesPerSecDesktop;
            _nextAllowedFriendSplashTime = now + (1f / Mathf.Max(1f, rate));
        }

        var pool = WaterSplashVFXPool.GetOrCreate();
        if (pool != null)
        {
            Vector3 splashPos = new Vector3(worldPos.x, waterLevel + 0.04f, worldPos.z);
            pool.EmitSplash(splashPos, intensity, isLanding, isRunning);
        }
    }
}
