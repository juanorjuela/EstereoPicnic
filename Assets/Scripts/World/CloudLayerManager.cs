using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// GPU-instanced 3D puffy cartoon cloud layer hovering at jump & trampoline bounce altitude (18m - 38m).
/// Generates 4 lightweight procedural puffy 3D cloud silhouettes (5-7 merged smooth ellipsoids each)
/// so clouds look volumetric from below, at eye level during bounces, and from above.
/// Wraps infinitely in XZ around the player to match WorldTiler, with zero per-cloud GameObjects
/// and zero per-frame GC allocations.
/// </summary>
public class CloudLayerManager : MonoBehaviour
{
    private const int MaxBatchSize = 1023;

    [Header("Assets")]
    [Tooltip("When true, uses lightweight 3D puffy cartoon cloud meshes instead of flat 2D quads.")]
    [SerializeField] private bool useProcedural3DClouds = true;
    [SerializeField] private Mesh[] cloudMeshes;
    [SerializeField] private Material cloudMaterial;

    [Header("Density & Altitude")]
    [Tooltip("Cloud count on desktop WebGL.")]
    [SerializeField] private int desktopCloudCount = 110;
    [Tooltip("Cloud count on mobile WebGL.")]
    [SerializeField] private int mobileCloudCount = 55;
    [Tooltip("Lowest cloud Y altitude in meters.")]
    [SerializeField] private float minHeight = 16.5f;
    [Tooltip("Highest cloud Y altitude in meters.")]
    [SerializeField] private float maxHeight = 36f;
    [Tooltip("Preferred center altitude for the densest cloud band.")]
    [SerializeField] private float centerBandHeight = 24f;
    [Tooltip("Side length of the wrapping XZ area around the player (meters).")]
    [SerializeField] private float areaSize = 240f;

    [Header("World Size & Drift")]
    [Tooltip("Minimum cloud width in world meters.")]
    [SerializeField] private float minWorldWidth = 8f;
    [Tooltip("Maximum cloud width in world meters.")]
    [SerializeField] private float maxWorldWidth = 18f;
    [SerializeField] private Vector2 windSpeed = new Vector2(1.3f, 0.4f);
    [SerializeField] private int randomSeed = 2026;

    [Header("Walkable Top Colliders")]
    [Tooltip("Enable lightweight top-only one-way colliders so player and friends can land and walk on clouds.")]
    [SerializeField] private bool enableWalkableTops = true;
    [Tooltip("Thickness of the top-surface BoxCollider slab in meters.")]
    [SerializeField] private float topColliderThickness = 0.35f;
    [Tooltip("Horizontal footprint scale of the top collider relative to cloud mesh bounds.")]
    [Range(0.4f, 1f)]
    [SerializeField] private float topColliderFootprint = 0.78f;
    [Tooltip("Horizontal radius around the player within which cloud top colliders evaluate one-way landing.")]
    [SerializeField] private float colliderActiveRadius = 45f;

    private struct CloudInstance
    {
        public float baseX;
        public float baseZ;
        public float y;
        public Quaternion rotation;
        public Vector3 scale;
        public int meshIndex;
        public float speedMul;
    }

    private Mesh[] _activeMeshes;
    private CloudInstance[] _clouds;
    private Matrix4x4[][] _buckets;
    private int[] _bucketCounts;
    private Transform _followTarget;
    private PLAYER_CONTROLLER _playerController;
    private CharacterController _playerCC;
    private Transform _colliderRoot;
    private Transform[] _colliderTransforms;
    private BoxCollider[] _colliders;
    private float[] _cloudTopLocalY;
    private bool[] _ignoredByPlayer;
    private Vector2 _windOffset;
    private bool _initialized;

    private void Start()
    {
        Initialize();
    }

    private void OnDestroy()
    {
        if (_colliderRoot != null)
            Destroy(_colliderRoot.gameObject);

        if (useProcedural3DClouds && _activeMeshes != null)
        {
            for (int i = 0; i < _activeMeshes.Length; i++)
            {
                if (_activeMeshes[i] != null)
                    Destroy(_activeMeshes[i]);
            }
        }
    }

