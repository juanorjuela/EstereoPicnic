using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Live 3D attract mode camera for the cover screen of "Un Mundo Distinto":
/// - Cycles smoothly through 5 scenic camera shots (slow dolly/pan/tilt) around the loaded spawn world.
/// - Hides the player, blocks player input, and hides ScreenSpaceOverlay HUD & touch controls until Play.
/// - Crossfades gently between shots using a lightweight full-screen CanvasGroup curtain.
/// - When JS calls SendMessage("CinematicAttractManager", "StartGame"), reveals the player and smoothly
///   blends the camera over ~1.0s into PLAYER_CAMERA_CONTROLLER's exact follow pose before handing off control.
/// - Order-independent & idempotent: if StartGame is called before Start() (e.g. during Unity splash),
///   Start() skips attract mode and enters gameplay immediately. Includes a ForcePlay fail-safe.
/// - Supports URL flags: ?skipAttract=1 (bypass directly to gameplay) and ?captureAttract=1 (zero fade for stills).
/// </summary>
public class CinematicAttractCamera : MonoBehaviour
{
    public static CinematicAttractCamera Instance { get; private set; }

    [Serializable]
    public struct AttractShot
    {
        public string label;
        public Vector3 startPos;
        public Vector3 endPos;
        public Vector3 startLook;
        public Vector3 endLook;
        public float fov;
        public float duration;
    }

    [Header("Timing")]
    [SerializeField] private float shotFadeSeconds = 0.45f;
    [SerializeField] private float transitionToPlaySeconds = 1.0f;

    [Header("Curated Scenic Shots (Around Loaded Spawn Area)")]
    [SerializeField] private AttractShot[] shots = new AttractShot[]
    {
        new AttractShot
        {
            label = "LagoonPanorama",
            startPos = new Vector3(-28f, 4.6f, -34f),
            endPos   = new Vector3(-12f, 5.4f, -24f),
            startLook = new Vector3(10f, 3.0f, 12f),
            endLook   = new Vector3(18f, 4.2f, 18f),
            fov = 52f,
            duration = 9.0f
        },
        new AttractShot
        {
            label = "PinwheelHillsTilt",
            startPos = new Vector3(24f, 4.2f, -20f),
            endPos   = new Vector3(18f, 6.8f, -10f),
            startLook = new Vector3(4f, 3.2f, 10f),
            endLook   = new Vector3(-4f, 12.5f, 24f),
            fov = 54f,
            duration = 9.0f
        },
        new AttractShot
        {
            label = "MushroomMeadowDrift",
            startPos = new Vector3(-36f, 7.6f, 16f),
            endPos   = new Vector3(-18f, 8.4f, 28f),
            startLook = new Vector3(8f, 3.4f, -4f),
            endLook   = new Vector3(14f, 4.2f, 8f),
            fov = 50f,
            duration = 9.0f
        },
        new AttractShot
        {
            label = "CloudArchipelagoVista",
            startPos = new Vector3(38f, 17.5f, 32f),
            endPos   = new Vector3(16f, 15.5f, 40f),
            startLook = new Vector3(-6f, 3.0f, -6f),
            endLook   = new Vector3(2f, 2.5f, -12f),
            fov = 56f,
            duration = 9.0f
        },
        new AttractShot
        {
            label = "GoldenHourLagoonGlide",
            startPos = new Vector3(14f, 3.8f, 36f),
            endPos   = new Vector3(28f, 5.0f, 22f),
            startLook = new Vector3(-18f, 4.8f, -16f),
            endLook   = new Vector3(-12f, 6.4f, -24f),
            fov = 52f,
            duration = 9.0f
        }
    };

    private enum Mode { Attract, BlendingToPlay, Playing }
    private Mode _mode = Mode.Playing;

    private Camera _cam;
    private PLAYER_CAMERA_CONTROLLER _followCam;
    private PLAYER_CONTROLLER _player;
    private Renderer[] _playerRenderers;
    private GameObject[] _hudCanvases;
    private bool[] _hudInitialActive;
    private CanvasGroup _fadeGroup;

    private int _shotIndex;
    private float _shotTime;
    private float _blendTime;
    private Vector3 _blendStartPos;
    private Quaternion _blendStartRot;
    private float _blendStartFov;

    private bool _initialized;
    private bool _startGameRequested;
    private bool _captureMode;
    private bool _debugTrack;
    private float _logTimer;

