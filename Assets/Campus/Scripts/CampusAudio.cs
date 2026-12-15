using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class CampusAudio : MonoBehaviour
{
    private readonly System.Random variation = new System.Random();
    private readonly AudioSource[] effects = new AudioSource[8];
    private readonly RaycastHit[] groundHits = new RaycastHit[24];
    private readonly List<Material> materials = new List<Material>(16);
    private AudioClip[] hardSteps, grassSteps, hardLandings, grassLandings;
    private AudioClip[] lowVoices, highVoices, contacts, crashes;
    private AudioClip doorEnter, doorExit, scrape, knock, engineStop, metalHit;
    private float nextKnock;
    private AudioSource engine, rolling, brake, rain;
    private CampusVehicleController vehicle;
    private FullCampusWeather weather;
    private float airborneTime, strideDistance, nextVoice, nextCrash;
    private bool hadGround, rightFoot, moving;
    private int lastTake = -1;
    private int nextEffect;

    private void Awake()
    {
        weather = FindAnyObjectByType<FullCampusWeather>();
        hardSteps = LoadSet("HardStep", 6);
        grassSteps = LoadSet("GrassStep", 6);
        hardLandings = LoadSet("HardLand", 2);
        grassLandings = LoadSet("GrassLand", 2);
        lowVoices = LoadSet("LowVoice", 4);
        highVoices = LoadSet("HighVoice", 4);
        contacts = LoadSet("Contact", 3);
        crashes = LoadSet("Crash", 2);
        scrape = Load("MetalScrape");
        knock = Load("EngineKnock");
        engineStop = Load("EngineStop");
        metalHit = Load("MetalHit");
        doorEnter = Load("DoorEnter");
        doorExit = Load("DoorExit");
        for (int index = 0; index < effects.Length; index++)
            effects[index] = CreateSource("Effect " + index);
        engine = CreateSource("Engine", true);
        rolling = CreateSource("Rolling", true);
        brake = CreateSource("Brake", true);
        rain = CreateSource("Rain", true);
    }

    private static AudioClip Load(string key)
    {
        var clip = Resources.Load<AudioClip>("CampusAudio/" + key);
        if (clip == null) Debug.LogWarning("Missing campus sound: " + key);
        return clip;
    }

    private static AudioClip[] LoadSet(string prefix, int count)
    {
        var clips = new AudioClip[count];
        for (int index = 0; index < count; index++)
            clips[index] = Load(prefix + (index + 1));
        return clips;
    }

    private AudioSource CreateSource(string label, bool loop = false)
    {
        var child = new GameObject("Campus Audio - " + label);
        child.transform.SetParent(transform, false);
        var source = child.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.dopplerLevel = 0f;
        source.loop = loop;
        source.volume = 0f;
        source.minDistance = 6f;
        source.maxDistance = 22f;
        source.rolloffMode = AudioRolloffMode.Linear;
        if (loop) source.clip = Load(label);
        return source;
    }

    private void Play(AudioClip clip, float volume, float pitch, Vector3? position = null,
        float delay = 0f)
    {
        if (!isActiveAndEnabled || clip == null) return;
        var source = effects[nextEffect];
        nextEffect = (nextEffect + 1) % effects.Length;
        source.transform.position = position ?? transform.position;
        source.spatialBlend = position.HasValue ? 0.72f : 0f;
        source.volume = volume;
        source.pitch = pitch * (0.96f + (float)variation.NextDouble() * 0.08f);
        source.clip = clip;
        if (delay > 0f) source.PlayDelayed(delay);
        else source.Play();
    }

    internal void ResetStride()
    {
        hadGround = moving = false;
        airborneTime = strideDistance = 0f;
    }

    internal void Move(Vector3 displacement, float speed, bool grounded, float verticalSpeed,
        float deltaTime)
    {
        if (deltaTime <= 0f || vehicle != null) return;
        if (!grounded)
        {
            airborneTime += deltaTime;
            return;
        }
        bool landed = hadGround && airborneTime > 0.13f && verticalSpeed < -3.4f;
        hadGround = true;
        airborneTime = 0f;
        if (landed)
        {
            var clips = IsGrass() ? grassLandings : hardLandings;
            float force = Mathf.InverseLerp(3.4f, 8f, -verticalSpeed);
            Play(clips[variation.Next(clips.Length)], Mathf.Lerp(0.38f, 0.68f, force), 1f);
            strideDistance = 0f;
            moving = true;
            return;
        }

        displacement.y = 0f;
        float distance = Mathf.Min(displacement.magnitude, speed * deltaTime);
        if (speed < 0.15f || distance < deltaTime * 0.1f)
        {
            moving = false;
            strideDistance = 0f;
            return;
        }
        float pace = Mathf.InverseLerp(1.85f, 5.2f, speed);
        float stride = Mathf.Lerp(0.835f, 1.24f, pace);
        if (!moving) strideDistance = stride * 0.53f;
        moving = true;
        strideDistance += distance;
        if (strideDistance < stride) return;
        strideDistance %= stride;
        var steps = IsGrass() ? grassSteps : hardSteps;
        int take = (lastTake + 1 + variation.Next(2)) % 3;
        lastTake = take;
        int index = take * 2 + (rightFoot ? 1 : 0);
        rightFoot = !rightFoot;
        Play(steps[index], Mathf.Lerp(0.32f, 0.46f, pace), Mathf.Lerp(0.99f, 1.12f, pace));
    }

    private bool IsGrass()
    {
        int count = Physics.RaycastNonAlloc(transform.position + Vector3.up * 0.36f,
            Vector3.down, groundHits, 0.81f, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        var ground = default(RaycastHit);
        float nearest = float.PositiveInfinity;
        for (int index = 0; index < count; index++)
        {
            var hit = groundHits[index];
            if (hit.normal.y < 0.45f || hit.collider is CharacterController
                || hit.distance >= nearest) continue;
            nearest = hit.distance;
            ground = hit;
        }
        if (ground.collider == null) return false;
        string surface = ground.collider.name;
        if (surface.Contains("草坪") || surface.Contains("草地") || surface.Contains("草土")
            || surface.Contains("草皮") || surface.Contains("绿地") || surface.Contains("草肩")
            || surface.EndsWith("地形") || surface.Contains("Safety Ground")) return true;
        if (ground.collider is not MeshCollider collider || ground.triangleIndex < 0
            || !collider.TryGetComponent<MeshRenderer>(out var renderer)) return false;
        var mesh = collider.sharedMesh;
        int triangle = ground.triangleIndex;
        for (int slot = 0; slot < mesh.subMeshCount; slot++)
        {
            int faces = (int)mesh.GetIndexCount(slot) / 3;
            if (triangle < faces)
            {
                renderer.GetSharedMaterials(materials);
                if (slot >= materials.Count || materials[slot] == null) return false;
                Texture texture = materials[slot].mainTexture;
                return texture != null && (texture.name.Contains("草皮")
                    || texture.name.Contains("草地") || texture.name.Contains("Grass"));
            }
            triangle -= faces;
        }
        return false;
    }

    internal void Hit(Vector3 attacker, Vector3 point, bool attackerHigh, bool victimHigh)
    {
        Play(contacts[variation.Next(contacts.Length)], 0.38f, 1f, point);
        if (Time.time < nextVoice) return;
        nextVoice = Time.time + 0.32f;
        var attack = attackerHigh ? highVoices : lowVoices;
        var hurt = victimHigh ? highVoices : lowVoices;
        Play(attack[variation.Next(2)], 0.105f, 1f, attacker);
        Play(hurt[2 + variation.Next(2)], 0.19f, 1f, point, 0.075f);
    }

    internal void ChangeVehicle(CampusVehicleController current)
    {
        vehicle = current;
        ResetStride();
        Play(vehicle != null ? doorEnter : doorExit, 0.43f, 1f);
        nextCrash = Time.time + 0.2f;
    }

    internal void Scrape(Vector3 point) => Play(scrape, 0.37f, 1f, point);
    internal void EngineStop() => Play(engineStop, 0.65f, 1f);

    internal void Crash(float speed, Vector3 point)
    {
        if (speed < 1.8f || Time.time < nextCrash) return;
        nextCrash = Time.time + 0.28f;
        float strength = Mathf.InverseLerp(1.8f, 14f, speed);
        if (speed > 6f) Play(metalHit, 0.4f * strength, 0.95f, point);
        Play(crashes[variation.Next(crashes.Length)], Mathf.Lerp(0.24f, 0.78f, strength),
            Mathf.Lerp(1.08f, 0.88f, strength), point);
    }

    private void LateUpdate()
    {
        float intensity = weather != null && weather.isActiveAndEnabled ? weather.Rainfall : 0f;
        Mix(rain, intensity * (vehicle == null ? 0.21f : 0.155f), 1f);
        if (vehicle == null)
        {
            Mix(engine, 0f, 0.75f);
            Mix(rolling, 0f, 1f);
            Mix(brake, 0f, 1f);
            return;
        }
        float speed = vehicle.SpeedKmh;
        float revs = Mathf.Sqrt(Mathf.Clamp01(speed / Mathf.Max(60f, vehicle.MaximumSpeedKmh)));
        float throttle = vehicle.AudioThrottle;
        float weight = Mathf.InverseLerp(850f, 3500f, vehicle.Body.mass);
        float pitch = (0.74f + revs * 1.04f + throttle * 0.19f) * Mathf.Lerp(1.06f, 0.84f, weight);
        if (!vehicle.IsWrecked && vehicle.Condition <= 0.4f && Time.time >= nextKnock)
        {
            nextKnock = Time.time + Mathf.Lerp(0.55f, 0.20f, revs);
            Play(knock, 0.36f - vehicle.Condition * 0.55f, 0.8f + revs * 0.4f);
        }
        Mix(engine, vehicle.IsWrecked ? 0f : 0.115f + revs * 0.16f + throttle * 0.11f, pitch);
        float road = Mathf.InverseLerp(1f, 85f, speed);
        bool touching = vehicle.GroundedWheelCount > 0;
        Mix(rolling, touching ? road * 0.155f : 0f, 0.72f + road * 0.48f);
        float pressure = vehicle.AudioBraking && touching ? Mathf.InverseLerp(2f, 35f, speed) : 0f;
        Mix(brake, Mathf.Sqrt(pressure) * 0.32f, 0.75f + pressure * 0.31f);
    }

    private static void Mix(AudioSource source, float target, float pitch)
    {
        if (source.clip == null || (target <= 0f && !source.isPlaying)) return;
        source.pitch = Mathf.MoveTowards(source.pitch, pitch, Time.deltaTime * 2.8f);
        source.volume = Mathf.MoveTowards(source.volume, target, Time.deltaTime * 1.85f);
        if (target > 0f && !source.isPlaying) source.Play();
        if (source.volume <= 0f && target <= 0f) source.Stop();
    }

    private void OnDisable()
    {
        ResetStride();
        foreach (var source in effects)
            if (source != null) source.Stop();
        if (engine != null) engine.Stop();
        if (rolling != null) rolling.Stop();
        if (brake != null) brake.Stop();
        if (rain != null) rain.Stop();
    }
}
