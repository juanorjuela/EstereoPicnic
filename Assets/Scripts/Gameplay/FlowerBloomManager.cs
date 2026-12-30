using UnityEngine;

/// <summary>
/// Blooms pooled flowers across the world as the player and their crowd explore:
/// - Walking: 1 flower every ~0.8m (0.6-1.0m), ±0.3m jitter, scale 0.8-1.2, random Y rot,
///   pop 0 -> 1.15 -> 1 in 0.25s with easeOutBack (keeps original trail colors).
/// - Landing: staggered ring of 8-15 flowers in radius 1.5-2.5m (20-30ms outward wave).
/// - Friend collected celebration: reuses the EXACT same trail flower prefabs recolored
///   in vivid rainbow colors — both an explosive aerial fountain burst at the friend and
///   a 50m celebratory meadow bloom around them (zero custom confetti particle shaders).
/// - Friends in crowd drop tinted flowers at lower frequency.
/// - Ground raycast with normal check so flowers never spawn in water, air, or steep rocks.
/// </summary>
public class FlowerBloomManager : MonoBehaviour
{
    public static FlowerBloomManager Instance { get; private set; }

    private const int PendingRingCapacity = 192;

    private static readonly Color[] RainbowPalette =
    {
        new Color(1.00f, 0.22f, 0.28f, 1f), // Red
        new Color(1.00f, 0.54f, 0.12f, 1f), // Orange
        new Color(1.00f, 0.88f, 0.14f, 1f), // Yellow
        new Color(0.22f, 0.88f, 0.42f, 1f), // Green
        new Color(0.16f, 0.64f, 1.00f, 1f), // Blue
        new Color(0.42f, 0.30f, 0.98f, 1f), // Indigo
        new Color(0.82f, 0.30f, 0.96f, 1f), // Violet
    };

    [Header("Flower Prefabs")]
    [SerializeField] private GameObject[] flowerPrefabs;

    [Header("Pool")]
    [SerializeField] private int desktopPoolSize = 260;
    [SerializeField] private int mobilePoolSize = 130;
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

    [Header("Friend Rainbow Celebration (Same Trail Flowers, 50m)")]
    [SerializeField] private int celebrationCountDesktop = 115;
    [SerializeField] private int celebrationCountMobile = 58;
    [SerializeField] private float celebrationMinRadius = 1.8f;
    [SerializeField] private float celebrationMaxRadius = 50.0f;
    [SerializeField] private float celebrationStaggerDuration = 1.05f;
    [SerializeField] private int aerialBurstCountDesktop = 40;
    [SerializeField] private int aerialBurstCountMobile = 20;
    [SerializeField] private float aerialSpeedMin = 6.5f;
    [SerializeField] private float aerialSpeedMax = 21.0f;
    [SerializeField] private float aerialGravity = 5.4f;
    [SerializeField] private float aerialDrag = 0.72f;
    [SerializeField] private float rainbowTintStrength = 0.90f;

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

    private struct AerialFlower
    {
        public GameObject Go;
        public Transform Tr;
        public Renderer[] Renderers;
        public Vector3 BaseNormalizedScale;
        public Vector3 TargetScale;
        public Vector3 Velocity;
        public Vector3 AngularVel;
        public float Age;
        public float Lifetime;
        public bool Active;
    }

    private struct PendingRingSpawn
    {
        public Vector3 Pos;
        public float Delay;
        public bool UseTint;
        public Color Tint;
        public float TintBlend;
        public bool Active;
    }

    private PooledFlower[] _pool;
    private AerialFlower[] _aerialPool;
    private readonly PendingRingSpawn[] _pendingRing = new PendingRingSpawn[PendingRingCapacity];
    private MaterialPropertyBlock _mpb;
    private PLAYER_CONTROLLER _player;
    private Vector3 _lastPlayerPos;
    private float _walkDistAccum;
    private int _spawnedCount;
    private int _rainbowIndex;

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
        BuildAerialPool();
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

