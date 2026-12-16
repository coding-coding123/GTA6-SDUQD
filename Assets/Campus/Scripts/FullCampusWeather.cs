using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;

[DefaultExecutionOrder(100)]
[RequireComponent(typeof(Light))]
public sealed class FullCampusWeather : MonoBehaviour
{
    public enum Weather { Sunny, Cloudy, Rain, Clearing }
    public Weather weather = Weather.Sunny;
    public bool automaticCycle = true;
    [Min(1)] public float secondsPerWeather = 55f;
    [Min(0.1f)] public float transitionSeconds = 12f;
    [Range(0f, 24f)] public float timeOfDay = 8.5f;
    [Min(30f)] public float realSecondsPerDay = 480f;
    public Camera playerCamera;
    public Material rainMaterial;

    private Light sunlight;
    private float sunnyIntensity, cloud, rainfall, elapsed;
    internal float Rainfall => rainfall;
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
    private Color skyTint, originalFogColor, originalAmbient;
    private bool originalFog;
    private FogMode originalMode;
    private float originalDensity;
    private Light moonlight;
    private readonly List<Light> streetLights = new List<Light>();
    private float streetLightTimer;
    private Vector3 sunDirection;
    private float nightAmount;

    private void OnEnable()
    {
        sunlight = GetComponent<Light>();
        sunnyIntensity = sunlight.intensity;
        originalFog = RenderSettings.fog;
        originalMode = RenderSettings.fogMode;
        originalDensity = RenderSettings.fogDensity;
        originalFogColor = RenderSettings.fogColor;
        originalAmbient = RenderSettings.ambientLight;
        originalSky = RenderSettings.skybox;
        if (originalSky && originalSky.HasProperty("_Exposure"))
        {
            sky = new Material(originalSky);
            skyExposure = sky.GetFloat("_Exposure");
            skyTint = sky.HasProperty("_Tint") ? sky.GetColor("_Tint") : Color.white;
            RenderSettings.skybox = sky;
        }
        previous = weather;
        elapsed = cloud = rainfall = 0f;
        rain = CreateRain();
        spray = CreateSplash(rain.transform);
        moonlight = CreateMoonlight();
        CreateStreetLights();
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

        // EmitExposedDrop already performs one precise roof/ground raycast and
        // assigns each streak the exact lifetime to that hit. Enabling the
        // particle system's high-quality world collision repeated the same
        // physics work for every moving drop and caused avoidable rain-time
        // CPU spikes without changing the visible result.
        var collision = particles.collision;
        collision.enabled = false;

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
        if (CampusIntro.Active) return;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (shift && Input.GetKeyDown(KeyCode.Alpha1)) Select(Weather.Sunny);
        else if (shift && Input.GetKeyDown(KeyCode.Alpha2)) Select(Weather.Cloudy);
        else if (shift && Input.GetKeyDown(KeyCode.Alpha3)) Select(Weather.Rain);
        else if (shift && Input.GetKeyDown(KeyCode.Alpha4)) Select(Weather.Clearing);
        else if (automaticCycle)
        {
            elapsed += Time.deltaTime;
            if (elapsed >= secondsPerWeather) Select((Weather)(((int)weather + 1) % 4));
        }
        timeOfDay = Mathf.Repeat(timeOfDay + Time.deltaTime * 24f / realSecondsPerDay, 24f);
        if (previous != weather) Select(weather);
        float step = Time.deltaTime / Mathf.Max(0.1f, transitionSeconds);
        float targetCloud = weather == Weather.Sunny ? 0f : weather == Weather.Cloudy ? 0.72f
            : weather == Weather.Rain ? 1f : 0.28f;
        cloud = Mathf.MoveTowards(cloud, targetCloud, step);
        rainfall = Mathf.MoveTowards(rainfall, weather == Weather.Rain ? 1f : 0f, step);
        UpdateCelestialLighting();
        RenderSettings.fog = cloud > 0f || originalFog;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        float weatherFog = Mathf.Lerp(0.00015f, rainfall > 0.05f ? 0.0026f : 0.0008f, cloud);
        RenderSettings.fogDensity = Mathf.Max(originalFog ? originalDensity : 0f, weatherFog);
        var dayFog = Color.Lerp(originalFogColor, new Color(0.45f, 0.51f, 0.57f), cloud);
        RenderSettings.fogColor = Color.Lerp(dayFog, new Color(0.055f, 0.085f, 0.14f), nightAmount);
        if (sky)
        {
            if (sky.HasProperty("_Cloudiness")) sky.SetFloat("_Cloudiness", cloud);
            if (sky.HasProperty("_CloudDrift")) sky.SetFloat("_CloudDrift", Time.time * 0.12f);
            if (sky.HasProperty("_Night")) sky.SetFloat("_Night", nightAmount);
            if (sky.HasProperty("_SunDirection")) sky.SetVector("_SunDirection", sunDirection);
            if (sky.HasProperty("_MoonDirection")) sky.SetVector("_MoonDirection", -sunDirection);
            if (sky.HasProperty("_Rotation")) sky.SetFloat("_Rotation", 110f + Time.time * 0.055f);
            sky.SetFloat("_Exposure", skyExposure * Mathf.Lerp(1f, 0.78f, cloud));
            if (sky.HasProperty("_Tint"))
                sky.SetColor("_Tint", Color.Lerp(skyTint, new Color(0.47f, 0.49f, 0.52f), cloud));
        }
        if (playerCamera) rain.transform.position = playerCamera.transform.position + Vector3.up * 6f;
        if (rainfall > 0f && !rain.isPlaying) rain.Play(false);
        if (rainfall == 0f && rain.isEmitting) rain.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        if (playerCamera) UpdateImpacts();
        UpdateStreetLights();
    }

