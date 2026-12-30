using UnityEngine;

/// <summary>
/// Controls a single friend in the player's crowd ("multitud organizada de bailarines"):
/// - 0.4s joy hop on join.
/// - Flocking steering (cohesion toward sunflower slot, separation from neighbors, light alignment).
/// - Individual speed ratio (70%-85% of player walk/run speed); mirrors player walk/run/jump style
///   using the player's locomotion AnimatorController (MAIN_CHARACTER_THREE) while moving/jumping.
/// - Switches seamlessly to its original dance AnimatorController (with random phase offset)
///   when settled around the idle player.
/// - Wave jumps (0.05-0.30s delayed) and trampoline mushroom bounces.
/// </summary>
public class FriendHerdFollower : MonoBehaviour
{
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int IsGroundedHash = Animator.StringToHash("IsGrounded");
    private static readonly int MovementStateHash = Animator.StringToHash("MovementState");
    private static readonly int MovementXHash = Animator.StringToHash("MovementX");
    private static readonly int MovementZHash = Animator.StringToHash("MovementZ");
    private static readonly int CycleOffsetHash = Animator.StringToHash("CycleOffset");
    private static readonly int JumpStartHash = Animator.StringToHash("JumpStart");
    private static readonly int NearGroundHash = Animator.StringToHash("NearGround");
    private static readonly int VerticalVelocityHash = Animator.StringToHash("VerticalVelocity");

    [Header("Join & Motion")]
    [SerializeField] private float joyJumpDuration = 0.4f;
    [SerializeField] private float joyJumpHeight = 1.6f;
    [SerializeField] private float acceleration = 18f;
    [SerializeField] private float rotationSpeed = 12f;
    [SerializeField] private float settleDistance = 0.35f;

    [Header("Vertical / Jump")]
    [SerializeField] private float groundProbeHeight = 3.5f;
    [SerializeField] private float groundProbeDistance = 40f;
    [Tooltip("Individual stable jump reaction delay (seconds) for natural crowd asynchrony.")]
    [SerializeField] private float personalJumpDelay = 0.12f;
    [Tooltip("Individual jump height multiplier for subtle vertical variation.")]
    [SerializeField] private float jumpHeightMultiplier = 1.0f;
    [Tooltip("Minimum height above ground (meters) before an unintended drop plays airborne animation.")]
    [SerializeField] private float fallAnimMinHeight = 0.55f;
    [Tooltip("Seconds ungrounded before an unintended drop plays airborne animation.")]
    [SerializeField] private float airborneCoyoteTime = 0.16f;
    [Tooltip("Distance to ground (meters) while falling that triggers landing anticipation.")]
    [SerializeField] private float landAnticipateDistance = 1.5f;
    [Tooltip("Predicted time to impact (seconds) while falling that triggers landing anticipation.")]
    [SerializeField] private float landAnticipateTime = 0.16f;

    [Header("Flowers")]
    [SerializeField] private float flowerDropDistance = 2.4f;

    private FriendHerdManager _manager;
    private Animator _animator;
    private RuntimeAnimatorController _danceController;
    private RuntimeAnimatorController _locomotionController;
    private bool _usingDanceController;
    private bool _hasLocomotionParams;
    private bool _hasJumpStartParam;
    private bool _hasNearGroundParam;
    private bool _hasVerticalVelocityParam;
    private bool _pendingJumpTrigger;
    private float _ungroundedTimer;
    private float _dancePhaseOffset;
    private float _runCycleOffset;
    private float _smoothedAnimSpeed;

    private Transform _visualRoot;
    private Vector3 _baseVisualScale = Vector3.one;

    private int _slotIndex;
    private float _speedRatio = 0.78f;
    private Color _friendColor = Color.white;
    private LayerMask _groundMask;

    private bool _inJoyJump;
    private float _joinTimer;
    private bool _isGrounded = true;
    private float _verticalVelocity;
    private float _groundY;
    private Vector3 _velocityXZ;
    private float _flowerDistAccum;
    private float _waterDistAccum;
    private Vector3 _lastPos;
    private float _lastTrampolineTime = -10f;

    private bool _hasPendingWaveJump;
    private float _pendingWaveJumpTimer;
    private float _pendingWaveJumpVelocity;

    public int SlotIndex => _slotIndex;
    public Color FriendColor => _friendColor;
    public float PersonalJumpDelay => personalJumpDelay;
    public float JumpHeightMultiplier => jumpHeightMultiplier;

