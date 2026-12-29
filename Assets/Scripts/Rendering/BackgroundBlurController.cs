using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Subtle Gaussian Depth of Field on the distant background only.
/// Automatically uses lighter settings (or disables) on mobile WebGL to keep FPS smooth.
/// </summary>
public class BackgroundBlurController : MonoBehaviour
{
    [Header("Volume Reference")]
    [SerializeField] private Volume globalVolume;

    [Header("Enable")]
    [SerializeField] private bool enableBlur = true;
    [SerializeField] private bool disableOnMobile = false;

    [Header("Desktop Gaussian DoF (meters)")]
    [SerializeField] private float desktopStart = 55f;
    [SerializeField] private float desktopEnd = 160f;
    [SerializeField, Range(0.5f, 1.5f)] private float desktopMaxRadius = 0.65f;

    [Header("Mobile Gaussian DoF (meters)")]
    [SerializeField] private float mobileStart = 65f;
    [SerializeField] private float mobileEnd = 175f;
    [SerializeField, Range(0.5f, 1.5f)] private float mobileMaxRadius = 0.50f;

    [Header("Quality")]
    [SerializeField] private bool highQualitySampling = false;

    private DepthOfField _dof;

    private void Start()
    {
        ApplySettings();
    }

    private void OnValidate()
    {
        if (Application.isPlaying)
            ApplySettings();
    }

    public void ApplySettings()
    {
        if (globalVolume == null)
            globalVolume = GetComponent<Volume>();

        if (globalVolume == null || globalVolume.profile == null)
            return;

        if (!globalVolume.profile.TryGet(out _dof))
            return;

        bool isMobile = Application.isMobilePlatform;
        bool active = enableBlur && !(isMobile && disableOnMobile);

        _dof.active = active;
        if (!active)
            return;

        _dof.mode.overrideState = true;
        _dof.mode.value = DepthOfFieldMode.Gaussian;

        _dof.gaussianStart.overrideState = true;
        _dof.gaussianStart.value = isMobile ? mobileStart : desktopStart;

        _dof.gaussianEnd.overrideState = true;
        _dof.gaussianEnd.value = isMobile ? mobileEnd : desktopEnd;

        _dof.gaussianMaxRadius.overrideState = true;
        _dof.gaussianMaxRadius.value = isMobile ? mobileMaxRadius : desktopMaxRadius;

        _dof.highQualitySampling.overrideState = true;
        _dof.highQualitySampling.value = highQualitySampling;
    }
}
