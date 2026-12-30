using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Third-person player controller: WASD (camera-relative), Shift to run, Space / Touch to jump.
/// Uses CharacterController and drives Animator (Speed, IsGrounded, MovementState, MovementX/Z,
/// JumpStart, NearGround, VerticalVelocity).
/// Extended cleanly for trampoline mushroom bounce curves, squash & stretch, ground-stick on hills,
/// and gameplay events.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PLAYER_CONTROLLER : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField] private float walkSpeed = 3f;
    [SerializeField] private float runSpeed = 6f;
    [SerializeField] private float rotationSmoothSpeed = 10f;

    [Header("Natural Turning")]
    [Tooltip("Body-pivot angular turn speed in degrees/sec while running.")]
    [SerializeField] private float turnSpeedDegPerSec = 580f;
    [Tooltip("Subtle visual bank/lean angle (deg) when turning sharply.")]
    [SerializeField] private float maxTurnLeanDeg = 8f;
    [SerializeField] private float leanSmoothSpeed = 9f;

    [Header("Movement Basis Lock")]
    [Tooltip("Lock movement reference yaw while move input is held so lateral/diagonal running moves in a straight line.")]
    [SerializeField] private bool lockMovementBasisWhileHeld = true;
    [Tooltip("Input direction change (degrees) that refreshes the locked movement basis.")]
    [SerializeField] private float basisReleaseAngleDeg = 45f;

    [Header("Gravity")]
    [SerializeField] private float gravityMultiplier = 2f;

    [Header("Ground Stick & Anti-False-Jump")]
    [Tooltip("Downward stick velocity while grounded so running downhill stays glued to slopes.")]
    [SerializeField] private float groundStickVelocity = 6f;
    [Tooltip("Max downhill step-down snap distance (meters) when cresting a slope without jumping.")]
    [SerializeField] private float stepDownDistance = 0.65f;
    [Tooltip("Seconds ungrounded before an unintended fall triggers airborne animation.")]
    [SerializeField] private float airborneCoyoteTime = 0.16f;
    [Tooltip("Minimum height above ground (meters) required to trigger airborne animation without an explicit jump.")]
    [SerializeField] private float fallAnimMinHeight = 0.55f;
    [Tooltip("Layer mask for ground proximity SphereCast (ignores IgnoreRaycast/UI/Water).")]
    [SerializeField] private LayerMask groundProbeMask = ~((1 << 2) | (1 << 3) | (1 << 4) | (1 << 5));

    [Header("Jump & Landing Anticipation")]
    [Tooltip("Allow jump when grounded (Spacebar / Touch button).")]
    [SerializeField] private bool enableJump = true;
    [Tooltip("Jump height in meters. Initial upward velocity is derived from this and gravity.")]
    [SerializeField] private float jumpHeight = 10.8f;
    [Tooltip("Distance to ground (meters) while falling that triggers the landing anticipation animation.")]
    [SerializeField] private float landAnticipateDistance = 1.5f;
    [Tooltip("Predicted time to impact (seconds) while falling that triggers the landing anticipation animation.")]
    [SerializeField] private float landAnticipateTime = 0.16f;

    [Header("Animation")]
    [Tooltip("Optional. Auto-finds on this object or in children if not set.")]
    [SerializeField] private Animator animator;

    [Header("Input Mode")]
    [SerializeField] private bool useMouseInput = false;
    [SerializeField] private float mouseXSensitivity = 1f;
    [SerializeField] private float mouseYSensitivity = 1f;
    [SerializeField] private bool invertVerticalMovement = false;

    [Header("Squash & Stretch")]
    [SerializeField] private float squashRecoverSpeed = 12f;

    [Header("Debug")]
    [SerializeField] private bool debugAnimator = false;

    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int IsGroundedHash = Animator.StringToHash("IsGrounded");
    private static readonly int MovementStateHash = Animator.StringToHash("MovementState");
    private static readonly int MovementXHash = Animator.StringToHash("MovementX");
    private static readonly int MovementZHash = Animator.StringToHash("MovementZ");
    private static readonly int JumpStartHash = Animator.StringToHash("JumpStart");
    private static readonly int NearGroundHash = Animator.StringToHash("NearGround");
    private static readonly int VerticalVelocityHash = Animator.StringToHash("VerticalVelocity");

    private CharacterController _controller;
    private Camera _camera;
    private PLAYER_CAMERA_CONTROLLER _cameraController;
    private Quaternion _baseVisualLocalRot = Quaternion.identity;
    private float _currentLeanDeg;
    private bool _hasLockedMoveYaw;
    private float _lockedMoveYaw;
    private Vector2 _lockedInputDir;
    private InputSystem_Actions _input;
    private Vector2 _moveInput;
    private bool _sprintHeld;
    private Vector3 _moveDirection;
    private float _verticalVelocity;
    private float _currentSpeed;
    private bool _jumpRequested;
    private float _lastJumpPressTime = -10f;

    // Ground stick & anti-false-airborne state
    private readonly RaycastHit[] _groundHits = new RaycastHit[8];
    private bool _animGrounded = true;
    private bool _wasAnimGrounded = true;
    private bool _explicitJumpActive;
    private float _jumpGraceTimer;
    private float _ungroundedTimer;
    private float _distToGround;
    private bool _pendingJumpTrigger;
    private bool _hasJumpStartParam;
    private bool _hasNearGroundParam;
    private bool _hasVerticalVelocityParam;
    private bool _trackTelemetry;
    private float _telemetryTimer;

    // Trampoline bounce state
    private bool _isBouncing;
    private int _bounceCombo;
    private float _lastBounceTime = -10f;
    private float _bounceAirControl = 0.75f;
    private float _bounceApexGravityScale = 0.5f;
    private float _bounceApexWindow = 0.2f;
    private float _bounceFallGravityScale = 1.3f;
    private float _apexTimer;
    private float _animFreezeTimer;
    private bool _wasGrounded = true;

    // Shallow lagoon water state
    private bool _isInWater;
    private float _waterRippleDistAccum;
    private Vector3 _lastWaterPos;
    private bool _hasLastWaterPos;

    // Visual squash/stretch (applied to animator child only, never to CharacterController root)
    private Transform _visualRoot;
    private Vector3 _baseVisualScale = Vector3.one;

    public enum MovementState
    {
        Idle = 0,
        Walking = 1,
        Running = 2,
        Sprinting = 3,
        Jumping = 4,
        Falling = 5
    }

    private MovementState _currentMovementState;
    public MovementState CurrentMovementState => _currentMovementState;
    public float CurrentSpeed => _currentSpeed;
    public float WalkSpeed => walkSpeed;
    public float RunSpeed => runSpeed;
    public bool IsSprinting => _sprintHeld;
    public Vector3 MoveDirection => _moveDirection;
    public Vector2 RawMoveInput => _moveInput;
    public static bool InputBlocked { get; set; }
    public bool IsGrounded { get; private set; } = true;
    public bool AnimGrounded => _animGrounded;
    public float DistanceToGround => _distToGround;
    public float VerticalVelocity => _verticalVelocity;
    public float JumpHeight => jumpHeight;
    public float GravityMultiplier => gravityMultiplier;
    public bool IsBouncing => _isBouncing;
    public int BounceCombo => _bounceCombo;
    public bool IsInWater => _isInWater;

    public event Action OnPlayerJumped;
    public event Action<float, int> OnPlayerBounced;
    public event Action<float> OnPlayerLanded;

    private float _debugLogTimer;

    private void Awake()
    {
        _controller = GetComponent<CharacterController>();
        _camera = Camera.main;
        _input = new InputSystem_Actions();
        _trackTelemetry = !string.IsNullOrEmpty(Application.absoluteURL) &&
                          Application.absoluteURL.IndexOf("debugTrack=1", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void Start()
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
            if (animator == null)
                animator = GetComponentInChildren<Animator>();
        }

        if (animator != null)
        {
            if (!animator.enabled)
                animator.enabled = true;
            animator.applyRootMotion = false;

            if (animator.transform != transform)
            {
                _visualRoot = animator.transform;
                _baseVisualScale = _visualRoot.localScale;
                _baseVisualLocalRot = _visualRoot.localRotation;
            }

            CacheOptionalAnimatorParams();

            animator.SetFloat(SpeedHash, 0f);
            animator.SetBool(IsGroundedHash, true);
            animator.SetInteger(MovementStateHash, 0);
            animator.SetFloat(MovementXHash, 0f);
            animator.SetFloat(MovementZHash, 0f);
            if (_hasNearGroundParam) animator.SetBool(NearGroundHash, true);
            if (_hasVerticalVelocityParam) animator.SetFloat(VerticalVelocityHash, 0f);
        }

        if (debugAnimator)
        {
            if (animator == null)
                Debug.LogWarning("[PLAYER_CONTROLLER] Animator not found on " + gameObject.name);
            else
                Debug.Log("[PLAYER_CONTROLLER] Animator found and enabled: " + animator.gameObject.name);
        }
    }

    private void CacheOptionalAnimatorParams()
    {
        _hasJumpStartParam = false;
        _hasNearGroundParam = false;
        _hasVerticalVelocityParam = false;
        if (animator == null || animator.runtimeAnimatorController == null) return;

        var pars = animator.parameters;
        for (int i = 0; i < pars.Length; i++)
        {
            int h = pars[i].nameHash;
            if (h == JumpStartHash) _hasJumpStartParam = true;
            else if (h == NearGroundHash) _hasNearGroundParam = true;
            else if (h == VerticalVelocityHash) _hasVerticalVelocityParam = true;
        }
    }

    private void OnEnable()
    {
        _input?.Enable();
        if (_input != null)
        {
            _input.Player.Move.performed += OnMove;
            _input.Player.Move.canceled += OnMove;
            _input.Player.Sprint.performed += OnSprint;
            _input.Player.Sprint.canceled += OnSprint;
            _input.Player.Jump.performed += OnJump;
        }
    }

    private void OnDisable()
    {
        if (_input != null)
        {
            _input.Player.Move.performed -= OnMove;
            _input.Player.Move.canceled -= OnMove;
            _input.Player.Sprint.performed -= OnSprint;
            _input.Player.Sprint.canceled -= OnSprint;
            _input.Player.Jump.performed -= OnJump;
            _input.Disable();
        }
    }

    private void OnMove(InputAction.CallbackContext ctx)
    {
        _moveInput = ctx.ReadValue<Vector2>();
        if (_moveInput.magnitude < 0.01f)
            _moveInput = Vector2.zero;
    }

    private void OnSprint(InputAction.CallbackContext ctx)
    {
        _sprintHeld = ctx.ReadValueAsButton();
    }

    private void OnJump(InputAction.CallbackContext ctx)
    {
        if (ctx.performed)
        {
            _jumpRequested = true;
            _lastJumpPressTime = Time.time;
        }
    }

    /// <summary>
    /// Triggered by TrampolineMushroom when the player contacts a large mushroom cap.
    /// Supports timed jump bonus (3.5x), combo (+15% up to maxCombo then reset),
    /// apex float, fast fall, air control, squash/stretch, and 50ms animation-only freeze.
    /// </summary>
    public bool TryTrampolineBounce(
        float baseMultiplier,
        float timedJumpMultiplier,
        float timedJumpWindow,
        float comboBonusPerBounce,
        int maxCombo,
        float airControl,
        float apexGravityScale,
        float apexWindow,
        float fallGravityScale,
        float animFreezeDuration)
    {
        if (Time.time - _lastBounceTime < 0.18f)
            return false;

        _lastBounceTime = Time.time;

        // Combo progression: 1 (+0%), 2 (+15%), 3 (+30%), then resets to 1
        if (_isBouncing && _bounceCombo < maxCombo)
            _bounceCombo++;
        else
            _bounceCombo = 1;

        bool timedJump = _jumpRequested || (Time.time - _lastJumpPressTime <= timedJumpWindow);
        float chosenBase = timedJump ? timedJumpMultiplier : baseMultiplier;
        float comboFactor = 1f + (_bounceCombo - 1) * comboBonusPerBounce;
        float effectiveMultiplier = chosenBase * comboFactor;

        _bounceAirControl = Mathf.Clamp(airControl, 0.2f, 1f);
        _bounceApexGravityScale = Mathf.Clamp(apexGravityScale, 0.2f, 1f);
        _bounceApexWindow = Mathf.Max(0f, apexWindow);
        _bounceFallGravityScale = Mathf.Max(1f, fallGravityScale);
        _apexTimer = 0f;
        _isBouncing = true;
        _jumpRequested = false;

        _explicitJumpActive = true;
        _jumpGraceTimer = 0.12f;
        _animGrounded = false;
        _ungroundedTimer = 0f;
        _pendingJumpTrigger = true;

        _verticalVelocity = Mathf.Sqrt(2f * (jumpHeight * effectiveMultiplier) * Mathf.Abs(Physics.gravity.y) * gravityMultiplier);

        // Launch stretch: Y=1.2, XZ=0.9
        ApplyVisualScale(0.9f, 1.2f, 0.9f);

        // Freeze only character animation for ~50ms (never Time.timeScale)
        if (animator != null && animFreezeDuration > 0f)
        {
            _animFreezeTimer = animFreezeDuration;
            animator.speed = 0f;
        }

        OnPlayerBounced?.Invoke(effectiveMultiplier, _bounceCombo);
        return true;
    }

    private void ApplyVisualScale(float sx, float sy, float sz)
    {
        if (_visualRoot == null)
            return;

        _visualRoot.localScale = new Vector3(
            _baseVisualScale.x * sx,
            _baseVisualScale.y * sy,
            _baseVisualScale.z * sz
        );
    }

    private Vector2 GetMouseInputVector()
    {
        if (!useMouseInput || Mouse.current == null)
            return _moveInput;

        Vector2 delta = Mouse.current.delta.ReadValue();
        Vector2 scaled = new Vector2(delta.x * mouseXSensitivity, delta.y * mouseYSensitivity);
        if (scaled.magnitude < 0.01f)
            return Vector2.zero;

        return Vector2.ClampMagnitude(scaled, 1f);
    }

    /// <summary>
    /// Probes distance from the CharacterController feet to the nearest non-self ground collider.
    /// Returns a large value (maxDistance) if no ground is found within range.
    /// </summary>
    private Vector3 GetFeetWorldPosition()
    {
        if (_controller == null)
            return transform.position;
        return transform.position + _controller.center - Vector3.up * (_controller.height * 0.5f);
    }

    private float ProbeDistanceToGround(float maxDistance)
    {
        if (_controller == null)
            return maxDistance;

        float radius = Mathf.Max(0.12f, _controller.radius * 0.9f);
        Vector3 feetWorld = transform.position + _controller.center - Vector3.up * (_controller.height * 0.5f);
        const float startLift = 0.15f;
        Vector3 origin = feetWorld + Vector3.up * (radius + startLift);

        int count = Physics.SphereCastNonAlloc(
            origin,
            radius,
            Vector3.down,
            _groundHits,
            maxDistance + startLift,
            groundProbeMask,
            QueryTriggerInteraction.Ignore
        );

        float closest = maxDistance;
        for (int i = 0; i < count; i++)
        {
            Collider col = _groundHits[i].collider;
            if (col == null || col.transform == transform || col.transform.IsChildOf(transform))
                continue;

            float d = Mathf.Max(0f, _groundHits[i].distance - startLift);
            if (d < closest)
                closest = d;
        }
        return closest;
    }

    private void Update()
    {
        float dt = Time.deltaTime;

        // Recover animation-only hitstop freeze
        if (_animFreezeTimer > 0f)
        {
            _animFreezeTimer -= dt;
            if (_animFreezeTimer <= 0f && animator != null)
            {
                animator.speed = 1f;
            }
        }

        // Recover visual squash & stretch smoothly
        if (_visualRoot != null)
        {
            _visualRoot.localScale = Vector3.Lerp(_visualRoot.localScale, _baseVisualScale, squashRecoverSpeed * dt);
        }

        bool isGrounded = _controller.isGrounded;
        bool wasGroundedBeforeMove = isGrounded || _wasGrounded;
        IsGrounded = isGrounded;

        if (isGrounded && _verticalVelocity < 0f && !_isBouncing)
            _verticalVelocity = -Mathf.Abs(groundStickVelocity);

        if (InputBlocked)
        {
            _moveInput = Vector2.zero;
            _jumpRequested = false;
        }

        // Allow jump while grounded OR within short coyote grace on hills
        bool canJumpNow = isGrounded || (!_explicitJumpActive && _ungroundedTimer < airborneCoyoteTime * 0.75f);
        bool jumpedThisFrame = false;
        if (enableJump && canJumpNow && _jumpRequested)
        {
            _verticalVelocity = Mathf.Sqrt(2f * jumpHeight * Mathf.Abs(Physics.gravity.y) * gravityMultiplier);
            _jumpRequested = false;
            _isBouncing = false;
            _bounceCombo = 0;
            jumpedThisFrame = true;
            isGrounded = false;
            IsGrounded = false;

            _explicitJumpActive = true;
            _jumpGraceTimer = 0.10f;
            _animGrounded = false;
            _ungroundedTimer = 0f;
            _pendingJumpTrigger = true;

            ApplyVisualScale(0.92f, 1.14f, 0.92f);
            OnPlayerJumped?.Invoke();
        }
        else if (_jumpRequested && Time.time - _lastJumpPressTime > 0.15f)
        {
            _jumpRequested = false;
        }

        _moveInput = useMouseInput ? GetMouseInputVector() : _moveInput;

        if (invertVerticalMovement && Mathf.Abs(_moveInput.y) > 0.0001f)
            _moveInput.y *= -1f;

        if (_camera == null)
        {
            _camera = Camera.main;
            _cameraController = _camera != null ? _camera.GetComponent<PLAYER_CAMERA_CONTROLLER>() : null;
        }
        else if (_cameraController == null)
        {
            _cameraController = _camera.GetComponent<PLAYER_CAMERA_CONTROLLER>();
        }

        float inputMagnitude = _moveInput.magnitude;
        float activeMoveYaw = _cameraController != null ? _cameraController.ReferenceYaw : transform.eulerAngles.y;

        if (_cameraController != null && lockMovementBasisWhileHeld)
        {
            if (inputMagnitude > 0.05f)
            {
                Vector2 inputDir = _moveInput / inputMagnitude;
                if (!_hasLockedMoveYaw || _cameraController.IsManualOrbiting)
                {
                    _lockedMoveYaw = _cameraController.ReferenceYaw;
                    _lockedInputDir = inputDir;
                    _hasLockedMoveYaw = true;
                }
                else if (Vector2.Angle(_lockedInputDir, inputDir) > basisReleaseAngleDeg)
                {
                    _lockedMoveYaw = _cameraController.ReferenceYaw;
                    _lockedInputDir = inputDir;
                }
                activeMoveYaw = _lockedMoveYaw;
            }
            else
            {
                _hasLockedMoveYaw = false;
            }
        }

        Vector3 camForward;
        Vector3 camRight;
        if (_cameraController != null)
        {
            Quaternion yawBasis = Quaternion.Euler(0f, activeMoveYaw, 0f);
            camForward = yawBasis * Vector3.forward;
            camRight = yawBasis * Vector3.right;
        }
        else
        {
            camForward = _camera != null ? _camera.transform.forward : transform.forward;
            camRight = _camera != null ? _camera.transform.right : transform.right;
            camForward.y = 0f;
            camRight.y = 0f;
            camForward.Normalize();
            camRight.Normalize();
        }

        _moveDirection = (camForward * _moveInput.y + camRight * _moveInput.x).normalized;

        var waterMgr = WaterRippleManager.Instance;
        _isInWater = waterMgr != null && waterMgr.IsInWater(GetFeetWorldPosition(), isGrounded);

        if (inputMagnitude > 0.001f)
        {
            float baseSpd = _sprintHeld ? runSpeed : walkSpeed;
            _currentSpeed = _isInWater ? baseSpd * waterMgr.WaterSpeedMultiplier : baseSpd;
        }
        else
        {
            _currentSpeed = 0f;
        }

        float horizontalControl = (!isGrounded && _isBouncing) ? _bounceAirControl : 1f;
        Vector3 motion = _moveDirection * (_currentSpeed * horizontalControl) * dt;

        // Custom bounce gravity curve: apex float (x0.5 for ~0.2s) and brisk fall (x1.3)
        float gravScale = 1f;
        if (!isGrounded && _isBouncing)
        {
            if (Mathf.Abs(_verticalVelocity) < 5.5f && _apexTimer < _bounceApexWindow)
            {
                _apexTimer += dt;
                gravScale = _bounceApexGravityScale;
            }
            else if (_verticalVelocity < 0f)
            {
                gravScale = _bounceFallGravityScale;
            }
        }

        _verticalVelocity += Physics.gravity.y * gravityMultiplier * gravScale * dt;
        motion.y = _verticalVelocity * dt;
        _controller.Move(motion);

        // Post-move ground check + downhill step-down snap so slopes never cause mini-hops
        bool postMoveGrounded = _controller.isGrounded;
        if (!postMoveGrounded && wasGroundedBeforeMove && !jumpedThisFrame && !_explicitJumpActive && !_isBouncing && _verticalVelocity <= 0f)
        {
            float snapDist = ProbeDistanceToGround(stepDownDistance + 0.1f);
            if (snapDist > 0.001f && snapDist <= stepDownDistance)
            {
                _controller.Move(Vector3.down * (snapDist + 0.04f));
                postMoveGrounded = _controller.isGrounded;
            }
        }

        _distToGround = postMoveGrounded ? 0f : ProbeDistanceToGround(15f);
        IsGrounded = postMoveGrounded;

        if (_jumpGraceTimer > 0f)
            _jumpGraceTimer -= dt;

        // Update animation grounded state (strictly decoupled from single-frame slope bumps)
        if (postMoveGrounded && _jumpGraceTimer <= 0f)
        {
            _explicitJumpActive = false;
            _ungroundedTimer = 0f;
            _animGrounded = true;
        }
        else if (_explicitJumpActive || _isBouncing)
        {
            _animGrounded = false;
        }
        else
        {
            _ungroundedTimer += dt;
            if (_ungroundedTimer >= airborneCoyoteTime && _distToGround > fallAnimMinHeight)
            {
                _animGrounded = false;
            }
            else
            {
                _animGrounded = true;
            }
        }

        // Landing detection (only after genuine airborne state, never on hill bumps)
        if (!_wasAnimGrounded && _animGrounded)
        {
            float impactSpeed = Mathf.Abs(_verticalVelocity);
            if (impactSpeed > 6f)
            {
                ApplyVisualScale(1.15f, 0.8f, 1.15f);
            }

            OnPlayerLanded?.Invoke(impactSpeed);

            if (waterMgr != null)
            {
                Vector3 landFeet = GetFeetWorldPosition();
                if (waterMgr.IsFeetAtWaterHeight(landFeet))
                {
                    float splashScale = Mathf.Clamp(impactSpeed / 12f, 0.85f, 1.55f);
                    waterMgr.SpawnRipple(landFeet, 1.35f * splashScale, true);
                    waterMgr.EmitSplash(landFeet, splashScale, true, true);
                }
            }

            if (Time.time - _lastBounceTime > 0.2f)
            {
                _isBouncing = false;
                _bounceCombo = 0;
            }
        }
        else if (!_wasGrounded && postMoveGrounded && Time.time - _lastBounceTime > 0.2f)
        {
            _isBouncing = false;
            _bounceCombo = 0;
        }

        _wasGrounded = postMoveGrounded;
        _wasAnimGrounded = _animGrounded;

        // Shallow lagoon ripples & splashes while wading/running in water
        if (waterMgr != null)
        {
            Vector3 feetPos = GetFeetWorldPosition();
            _isInWater = waterMgr.IsInWater(feetPos, postMoveGrounded);
            if (_isInWater && _currentSpeed > 0.3f && _hasLastWaterPos)
            {
                float stepDist = Vector2.Distance(
                    new Vector2(transform.position.x, transform.position.z),
                    new Vector2(_lastWaterPos.x, _lastWaterPos.z)
                );
                if (stepDist < 5f)
                {
                    _waterRippleDistAccum += stepDist;
                    float emitInterval = _sprintHeld ? 0.65f : 0.95f;
                    if (_waterRippleDistAccum >= emitInterval)
                    {
                        _waterRippleDistAccum = 0f;
                        float strength = _sprintHeld ? 1.0f : 0.65f;
                        waterMgr.SpawnRipple(feetPos, strength, true);
                        waterMgr.EmitSplash(feetPos, strength, false, true, _sprintHeld);
                    }
                }
            }
        }
        _lastWaterPos = transform.position;
        _hasLastWaterPos = true;

        float targetLeanDeg = 0f;
        if (_moveDirection.sqrMagnitude > 0.0001f)
        {
            Quaternion targetRot = Quaternion.LookRotation(_moveDirection);
            float currentYaw = transform.eulerAngles.y;
            float targetYaw = targetRot.eulerAngles.y;
            float deltaYaw = Mathf.DeltaAngle(currentYaw, targetYaw);

            // Slightly snappier pivot at low speed/idle start, smoother weighty curve at sprint speed
            float speedT = runSpeed > 0f ? Mathf.Clamp01(_currentSpeed / runSpeed) : 0f;
            float effectiveTurnSpeed = Mathf.Lerp(turnSpeedDegPerSec * 1.25f, turnSpeedDegPerSec, speedT);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, effectiveTurnSpeed * dt);

            if (_animGrounded && _currentSpeed > 0.5f)
            {
                float leanFrac = Mathf.Clamp(deltaYaw / 60f, -1f, 1f);
                targetLeanDeg = -leanFrac * maxTurnLeanDeg * Mathf.Clamp01(_currentSpeed / Mathf.Max(0.1f, walkSpeed));
            }
        }

        if (_visualRoot != null && maxTurnLeanDeg > 0.01f)
        {
            _currentLeanDeg = Mathf.Lerp(_currentLeanDeg, targetLeanDeg, Mathf.Clamp01(leanSmoothSpeed * dt));
            _visualRoot.localRotation = _baseVisualLocalRot * Quaternion.Euler(0f, 0f, _currentLeanDeg);
        }

        if (!_animGrounded)
            _currentMovementState = _verticalVelocity > 0f ? MovementState.Jumping : MovementState.Falling;
        else if (inputMagnitude < 0.001f)
            _currentMovementState = MovementState.Idle;
        else if (_sprintHeld)
            _currentMovementState = MovementState.Sprinting;
        else if (_currentSpeed >= runSpeed * 0.9f)
            _currentMovementState = MovementState.Running;
        else
            _currentMovementState = MovementState.Walking;

        bool nearGround = _animGrounded;
        if (!_animGrounded && _verticalVelocity < -0.5f)
        {
            float predictedTime = _distToGround / Mathf.Max(1f, -_verticalVelocity);
            nearGround = _distToGround <= landAnticipateDistance || predictedTime <= landAnticipateTime;
        }

        UpdateAnimator(_animGrounded, nearGround);

        if (_trackTelemetry && Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame)
        {
            TeleportBeforeNearestEcologicalBin();
        }

        if (_trackTelemetry)
        {
            _telemetryTimer += dt;
            if (_telemetryTimer >= 0.25f)
            {
                _telemetryTimer = 0f;
                string animState = GetCurrentAnimStateName();
                float camYaw = _cameraController != null ? _cameraController.ReferenceYaw : 0f;
                Vector3 p = transform.position;
                Debug.Log(
                    $"[UMD_TRACK] t={Time.time:F2} pos=({p.x:F2},{p.y:F2},{p.z:F2}) playerYaw={transform.eulerAngles.y:F1} camYaw={camYaw:F1} moveYaw={activeMoveYaw:F1} ccGnd={postMoveGrounded} animGnd={_animGrounded} dist={_distToGround:F2} vy={_verticalVelocity:F1} near={nearGround} state={animState} inWater={_isInWater} spd={_currentSpeed:F2}"
                );
            }
        }
    }

    private string GetCurrentAnimStateName()
    {
        if (animator == null || !animator.enabled) return "None";
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        if (info.IsName("Idle")) return "Idle";
        if (info.IsName("Walking")) return "Walking";
        if (info.IsName("Sprinting")) return "Sprinting";
        if (info.IsName("JumpStart")) return "JumpStart";
        if (info.IsName("JumpAir")) return "JumpAir";
        if (info.IsName("JumpLand")) return "JumpLand";
        if (info.IsName("Jump")) return "Jump";
        return "Hash:" + info.shortNameHash;
    }

    private void UpdateAnimator(bool animGrounded, bool nearGround)
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
            if (animator == null)
                animator = GetComponentInChildren<Animator>();
            if (animator != null)
                CacheOptionalAnimatorParams();
        }

        if (animator == null || !animator.enabled) return;

        float normalizedSpeed = runSpeed > 0f ? Mathf.Clamp01(_currentSpeed / runSpeed) : 0f;
        Vector2 moveForBlend = _moveInput.sqrMagnitude > 1f ? _moveInput.normalized : _moveInput;

        animator.SetFloat(SpeedHash, normalizedSpeed);
        animator.SetBool(IsGroundedHash, animGrounded);
        animator.SetInteger(MovementStateHash, (int)_currentMovementState);
        animator.SetFloat(MovementXHash, moveForBlend.x);
        animator.SetFloat(MovementZHash, moveForBlend.y);

        if (_hasNearGroundParam)
            animator.SetBool(NearGroundHash, nearGround);
        if (_hasVerticalVelocityParam)
            animator.SetFloat(VerticalVelocityHash, _verticalVelocity);
        if (_pendingJumpTrigger)
        {
            _pendingJumpTrigger = false;
            if (_hasJumpStartParam)
                animator.SetTrigger(JumpStartHash);
        }

        if (debugAnimator)
        {
            _debugLogTimer += Time.deltaTime;
            if (_debugLogTimer >= 0.5f)
            {
                _debugLogTimer = 0f;
                Debug.Log("[PLAYER_CONTROLLER] Speed=" + normalizedSpeed.ToString("F2") + ", State=" + _currentMovementState + ", AnimGrounded=" + animGrounded + ", Dist=" + _distToGround.ToString("F2"));
            }
        }
    }

    private void TeleportBeforeNearestEcologicalBin()
    {
        Transform best = null;
        float bestDist = float.MaxValue;
        Vector3 p = transform.position;
        var allTransforms = FindObjectsByType<Transform>(FindObjectsSortMode.None);
        for (int i = 0; i < allTransforms.Length; i++)
        {
            var t = allTransforms[i];
            if (t == null || t.name.IndexOf("puntoecologico", StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            float d = Vector3.Distance(p, t.position);
            if (d < bestDist)
            {
                bestDist = d;
                best = t;
            }
        }
        if (best == null)
        {
            Debug.Log("[UMD_BIN] No puntoecologico found in scene.");
            return;
        }
        Vector3 binPos = best.position;
        Vector3 startXZ = new Vector3(binPos.x, binPos.y + 8f, binPos.z - 4.0f);
        float groundY = binPos.y + 1.0f;
        if (Physics.Raycast(startXZ, Vector3.down, out RaycastHit hit, 20f, groundProbeMask, QueryTriggerInteraction.Ignore))
            groundY = hit.point.y + (_controller != null ? _controller.height * 0.5f + 0.05f : 1.05f);

        if (_controller != null) _controller.enabled = false;
        transform.position = new Vector3(binPos.x, groundY, binPos.z - 4.0f);
        transform.rotation = Quaternion.LookRotation(Vector3.forward);
        if (_controller != null) _controller.enabled = true;
        _verticalVelocity = 0f;
        _explicitJumpActive = false;
        _isBouncing = false;
        _animGrounded = true;
        Debug.Log($"[UMD_BIN] Positioned before '{best.name}' at bin={binPos} player={transform.position}");
    }
}