    public void Initialize(
        FriendHerdManager manager,
        int slotIndex,
        RuntimeAnimatorController locomotionController,
        float speedRatio,
        Color friendColor,
        LayerMask groundMask,
        float individualJumpDelay = 0.12f,
        float individualJumpHeightMul = 1.0f)
    {
        _manager = manager;
        _slotIndex = slotIndex;
        _locomotionController = locomotionController;
        _speedRatio = Mathf.Clamp(speedRatio, 0.65f, 0.90f);
        _friendColor = friendColor;
        _groundMask = groundMask;
        personalJumpDelay = Mathf.Max(0f, individualJumpDelay);
        jumpHeightMultiplier = Mathf.Clamp(individualJumpHeightMul, 0.75f, 1.30f);
        _dancePhaseOffset = Random.Range(0f, 1f);
        _groundY = transform.position.y;
        _lastPos = transform.position;

        // Disable solid colliders & CharacterController so crowd never blocks player or camera
        var cc = GetComponent<CharacterController>();
        if (cc != null)
            cc.enabled = false;

        var cols = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
        {
            if (!cols[i].isTrigger)
                cols[i].enabled = false;
        }

        _animator = GetComponentInChildren<Animator>();
        if (_animator != null)
        {
            _visualRoot = _animator.transform;
            _baseVisualScale = _visualRoot.localScale;
            _animator.applyRootMotion = false;
            _animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            // Preserve the NPC's original dance controller so they dance when settled idle
            _danceController = _animator.runtimeAnimatorController;
            SwitchToLocomotion();
        }

        _inJoyJump = true;
        _joinTimer = 0f;
        _isGrounded = false;
        _pendingJumpTrigger = true;
    }

    public void ScheduleWaveJump(float delay, float launchVelocity)
    {
        if (_inJoyJump)
            return;

        _hasPendingWaveJump = true;
        _pendingWaveJumpTimer = Mathf.Max(0.01f, delay);
        _pendingWaveJumpVelocity = launchVelocity * Mathf.Sqrt(Mathf.Max(0.5f, jumpHeightMultiplier));
    }

    public void TriggerTrampolineBounce(float heightMultiplier)
    {
        if (Time.time - _lastTrampolineTime < 0.2f)
            return;

        _lastTrampolineTime = Time.time;
        SwitchToLocomotion();

        float baseJumpHeight = _manager != null ? _manager.PlayerJumpHeight : 10.8f;
        float gravMult = _manager != null ? _manager.PlayerGravityMultiplier : 3f;
        float g = Mathf.Abs(Physics.gravity.y) * gravMult;
        _verticalVelocity = Mathf.Sqrt(2f * (baseJumpHeight * heightMultiplier) * g);
        _isGrounded = false;
        _pendingJumpTrigger = true;

        if (_visualRoot != null)
        {
            _visualRoot.localScale = new Vector3(
                _baseVisualScale.x * 0.9f,
                _baseVisualScale.y * 1.2f,
                _baseVisualScale.z * 0.9f
            );
        }
    }

    private void SwitchToLocomotion()
    {
        if (_animator == null || _locomotionController == null)
            return;

        if (!_usingDanceController && _animator.runtimeAnimatorController == _locomotionController)
            return;

        _animator.runtimeAnimatorController = _locomotionController;
        _usingDanceController = false;
        CacheLocomotionParameters(_animator);
        if (_hasLocomotionParams)
            _animator.SetFloat(CycleOffsetHash, _runCycleOffset);
    }

    private void SwitchToDance()
    {
        if (_animator == null || _danceController == null || _usingDanceController)
            return;

        _animator.runtimeAnimatorController = _danceController;
        _usingDanceController = true;
        _hasLocomotionParams = false;

        // Play default dance state with a randomized phase offset so the crowd dances organically
        _animator.Play(0, 0, _dancePhaseOffset);
    }

    private void Update()
    {
        if (_manager == null)
            return;

        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        if (_visualRoot != null)
        {
            _visualRoot.localScale = Vector3.Lerp(_visualRoot.localScale, _baseVisualScale, 12f * dt);
        }

        // 1) Initial 0.4s joy hop when joining
        if (_inJoyJump)
        {
            _joinTimer += dt;
            float t = Mathf.Clamp01(_joinTimer / Mathf.Max(0.05f, joyJumpDuration));
            float hopOffset = Mathf.Sin(t * Mathf.PI) * joyJumpHeight;
            Vector3 p = transform.position;
            p.y = _groundY + hopOffset;
            transform.position = p;

            Vector3 toPlayer = _manager.PlayerPosition - transform.position;
            toPlayer.y = 0f;
            if (toPlayer.sqrMagnitude > 0.01f)
            {
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    Quaternion.LookRotation(toPlayer.normalized),
                    rotationSpeed * dt
                );
            }

            float joyDist = Mathf.Max(0f, p.y - _groundY);
            bool joyNear = t > 0.7f && joyDist <= landAnticipateDistance;
            UpdateLocomotionAnimator(0f, false, 4, joyNear, t < 0.5f ? 8f : -8f);

            if (t >= 1f)
            {
                _inJoyJump = false;
                _isGrounded = true;
                _verticalVelocity = 0f;
                p.y = _groundY;
                transform.position = p;
            }
            return;
        }

