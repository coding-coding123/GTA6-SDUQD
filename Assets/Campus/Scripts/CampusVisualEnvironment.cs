using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Neutral Qingdao daylight for inspecting the evidence-backed campus model.
// A readable daytime baseline is intentionally used instead of the optional
// sunset presentation, so stone, brick, road markings and planting can be
// compared directly with the source photographs.
[DefaultExecutionOrder(-200)]
[RequireComponent(typeof(Light))]
public sealed class CampusVisualEnvironment : MonoBehaviour
{
    public Material daylightSkybox;
    public Camera playerCamera;

    [Header("Reference lighting")]
    public Color sunlightColor = new Color(1f, 0.997f, 0.985f, 1f);
    [Min(0f)] public float sunlightIntensity = 1.35f;
    [Range(0f, 1f)] public float shadowStrength = 0.56f;
    [Min(0f)] public float reflectionIntensity = 0.82f;

    private GameObject volumeObject;
    private VolumeProfile runtimeProfile;

    private void OnEnable()
    {
        ConfigureEnvironment();
    }

    private void ConfigureEnvironment()
    {
#if UNITY_EDITOR
        // The editor was being throttled to roughly five frames per second
        // whenever Hub had focus, invalidating timing-sensitive gait/combat
        // audits. This affects editor validation only; the Windows build keeps
        // its normal foreground/background policy.
        Application.runInBackground = true;
#endif
        // Editor play mode inherits the editor's last selected tier, which was
        // often High Fidelity even though Standalone defaulted to Balanced.
        // Select the intended pipeline asset before applying the per-scene
        // limits so editor tests and Windows builds render the same workload.
        if (QualitySettings.GetQualityLevel() != 1)
            QualitySettings.SetQualityLevel(1, true);

        var sun = GetComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = sunlightColor;
        sun.intensity = sunlightIntensity;
        sun.colorTemperature = 6500f;
        sun.useColorTemperature = true;
        // A single medium-resolution soft sun keeps useful contact shadows
        // without rendering four full campus cascades every frame.
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = shadowStrength;
        sun.shadowBias = 0.035f;
        sun.shadowNormalBias = 0.28f;
        sun.shadowNearPlane = 0.2f;

        // High, slightly south-western daylight keeps the west gate and main
        // library axis readable while retaining clear architectural relief.
        transform.rotation = Quaternion.Euler(48f, -32f, 0f);
        RenderSettings.sun = sun;

        if (daylightSkybox != null)
        {
            RenderSettings.skybox = daylightSkybox;
            DynamicGI.UpdateEnvironment();
        }

        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.52f, 0.55f, 0.58f);
        RenderSettings.ambientSkyColor = new Color(0.52f, 0.62f, 0.74f);
        RenderSettings.ambientEquatorColor = new Color(0.36f, 0.40f, 0.43f);
        RenderSettings.ambientGroundColor = new Color(0.17f, 0.16f, 0.14f);
        RenderSettings.ambientIntensity = 1.12f;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.reflectionIntensity = reflectionIntensity;
        RenderSettings.reflectionBounces = 1;
        DynamicGI.UpdateEnvironment();

        // Do not override the Balanced quality tier with the former showcase
        // settings (4 cascades, 150 m shadows and forced anisotropy). Those
        // values made the full campus and the moving vehicle camera GPU-bound.
        QualitySettings.shadows = UnityEngine.ShadowQuality.All;
        QualitySettings.shadowResolution = UnityEngine.ShadowResolution.Medium;
        QualitySettings.shadowCascades = 1;
        QualitySettings.shadowDistance = 55f;
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
        QualitySettings.realtimeReflectionProbes = false;
        QualitySettings.lodBias = 1f;
        QualitySettings.antiAliasing = 0;
        QualitySettings.streamingMipmapsActive = true;

        if (playerCamera == null) playerCamera = Camera.main;
        if (playerCamera != null)
        {
            playerCamera.allowHDR = true;
            playerCamera.allowMSAA = false;
            playerCamera.farClipPlane = 1100f;
            var cameraData = playerCamera.GetComponent<UniversalAdditionalCameraData>();
            if (cameraData != null)
            {
                cameraData.renderPostProcessing = true;
                cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                cameraData.antialiasingQuality = AntialiasingQuality.Low;
                cameraData.dithering = true;
                cameraData.stopNaN = true;
            }
        }

        BuildRuntimeVolume();

        var campus = GameObject.Find("FullCampus");
        if (campus != null && campus.GetComponent<CampusWaterAnimator>() == null)
            campus.AddComponent<CampusWaterAnimator>();
    }

    private void BuildRuntimeVolume()
    {
        if (volumeObject != null) return;

        volumeObject = new GameObject("Campus Global Visual Volume");
        volumeObject.transform.SetParent(transform, false);
        volumeObject.hideFlags = HideFlags.DontSave;
        var volume = volumeObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 50f;

        runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        runtimeProfile.hideFlags = HideFlags.DontSave;
        volume.sharedProfile = runtimeProfile;

        var tone = runtimeProfile.Add<Tonemapping>(true);
        // Neutral is deliberately used for the map-review baseline. ACES made
        // the grey stone and shaded glazing unnaturally black and exaggerated
        // the red roofs, which hid geometry and material errors.
        tone.mode.Override(TonemappingMode.Neutral);

        var color = runtimeProfile.Add<ColorAdjustments>(true);
        color.postExposure.Override(0.30f);
        color.contrast.Override(-3f);
        color.saturation.Override(-4f);
        color.colorFilter.Override(Color.white);

        var whiteBalance = runtimeProfile.Add<WhiteBalance>(true);
        whiteBalance.temperature.Override(-4f);
        whiteBalance.tint.Override(0f);

        var bloom = runtimeProfile.Add<Bloom>(true);
        bloom.intensity.Override(0.025f);
        bloom.threshold.Override(1.18f);
        bloom.scatter.Override(0.42f);
        bloom.highQualityFiltering.Override(false);

        var vignette = runtimeProfile.Add<Vignette>(true);
        vignette.intensity.Override(0f);
        vignette.smoothness.Override(0.28f);
        vignette.rounded.Override(true);

        var chromatic = runtimeProfile.Add<ChromaticAberration>(true);
        chromatic.intensity.Override(0f);
    }

    private void OnDisable()
    {
        if (volumeObject != null)
        {
            if (Application.isPlaying) Destroy(volumeObject);
            else DestroyImmediate(volumeObject);
        }
        if (runtimeProfile != null)
        {
            if (Application.isPlaying) Destroy(runtimeProfile);
            else DestroyImmediate(runtimeProfile);
        }
    }
}