    private void Initialize()
    {
        if (_initialized)
            return;

        if (cloudMaterial == null)
        {
            Debug.LogWarning("[CloudLayerManager] Missing cloudMaterial.");
            return;
        }

        if (!cloudMaterial.enableInstancing)
            cloudMaterial.enableInstancing = true;

        if (useProcedural3DClouds)
        {
            _activeMeshes = BuildProceduralCloudVariants();
        }
        else
        {
            _activeMeshes = cloudMeshes;
        }

        if (_activeMeshes == null || _activeMeshes.Length == 0)
            return;

        int meshCount = _activeMeshes.Length;
        float[] meshNormFactors = new float[meshCount];
        for (int m = 0; m < meshCount; m++)
        {
            if (_activeMeshes[m] != null)
            {
                Vector3 sz = _activeMeshes[m].bounds.size;
                float horiz = Mathf.Max(0.01f, Mathf.Max(sz.x, sz.z));
                meshNormFactors[m] = 1f / horiz;
            }
            else
            {
                meshNormFactors[m] = 1f;
            }
        }

        int count = Application.isMobilePlatform ? mobileCloudCount : desktopCloudCount;
        count = Mathf.Clamp(count, 10, MaxBatchSize);

        var rng = new System.Random(randomSeed);
        _clouds = new CloudInstance[count];
        _buckets = new Matrix4x4[meshCount][];
        _bucketCounts = new int[meshCount];

        int[] perMeshCount = new int[meshCount];
        float halfArea = areaSize * 0.5f;

        for (int i = 0; i < count; i++)
        {
            int mIdx = i % meshCount;
            perMeshCount[mIdx]++;

            float r1 = (float)rng.NextDouble();
            float r2 = (float)rng.NextDouble();
            float tri = (r1 + r2) * 0.5f;
            float y = Mathf.Lerp(minHeight, maxHeight, tri);
            y = Mathf.Lerp(y, centerBandHeight + (tri - 0.5f) * (maxHeight - minHeight) * 0.65f, 0.45f);
            y = Mathf.Clamp(y, minHeight, maxHeight);

            float targetWidth = Mathf.Lerp(minWorldWidth, maxWorldWidth, (float)rng.NextDouble());
            float baseScale = targetWidth * meshNormFactors[mIdx];
            float sy = baseScale * Mathf.Lerp(0.75f, 1.05f, (float)rng.NextDouble());
            float sz = baseScale * Mathf.Lerp(0.80f, 1.15f, (float)rng.NextDouble());

            _clouds[i] = new CloudInstance
            {
                baseX = (float)(rng.NextDouble() * areaSize - halfArea),
                baseZ = (float)(rng.NextDouble() * areaSize - halfArea),
                y = y,
                rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f),
                scale = new Vector3(baseScale, sy, sz),
                meshIndex = mIdx,
                speedMul = Mathf.Lerp(0.75f, 1.35f, (float)rng.NextDouble())
            };
        }

        for (int m = 0; m < meshCount; m++)
        {
            _buckets[m] = new Matrix4x4[Mathf.Max(1, perMeshCount[m])];
        }

        _playerController = FindFirstObjectByType<PLAYER_CONTROLLER>();
        _playerCC = _playerController != null ? _playerController.GetComponent<CharacterController>() : null;
        _followTarget = _playerController != null ? _playerController.transform : (Camera.main != null ? Camera.main.transform : transform);

        if (enableWalkableTops)
            BuildTopColliders();