    private void UpdateCelestialLighting()
    {
        float solarAngle = (timeOfDay - 6f) / 12f * Mathf.PI;
        float elevation = Mathf.Sin(solarAngle) * 67f;
        float azimuth = Mathf.Lerp(82f, 278f, Mathf.Repeat(timeOfDay - 6f, 24f) / 24f);
        sunDirection = DirectionFromElevation(elevation, azimuth);
        transform.rotation = Quaternion.LookRotation(-sunDirection, Vector3.up);

        float daylight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-5f, 8f, elevation));
        nightAmount = 1f - daylight;
        float warm = 1f - Mathf.SmoothStep(0f, 18f, elevation);
        sunlight.color = Color.Lerp(new Color(1f, 0.97f, 0.91f), new Color(1f, 0.66f, 0.42f), warm);
        sunlight.intensity = sunnyIntensity * daylight * Mathf.Lerp(1f, 0.34f, cloud);

        if (moonlight != null)
        {
            moonlight.transform.rotation = Quaternion.LookRotation(sunDirection, Vector3.up);
            moonlight.intensity = 0.24f * nightAmount * Mathf.Lerp(1f, 0.42f, cloud);
            moonlight.enabled = moonlight.intensity > 0.005f;
        }

        var nightAmbient = new Color(0.105f, 0.145f, 0.235f);
        var cloudAmbient = Color.Lerp(originalAmbient, new Color(0.34f, 0.38f, 0.43f), cloud);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.Lerp(cloudAmbient, nightAmbient, nightAmount);
        RenderSettings.ambientIntensity = Mathf.Lerp(1.05f, 0.88f, nightAmount);
    }

    private static Vector3 DirectionFromElevation(float elevationDegrees, float azimuthDegrees)
    {
        float elevation = elevationDegrees * Mathf.Deg2Rad;
        float azimuth = azimuthDegrees * Mathf.Deg2Rad;
        float horizontal = Mathf.Cos(elevation);
        return new Vector3(Mathf.Sin(azimuth) * horizontal, Mathf.Sin(elevation),
            Mathf.Cos(azimuth) * horizontal).normalized;
    }

    private Light CreateMoonlight()
    {
        var moon = new GameObject("Moon Directional Light");
        moon.transform.SetParent(transform, false);
        var light = moon.AddComponent<Light>();
        light.type = LightType.Directional;
        light.color = new Color(0.54f, 0.66f, 0.88f);
        light.intensity = 0f;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 0.38f;
        light.enabled = false;
        return light;
    }

    private void CreateStreetLights()
    {
        var campus = GameObject.Find("FullCampus");
        if (campus == null) return;
        var positions = new List<Vector3>();
        foreach (var renderer in campus.GetComponentsInChildren<Renderer>())
        {
            string objectName = renderer.name;
            if (!objectName.Contains("路灯") && !objectName.Contains("灯杆")
                && !objectName.Contains("庭院灯") && !objectName.Contains("照明灯")) continue;
            var bounds = renderer.bounds;
            Vector3 position = new Vector3(bounds.center.x,
                bounds.size.y > 2f ? bounds.max.y - 0.2f : bounds.center.y + 4.2f, bounds.center.z);
            bool duplicate = false;
            for (int i = 0; i < positions.Count; i++)
                if ((positions[i] - position).sqrMagnitude < 7f * 7f) { duplicate = true; break; }
            if (duplicate) continue;
            positions.Add(position);
            if (positions.Count >= 96) break;
        }
        if (positions.Count < 32) AddFallbackStreetLightPositions(positions);

        for (int i = 0; i < positions.Count; i++)
        {
            var lamp = new GameObject("Campus Street Light " + (i + 1));
            lamp.transform.SetParent(transform, false);
            lamp.transform.position = positions[i];
            var light = lamp.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.78f, 0.48f);
            light.intensity = 5.2f;
            light.range = 23f;
            light.shadows = LightShadows.None;
            light.enabled = false;
            streetLights.Add(light);
        }

        // Landmark lights authored by the map-detail pass participate in the
        // same day/night and distance culling as generated street lights.
        foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
        {
            if (light.name.StartsWith("Campus Authored Night Light") && !streetLights.Contains(light))
                streetLights.Add(light);
        }
    }

    private static void AddFallbackStreetLightPositions(List<Vector3> positions)
    {
        // The imported Blender scene merges most lamp meshes into large blocks,
        // so their renderer names are not individually discoverable. These
        // points follow the principal campus walks and guarantee readable,
        // evenly spaced night navigation over the whole map.
        Vector2[] plan =
        {
            new Vector2(185,-105), new Vector2(90,-105), new Vector2(-10,-105),
            new Vector2(-110,-105), new Vector2(-205,-105), new Vector2(185,-25),
            new Vector2(70,-25), new Vector2(-55,-25), new Vector2(-185,-25),
            new Vector2(105,90), new Vector2(105,230), new Vector2(70,355),
            new Vector2(-35,95), new Vector2(-35,235), new Vector2(-35,355),
            new Vector2(-190,75), new Vector2(-315,75), new Vector2(-430,110),
            new Vector2(-210,215), new Vector2(-350,220), new Vector2(-485,235),
            new Vector2(-120,465), new Vector2(-245,510), new Vector2(-390,520),
            new Vector2(-525,485), new Vector2(-560,615), new Vector2(-370,620),
            new Vector2(-170,590), new Vector2(-175,690), new Vector2(-335,690),
            new Vector2(-480,735), new Vector2(-430,845), new Vector2(-250,850),
            new Vector2(100,450), new Vector2(235,445), new Vector2(325,525),
            new Vector2(285,690), new Vector2(155,820), new Vector2(70,650),
            new Vector2(-50,-430), new Vector2(85,-500), new Vector2(100,-650),
            new Vector2(-55,-690), new Vector2(-150,-835), new Vector2(60,-870),
            new Vector2(100,-1030), new Vector2(-25,-1160), new Vector2(-175,-1030),
            new Vector2(-525,-350), new Vector2(-625,-480), new Vector2(-675,-640),
            new Vector2(-585,-760), new Vector2(-500,-570), new Vector2(-210,920),
            new Vector2(-300,1040), new Vector2(-285,1145), new Vector2(-150,1050)
        };
        for (int i = 0; i < plan.Length && positions.Count < 96; i++)
        {
            var candidate = new Vector3(plan[i].x, 6f, plan[i].y);
            if (Physics.Raycast(new Vector3(candidate.x, 160f, candidate.z), Vector3.down,
                out var hit, 210f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                candidate.y = hit.point.y + 6.2f;
            bool duplicate = false;
            for (int p = 0; p < positions.Count; p++)
                if ((positions[p] - candidate).sqrMagnitude < 7f * 7f) { duplicate = true; break; }
            if (!duplicate) positions.Add(candidate);
        }
    }

    private void UpdateStreetLights()
    {
        streetLightTimer -= Time.deltaTime;
        if (streetLightTimer > 0f) return;
        streetLightTimer = 0.4f;
        Vector3 viewer = playerCamera ? playerCamera.transform.position : Vector3.zero;
        bool night = nightAmount > 0.22f;
        for (int i = 0; i < streetLights.Count; i++)
        {
            var light = streetLights[i];
            bool nearby = !playerCamera || (light.transform.position - viewer).sqrMagnitude < 180f * 180f;
            light.enabled = night && nearby;
            light.intensity = 5.2f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0.75f, nightAmount));
        }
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

    private void OnGUI()
    {
        int hour = Mathf.FloorToInt(timeOfDay);
        int minute = Mathf.FloorToInt((timeOfDay - hour) * 60f);
        using var hud = CampusHudLayout.Begin();
        GUI.Box(hud.Weather,
            $"Campus time {hour:00}:{minute:00}    Weather: {weather}\n"
            + "Shift + 1 Sunny  2 Cloudy  3 Rain  4 Clearing");
    }

    private void OnDisable()
    {
        sunlight.intensity = sunnyIntensity;
        RenderSettings.fog = originalFog;
        RenderSettings.fogMode = originalMode;
        RenderSettings.fogDensity = originalDensity;
        RenderSettings.fogColor = originalFogColor;
        RenderSettings.ambientLight = originalAmbient;
        if (sky)
        {
            RenderSettings.skybox = originalSky;
            Destroy(sky);
        }
        if (rain) Destroy(rain.gameObject);
        if (moonlight) Destroy(moonlight.gameObject);
        for (int i = 0; i < streetLights.Count; i++)
            if (streetLights[i] && streetLights[i].transform.parent == transform)
                Destroy(streetLights[i].gameObject);
        streetLights.Clear();
    }
}
