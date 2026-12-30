using UnityEngine;

/// <summary>
/// Single pooled delicate water droplet ParticleSystem.
/// Uses Custom/SoftRoundParticle (procedural radial gradient in fragment shader) loaded from
/// Resources/VFX/WaterDropletMat so droplets are always soft round beads — never squares.
/// Emits more droplets when running than when walking, with automatic mobile scaling.
/// </summary>
public class WaterSplashVFXPool : MonoBehaviour
{
    public static WaterSplashVFXPool Instance { get; private set; }

    [Header("Burst Counts")]
    [SerializeField] private int walkBurstDesktop = 4;
    [SerializeField] private int walkBurstMobile = 2;
    [SerializeField] private int runBurstDesktop = 9;
    [SerializeField] private int runBurstMobile = 5;
    [SerializeField] private int landBurstDesktop = 18;
    [SerializeField] private int landBurstMobile = 10;

    [Header("Delicate Droplet Look")]
    [SerializeField] private Color dropletColorA = new Color(1.0f, 1.0f, 1.0f, 0.80f);
    [SerializeField] private Color dropletColorB = new Color(0.68f, 0.96f, 0.96f, 0.68f);

    private ParticleSystem _ps;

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

    private void EnsureParticleSystem()
    {
        _ps = GetComponent<ParticleSystem>();
        if (_ps == null)
            _ps = gameObject.AddComponent<ParticleSystem>();

        _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.58f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 3.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.105f);
        main.startColor = new ParticleSystem.MinMaxGradient(dropletColorA, dropletColorB);
        main.gravityModifier = 1.45f;
        main.maxParticles = Application.isMobilePlatform ? 96 : 220;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = _ps.emission;
        emission.enabled = false;

        var shape = _ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 36f;
        shape.radius = 0.24f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var sizeOverLifetime = _ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.55f),
            new Keyframe(0.16f, 1.0f),
            new Keyframe(1f, 0.0f)
        ));

        var colorOverLifetime = _ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var alphaGrad = new Gradient();
        alphaGrad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.85f, 0.45f), new GradientAlphaKey(0f, 1f) }
        );
        colorOverLifetime.color = new ParticleSystem.MinMaxGradient(alphaGrad);

        var renderer = GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.04f;
        renderer.lengthScale = 1.15f;

        Material mat = Resources.Load<Material>("VFX/WaterDropletMat");
        if (mat == null)
        {
            Shader s = Shader.Find("Custom/SoftRoundParticle");
            if (s != null)
            {
                mat = new Material(s);
                mat.SetFloat("_SoftInner", 0.22f);
            }
        }
        if (mat != null)
            renderer.sharedMaterial = mat;
    }

    public void EmitSplash(Vector3 worldPos, float intensity = 1f, bool isLanding = false, bool isRunning = true)
    {
        if (_ps == null)
            EnsureParticleSystem();
        if (_ps == null)
            return;

        transform.position = worldPos;

        var main = _ps.main;
        var shape = _ps.shape;

        float scale = Mathf.Clamp(intensity, 0.55f, 1.6f);
        if (isLanding)
        {
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.40f, 0.62f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.6f * scale, 5.2f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.055f, 0.12f);
            shape.angle = 52f;
            shape.radius = 0.42f;
            int count = Application.isMobilePlatform ? landBurstMobile : landBurstDesktop;
            _ps.Emit(Mathf.Clamp(Mathf.RoundToInt(count * scale), 6, 24));
        }
        else if (isRunning)
        {
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.56f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.0f * scale, 4.0f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.105f);
            shape.angle = 38f;
            shape.radius = 0.26f;
            int count = Application.isMobilePlatform ? runBurstMobile : runBurstDesktop;
            _ps.Emit(Mathf.Clamp(Mathf.RoundToInt(count * scale), 4, 12));
        }
        else
        {
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.48f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.3f * scale, 2.5f * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.085f);
            shape.angle = 30f;
            shape.radius = 0.20f;
            int count = Application.isMobilePlatform ? walkBurstMobile : walkBurstDesktop;
            _ps.Emit(Mathf.Clamp(count, 2, 6));
        }
    }
}