        Vector3 currentPos = transform.position;
        Vector3 playerPos = _manager.PlayerPosition;
        float distToPlayer = Vector3.Distance(
            new Vector3(currentPos.x, 0f, currentPos.z),
            new Vector3(playerPos.x, 0f, playerPos.z)
        );

        // 2) Off-camera catch-up only if very far (>45m) AND currently off-camera (never visible teleport)
        if (distToPlayer > _manager.OffscreenRelocateDistance && _manager.IsPositionOffCamera(currentPos))
        {
            if (_manager.TryGetOffCameraCatchUpPoint(_slotIndex, out Vector3 catchUpPt))
            {
                currentPos.x = catchUpPt.x;
                currentPos.z = catchUpPt.z;
                SampleGroundHeight(currentPos);
                currentPos.y = _groundY;
                transform.position = currentPos;
                _lastPos = currentPos;
                _velocityXZ = Vector3.zero;
                return;
            }
        }

        // 3) Flocking steering: cohesion to sunflower slot + separation + light alignment
        bool playerIdle = _manager.IsPlayerIdle;
        Vector3 slotPos = _manager.GetSunflowerSlotPosition(_slotIndex, playerIdle);
        Vector3 toSlot = new Vector3(slotPos.x - currentPos.x, 0f, slotPos.z - currentPos.z);
        float distToSlot = toSlot.magnitude;

        Vector3 cohesion = distToSlot > 0.05f ? toSlot.normalized * Mathf.Clamp01(distToSlot / 1.5f) : Vector3.zero;
        Vector3 separation = ComputeSeparation(currentPos);
        Vector3 alignment = playerIdle ? Vector3.zero : _manager.PlayerMoveDirection;
        alignment.y = 0f;

        Vector3 steer =
            cohesion * _manager.CohesionWeight +
            separation * _manager.SeparationWeight +
            alignment * _manager.AlignmentWeight;
        steer.y = 0f;

        // Individual max speed (70%-85% of player walk or run speed, matching player's gait)
        bool shouldRun = _manager.IsPlayerSprinting || distToSlot > 4.5f;
        float baseTargetSpeed = shouldRun
            ? _manager.PlayerRunSpeed * _speedRatio
            : _manager.PlayerWalkSpeed * _speedRatio;

        if (distToPlayer > _manager.FarBoostDistance)
        {
            baseTargetSpeed = _manager.PlayerRunSpeed * _manager.FarBoostSpeedMultiplier;
        }

        var waterMgr = WaterRippleManager.Instance;
        if (waterMgr != null && waterMgr.IsInWater(currentPos, _isGrounded))
        {
            baseTargetSpeed *= waterMgr.WaterSpeedMultiplier;
        }

        bool settledIdle = playerIdle && _isGrounded && distToSlot <= settleDistance && separation.sqrMagnitude < 0.04f;

        if (settledIdle)
        {
            _velocityXZ = Vector3.Lerp(_velocityXZ, Vector3.zero, acceleration * dt);
        }
        else if (steer.sqrMagnitude > 0.001f)
        {
            Vector3 desiredVel = steer.normalized * baseTargetSpeed;
            // Smooth arrival near slot when player is idle
            if (playerIdle && distToSlot < 1.5f)
            {
                desiredVel *= Mathf.Clamp01(distToSlot / 1.5f);
            }
            _velocityXZ = Vector3.MoveTowards(_velocityXZ, desiredVel, acceleration * dt);
        }
        else
        {
            _velocityXZ = Vector3.Lerp(_velocityXZ, Vector3.zero, acceleration * dt);
        }

        currentPos.x += _velocityXZ.x * dt;
        currentPos.z += _velocityXZ.z * dt;

