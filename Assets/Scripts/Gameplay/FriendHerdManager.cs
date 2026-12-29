using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Manages the player's crowd ("multitud / rebaño") of collected friends:
/// - Flocking steering: cohesion toward organized sunflower/phyllotaxis slots around/behind the player,
///   separation so friends never overlap, and light alignment with player movement.
/// - Each friend has individual speed (70%-85% of player walk/run speed); lags when player sprints
///   and always catches up into an organized dancing crowd when player slows or stops.
/// - Off-camera catch-up if >45m away (never teleports on-screen) and gentle speed boost past 25m.
/// - Broadcasts player jumps and trampoline bounces with a distance-based 0.05-0.30s wave delay.
/// </summary>
public class FriendHerdManager : MonoBehaviour
{
    public static FriendHerdManager Instance { get; private set; }

    private const float GoldenAngleRad = 2.39996323f; // ~137.508 degrees

    [Header("Flocking & Crowd")]
    [SerializeField] private float minSpeedRatio = 0.70f;
    [SerializeField] private float maxSpeedRatio = 0.85f;
    [SerializeField] private float separationRadius = 1.35f;
    [SerializeField] private float separationWeight = 2.6f;
    [SerializeField] private float cohesionWeight = 1.8f;
    [SerializeField] private float alignmentWeight = 0.45f;
    [SerializeField] private float crowdFollowOffsetBehind = 2.0f;

    [Header("Organized Sunflower Idle")]
    [SerializeField] private float idleThresholdTime = 0.35f;
    [SerializeField] private float sunflowerBaseRadius = 1.35f;
    [SerializeField] private float sunflowerSpacing = 0.95f;

    [Header("Catch-Up (Never Visible Teleport)")]
    [SerializeField] private float farBoostDistance = 25f;
    [SerializeField] private float farBoostSpeedMultiplier = 1.25f;
    [SerializeField] private float offscreenRelocateDistance = 45f;
    [SerializeField] private float offscreenRelocateRange = 16f;

    [Header("Wave Jump & Asynchrony")]
    [SerializeField] private float minWaveDelay = 0.04f;
    [SerializeField] private float maxWaveDelay = 0.28f;
    [SerializeField] private float maxWaveDistance = 12f;
    [Tooltip("Minimum individual stable reaction delay per friend (seconds).")]
    [SerializeField] private float minPersonalJumpDelay = 0.04f;
    [Tooltip("Maximum individual stable reaction delay per friend (seconds).")]
    [SerializeField] private float maxPersonalJumpDelay = 0.25f;
    [Tooltip("Small extra per-jump timing jitter (seconds) so repeated jumps stay organic.")]
    [SerializeField] private float perJumpJitter = 0.035f;
    [Tooltip("Minimum individual jump height multiplier.")]
    [SerializeField] private float minJumpHeightMultiplier = 0.92f;
    [Tooltip("Maximum individual jump height multiplier.")]
    [SerializeField] private float maxJumpHeightMultiplier = 1.08f;

    [Header("Animation")]
    [Tooltip("Locomotion controller shared with player (MAIN_CHARACTER_THREE). Auto-detected from player if null.")]
    [SerializeField] private RuntimeAnimatorController followerLocomotionController;

    [Header("Ground Raycast")]
    [SerializeField] private LayerMask groundMask = ~((1 << 2) | (1 << 3) | (1 << 4) | (1 << 5));

    [Header("Join Burst VFX")]
    [SerializeField] private int joinBurstCountDesktop = 10;
    [SerializeField] private int joinBurstCountMobile = 8;

    private readonly List<FriendHerdFollower> _followers = new List<FriendHerdFollower>(32);
    private Transform _herdContainer;
    private PLAYER_CONTROLLER _player;
    private Camera _mainCamera;
    private float _idleTimer;
    private ParticleSystem _joinBurstPs;

    private static readonly Color[] FriendPalette =
    {
        new Color(1.00f, 0.42f, 0.62f),
        new Color(1.00f, 0.84f, 0.25f),
        new Color(0.40f, 0.86f, 0.98f),
        new Color(0.68f, 0.48f, 1.00f),
        new Color(1.00f, 0.58f, 0.25f),
        new Color(0.42f, 0.92f, 0.55f),
    };

