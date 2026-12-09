using UnityEngine;
using UnityEngine.Rendering;

[DefaultExecutionOrder(100)]
[RequireComponent(typeof(Light))]
public sealed class FullCampusWeather : MonoBehaviour
{
    public enum Weather { Sunny, Overcast, Rain }
    public Weather weather = Weather.Sunny;
    public bool automaticCycle = true;
    [Min(1)] public float secondsPerWeather = 45f;
    [Min(0.1f)] public float transitionSeconds = 5f;
    public Camera playerCamera;
    public Material rainMaterial;

    private Light sunlight;
    private float sunnyIntensity, cloud, rainfall, elapsed;
    private Weather previous;
    private ParticleSystem rain, spray;
    private readonly Impact[] impacts = new Impact[64];
    private int nextImpact;
    private float dropBudget, backgroundBudget;

    private struct Impact
    {
        public Vector3 point, normal;
        public float arrival;
        public bool pending;
    }
    private Material originalSky, sky;
    private float skyExposure;
    private Color skyTint, originalFogColor;
    private bool originalFog;
    private FogMode originalMode;
    private float originalDensity;

    private void OnEnable()
    {
        sunlight = GetComponent<Light>();
        sunnyIntensity = sunlight.intensity;
        originalFog = RenderSettings.fog;
        originalMode = RenderSettings.fogMode;
        originalDensity = RenderSettings.fogDensity;
        originalFogColor = RenderSettings.fogColor;
        originalSky = RenderSettings.skybox;
        if (originalSky && originalSky.HasProperty("_Exposure") && originalSky.HasProperty("_SkyTint"))
        {
            sky = new Material(originalSky);
            skyExposure = sky.GetFloat("_Exposure");
            skyTint = sky.GetColor("_SkyTint");
            RenderSettings.skybox = sky;
        }
        previous = weather;
        elapsed = cloud = rainfall = 0f;
        rain = CreateRain();
        spray = CreateSplash(rain.transform);
        System.Array.Clear(impacts, 0, impacts.Length);
        dropBudget = backgroundBudget = 0f;
    }

    private ParticleSystem CreateRain()
    {
        var emitter = new GameObject("Local Rain");
        emitter.transform.SetParent(transform, false);
        emitter.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        var particles = emitter.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = particles.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startSize = 0.035f;
        main.startSpeed = 14f;
        main.startLifetime = 1.05f;
        main.maxParticles = 400;
        main.startColor = new Color(0.8f, 0.88f, 1f, 0.58f);
        var shape = particles.shape;
        shape.enabled = false;
        var emission = particles.emission;
        emission.enabled = false;
        var renderer = emitter.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = rainMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.022f;
        renderer.lengthScale = 1f;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        var collision = particles.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.quality = ParticleSystemCollisionQuality.High;
        collision.collidesWith = Physics.DefaultRaycastLayers;
        collision.enableDynamicColliders = false;
        collision.lifetimeLoss = 1f;
        collision.bounce = 0f;

        return particles;
    }

    private ParticleSystem CreateSplash(Transform rainEmitter)
    {
        var obj = new GameObject("Ground Splash");
        obj.transform.SetParent(rainEmitter, false);
        obj.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
        var splash = obj.AddComponent<ParticleSystem>();
        splash.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = splash.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = new Color(0.88f, 0.95f, 1f, 0.95f);
        main.gravityModifier = 1.25f;
        main.maxParticles = 256;
        var emission = splash.emission;
        emission.enabled = false;
        var shape = splash.shape;
        shape.enabled = false;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        var size = splash.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
        var renderer = obj.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = rainMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        splash.Play(false);
        return splash;
    }