        float horizSpeed = _velocityXZ.magnitude;
        if (horizSpeed > 0.15f)
        {
            Quaternion targetRot = Quaternion.LookRotation(_velocityXZ.normalized);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotationSpeed * dt);
        }
        else if (settledIdle)
        {
            // Face gently toward the player while dancing in the organized circle
            Vector3 toP = playerPos - currentPos;
            toP.y = 0f;
            if (toP.sqrMagnitude > 0.01f)
            {
                transform.rotation = Quaternion.Slerp(
                    transform.rotation,
                    Quaternion.LookRotation(toP.normalized),
                    rotationSpeed * 0.5f * dt
                );
            }
        }

        // 4) Ground probe
        SampleGroundHeight(currentPos);

        // 5) Delayed wave jump
        if (_hasPendingWaveJump)
        {
            _pendingWaveJumpTimer -= dt;
            if (_pendingWaveJumpTimer <= 0f)
            {
                _hasPendingWaveJump = false;
                if (_isGrounded)
                {
                    SwitchToLocomotion();
                    _verticalVelocity = _pendingWaveJumpVelocity;
                    _isGrounded = false;
                    _pendingJumpTrigger = true;
                    if (_visualRoot != null)
                    {
                        _visualRoot.localScale = new Vector3(
                            _baseVisualScale.x * 0.92f,
                            _baseVisualScale.y * 1.16f,
                            _baseVisualScale.z * 0.92f
                        );
                    }
                }
            }
        }

        // 6) Vertical physics (same gravity curve as PLAYER_CONTROLLER)
        float gravMult = _manager.PlayerGravityMultiplier;
        if (!_isGrounded)
        {
            _verticalVelocity += Physics.gravity.y * gravMult * dt;
            currentPos.y += _verticalVelocity * dt;
            if (currentPos.y <= _groundY && _verticalVelocity <= 0f)
            {
                currentPos.y = _groundY;
                _verticalVelocity = 0f;
                _isGrounded = true;
                if (_visualRoot != null)
                {
                    _visualRoot.localScale = new Vector3(
                        _baseVisualScale.x * 1.12f,
                        _baseVisualScale.y * 0.85f,
                        _baseVisualScale.z * 1.12f
                    );
                }
                if (waterMgr != null && waterMgr.IsFeetAtWaterHeight(currentPos))
                {
                    waterMgr.SpawnRipple(currentPos, 1.1f, false);
                    waterMgr.EmitSplash(currentPos, 0.95f, true, false);
                }
            }
        }
        else
        {
            currentPos.y = Mathf.Lerp(currentPos.y, _groundY, 16f * dt);
        }

        transform.position = currentPos;

        // 7) Friend flower trail
        if (_isGrounded)
        {
            float moved = Vector2.Distance(new Vector2(currentPos.x, currentPos.z), new Vector2(_lastPos.x, _lastPos.z));
            _flowerDistAccum += moved;
            if (_flowerDistAccum >= flowerDropDistance)
            {
                _flowerDistAccum = 0f;
                if (FlowerBloomManager.Instance != null)
                {
                    FlowerBloomManager.Instance.TrySpawnFriendFlower(currentPos, _friendColor);
                }
            }

            if (waterMgr != null && waterMgr.IsInWater(currentPos, true) && horizSpeed > 0.35f)
            {
                _waterDistAccum += moved;
                if (_waterDistAccum >= 0.95f)
                {
                    _waterDistAccum = 0f;
                    float strength = shouldRun ? 0.85f : 0.55f;
                    waterMgr.SpawnRipple(currentPos, strength, false);
                    bool friendRunning = horizSpeed > (_manager != null ? _manager.PlayerWalkSpeed * 1.15f : 4.5f);
                    waterMgr.EmitSplash(currentPos, strength, false, false, friendRunning);
                }
            }
        }
        _lastPos = currentPos;

        // 8) Animator: dance when settled idle around player, otherwise same locomotion/jump as player
        if (settledIdle && horizSpeed < 0.15f && _danceController != null)
        {
            SwitchToDance();
        }
        else
        {
            SwitchToLocomotion();
            int moveState;
            float runThreshold = _manager.PlayerRunSpeed * _speedRatio * 0.72f;
            if (!_isGrounded)
                moveState = _verticalVelocity > 0f ? 4 : 5;
            else if (horizSpeed < 0.15f)
                moveState = 0;
            else if (shouldRun && horizSpeed >= runThreshold)
                moveState = _manager.IsPlayerSprinting ? 3 : 2;
            else
                moveState = 1;

            float heightAboveGround = Mathf.Max(0f, currentPos.y - _groundY);
            bool animGrounded = _isGrounded;
            if (!_isGrounded)
            {
                _ungroundedTimer += dt;
            }
            else
            {
                if (heightAboveGround > fallAnimMinHeight)
                {
                    _ungroundedTimer += dt;
                    if (_ungroundedTimer >= airborneCoyoteTime)
                        animGrounded = false;
                }
                else
                {
                    _ungroundedTimer = 0f;
                }
            }
            bool nearGround = animGrounded;
            if (!animGrounded && _verticalVelocity < -0.5f)
            {
                float predicted = heightAboveGround / Mathf.Max(1f, -_verticalVelocity);
                nearGround = heightAboveGround <= landAnticipateDistance || predicted <= landAnticipateTime;
            }
            UpdateLocomotionAnimator(horizSpeed, animGrounded, moveState, nearGround, _verticalVelocity);
        }
    }

    private Vector3 ComputeSeparation(Vector3 myPos)
    {
        Vector3 sep = Vector3.zero;
        var list = _manager.Followers;
        float sepRad = _manager.SeparationRadius;
        float sepRadSq = sepRad * sepRad;

        for (int i = 0; i < list.Count; i++)
        {
            var other = list[i];
            if (other == null || other == this)
                continue;

            Vector3 diff = myPos - other.transform.position;
            diff.y = 0f;
            float dSq = diff.sqrMagnitude;
            if (dSq > 0.0001f && dSq < sepRadSq)
            {
                float d = Mathf.Sqrt(dSq);
                sep += (diff / d) * ((sepRad - d) / sepRad);
            }
        }

        // Also keep a small personal buffer from the player so nobody clips through them
        Vector3 fromPlayer = myPos - _manager.PlayerPosition;
        fromPlayer.y = 0f;
        float pDistSq = fromPlayer.sqrMagnitude;
        const float playerBuffer = 1.05f;
        if (pDistSq > 0.0001f && pDistSq < playerBuffer * playerBuffer)
        {
            float d = Mathf.Sqrt(pDistSq);
            sep += (fromPlayer / d) * ((playerBuffer - d) / playerBuffer) * 1.4f;
        }

        return sep;
    }

    private void SampleGroundHeight(Vector3 pos)
    {
        Vector3 origin = new Vector3(pos.x, Mathf.Max(pos.y, _groundY) + groundProbeHeight, pos.z);
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, groundProbeDistance, _groundMask, QueryTriggerInteraction.Ignore))
        {
            _groundY = hit.point.y;
        }
    }

    private void UpdateLocomotionAnimator(float speed, bool isGrounded, int movementState, bool nearGround = true, float verticalVel = 0f)
    {
        if (_animator == null || !_animator.enabled || !_hasLocomotionParams)
            return;

        // Normalize against this friend's run speed with light damping so minor steering dips never jitter Walk/Sprint
        float maxRun = Mathf.Max(0.1f, _manager.PlayerRunSpeed * _speedRatio);
        float targetNorm = Mathf.Clamp01(speed / maxRun);
        _smoothedAnimSpeed = Mathf.MoveTowards(_smoothedAnimSpeed, targetNorm, 6f * Time.deltaTime);
        _animator.SetFloat(SpeedHash, _smoothedAnimSpeed);
        _animator.SetBool(IsGroundedHash, isGrounded);
        _animator.SetInteger(MovementStateHash, movementState);
        _animator.SetFloat(MovementXHash, 0f);
        _animator.SetFloat(MovementZHash, _smoothedAnimSpeed);
        if (_hasNearGroundParam) _animator.SetBool(NearGroundHash, nearGround);
        if (_hasVerticalVelocityParam) _animator.SetFloat(VerticalVelocityHash, verticalVel);
        if (_pendingJumpTrigger)
        {
            _pendingJumpTrigger = false;
            if (_hasJumpStartParam) _animator.SetTrigger(JumpStartHash);
        }
    }

    private void CacheLocomotionParameters(Animator anim)
    {
        _hasLocomotionParams = false;
        _hasJumpStartParam = false;
        _hasNearGroundParam = false;
        _hasVerticalVelocityParam = false;
        if (anim == null || anim.runtimeAnimatorController == null)
            return;

        var pars = anim.parameters;
        for (int i = 0; i < pars.Length; i++)
        {
            int h = pars[i].nameHash;
            if (h == SpeedHash) _hasLocomotionParams = true;
            else if (h == JumpStartHash) _hasJumpStartParam = true;
            else if (h == NearGroundHash) _hasNearGroundParam = true;
            else if (h == VerticalVelocityHash) _hasVerticalVelocityParam = true;
        }
    }
}