        _initialized = true;
    }

    private void LateUpdate()
    {
        if (!_initialized || _clouds == null)
            return;

        if (_followTarget == null)
        {
            var cam = Camera.main;
            _followTarget = cam != null ? cam.transform : transform;
        }

        _windOffset += windSpeed * Time.deltaTime;

        Vector3 center = _followTarget.position;
        float size = Mathf.Max(40f, areaSize);
        float half = size * 0.5f;

        for (int m = 0; m < _bucketCounts.Length; m++)
            _bucketCounts[m] = 0;

        float playerFeetY = -9999f;
        float playerVelY = 0f;
        bool hasPlayer = _playerCC != null && _playerController != null;
        if (hasPlayer)
        {
            playerFeetY = _playerController.transform.position.y - _playerCC.height * 0.5f + _playerCC.center.y;
            playerVelY = _playerController.VerticalVelocity;
        }
        float activeRadiusSq = colliderActiveRadius * colliderActiveRadius;
        float halfSlab = topColliderThickness * 0.5f;

        for (int i = 0; i < _clouds.Length; i++)
        {
            ref CloudInstance c = ref _clouds[i];
            float wx = WrapAround(c.baseX + _windOffset.x * c.speedMul, center.x, size, half);
            float wz = WrapAround(c.baseZ + _windOffset.y * c.speedMul, center.z, size, half);

            int m = c.meshIndex;
            int idx = _bucketCounts[m]++;
            _buckets[m][idx] = Matrix4x4.TRS(new Vector3(wx, c.y, wz), c.rotation, c.scale);

            if (enableWalkableTops && _colliderTransforms != null && _colliderTransforms[i] != null)
            {
                float topWorldY = c.y + _cloudTopLocalY[i];
                _colliderTransforms[i].position = new Vector3(wx, topWorldY - halfSlab, wz);

                if (hasPlayer)
                {
                    float dx = wx - center.x;
                    float dz = wz - center.z;
                    bool withinRange = (dx * dx + dz * dz) <= activeRadiusSq;
                    // One-way platform: only solid when player feet are at/above top surface and not rising fast
                    bool shouldSolid = withinRange && playerFeetY >= (topWorldY - 0.30f) && playerVelY <= 0.6f;
                    bool shouldIgnore = !shouldSolid;
                    if (shouldIgnore != _ignoredByPlayer[i])
                    {
                        Physics.IgnoreCollision(_playerCC, _colliders[i], shouldIgnore);
                        _ignoredByPlayer[i] = shouldIgnore;
                    }
                }
            }
        }

        for (int m = 0; m < _activeMeshes.Length; m++)
        {
            int cCount = _bucketCounts[m];
            if (cCount > 0 && _activeMeshes[m] != null)
            {
                Graphics.DrawMeshInstanced(
                    _activeMeshes[m],
                    0,
                    cloudMaterial,
                    _buckets[m],
                    cCount,
                    null,
                    ShadowCastingMode.Off,
                    false
                );
            }
        }
    }

    private void BuildTopColliders()
    {
        if (_clouds == null || _activeMeshes == null)
            return;

        var rootGo = new GameObject("CloudTopColliders");
        rootGo.transform.SetParent(transform, false);
        _colliderRoot = rootGo.transform;

        int n = _clouds.Length;
        _colliderTransforms = new Transform[n];
        _colliders = new BoxCollider[n];
        _cloudTopLocalY = new float[n];
        _ignoredByPlayer = new bool[n];

        for (int i = 0; i < n; i++)
        {
            ref CloudInstance c = ref _clouds[i];
            Mesh mesh = _activeMeshes[c.meshIndex];
            Bounds b = mesh != null ? mesh.bounds : new Bounds(Vector3.zero, Vector3.one);

            float topOffset = b.max.y * c.scale.y;
            _cloudTopLocalY[i] = topOffset;

            var go = new GameObject("CloudTop_" + i);
            go.layer = 0; // Default layer so CharacterController & FriendHerdFollower raycasts hit it
            go.transform.SetParent(_colliderRoot, false);
            go.transform.position = new Vector3(c.baseX, c.y + topOffset - topColliderThickness * 0.5f, c.baseZ);
            go.transform.rotation = c.rotation;

            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(
                Mathf.Max(1.5f, b.size.x * c.scale.x * topColliderFootprint),
                topColliderThickness,
                Mathf.Max(1.5f, b.size.z * c.scale.z * topColliderFootprint)
            );
            box.center = Vector3.zero;

            _colliderTransforms[i] = go.transform;
            _colliders[i] = box;

            if (_playerCC != null)
            {
                Physics.IgnoreCollision(_playerCC, box, true);
                _ignoredByPlayer[i] = true;
            }
        }
    }

    private static float WrapAround(float worldCoord, float centerCoord, float size, float halfSize)
    {
        float delta = worldCoord - centerCoord;
        delta = Mathf.Repeat(delta + halfSize, size) - halfSize;
        return centerCoord + delta;
    }

    private static Mesh[] BuildProceduralCloudVariants()
    {
        // 4 varied cartoon puff clusters (each puff: center xyz, radii xyz)
        Vector4[][] specs =
        {
            // Classic billowy cumulus
            new[]
            {
                new Vector4(0.0f, 0.10f, 0.0f, 0.55f),
                new Vector4(-0.48f, -0.02f, 0.08f, 0.38f),
                new Vector4(0.50f, -0.04f, -0.06f, 0.40f),
                new Vector4(-0.18f, 0.24f, -0.15f, 0.36f),
                new Vector4(0.22f, 0.18f, 0.18f, 0.34f),
            },
            // Wide wispy flat-bottom cloud
            new[]
            {
                new Vector4(-0.62f, -0.05f, 0.0f, 0.34f),
                new Vector4(-0.22f, 0.12f, 0.06f, 0.44f),
                new Vector4(0.24f, 0.08f, -0.05f, 0.42f),
                new Vector4(0.65f, -0.06f, 0.04f, 0.30f),
                new Vector4(0.02f, 0.02f, 0.22f, 0.32f),
            },
            // Compact double-dome puff
            new[]
            {
                new Vector4(-0.25f, 0.08f, 0.0f, 0.46f),
                new Vector4(0.30f, 0.02f, 0.08f, 0.42f),
                new Vector4(0.02f, 0.22f, -0.12f, 0.38f),
                new Vector4(-0.08f, -0.04f, 0.26f, 0.32f),
            },
            // Asymmetric festival cluster
            new[]
            {
                new Vector4(0.0f, 0.14f, 0.0f, 0.50f),
                new Vector4(-0.46f, 0.0f, -0.12f, 0.38f),
                new Vector4(0.42f, 0.06f, 0.14f, 0.36f),
                new Vector4(0.18f, -0.05f, -0.26f, 0.32f),
                new Vector4(-0.20f, -0.04f, 0.24f, 0.30f),
                new Vector4(0.68f, -0.08f, 0.0f, 0.25f),
            },
        };

        var result = new Mesh[specs.Length];
        for (int i = 0; i < specs.Length; i++)
        {
            result[i] = BuildPuffClusterMesh("CartoonCloud3D_" + (i + 1), specs[i]);
        }
        return result;
    }

    private static Mesh BuildPuffClusterMesh(string name, Vector4[] puffs)
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var tris = new List<int>();

        const int segU = 10;
        const int segV = 6;

        for (int p = 0; p < puffs.Length; p++)
        {
            Vector3 center = new Vector3(puffs[p].x, puffs[p].y, puffs[p].z);
            float r = puffs[p].w;
            Vector3 radii = new Vector3(r * 1.15f, r * 0.68f, r * 0.95f);

            int baseVert = verts.Count;
            for (int iv = 0; iv <= segV; iv++)
            {
                float vFrac = (float)iv / segV;
                float phi = vFrac * Mathf.PI;
                float sinPhi = Mathf.Sin(phi);
                float cosPhi = Mathf.Cos(phi);

                for (int iu = 0; iu <= segU; iu++)
                {
                    float uFrac = (float)iu / segU;
                    float theta = uFrac * Mathf.PI * 2f;
                    float x = sinPhi * Mathf.Cos(theta);
                    float y = cosPhi;
                    float z = sinPhi * Mathf.Sin(theta);

                    // Gently flatten underside for classic cartoon cloud silhouette
                    float yFlat = y < 0f ? y * 0.55f : y;
                    Vector3 localPos = new Vector3(x * radii.x, yFlat * radii.y, z * radii.z);
                    verts.Add(center + localPos);
                    norms.Add(new Vector3(x, y, z).normalized);
                }
            }

            int ring = segU + 1;
            for (int iv = 0; iv < segV; iv++)
            {
                for (int iu = 0; iu < segU; iu++)
                {
                    int a = baseVert + iv * ring + iu;
                    int b = a + ring;
                    int c = b + 1;
                    int d = a + 1;

                    tris.Add(a);
                    tris.Add(b);
                    tris.Add(d);

                    tris.Add(d);
                    tris.Add(b);
                    tris.Add(c);
                }
            }
        }

        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