    private void LateUpdate()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1)) Select(Weather.Sunny);
        else if (Input.GetKeyDown(KeyCode.Alpha2)) Select(Weather.Overcast);
        else if (Input.GetKeyDown(KeyCode.Alpha3)) Select(Weather.Rain);
        else if (automaticCycle)
        {
            elapsed += Time.deltaTime;
            if (elapsed >= secondsPerWeather) Select((Weather)(((int)weather + 1) % 3));
        }
        if (previous != weather) Select(weather);
        float step = Time.deltaTime / Mathf.Max(0.1f, transitionSeconds);
        cloud = Mathf.MoveTowards(cloud, weather == Weather.Sunny ? 0f : weather == Weather.Rain ? 1f : 0.7f, step);
        rainfall = Mathf.MoveTowards(rainfall, weather == Weather.Rain ? 1f : 0f, step);
        sunlight.intensity = sunnyIntensity * Mathf.Lerp(1f, 0.32f, cloud);
        RenderSettings.fog = cloud > 0f || originalFog;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = Mathf.Lerp(originalFog ? originalDensity : 0f, 0.014f, cloud);
        RenderSettings.fogColor = Color.Lerp(originalFogColor, new Color(0.42f, 0.48f, 0.55f), cloud);
        if (sky)
        {
            sky.SetFloat("_Exposure", skyExposure * Mathf.Lerp(1f, 0.38f, cloud));
            sky.SetColor("_SkyTint", Color.Lerp(skyTint, new Color(0.7f, 0.68f, 0.65f), cloud));
        }
        if (playerCamera) rain.transform.position = playerCamera.transform.position + Vector3.up * 6f;
        if (rainfall > 0f && !rain.isPlaying) rain.Play(false);
        if (rainfall == 0f && rain.isEmitting) rain.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        if (playerCamera) UpdateImpacts();
    }

    // Trace a few foreground drops before emitting them. Use the same trajectory
    // for their visible streak and their impact, even on stairs and sloping roads.
    private void UpdateImpacts()
    {
        float now = Time.time;
        for (int i = 0; i < impacts.Length; i++)
        {
            if (!impacts[i].pending || impacts[i].arrival > now) continue;
            EmitSplash(impacts[i].point, impacts[i].normal);
            impacts[i].pending = false;
        }

        dropBudget = Mathf.Min(6f, dropBudget + 42f * rainfall * Time.deltaTime);
        var cameraTransform = playerCamera.transform;
        Vector3 forward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        backgroundBudget = Mathf.Min(40f, backgroundBudget + 500f * rainfall * Time.deltaTime);
        while (backgroundBudget >= 1f)
        {
            backgroundBudget -= 1f;
            var offset = new Vector3(Random.Range(-6f, 6f), 6f, Random.Range(-6f, 6f));
            EmitExposedDrop(cameraTransform.position + offset, false);
        }
        while (dropBudget >= 1f)
        {
            dropBudget -= 1f;
            var origin = cameraTransform.position + forward * Random.Range(1.3f, 6f)
                + right * Random.Range(-3.2f, 3.2f) + Vector3.up * 5f;
            EmitExposedDrop(origin, true);
        }
    }

    private void EmitExposedDrop(Vector3 origin, bool splashOnImpact)
    {
        // Looking down from above the campus also detects single-sided roof tops.
        const float skyHeight = 512f;
        const float fallDistance = 14f;
        bool hitSurface = Physics.Raycast(origin + Vector3.up * skyHeight, Vector3.down,
            out var hit, skyHeight + fallDistance, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        float distance = hitSurface ? origin.y - hit.point.y : fallDistance;
        if (distance <= 0.05f) return;
        float travelTime = distance / 14f;
        rain.Emit(new ParticleSystem.EmitParams {
            position = origin, velocity = Vector3.down * 14f, startLifetime = travelTime
        }, 1);
        if (!splashOnImpact || !hitSurface || hit.normal.y < 0.45f || hit.collider is CharacterController)
            return;
        impacts[nextImpact] = new Impact { point = hit.point, normal = hit.normal,
            arrival = Time.time + travelTime, pending = true };
        nextImpact = (nextImpact + 1) % impacts.Length;
    }

    private void EmitSplash(Vector3 point, Vector3 normal)
    {
        Quaternion surface = Quaternion.FromToRotation(Vector3.up, normal);
        float phase = Random.value * Mathf.PI * 2f;
        for (int i = 0; i < 6; i++)
        {
            float angle = phase + i * Mathf.PI / 3f;
            var radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            var velocity = radial * Random.Range(0.55f, 1.05f) + Vector3.up * Random.Range(1.1f, 1.8f);
            spray.Emit(new ParticleSystem.EmitParams {
                position = point + normal * 0.03f, velocity = surface * velocity,
                startSize = Random.Range(0.045f, 0.075f), startLifetime = 2f * velocity.y / 12.26f
            }, 1);
        }
    }

    private void Select(Weather value)
    {
        previous = weather = value;
        elapsed = 0f;
    }

    private void OnDisable()
    {
        sunlight.intensity = sunnyIntensity;
        RenderSettings.fog = originalFog;
        RenderSettings.fogMode = originalMode;
        RenderSettings.fogDensity = originalDensity;
        RenderSettings.fogColor = originalFogColor;
        if (sky)
        {
            RenderSettings.skybox = originalSky;
            Destroy(sky);
        }
        if (rain) Destroy(rain.gameObject);
    }
}
