using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Third-person follow camera with smooth herd pullback, gentle bounce FOV boost,
/// and subtle hard-landing shake.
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
    [SerializeField] private float positionSmoothTime = 0.16f;
    [SerializeField] private float lookTargetSmoothTime = 0.10f;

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

    /// <summary>Stable horizontal camera yaw decoupled from follow-lag LookAt rotation.</summary>
    public float ReferenceYaw => _yaw;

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

        float dt = Time.deltaTime;

        if (useMouseOrbit && Mouse.current != null)
        {
            Vector2 delta = Mouse.current.delta.ReadValue();
            _yaw += delta.x * mouseXSensitivity * dt;
            _pitch -= delta.y * mouseYSensitivity * dt;
            _pitch = Mathf.Clamp(_pitch, minPitch, maxPitch);
        }

        // Dynamic pullback as herd grows so the trailing friends stay visible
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

        Vector3 lookDir = _smoothedLookTarget - transform.position;
        if (lookDir.sqrMagnitude > 0.01f)
        {
            Quaternion targetRot = Quaternion.LookRotation(lookDir);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Mathf.Clamp01(rotationSmoothTime * 2f * dt));
        }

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
    }
}
