using UnityEngine;

/// <summary>
/// Single shared zero-allocation ParticleSystem for trampoline mushroom pollen bursts.
/// Uses Custom/SoftRoundParticle (Resources/VFX/SoftPollenMat) so pollen renders as soft round
/// glowing motes rather than opaque squares. Keeps mobile burst counts <= 24.
/// </summary>
public class PollenVFXPool : MonoBehaviour
{
    private static PollenVFXPool _instance;

    [SerializeField] private int burstCountDesktop = 16;
    [SerializeField] private int burstCountMobile = 10;

    private ParticleSystem _ps;

    public static PollenVFXPool GetOrCreate()
    {
        if (_instance != null)
            return _instance;

        _instance = FindFirstObjectByType<PollenVFXPool>();
        if (_instance != null)
            return _instance;

        var go = new GameObject("PollenVFXPool");
        _instance = go.AddComponent<PollenVFXPool>();
        return _instance;
    }

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;
        BuildParticleSystem();
    }

    private void BuildParticleSystem()
    {
        _ps = gameObject.AddComponent<ParticleSystem>();
        _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = _ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 5.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.22f);
        main.gravityModifier = 0.35f;
        main.maxParticles = 80;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = _ps.emission;
        emission.enabled = false;

        var shape = _ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.85f;

        var sizeOverLifetime = _ps.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.5f),
            new Keyframe(0.2f, 1.0f),
            new Keyframe(1f, 0f)
        ));

        var colorOverLifetime = _ps.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var alphaGrad = new Gradient();
        alphaGrad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.8f, 0.55f), new GradientAlphaKey(0f, 1f) }
        );
        colorOverLifetime.color = new ParticleSystem.MinMaxGradient(alphaGrad);

        var renderer = GetComponent<ParticleSystemRenderer>();
        Material mat = Resources.Load<Material>("VFX/SoftPollenMat");
        if (mat == null)
        {
            Shader s = Shader.Find("Custom/SoftRoundParticle");
            if (s != null)
            {
                mat = new Material(s);
                mat.SetFloat("_SoftInner", 0.15f);
            }
        }
        if (mat != null)
            renderer.sharedMaterial = mat;
    }

    public void EmitPollen(Vector3 worldPos, Color capColor)
    {
        if (_ps == null)
            return;

        transform.position = worldPos;
        var main = _ps.main;
        Color bright = Color.Lerp(capColor, Color.white, 0.35f);
        main.startColor = new ParticleSystem.MinMaxGradient(capColor, bright);

        int count = Application.isMobilePlatform ? burstCountMobile : burstCountDesktop;
        _ps.Emit(Mathf.Clamp(count, 8, 24));
    }
}
