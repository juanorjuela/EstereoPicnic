using UnityEngine;

/// <summary>
/// Blooms pooled flowers across the world as the player and their crowd explore:
/// - Walking: 1 flower every ~0.8m (0.6-1.0m), ±0.3m jitter, scale 0.8-1.2, random Y rot,
///   pop 0 -> 1.15 -> 1 in 0.25s with easeOutBack.
/// - Landing: staggered ring of 8-15 flowers in radius 1.5-2.5m (20-30ms outward wave).
/// - Friends in crowd drop tinted flowers at lower frequency.
/// - Fixed pool: ~200 desktop / ~100 mobile; oldest shrink and recycle after 20-30s.
/// - Ground raycast with normal check so flowers never spawn in water, air, or steep rocks.
/// </summary>
public class FlowerBloomManager : MonoBehaviour
{
    public static FlowerBloomManager Instance { get; private set; }

    private const int PendingRingCapacity = 128;

    [Header("Flower Prefabs")]
    [SerializeField] private GameObject[] flowerPrefabs;

    [Header("Pool")]
    [SerializeField] private int desktopPoolSize = 240;
    [SerializeField] private int mobilePoolSize = 110;
    [SerializeField] private float flowerLifetimeMin = 20f;
    [SerializeField] private float flowerLifetimeMax = 30f;

    [Header("Walking Bloom")]
    [SerializeField] private float walkSpawnDistance = 0.8f;
    [SerializeField] private float positionJitter = 0.3f;
    [SerializeField] private float targetFlowerHeight = 0.55f;
    [SerializeField] private float minScale = 0.8f;
    [SerializeField] private float maxScale = 1.2f;
    [SerializeField] private float popDuration = 0.25f;
    [SerializeField] private float shrinkDuration = 0.40f;

    [Header("Landing Ring Bloom")]
    [SerializeField] private float minLandingImpactSpeed = 4.5f;
    [SerializeField] private int landingRingCountMin = 9;
    [SerializeField] private int landingRingCountMax = 14;
    [SerializeField] private float landingRingMinRadius = 1.5f;
    [SerializeField] private float landingRingMaxRadius = 2.5f;
    [SerializeField] private float landingStaggerSeconds = 0.025f;

    [Header("Friend Celebration Bloom (50m)")]
    [SerializeField] private int celebrationCountDesktop = 75;
    [SerializeField] private int celebrationCountMobile = 38;
    [SerializeField] private float celebrationMinRadius = 2.0f;
    [SerializeField] private float celebrationMaxRadius = 50.0f;
    [SerializeField] private float celebrationStaggerDuration = 1.05f;

    [Header("Ground Raycast")]
    [SerializeField] private LayerMask groundMask = ~((1 << 2) | (1 << 3) | (1 << 4) | (1 << 5));
    [SerializeField] private float minWalkableNormalY = 0.65f;

    private struct PooledFlower
    {
        public GameObject Go;
        public Transform Tr;
        public Renderer[] Renderers;
        public Vector3 BaseNormalizedScale;
        public Vector3 TargetScale;
        public float Age;
        public float Lifetime;
        public float SpawnTime;
        public bool Active;
    }

    private struct PendingRingSpawn
    {
        public Vector3 Pos;
        public float Delay;
        public bool Active;
    }

    private PooledFlower[] _pool;
    private readonly PendingRingSpawn[] _pendingRing = new PendingRingSpawn[PendingRingCapacity];
    private MaterialPropertyBlock _mpb;
    private PLAYER_CONTROLLER _player;
    private Vector3 _lastPlayerPos;
    private float _walkDistAccum;
    private int _spawnedCount;

    public int ActiveFlowerCount
    {
        get
        {
            if (_pool == null) return 0;
            int c = 0;
            for (int i = 0; i < _pool.Length; i++)
                if (_pool[i].Active) c++;
            return c;
        }
    }