    public bool IsAttractActive => _mode != Mode.Playing;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        gameObject.name = "CinematicAttractManager";
    }

    private void Start()
    {
        _initialized = true;

        string url = Application.absoluteURL ?? "";
        bool skipAttract = url.IndexOf("skipAttract=1", StringComparison.OrdinalIgnoreCase) >= 0;
        _captureMode = url.IndexOf("captureAttract=1", StringComparison.OrdinalIgnoreCase) >= 0;
        _debugTrack = url.IndexOf("debugTrack=1", StringComparison.OrdinalIgnoreCase) >= 0;

        ResolveReferences();

        if (skipAttract || _startGameRequested || _cam == null || shots == null || shots.Length == 0)
        {
            Debug.Log("[Attract] StartGame — skipping attract mode (early request or skipAttract).");
            FinishTransitionToPlay();
            return;
        }

        BuildFadeCurtain();
        EnterAttractMode();
    }

    private void ResolveReferences()
    {
        _cam = Camera.main;
        if (_cam == null)
            _cam = FindFirstObjectByType<Camera>();
        if (_cam != null)
            _followCam = _cam.GetComponent<PLAYER_CAMERA_CONTROLLER>();

        _player = FindFirstObjectByType<PLAYER_CONTROLLER>();
        if (_player != null)
            _playerRenderers = _player.GetComponentsInChildren<Renderer>(true);

        var allCanvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var list = new System.Collections.Generic.List<GameObject>();
        var states = new System.Collections.Generic.List<bool>();
        for (int i = 0; i < allCanvases.Length; i++)
        {
            var c = allCanvases[i];
            if (c == null || c.renderMode != RenderMode.ScreenSpaceOverlay)
                continue;
            if (c.gameObject.name == "AttractFadeCanvas")
                continue;
            list.Add(c.gameObject);
            states.Add(c.gameObject.activeSelf);
        }
        _hudCanvases = list.ToArray();
        _hudInitialActive = states.ToArray();
    }

    private void BuildFadeCurtain()
    {
        var go = new GameObject("AttractFadeCanvas");
        go.transform.SetParent(transform, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 999;

        _fadeGroup = go.AddComponent<CanvasGroup>();
        _fadeGroup.alpha = 0f;
        _fadeGroup.blocksRaycasts = false;
        _fadeGroup.interactable = false;

        var imgGo = new GameObject("Curtain");
        imgGo.transform.SetParent(go.transform, false);
        var img = imgGo.AddComponent<Image>();
        img.color = new Color(0.05f, 0.08f, 0.11f, 1f);
        img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private void EnterAttractMode()
    {
        _mode = Mode.Attract;
        _shotIndex = 0;
        _shotTime = 0f;

        if (_followCam != null)
            _followCam.enabled = false;

        PLAYER_CONTROLLER.InputBlocked = true;

        SetPlayerVisible(false);
        SetHudVisible(false);

        ApplyShotPose(_shotIndex, 0f);
        Debug.Log("[UMD_ATTRACT] Entered 3D attract mode (shots=" + shots.Length + ")");
    }

    private void SetPlayerVisible(bool visible)
    {
        if (_playerRenderers == null)
            return;
        for (int i = 0; i < _playerRenderers.Length; i++)
        {
            if (_playerRenderers[i] != null)
                _playerRenderers[i].enabled = visible;
        }
    }

    private void SetHudVisible(bool visible)
    {
        if (_hudCanvases == null)
            return;
        for (int i = 0; i < _hudCanvases.Length; i++)
        {
            if (_hudCanvases[i] != null)
                _hudCanvases[i].SetActive(visible ? _hudInitialActive[i] : false);
        }
    }

    /// <summary>
    /// Called from index.html when the user clicks Play, taps the attract screen, or presses Enter/Space.
    /// Idempotent and safe even if invoked before Start() finishes.
    /// </summary>
    public void StartGame()
    {
        _startGameRequested = true;

        if (!_initialized)
        {
            Debug.Log("[Attract] StartGame queued before Start().");
            return;
        }

        if (_mode != Mode.Attract)
            return;

        Debug.Log("[Attract] StartGame");

        if (_cam == null)
        {
            FinishTransitionToPlay();
            return;
        }

        SetPlayerVisible(true);
        if (_fadeGroup != null)
            _fadeGroup.alpha = 0f;

        _blendStartPos = _cam.transform.position;
        _blendStartRot = _cam.transform.rotation;
        _blendStartFov = _cam.fieldOfView;
        _blendTime = 0f;
        _mode = Mode.BlendingToPlay;
        Debug.Log("[UMD_ATTRACT] StartGame triggered — blending to player follow camera.");
    }

    /// <summary>
    /// Fail-safe invoked from JS if attract or blend is still active 3s after Play was requested.
    /// No-op if already in gameplay.
    /// </summary>
    public void ForcePlay()
    {
        _startGameRequested = true;
        if (!_initialized || _mode == Mode.Playing)
            return;
        Debug.Log("[Attract] ForcePlay fail-safe — snapping directly to gameplay.");
        FinishTransitionToPlay();
    }

    /// <summary>
    /// QA/Capture hook: jump immediately to shot index (0..shots.Length-1) at mid-pose with zero fade.
    /// </summary>
    public void JumpToShot(string indexStr)
    {
        if (shots == null || shots.Length == 0)
            return;
        if (!int.TryParse(indexStr, out int idx))
            idx = 0;
        _shotIndex = Mathf.Clamp(idx, 0, shots.Length - 1);
        _shotTime = shots[_shotIndex].duration * 0.45f;
        _captureMode = true;
        if (_fadeGroup != null)
            _fadeGroup.alpha = 0f;
        ApplyShotPose(_shotIndex, 0.45f);
        Debug.Log($"[UMD_ATTRACT] JumpToShot({_shotIndex}) label={shots[_shotIndex].label} pos={_cam.transform.position}");
    }

    private void LateUpdate()
    {
        if (_mode == Mode.Playing)
            return;

        if (_startGameRequested && _mode == Mode.Attract)
        {
            StartGame();
            return;
        }

        if (_cam == null)
        {
            if (_startGameRequested)
                FinishTransitionToPlay();
            return;
        }

        float dt = Time.deltaTime;

        if (_mode == Mode.Attract)
        {
            if (!_captureMode)
                _shotTime += dt;

            AttractShot shot = shots[_shotIndex];
            float dur = Mathf.Max(2f, shot.duration);
            if (_shotTime >= dur)
            {
                _shotTime -= dur;
                _shotIndex = (_shotIndex + 1) % shots.Length;
                shot = shots[_shotIndex];
                dur = Mathf.Max(2f, shot.duration);
            }

            float u = Mathf.Clamp01(_shotTime / dur);
            float eased = u * u * (3f - 2f * u);
            ApplyShotPose(_shotIndex, eased);

            if (_fadeGroup != null)
            {
                if (_captureMode)
                {
                    _fadeGroup.alpha = 0f;
                }
                else
                {
                    float fadeIn = shotFadeSeconds > 0.01f ? Mathf.Clamp01(_shotTime / shotFadeSeconds) : 1f;
                    float fadeOut = shotFadeSeconds > 0.01f ? Mathf.Clamp01((dur - _shotTime) / shotFadeSeconds) : 1f;
                    float vis = Mathf.Min(fadeIn, fadeOut);
                    _fadeGroup.alpha = 1f - vis;
                }
            }

            if (_debugTrack)
            {
                _logTimer += dt;
                if (_logTimer >= 0.5f)
                {
                    _logTimer = 0f;
                    Vector3 p = _cam.transform.position;
                    Debug.Log($"[UMD_ATTRACT] shot={_shotIndex}({shot.label}) t={_shotTime:F2} pos=({p.x:F2},{p.y:F2},{p.z:F2})");
                }
            }
        }
        else if (_mode == Mode.BlendingToPlay)
        {
            _blendTime += dt;
            float blendDur = Mathf.Max(0.15f, transitionToPlaySeconds);
            float u = Mathf.Clamp01(_blendTime / blendDur);
            float eased = u * u * (3f - 2f * u);

            Vector3 targetPos = _blendStartPos;
            Quaternion targetRot = _blendStartRot;
            float targetFov = _blendStartFov;

            if (_followCam != null)
                _followCam.GetDesiredFollowPose(out targetPos, out targetRot, out targetFov);

            _cam.transform.position = Vector3.Lerp(_blendStartPos, targetPos, eased);
            _cam.transform.rotation = Quaternion.Slerp(_blendStartRot, targetRot, eased);
            _cam.fieldOfView = Mathf.Lerp(_blendStartFov, targetFov, eased);

            if (u >= 1f || _blendTime >= 3.0f)
            {
                FinishTransitionToPlay();
            }
        }
    }

    private void ApplyShotPose(int index, float easedT)
    {
        if (_cam == null || shots == null || index < 0 || index >= shots.Length)
            return;

        AttractShot shot = shots[index];
        Vector3 pos = Vector3.Lerp(shot.startPos, shot.endPos, easedT);
        Vector3 look = Vector3.Lerp(shot.startLook, shot.endLook, easedT);
        _cam.transform.position = pos;
        _cam.transform.rotation = Quaternion.LookRotation((look - pos).normalized, Vector3.up);
        _cam.fieldOfView = shot.fov > 10f ? shot.fov : 52f;
    }

    private void FinishTransitionToPlay()
    {
        _mode = Mode.Playing;
        SetPlayerVisible(true);
        SetHudVisible(true);

        if (_followCam != null)
        {
            _followCam.SnapToFollowPose();
            _followCam.enabled = true;
        }

        PLAYER_CONTROLLER.InputBlocked = false;

        if (_fadeGroup != null)
            _fadeGroup.gameObject.SetActive(false);

        Debug.Log("[UMD_ATTRACT] Transition complete — gameplay active.");
    }
}