    public int HerdCount => _followers.Count;
    public IReadOnlyList<FriendHerdFollower> Followers => _followers;
    public bool IsPlayerIdle => _idleTimer >= idleThresholdTime;
    public Vector3 PlayerPosition => _player != null ? _player.transform.position : Vector3.zero;
    public Vector3 PlayerForward => _player != null ? _player.transform.forward : Vector3.forward;
    public Vector3 PlayerMoveDirection => _player != null ? _player.MoveDirection : Vector3.zero;
    public float PlayerCurrentSpeed => _player != null ? _player.CurrentSpeed : 0f;
    public float PlayerWalkSpeed => _player != null ? _player.WalkSpeed : 4f;
    public float PlayerRunSpeed => _player != null ? _player.RunSpeed : 12f;
    public bool IsPlayerSprinting => _player != null && _player.IsSprinting;
    public float PlayerJumpHeight => _player != null ? _player.JumpHeight : 10.8f;
    public float PlayerGravityMultiplier => _player != null ? _player.GravityMultiplier : 3f;

    public float SeparationRadius => separationRadius;
    public float SeparationWeight => separationWeight;
    public float CohesionWeight => cohesionWeight;
    public float AlignmentWeight => alignmentWeight;
    public float FarBoostDistance => farBoostDistance;
    public float FarBoostSpeedMultiplier => farBoostSpeedMultiplier;
    public float OffscreenRelocateDistance => offscreenRelocateDistance;
    public float OffscreenRelocateRange => offscreenRelocateRange;

    public static FriendHerdManager GetOrCreate()
    {
        if (Instance != null)
            return Instance;

        Instance = FindFirstObjectByType<FriendHerdManager>();
        if (Instance != null)
            return Instance;

        var go = new GameObject("FriendHerdManager");
        Instance = go.AddComponent<FriendHerdManager>();
        return Instance;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        var containerGo = new GameObject("HerdContainer");
        _herdContainer = containerGo.transform;
        BuildJoinBurstParticles();
    }

    private void Start()
    {
        _mainCamera = Camera.main;
        ResolvePlayer();
    }

