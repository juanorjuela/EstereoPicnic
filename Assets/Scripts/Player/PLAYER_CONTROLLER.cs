using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Third-person player controller: WASD (camera-relative), Shift to run, Space / Touch to jump.
/// Uses CharacterController and drives Animator (Speed, IsGrounded, MovementState, MovementX/Z).
/// Extended cleanly for trampoline mushroom bounce curves, squash & stretch, and gameplay events.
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

    [Header("Gravity")]
    [SerializeField] private float gravityMultiplier = 2f;

    [Header("Jump")]
    [Tooltip("Allow jump when grounded (Spacebar / Touch button).")]
    [SerializeField] private bool enableJump = true;
    [Tooltip("Jump height in meters. Initial upward velocity is derived from this and gravity.")]
    [SerializeField] private float jumpHeight = 10.8f;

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

    private CharacterController _controller;
    private Camera _camera;
    private PLAYER_CAMERA_CONTROLLER _cameraController;
    private Quaternion _baseVisualLocalRot = Quaternion.identity;
    private float _currentLeanDeg;
    private InputSystem_Actions _input;
    private Vector2 _moveInput;
    private bool _sprintHeld;
    private Vector3 _moveDirection;
    private float _verticalVelocity;
    private float _currentSpeed;
    private bool _jumpRequested;
    private float _lastJumpPressTime = -10f;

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
    public static bool InputBlocked { get; set; }
    public bool IsGrounded { get; private set; } = true;
    public float VerticalVelocity => _verticalVelocity;
    public float JumpHeight => jumpHeight;
    public float GravityMultiplier => gravityMultiplier;
    public bool IsBouncing => _isBouncing;
    public int BounceCombo => _bounceCombo;

    public event Action OnPlayerJumped;
    public event Action<float, int> OnPlayerBounced;
    public event Action<float> OnPlayerLanded;

    private float _debugLogTimer;

    private void Awake()
    {
        _controller = GetComponent<CharacterController>();
        _camera = Camera.main;
        _input = new InputSystem_Actions();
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

            animator.SetFloat(SpeedHash, 0f);
            animator.SetBool(IsGroundedHash, true);
            animator.SetInteger(MovementStateHash, 0);
            animator.SetFloat(MovementXHash, 0f);
            animator.SetFloat(MovementZHash, 0f);
        }

        if (debugAnimator)
        {
            if (animator == null)
                Debug.LogWarning("[PLAYER_CONTROLLER] Animator not found on " + gameObject.name);
            else
                Debug.Log("[PLAYER_CONTROLLER] Animator found and enabled: " + animator.gameObject.name);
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
        IsGrounded = isGrounded;

        // Landing detection
        if (!_wasGrounded && isGrounded)
        {
            float impactSpeed = Mathf.Abs(_verticalVelocity);
            // Landing squash: Y=0.8, XZ=1.15
            if (impactSpeed > 6f)
            {
                ApplyVisualScale(1.15f, 0.8f, 1.15f);
            }

            OnPlayerLanded?.Invoke(impactSpeed);

            // Reset bounce state if we landed on regular ground (not immediately re-bouncing)
            if (Time.time - _lastBounceTime > 0.2f)
            {
                _isBouncing = false;
                _bounceCombo = 0;
            }
        }
        _wasGrounded = isGrounded;

        if (isGrounded && _verticalVelocity < 0f)
            _verticalVelocity = -2f;

        if (InputBlocked)
        {
            _moveInput = Vector2.zero;
            _jumpRequested = false;
        }

        bool jumpedThisFrame = false;
        if (enableJump && isGrounded && _jumpRequested)
        {
            _verticalVelocity = Mathf.Sqrt(2f * jumpHeight * Mathf.Abs(Physics.gravity.y) * gravityMultiplier);
            _jumpRequested = false;
            _isBouncing = false;
            _bounceCombo = 0;
            jumpedThisFrame = true;
            isGrounded = false;
            IsGrounded = false;
            ApplyVisualScale(0.92f, 1.14f, 0.92f);
            OnPlayerJumped?.Invoke();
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

        Vector3 camForward;
        Vector3 camRight;
        if (_cameraController != null)
        {
            // Decouple movement basis from lagging camera LookAt swing so joystick turns never orbit a camera pivot
            Quaternion yawBasis = Quaternion.Euler(0f, _cameraController.ReferenceYaw, 0f);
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

        float inputMagnitude = _moveInput.magnitude;
        if (inputMagnitude > 0.001f)
            _currentSpeed = _sprintHeld ? runSpeed : walkSpeed;
        else
            _currentSpeed = 0f;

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

            if (isGrounded && _currentSpeed > 0.5f)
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

        if (!isGrounded)
            _currentMovementState = _verticalVelocity > 0f ? MovementState.Jumping : MovementState.Falling;
        else if (inputMagnitude < 0.001f)
            _currentMovementState = MovementState.Idle;
        else if (_sprintHeld)
            _currentMovementState = MovementState.Sprinting;
        else if (_currentSpeed >= runSpeed * 0.9f)
            _currentMovementState = MovementState.Running;
        else
            _currentMovementState = MovementState.Walking;

        UpdateAnimator(isGrounded && !jumpedThisFrame && !_isBouncing);
    }

    private void UpdateAnimator(bool isGrounded)
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
            if (animator == null)
                animator = GetComponentInChildren<Animator>();
        }

        if (animator == null || !animator.enabled) return;

        float normalizedSpeed = runSpeed > 0f ? Mathf.Clamp01(_currentSpeed / runSpeed) : 0f;
        Vector2 moveForBlend = _moveInput.sqrMagnitude > 1f ? _moveInput.normalized : _moveInput;

        animator.SetFloat(SpeedHash, normalizedSpeed);
        animator.SetBool(IsGroundedHash, isGrounded);
        animator.SetInteger(MovementStateHash, (int)_currentMovementState);
        animator.SetFloat(MovementXHash, moveForBlend.x);
        animator.SetFloat(MovementZHash, moveForBlend.y);

        if (debugAnimator)
        {
            _debugLogTimer += Time.deltaTime;
            if (_debugLogTimer >= 0.5f)
            {
                _debugLogTimer = 0f;
                Debug.Log("[PLAYER_CONTROLLER] Speed=" + normalizedSpeed.ToString("F2") + ", State=" + _currentMovementState + ", Grounded=" + isGrounded);
            }
        }
    }
}
