using UnityEngine;

/// <summary>
/// Single shared zero-allocation ParticleSystem for trampoline mushroom pollen bursts.
/// Keeps mobile burst counts <= 24 to prevent overdraw.
/// </summary>
public class PollenVFXPool : MonoBehaviour
{
    private static PollenVFXPool _instance;

    [SerializeField] private int burstCountDesktop = 16;
    [SerializeField] private int burstCountMobile = 12;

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
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 6.0f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.20f, 0.42f);
        main.gravityModifier = 0.45f;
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
            new Keyframe(0.2f, 1.1f),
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
            renderer.sharedMaterial = mat;
        }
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