    private GameObject InstantiateFlowerClean(GameObject src, Transform parent, string instName, out Renderer[] rends, out Vector3 normalizedScale)
    {
        GameObject inst = Instantiate(src, parent);
        inst.name = instName;

        var cols = inst.GetComponentsInChildren<Collider>(true);
        for (int c = 0; c < cols.Length; c++)
            Destroy(cols[c]);

        rends = inst.GetComponentsInChildren<Renderer>(true);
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

        float normFactor = 1f;
        if (hasBounds && b.size.y > 0.05f)
            normFactor = Mathf.Clamp(targetFlowerHeight / b.size.y, 0.04f, 1.8f);

        normalizedScale = src.transform.localScale * normFactor;
        inst.SetActive(false);
        return inst;
    }

    private void BuildPool()
    {
        if (flowerPrefabs == null || flowerPrefabs.Length == 0)
        {
            Debug.LogWarning("[FlowerBloomManager] No flowerPrefabs assigned.");
            return;
        }

        int size = Application.isMobilePlatform ? mobilePoolSize : desktopPoolSize;
        size = Mathf.Clamp(size, 20, 360);

        var poolRoot = new GameObject("FlowerBloomPool").transform;
        _pool = new PooledFlower[size];

        for (int i = 0; i < size; i++)
        {
            GameObject src = flowerPrefabs[i % flowerPrefabs.Length];
            if (src == null)
                continue;

            GameObject inst = InstantiateFlowerClean(src, poolRoot, "BloomFlower_" + i, out Renderer[] rends, out Vector3 normalizedScale);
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

    private void BuildAerialPool()
    {
        if (flowerPrefabs == null || flowerPrefabs.Length == 0)
            return;

        int size = Application.isMobilePlatform ? aerialBurstCountMobile : aerialBurstCountDesktop;
        size = Mathf.Clamp(size, 8, 64);

        var aerialRoot = new GameObject("FlowerAerialBurstPool").transform;
        _aerialPool = new AerialFlower[size];

        for (int i = 0; i < size; i++)
        {
            GameObject src = flowerPrefabs[i % flowerPrefabs.Length];
            if (src == null)
                continue;

            GameObject inst = InstantiateFlowerClean(src, aerialRoot, "AerialRainbowFlower_" + i, out Renderer[] rends, out Vector3 normalizedScale);
            _aerialPool[i] = new AerialFlower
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

    private Color NextRainbowColor()
    {
        Color c = RainbowPalette[_rainbowIndex % RainbowPalette.Length];
        _rainbowIndex++;
        return c;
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
            EnqueuePendingRingSpawn(pos, i * landingStaggerSeconds, false, Color.white, 0f);
        }
    }

    private void EnqueuePendingRingSpawn(Vector3 pos, float delay, bool useTint, Color tint, float tintBlend)
    {
        for (int i = 0; i < _pendingRing.Length; i++)
        {
            if (!_pendingRing[i].Active)
            {
                _pendingRing[i] = new PendingRingSpawn
                {
                    Pos = pos,
                    Delay = delay,
                    UseTint = useTint,
                    Tint = tint,
                    TintBlend = tintBlend,
                    Active = true
                };
                return;
            }
        }
    }

    /// <summary>
    /// Celebrates collecting a new friend by exploding the player's own trail flowers
    /// recolored in vivid rainbow hues: an immediate aerial burst plus a 50m meadow bloom.
    /// </summary>
    public void BloomFriendCelebration(Vector3 centerPos)
    {
        if (_pool == null)
            return;

        // 1) Immediate aerial rainbow fountain using the exact same trail flower prefabs
        LaunchAerialRainbowBurst(centerPos + Vector3.up * 1.35f);

        // 2) Staggered 50m rainbow meadow bloom on walkable terrain
        int count = Application.isMobilePlatform ? celebrationCountMobile : celebrationCountDesktop;
        for (int i = 0; i < count; i++)
        {
            float u = Random.value;
            float r = Mathf.Lerp(celebrationMinRadius, celebrationMaxRadius, Mathf.Pow(u, 0.78f));
            float angle = Random.Range(0f, Mathf.PI * 2f);
            Vector3 pos = centerPos + new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
            float delay = (r / Mathf.Max(1f, celebrationMaxRadius)) * celebrationStaggerDuration * 0.72f + Random.Range(0f, 0.22f);
            Color rainbow = NextRainbowColor();
            EnqueuePendingRingSpawn(pos, delay, true, rainbow, rainbowTintStrength);
        }
    }

    private void LaunchAerialRainbowBurst(Vector3 origin)
    {
        if (_aerialPool == null || _aerialPool.Length == 0)
            return;

        int count = _aerialPool.Length;
        for (int i = 0; i < count; i++)
        {
            ref AerialFlower af = ref _aerialPool[i];
            if (af.Go == null)
                continue;

            float azimuth = (i / (float)count) * Mathf.PI * 2f + Random.Range(-0.22f, 0.22f);
            float elevDeg = Random.Range(24f, 68f);
            float elevRad = elevDeg * Mathf.Deg2Rad;
            float speed = Random.Range(aerialSpeedMin, aerialSpeedMax);

            Vector3 dir = new Vector3(
                Mathf.Cos(azimuth) * Mathf.Cos(elevRad),
                Mathf.Sin(elevRad),
                Mathf.Sin(azimuth) * Mathf.Cos(elevRad)
            );

            af.Tr.position = origin + dir * Random.Range(0.2f, 0.8f);
            af.Tr.rotation = Random.rotation;
            af.TargetScale = af.BaseNormalizedScale * Random.Range(0.95f, 1.45f);
            af.Tr.localScale = af.TargetScale * 0.15f;
            af.Velocity = dir * speed;
            af.AngularVel = new Vector3(
                Random.Range(-220f, 220f),
                Random.Range(-260f, 260f),
                Random.Range(-220f, 220f)
            );
            af.Age = 0f;
            af.Lifetime = Random.Range(2.4f, 3.6f);
            af.Active = true;

            Color rainbow = NextRainbowColor();
            ApplyRendererTint(af.Renderers, true, rainbow, rainbowTintStrength);
            af.Go.SetActive(true);
        }
    }

    public void TrySpawnFriendFlower(Vector3 worldPos, Color friendTint)
    {
        if (_pool == null)
            return;

        SpawnFlowerAt(worldPos, true, friendTint, 0.55f);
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
                    SpawnFlowerAt(pPos, false, Color.white, 0f);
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
                var item = _pendingRing[i];
                _pendingRing[i].Active = false;
                SpawnFlowerAt(item.Pos, item.UseTint, item.Tint, item.TintBlend);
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

        if (_aerialPool != null)
        {
            float dragMul = Mathf.Clamp01(1f - aerialDrag * dt);
            for (int i = 0; i < _aerialPool.Length; i++)
            {
                if (!_aerialPool[i].Active)
                    continue;

                ref AerialFlower af = ref _aerialPool[i];
                af.Age += dt;
                if (af.Age >= af.Lifetime)
                {
                    af.Active = false;
                    af.Go.SetActive(false);
                    continue;
                }

                af.Velocity.x *= dragMul;
                af.Velocity.z *= dragMul;
                af.Velocity.y -= aerialGravity * dt;
                af.Tr.position += af.Velocity * dt;
                af.Tr.Rotate(af.AngularVel * dt, Space.Self);

                float lifeT = af.Age / af.Lifetime;
                float scaleMul = lifeT < 0.10f
                    ? Mathf.Lerp(0.15f, 1.15f, lifeT / 0.10f)
                    : (lifeT > 0.78f ? Mathf.Lerp(1.0f, 0.0f, (lifeT - 0.78f) / 0.22f) : 1.0f);
                af.Tr.localScale = af.TargetScale * Mathf.Max(0.001f, scaleMul);
            }
        }
    }

    private void ApplyRendererTint(Renderer[] renderers, bool useTint, Color tint, float tintBlend)
    {
        if (renderers == null)
            return;

        Color finalColor = useTint ? Color.Lerp(Color.white, tint, Mathf.Clamp01(tintBlend)) : Color.white;
        for (int r = 0; r < renderers.Length; r++)
        {
            var rend = renderers[r];
            if (rend == null)
                continue;

            rend.GetPropertyBlock(_mpb);
            _mpb.SetColor("_BaseColor", finalColor);
            rend.SetPropertyBlock(_mpb);
        }
    }

    private void SpawnFlowerAt(Vector3 basePos, bool useTint, Color tint, float tintBlend)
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

        ApplyRendererTint(f.Renderers, useTint, tint, tintBlend);

        f.Go.SetActive(true);
        _spawnedCount++;
    }

    private int AcquireSlot()
    {
        int oldestSlot = -1;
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
                oldestSlot = i;
            }
        }
        return oldestSlot;
    }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        float x = t - 1f;
        return 1f + c3 * x * x * x + c1 * x * x;
    }
}