    private void OnDestroy()
    {
        if (_player != null)
        {
            _player.OnPlayerJumped -= HandlePlayerJumped;
            _player.OnPlayerBounced -= HandlePlayerBounced;
        }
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
            _player.OnPlayerJumped += HandlePlayerJumped;
            _player.OnPlayerBounced += HandlePlayerBounced;

            if (followerLocomotionController == null)
            {
                var pAnim = _player.GetComponentInChildren<Animator>();
                if (pAnim != null)
                    followerLocomotionController = pAnim.runtimeAnimatorController;
            }
        }
    }

    private void HandlePlayerJumped()
    {
        if (_player == null)
            return;

        BroadcastWaveJump(_player.VerticalVelocity);
    }

    private void HandlePlayerBounced(float heightMultiplier, int combo)
    {
        if (_player == null)
            return;

        BroadcastWaveJump(_player.VerticalVelocity);
    }

    private void BroadcastWaveJump(float launchVelocity)
    {
        Vector3 pPos = PlayerPosition;
        for (int i = 0; i < _followers.Count; i++)
        {
            var f = _followers[i];
            if (f == null)
                continue;

            float dist = Vector3.Distance(pPos, f.transform.position);
            float distNorm = Mathf.Clamp01(dist / Mathf.Max(1f, maxWaveDistance));
            float distDelay = Mathf.Lerp(minWaveDelay, maxWaveDelay, distNorm);
            float jitter = Random.Range(-perJumpJitter, perJumpJitter);
            float delay = Mathf.Max(0.02f, distDelay + f.PersonalJumpDelay + jitter);
            f.ScheduleWaveJump(delay, launchVelocity);
        }
    }

    private void Update()
    {
        if (_player == null)
        {
            ResolvePlayer();
            if (_player == null)
                return;
        }

        if (_mainCamera == null)
            _mainCamera = Camera.main;

        bool moving = _player.CurrentSpeed > 0.15f || !_player.IsGrounded;
        if (moving)
            _idleTimer = 0f;
        else
            _idleTimer += Time.deltaTime;
    }

    /// <summary>
    /// Computes an organized sunflower/phyllotaxis target slot around (when idle)
    /// or slightly behind (when moving) the player.
    /// </summary>
    public Vector3 GetSunflowerSlotPosition(int slotIndex, bool forIdle)
    {
        if (_player == null)
            return Vector3.zero;

        float r = sunflowerBaseRadius + sunflowerSpacing * Mathf.Sqrt(slotIndex + 1f);
        float baseYaw = _player.transform.eulerAngles.y * Mathf.Deg2Rad + Mathf.PI;
        float angle = baseYaw + slotIndex * GoldenAngleRad;

        Vector3 center = _player.transform.position;
        if (!forIdle)
        {
            Vector3 back = -_player.transform.forward;
            back.y = 0f;
            if (back.sqrMagnitude > 0.001f)
                center += back.normalized * crowdFollowOffsetBehind;
        }

        return center + new Vector3(Mathf.Sin(angle) * r, 0f, Mathf.Cos(angle) * r);
    }

    /// <summary>
    /// Returns true if the world point is outside the main camera viewport (safe for off-camera catch-up).
    /// </summary>
    public bool IsPositionOffCamera(Vector3 worldPos)
    {
        if (_mainCamera == null)
            return false;

        Vector3 vp = _mainCamera.WorldToViewportPoint(worldPos);
        return vp.z < -0.5f || vp.x < -0.15f || vp.x > 1.15f || vp.y < -0.15f || vp.y > 1.15f;
    }

    public bool TryGetOffCameraCatchUpPoint(int slotIndex, out Vector3 point)
    {
        point = Vector3.zero;
        if (_player == null || _mainCamera == null)
            return false;

        Vector3 camBack = -_mainCamera.transform.forward;
        camBack.y = 0f;
        if (camBack.sqrMagnitude < 0.001f)
            camBack = -_player.transform.forward;
        camBack.Normalize();

        float lateralAngle = ((slotIndex % 7) - 3) * 14f * Mathf.Deg2Rad;
        Vector3 dir = Quaternion.Euler(0f, lateralAngle * Mathf.Rad2Deg, 0f) * camBack;
        Vector3 candidate = _player.transform.position + dir * offscreenRelocateRange;

        if (IsPositionOffCamera(candidate))
        {
            point = candidate;
            return true;
        }
        return false;
    }

    public void AddFriendToHerd(FriendNPC npc)
    {
        if (npc == null)
            return;

        if (npc.GetComponent<FriendHerdFollower>() != null)
            return;

        ResolvePlayer();

        if (_herdContainer != null)
        {
            npc.transform.SetParent(_herdContainer, true);
        }

        int slotIndex = _followers.Count;
        Color color = FriendPalette[slotIndex % FriendPalette.Length];
        float speedRatio = Random.Range(minSpeedRatio, maxSpeedRatio);
        float personalDelay = Random.Range(minPersonalJumpDelay, maxPersonalJumpDelay);
        float jumpHeightMul = Random.Range(minJumpHeightMultiplier, maxJumpHeightMultiplier);

        var follower = npc.gameObject.AddComponent<FriendHerdFollower>();
        follower.Initialize(this, slotIndex, followerLocomotionController, speedRatio, color, groundMask, personalDelay, jumpHeightMul);
        _followers.Add(follower);

        FloatingPlusOneUI.GetOrCreate().SpawnAtWorldPosition(npc.transform.position, "+1");
        EmitJoinBurst(npc.transform.position + Vector3.up * 1.4f, color);
    }

    private void BuildJoinBurstParticles()
    {
        var go = new GameObject("FriendJoinBurstVFX");
        go.transform.SetParent(transform, false);
        _joinBurstPs = go.AddComponent<ParticleSystem>();
        _joinBurstPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _joinBurstPs.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.34f);
        main.gravityModifier = 0.6f;
        main.maxParticles = 60;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = _joinBurstPs.emission;
        emission.enabled = false;

        var shape = _joinBurstPs.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.35f;

        var sizeOverLifetime = _joinBurstPs.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        AnimationCurve curve = new AnimationCurve(
            new Keyframe(0f, 0.4f),
            new Keyframe(0.25f, 1.15f),
            new Keyframe(1f, 0f)
        );
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, curve);

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        Shader urpUnlit = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (urpUnlit == null)
            urpUnlit = Shader.Find("Particles/Standard Unlit");
        if (urpUnlit == null)
            urpUnlit = Shader.Find("Sprites/Default");
        if (urpUnlit != null)
        {
            var mat = new Material(urpUnlit);
            mat.color = Color.white;
            renderer.sharedMaterial = mat;
        }
    }

    private void EmitJoinBurst(Vector3 worldPos, Color tint)
    {
        if (_joinBurstPs == null)
            return;

        _joinBurstPs.transform.position = worldPos;
        var main = _joinBurstPs.main;
        main.startColor = new ParticleSystem.MinMaxGradient(tint, Color.white);
        int count = Application.isMobilePlatform ? joinBurstCountMobile : joinBurstCountDesktop;
        _joinBurstPs.Emit(Mathf.Clamp(count, 4, 24));
    }
}