    public int TotalBloomedCount => _spawnedCount;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        _mpb = new MaterialPropertyBlock();
    }

    private void Start()
    {
        BuildPool();
        ResolvePlayer();
    }

    private void OnDestroy()
    {
        if (_player != null)
            _player.OnPlayerLanded -= HandlePlayerLanded;
        if (Instance == this)
            Instance = null;
    }

    private void ResolvePlayer()
    {
        if (_player != null)
            return;

        _player = FindFirstObjectByType<PLAYER_CONTROLLER>();
        if (_player != null)
        {
            _lastPlayerPos = _player.transform.position;
            _player.OnPlayerLanded += HandlePlayerLanded;
        }
    }

    private void BuildPool()
    {
        if (flowerPrefabs == null || flowerPrefabs.Length == 0)
        {
            Debug.LogWarning("[FlowerBloomManager] No flowerPrefabs assigned.");
            return;
        }

        int size = Application.isMobilePlatform ? mobilePoolSize : desktopPoolSize;
        size = Mathf.Clamp(size, 20, 300);

        var poolRoot = new GameObject("FlowerBloomPool").transform;
        _pool = new PooledFlower[size];

        for (int i = 0; i < size; i++)
        {
            GameObject src = flowerPrefabs[i % flowerPrefabs.Length];
            if (src == null)
                continue;

            GameObject inst = Instantiate(src, poolRoot);
            inst.name = "BloomFlower_" + i;

            var cols = inst.GetComponentsInChildren<Collider>(true);
            for (int c = 0; c < cols.Length; c++)
                Destroy(cols[c]);

            var rends = inst.GetComponentsInChildren<Renderer>(true);
            Bounds b = new Bounds(inst.transform.position, Vector3.one * 0.5f);
            bool hasBounds = false;
            for (int r = 0; r < rends.Length; r++)
            {
                if (rends[r].sharedMaterial != null)
                    rends[r].sharedMaterial.enableInstancing = true;

                if (!hasBounds)
                {
                    b = rends[r].bounds;
                    hasBounds = true;
                }
                else
                {
                    b.Encapsulate(rends[r].bounds);
                }
            }

            // Normalize giant environment flower props into cute ground-level flowers
            float normFactor = 1f;
            if (hasBounds && b.size.y > 0.05f)
            {
                normFactor = Mathf.Clamp(targetFlowerHeight / b.size.y, 0.04f, 1.8f);
            }
            Vector3 normalizedScale = src.transform.localScale * normFactor;

            inst.SetActive(false);

            _pool[i] = new PooledFlower
            {
                Go = inst,
                Tr = inst.transform,
                Renderers = rends,
                BaseNormalizedScale = normalizedScale,
                TargetScale = normalizedScale,
                Active = false
            };
        }
    }

    private void HandlePlayerLanded(float impactSpeed)
    {
        if (impactSpeed < minLandingImpactSpeed || _player == null || _pool == null)
            return;

        Vector3 center = _player.transform.position;
        int count = Random.Range(landingRingCountMin, landingRingCountMax + 1);
        float angleStep = (Mathf.PI * 2f) / count;
        float startAngle = Random.Range(0f, Mathf.PI * 2f);

        for (int i = 0; i < count; i++)
        {
            float ringT = (float)i / Mathf.Max(1, count - 1);
            float radius = Mathf.Lerp(landingRingMinRadius, landingRingMaxRadius, ringT) + Random.Range(-0.15f, 0.15f);
            float angle = startAngle + i * angleStep + Random.Range(-0.18f, 0.18f);
            Vector3 pos = center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            EnqueuePendingRingSpawn(pos, i * landingStaggerSeconds);
        }
    }

    private void EnqueuePendingRingSpawn(Vector3 pos, float delay)
    {
        for (int i = 0; i < _pendingRing.Length; i++)
        {
            if (!_pendingRing[i].Active)
            {
                _pendingRing[i] = new PendingRingSpawn { Pos = pos, Delay = delay, Active = true };
                return;
            }
        }
    }

    public void BloomFriendCelebration(Vector3 centerPos)
    {
        if (_pool == null)
            return;

        int count = Application.isMobilePlatform ? celebrationCountMobile : celebrationCountDesktop;
        for (int i = 0; i < count; i++)
        {
            // Slightly denser near/mid-ground while still reaching the full 50m radius
            float u = Random.value;
            float r = Mathf.Lerp(celebrationMinRadius, celebrationMaxRadius, Mathf.Pow(u, 0.78f));
            float angle = Random.Range(0f, Mathf.PI * 2f);
            Vector3 pos = centerPos + new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
            float delay = (r / Mathf.Max(1f, celebrationMaxRadius)) * celebrationStaggerDuration * 0.75f + Random.Range(0f, 0.25f);
            EnqueuePendingRingSpawn(pos, delay);
        }
    }

    public void TrySpawnFriendFlower(Vector3 worldPos, Color friendTint)
    {
        if (_pool == null)
            return;

        SpawnFlowerAt(worldPos, true, friendTint);
    }

    private void Update()
    {
        if (_pool == null)
            return;

        if (_player == null)
            ResolvePlayer();

        float dt = Time.deltaTime;

        if (_player != null)
        {
            Vector3 pPos = _player.transform.position;
            if (_player.IsGrounded)
            {
                float dist = Vector2.Distance(new Vector2(pPos.x, pPos.z), new Vector2(_lastPlayerPos.x, _lastPlayerPos.z));
                _walkDistAccum += dist;
                if (_walkDistAccum >= walkSpawnDistance)
                {
                    _walkDistAccum = 0f;
                    SpawnFlowerAt(pPos, false, Color.white);
                }
            }
            _lastPlayerPos = pPos;
        }

        for (int i = 0; i < _pendingRing.Length; i++)
        {
            if (!_pendingRing[i].Active)
                continue;

            _pendingRing[i].Delay -= dt;
            if (_pendingRing[i].Delay <= 0f)
            {
                _pendingRing[i].Active = false;
                SpawnFlowerAt(_pendingRing[i].Pos, false, Color.white);
            }
        }

        for (int i = 0; i < _pool.Length; i++)
        {
            if (!_pool[i].Active)
                continue;

            ref PooledFlower f = ref _pool[i];
            f.Age += dt;

            if (f.Age <= popDuration)
            {
                float t = Mathf.Clamp01(f.Age / Mathf.Max(0.01f, popDuration));
                float s = EaseOutBack(t);
                f.Tr.localScale = f.TargetScale * Mathf.Max(0.001f, s);
            }
            else if (f.Age >= f.Lifetime)
            {
                float shrinkT = Mathf.Clamp01((f.Age - f.Lifetime) / Mathf.Max(0.05f, shrinkDuration));
                float s = 1f - shrinkT;
                if (s <= 0.01f)
                {
                    f.Active = false;
                    f.Go.SetActive(false);
                }
                else
                {
                    f.Tr.localScale = f.TargetScale * s;
                }
            }
            else
            {
                f.Tr.localScale = f.TargetScale;
            }
        }
    }

    private void SpawnFlowerAt(Vector3 basePos, bool useTint, Color tint)
    {
        Vector3 jittered = new Vector3(
            basePos.x + Random.Range(-positionJitter, positionJitter),
            basePos.y + 18f,
            basePos.z + Random.Range(-positionJitter, positionJitter)
        );

        if (!Physics.Raycast(jittered, Vector3.down, out RaycastHit hit, 36f, groundMask, QueryTriggerInteraction.Ignore))
            return;

        if (WaterRippleManager.Instance != null && WaterRippleManager.Instance.IsFeetAtWaterHeight(hit.point))
            return;

        if (hit.normal.y < minWalkableNormalY)
            return;

        // Exclude Water layer (layer 4)
        if (hit.collider != null && hit.collider.gameObject.layer == 4)
            return;

        int slot = AcquireSlot();
        if (slot < 0)
            return;

        ref PooledFlower f = ref _pool[slot];
        float scaleFactor = Random.Range(minScale, maxScale);
        f.TargetScale = f.BaseNormalizedScale * scaleFactor;
        f.Tr.position = hit.point;
        Quaternion alignUp = Quaternion.FromToRotation(Vector3.up, hit.normal);
        Quaternion randomSpin = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        f.Tr.rotation = alignUp * randomSpin;
        f.Tr.localScale = Vector3.one * 0.001f;
        f.Age = 0f;
        f.Lifetime = Random.Range(flowerLifetimeMin, flowerLifetimeMax);
        f.SpawnTime = Time.time;
        f.Active = true;

        if (f.Renderers != null)
        {
            for (int r = 0; r < f.Renderers.Length; r++)
            {
                var rend = f.Renderers[r];
                if (rend == null) continue;
                if (useTint)
                {
                    rend.GetPropertyBlock(_mpb);
                    _mpb.SetColor("_BaseColor", Color.Lerp(Color.white, tint, 0.55f));
                    rend.SetPropertyBlock(_mpb);
                }
                else
                {
                    rend.SetPropertyBlock(null);
                }
            }
        }

        f.Go.SetActive(true);
        _spawnedCount++;
    }

    private int AcquireSlot()
    {
        int oldestIdx = -1;
        float oldestTime = float.MaxValue;

        for (int i = 0; i < _pool.Length; i++)
        {
            if (_pool[i].Go == null)
                continue;

            if (!_pool[i].Active)
                return i;

            if (_pool[i].SpawnTime < oldestTime)
            {
                oldestTime = _pool[i].SpawnTime;
                oldestIdx = i;
            }
        }
        return oldestIdx;
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.95f;
        const float c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }
}
