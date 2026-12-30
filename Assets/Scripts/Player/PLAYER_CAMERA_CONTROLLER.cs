using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Hybrid third-person follow camera:
/// - Tracks player position smoothly without lateral LookAt yaw-swing (fixes camera-pivot feel).
/// - Gently auto-recenters behind the player ONLY when moving forward/diagonal away from camera.
/// - Preserves side-profile views (pure lateral motion) and front views (walking toward camera).
/// - Supports optional manual mouse orbit, herd pullback, bounce FOV boost, and landing shake.
/// </summary>
[RequireComponent(typeof(Camera))]
public class PLAYER_CAMERA_CONTROLLER : MonoBehaviour
{
    [Header("Target")]
    [SerializeField] private Transform target;

    [Header("Position")]
    [SerializeField] private float distance = 5f;
    [SerializeField] private float heightOffset = 2f;
    [SerializeField] private float pitchAngle = 25f;

    [Header("Smoothing")]
    [SerializeField] private float followSmoothTime = 5f;
    [SerializeField] private float rotationSmoothTime = 10f;
    [SerializeField] private float positionSmoothTime = 0.12f;
    [SerializeField] private float lookTargetSmoothTime = 0.09f;

    [Header("Hybrid Auto-Recenter")]
    [Tooltip("Gently orbit camera behind the character only when moving forward away from camera.")]
    [SerializeField] private bool enableAutoRecenter = true;
    [Tooltip("Seconds of forward movement before gentle auto-recenter begins.")]
    [SerializeField] private float autoRecenterDelay = 0.45f;
    [Tooltip("Max auto-recenter angular speed (degrees/sec).")]
    [SerializeField] private float autoRecenterSpeedDegPerSec = 55f;
    [Tooltip("Min forward dot product (0=sideways, 1=straight away) required to auto-recenter. Preserves side & front views.")]
    [SerializeField] private float autoRecenterMinForwardDot = 0.35f;
    [Tooltip("Min horizontal player speed (m/s) required to auto-recenter.")]
    [SerializeField] private float autoRecenterMinSpeed = 1.0f;
    [Tooltip("Angular deadzone (degrees) within which auto-recenter stops.")]
    [SerializeField] private float autoRecenterDeadzoneDeg = 6f;
    [Tooltip("Cooldown (seconds) after manual orbit before auto-recenter resumes.")]
    [SerializeField] private float manualOrbitCooldown = 1.2f;

    [Header("Collision")]
    [SerializeField] private LayerMask collisionLayerMask = -1;
    [SerializeField] private float collisionRadius = 0.3f;

    [Header("Orbit")]
    [SerializeField] private bool useMouseOrbit = true;
    [SerializeField] private float mouseXSensitivity = 120f;
    [SerializeField] private float mouseYSensitivity = 120f;
    [SerializeField] private float minPitch = -10f;
    [SerializeField] private float maxPitch = 60f;

    [Header("Gameplay Juice")]
    [SerializeField] private float bounceFovBoost = 6.5f;
    [SerializeField] private float fovSmoothSpeed = 5.5f;
    [SerializeField] private float herdPullbackPerFriend = 0.25f;
    [SerializeField] private float maxHerdPullback = 3.5f;
    [SerializeField] private float hardLandingSpeedThreshold = 18f;
    [SerializeField] private float landingShakeDuration = 0.10f;
    [SerializeField] private float landingShakeIntensity = 0.10f;

    private Camera _camera;
    private PLAYER_CONTROLLER _player;
    private float _baseFov = 56.9f;
    private float _currentDistance;
    private float _yaw;
    private float _pitch;
    private float _shakeTimer;
    private Vector3 _camPositionVel;
    private Vector3 _smoothedLookTarget;
    private Vector3 _lookTargetVel;
    private bool _hasLookTarget;

    private float _recenterTimer;
    private float _manualOrbitCooldownTimer;
    private bool _isManualOrbiting;

    /// <summary>Stable horizontal camera yaw decoupled from follow-lag rotation.</summary>
    public float ReferenceYaw => _yaw;
    /// <summary>True on frames where the user is actively orbiting the camera manually.</summary>
    public bool IsManualOrbiting => _isManualOrbiting;

