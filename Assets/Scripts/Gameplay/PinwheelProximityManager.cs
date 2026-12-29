using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Drives smooth proximity-based spin speed on every Pinwheel_Blades renderer using TextureAtlas_PinwheelSpin.
/// The closer the player is, the faster the rotor spins; far away it smoothly coasts back to a gentle slow spin.
/// Accumulates angle per pinwheel in C# and pushes _SpinAngle via MaterialPropertyBlock so speed transitions
/// never jump or pop, while Pinwheel_Handle remains 100% static. Compatible with WorldTiler dynamic islands.
/// </summary>
public class PinwheelProximityManager : MonoBehaviour
{
    private static readonly int SpinAngleId = Shader.PropertyToID("_SpinAngle");
    private static readonly int UseExternalAngleId = Shader.PropertyToID("_UseExternalAngle");

    [Header("Spin Speed (deg/s)")]
    [Tooltip("Gentle idle spin speed when player is far away.")]
    [SerializeField] private float slowSpeedDegPerSec = 30f;
    [Tooltip("Maximum fast spin speed when player is right next to the pinwheel.")]
    [SerializeField] private float fastSpeedDegPerSec = 1440f;

    [Header("Proximity Distances (m)")]
    [Tooltip("Distance at or closer than which the pinwheel reaches maximum speed.")]
    [SerializeField] private float fullFastDistance = 3f;
    [Tooltip("Distance at or beyond which the pinwheel returns to slow idle speed.")]
    [SerializeField] private float slowDistance = 15f;

    [Header("Smoothing (s)")]
    [Tooltip("SmoothDamp time when accelerating as the player approaches.")]
    [SerializeField] private float accelSmoothTime = 0.6f;
    [Tooltip("SmoothDamp time when coasting back down as the player moves away.")]
    [SerializeField] private float decelSmoothTime = 1.6f;

    [Header("Discovery")]
    [SerializeField] private float rescanInterval = 1.0f;

    private class PinwheelEntry
    {
        public Renderer renderer;
        public float currentSpeedDeg;
        public float speedVelocity;
        public float angleRad;
    }

    private readonly Dictionary<int, PinwheelEntry> _entries = new Dictionary<int, PinwheelEntry>(64);
    private readonly List<int> _staleIds = new List<int>(16);
    private MaterialPropertyBlock _mpb;
    private Transform _player;
    private float _rescanTimer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void EnsureInstance()
    {
        if (FindFirstObjectByType<PinwheelProximityManager>() != null)
            return;

        var go = new GameObject("PinwheelProximityManager");
        go.AddComponent<PinwheelProximityManager>();
    }

    private void Awake()
    {
        _mpb = new MaterialPropertyBlock();
    }

    private void Start()
    {
        FindPlayer();
        ScanPinwheels();
    }

    private void FindPlayer()
    {
        var pc = FindFirstObjectByType<PLAYER_CONTROLLER>();
        if (pc != null)
            _player = pc.transform;
    }

    private void ScanPinwheels()
    {
        // Prune destroyed renderers
        _staleIds.Clear();
        foreach (var kv in _entries)
        {
            if (kv.Value.renderer == null)
                _staleIds.Add(kv.Key);
        }
        for (int i = 0; i < _staleIds.Count; i++)
            _entries.Remove(_staleIds[i]);

        // Discover any newly tiled Pinwheel_Blades renderers
        var renderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null) continue;
            int id = r.GetInstanceID();
            if (_entries.ContainsKey(id)) continue;

            var mat = r.sharedMaterial;
            if (mat == null) continue;

            string matName = mat.name;
            if (matName.IndexOf("PinwheelSpin", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            Vector3 p = r.transform.position;
            float seed = Mathf.Abs(Mathf.Sin(p.x * 12.9898f + p.z * 78.233f) * 43758.5453f);
            float initialPhase = (seed - Mathf.Floor(seed)) * Mathf.PI * 2f;

            _entries[id] = new PinwheelEntry
            {
                renderer = r,
                currentSpeedDeg = slowSpeedDegPerSec,
                speedVelocity = 0f,
                angleRad = initialPhase
            };
        }
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (_player == null)
            FindPlayer();

        _rescanTimer += dt;
        if (_rescanTimer >= rescanInterval)
        {
            _rescanTimer = 0f;
            ScanPinwheels();
        }

        bool hasPlayer = _player != null;
        Vector3 playerPos = hasPlayer ? _player.position : Vector3.zero;
        float distSpan = Mathf.Max(0.01f, slowDistance - fullFastDistance);

        foreach (var kv in _entries)
        {
            var entry = kv.Value;
            if (entry.renderer == null || !entry.renderer.gameObject.activeInHierarchy)
                continue;

            float targetSpeed = slowSpeedDegPerSec;
            if (hasPlayer)
            {
                float dist = Vector3.Distance(playerPos, entry.renderer.bounds.center);
                float t = 1f - Mathf.Clamp01((dist - fullFastDistance) / distSpan);
                float smoothT = t * t * (3f - 2f * t);
                targetSpeed = Mathf.Lerp(slowSpeedDegPerSec, fastSpeedDegPerSec, smoothT);
            }

            float smoothTime = targetSpeed > entry.currentSpeedDeg ? accelSmoothTime : decelSmoothTime;
            entry.currentSpeedDeg = Mathf.SmoothDamp(
                entry.currentSpeedDeg,
                targetSpeed,
                ref entry.speedVelocity,
                Mathf.Max(0.05f, smoothTime),
                Mathf.Infinity,
                dt
            );

            entry.angleRad += entry.currentSpeedDeg * Mathf.Deg2Rad * dt;
            if (entry.angleRad > 6283.185f) // keep float precision crisp
                entry.angleRad -= 6283.185f;

            entry.renderer.GetPropertyBlock(_mpb);
            _mpb.SetFloat(UseExternalAngleId, 1f);
            _mpb.SetFloat(SpinAngleId, entry.angleRad);
            entry.renderer.SetPropertyBlock(_mpb);
        }
    }
}
