using UnityEngine;

/// <summary>
/// Single pooled stylized water splash ParticleSystem (same lightweight pattern as PollenVFXPool).
/// Generates a crisp 32x32 circular droplet texture in memory so splashes render as round cartoon
/// droplets (never squares). Zero per-emit allocations and automatic mobile particle reduction.
/// </summary>
public class WaterSplashVFXPool : MonoBehaviour
{
    public static WaterSplashVFXPool Instance { get; private set; }

    [Header("Burst Counts")]
    [SerializeField] private int runBurstDesktop = 9;
    [SerializeField] private int runBurstMobile = 5;
    [SerializeField] private int landBurstDesktop = 22;
    [SerializeField] private int landBurstMobile = 11;

    [Header("Colors")]
    [SerializeField] private Color dropletColorA = new Color(0.99f, 1.0f, 1.0f, 0.98f);
    [SerializeField] private Color dropletColorB = new Color(0.55f, 0.96f, 0.94f, 0.92f);

    private ParticleSystem _ps;
    private static Texture2D _dropletTex;

    public static WaterSplashVFXPool GetOrCreate()
    {
        if (Instance != null)
            return Instance;

        Instance = FindFirstObjectByType<WaterSplashVFXPool>();
        if (Instance != null)
            return Instance;

        var go = new GameObject("WaterSplashVFXPool");
        Instance = go.AddComponent<WaterSplashVFXPool>();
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
        EnsureParticleSystem();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    private static Texture2D GetOrCreateDropletTexture()
    {
        if (_dropletTex != null)
            return _dropletTex;

        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "WaterDropletCircle",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        float half = (size - 1) * 0.5f;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                // Crisp cartoon round droplet with subtle soft rim
                float alpha = 1f - Mathf.SmoothStep(0.72f, 0.98f, r);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply(false, true);
        _dropletTex = tex;
        return _dropletTex;
    }

    private void EnsureParticleSystem()
    {
        _ps = GetComponent<ParticleSystem>();
        if (_ps == null)
            _ps = gameObject.AddComponent<ParticleSystem>();

        _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.58f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.4f, 4.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.34f);
        main.startColor = new ParticleSystem.MinMaxGradient(dropletColorA, dropletColorB);
        main.gravityModifier = 1.65f;
        main.maxParticles = Application.isMobilePlatform ? 84 : 180;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = _ps.emission;
        emission.enabled = false;

        var shape = _ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 40f;
        shape.radius = 0.32f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var sizeOverLifetime = _ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.65f),
            new Keyframe(0.18f, 1.15f),
            new Keyframe(1f, 0f)
        ));

        var renderer = GetComponent<ParticleSystemRenderer>();
        Shader urpUnlit = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (urpUnlit == null)
            urpUnlit = Shader.Find("Particles/Standard Unlit");
        if (urpUnlit == null)
            urpUnlit = Shader.Find("Sprites/Default");
        if (urpUnlit != null)
        {
            var mat = new Material(urpUnlit);
            mat.color = Color.white;
            Texture2D circle = GetOrCreateDropletTexture();
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", circle);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", circle);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10;
            renderer.sharedMaterial = mat;
        }
    }

    public void EmitSplash(Vector3 worldPos, float intensity = 1f, bool isLanding = false)
    {
        if (_ps == null)
            EnsureParticleSystem();
        if (_ps == null)
            return;

        transform.position = worldPos;

        var main = _ps.main;
        var shape = _ps.shape;

        float scale = Mathf.Clamp(intensity, 0.55f, 1.8f);
        if (isLanding)
        {
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.4f * scale, 6.4f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.24f, 0.44f);
            shape.angle = 54f;
            shape.radius = 0.52f;
            int count = Application.isMobilePlatform ? landBurstMobile : landBurstDesktop;
            _ps.Emit(Mathf.Clamp(Mathf.RoundToInt(count * scale), 8, 30));
        }
        else
        {
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f * scale, 4.4f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.34f);
            shape.angle = 40f;
            shape.radius = 0.32f;
            int count = Application.isMobilePlatform ? runBurstMobile : runBurstDesktop;
            _ps.Emit(Mathf.Clamp(Mathf.RoundToInt(count * scale), 3, 14));
        }
    }
}