    private void Awake()
    {
        _camera = GetComponent<Camera>();
        if (_camera != null)
            _baseFov = _camera.fieldOfView;

        _currentDistance = distance;
        if (target != null)
        {
            _player = target.GetComponent<PLAYER_CONTROLLER>();
            Vector3 flatForward = target.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude > 0.001f)
            {
                _yaw = Quaternion.LookRotation(flatForward).eulerAngles.y;
            }
        }
        _pitch = pitchAngle;
    }

    private void OnEnable()
    {
        if (_player == null && target != null)
            _player = target.GetComponent<PLAYER_CONTROLLER>();
        if (_player != null)
            _player.OnPlayerLanded += HandlePlayerLanded;
    }

    private void OnDisable()
    {
        if (_player != null)
            _player.OnPlayerLanded -= HandlePlayerLanded;
    }

    private void HandlePlayerLanded(float impactSpeed)
    {
        if (impactSpeed >= hardLandingSpeedThreshold)
        {
            _shakeTimer = landingShakeDuration;
        }
    }

    private void LateUpdate()
    {
        if (target == null) return;
        if (_player == null)
            _player = target.GetComponent<PLAYER_CONTROLLER>();

        float dt = Time.deltaTime;

        // 1) Optional manual mouse orbit
        _isManualOrbiting = false;
        if (useMouseOrbit && Mouse.current != null)
        {
            Vector2 delta = Mouse.current.delta.ReadValue();
            if (delta.sqrMagnitude > 0.0001f)
            {
                _yaw += delta.x * mouseXSensitivity * dt;
                _pitch -= delta.y * mouseYSensitivity * dt;
                _pitch = Mathf.Clamp(_pitch, minPitch, maxPitch);
                _isManualOrbiting = true;
                _manualOrbitCooldownTimer = manualOrbitCooldown;
                _recenterTimer = 0f;
            }
        }

        if (_manualOrbitCooldownTimer > 0f)
            _manualOrbitCooldownTimer -= dt;

        // 2) Gentle hybrid auto-recenter ONLY when moving forward/diagonal away from camera.
        //    Pure sideways (profile view) and moving toward camera (front view) never auto-recenter.
        if (enableAutoRecenter && !_isManualOrbiting && _manualOrbitCooldownTimer <= 0f && _player != null)
        {
            Vector3 moveDir = _player.MoveDirection;
            moveDir.y = 0f;
            if (_player.CurrentSpeed >= autoRecenterMinSpeed && moveDir.sqrMagnitude > 0.01f)
            {
                moveDir.Normalize();
                Vector3 camForward = Quaternion.Euler(0f, _yaw, 0f) * Vector3.forward;
                float forwardDot = Vector3.Dot(camForward, moveDir);
                float targetYaw = Quaternion.LookRotation(moveDir).eulerAngles.y;
                float deltaYaw = Mathf.DeltaAngle(_yaw, targetYaw);

                if (forwardDot >= autoRecenterMinForwardDot && Mathf.Abs(deltaYaw) > autoRecenterDeadzoneDeg)
                {
                    _recenterTimer += dt;
                    if (_recenterTimer >= autoRecenterDelay)
                    {
                        float ease = Mathf.Clamp01(Mathf.Abs(deltaYaw) / 35f);
                        float step = autoRecenterSpeedDegPerSec * Mathf.Max(0.25f, ease) * dt;
                        _yaw = Mathf.MoveTowardsAngle(_yaw, targetYaw, step);
                    }
                }
                else
                {
                    _recenterTimer = 0f;
                }
            }
            else
            {
                _recenterTimer = 0f;
            }
        }

        // 3) Dynamic pullback as herd grows so trailing friends stay visible
        int herdCount = FriendHerdManager.Instance != null ? FriendHerdManager.Instance.HerdCount : 0;
        float extraDist = Mathf.Min(herdCount * herdPullbackPerFriend, maxHerdPullback);
        float desiredBaseDistance = distance + extraDist;

        Quaternion orbitRotation = Quaternion.Euler(_pitch, _yaw, 0f);

        Vector3 targetPos = target.position + Vector3.up * heightOffset;
        Vector3 cameraDir = orbitRotation * Vector3.forward;

        Vector3 desiredPos = targetPos - cameraDir * desiredBaseDistance;
        Vector3 toCamera = desiredPos - targetPos;
        float desiredDist = toCamera.magnitude;

        if (Physics.SphereCast(targetPos, collisionRadius, toCamera.normalized, out RaycastHit hit, desiredDist, collisionLayerMask))
            _currentDistance = Mathf.Max(hit.distance - collisionRadius, 0.5f);
        else
            _currentDistance = Mathf.Lerp(_currentDistance, desiredBaseDistance, followSmoothTime * dt);

        _currentDistance = Mathf.Clamp(_currentDistance, 0.5f, desiredBaseDistance);
        Vector3 finalPos = targetPos - cameraDir * _currentDistance;

        // Subtle landing shake (0.1s, hard landings only)
        if (_shakeTimer > 0f)
        {
            _shakeTimer -= dt;
            float decay = Mathf.Clamp01(_shakeTimer / Mathf.Max(0.01f, landingShakeDuration));
            float amp = landingShakeIntensity * decay;
            finalPos += new Vector3(
                (Mathf.PerlinNoise(Time.time * 45f, 0f) - 0.5f) * 2f * amp,
                (Mathf.PerlinNoise(0f, Time.time * 45f) - 0.5f) * 2f * amp,
                0f
            );
        }

        float posSmooth = Mathf.Max(0.02f, positionSmoothTime);
        transform.position = Vector3.SmoothDamp(transform.position, finalPos, ref _camPositionVel, posSmooth, Mathf.Infinity, dt);

        if (!_hasLookTarget)
        {
            _smoothedLookTarget = targetPos;
            _hasLookTarget = true;
        }
        else
        {
            _smoothedLookTarget = Vector3.SmoothDamp(_smoothedLookTarget, targetPos, ref _lookTargetVel, Mathf.Max(0.02f, lookTargetSmoothTime), Mathf.Infinity, dt);
        }

        // Keep yaw strictly at _yaw (no lateral LookAt yaw-swing from SmoothDamp lag!),
        // while still gently adjusting pitch vertically when the player jumps high.
        Vector3 toTarget = _smoothedLookTarget - transform.position;
        float horizDist = Mathf.Max(0.5f, new Vector2(toTarget.x, toTarget.z).magnitude);
        float verticalPitch = -Mathf.Atan2(toTarget.y, horizDist) * Mathf.Rad2Deg;
        float desiredPitch = Mathf.Lerp(_pitch, Mathf.Clamp(verticalPitch, minPitch, maxPitch), 0.35f);
        Quaternion targetRot = Quaternion.Euler(desiredPitch, _yaw, 0f);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Mathf.Clamp01(Mathf.Max(rotationSmoothTime * 3f, 12f) * dt));

        // Smooth FOV boost while rising on a trampoline bounce
        if (_camera != null)
        {
            bool risingBounce = _player != null && _player.IsBouncing && _player.VerticalVelocity > 1.5f;
            float targetFov = risingBounce ? _baseFov + bounceFovBoost : _baseFov;
            _camera.fieldOfView = Mathf.Lerp(_camera.fieldOfView, targetFov, fovSmoothSpeed * dt);
        }
    }

    private void OnValidate()
    {
        distance = Mathf.Max(0.5f, distance);
        followSmoothTime = Mathf.Max(0.01f, followSmoothTime);
        rotationSmoothTime = Mathf.Max(0.01f, rotationSmoothTime);
        collisionRadius = Mathf.Max(0.05f, collisionRadius);
        autoRecenterDelay = Mathf.Max(0f, autoRecenterDelay);
        autoRecenterSpeedDegPerSec = Mathf.Max(5f, autoRecenterSpeedDegPerSec);
    }

    /// <summary>Computes the ideal follow camera pose for smooth attract-to-gameplay handoff.</summary>
    public void GetDesiredFollowPose(out Vector3 pos, out Quaternion rot, out float fov)
    {
        fov = _baseFov > 10f ? _baseFov : 56.9f;
        if (target == null)
        {
            pos = transform.position;
            rot = transform.rotation;
            return;
        }
        Quaternion orbitRotation = Quaternion.Euler(_pitch, _yaw, 0f);
        Vector3 targetPos = target.position + Vector3.up * heightOffset;
        Vector3 cameraDir = orbitRotation * Vector3.forward;
        pos = targetPos - cameraDir * distance;
        rot = orbitRotation;
    }

    /// <summary>Snaps internal SmoothDamp state to the current follow pose so there is zero post-blend pop.</summary>
    public void SnapToFollowPose()
    {
        GetDesiredFollowPose(out Vector3 pos, out Quaternion rot, out float fov);
        transform.position = pos;
        transform.rotation = rot;
        if (_camera != null) _camera.fieldOfView = fov;
        _currentDistance = distance;
        _camPositionVel = Vector3.zero;
        _lookTargetVel = Vector3.zero;
        if (target != null)
        {
            _smoothedLookTarget = target.position + Vector3.up * heightOffset;
            _hasLookTarget = true;
        }
    }
}
