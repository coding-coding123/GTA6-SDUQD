using UnityEngine;
using UnityEngine.Rendering;

// The fleet shares two fixed-size world-space particle pools.
public sealed class CampusVehicleEffects : MonoBehaviour
{
    private ParticleSystem sparks, plumes;
    private Material material;
    internal Material ScuffMaterial { get; private set; }

    private void Awake()
    {
        Shader scuff = Resources.Load<Shader>("CampusVehicleScuff");
        if (scuff != null) ScuffMaterial = new Material(scuff);
        Shader shader = Resources.Load<Shader>("CampusVehicleParticles");
        if (shader == null) return;
        material = new Material(shader);
        sparks = CreatePool("Metal sparks", true);
        plumes = CreatePool("Smoke and dust", false);
    }

    private ParticleSystem CreatePool(string label, bool streak)
    {
        var obj = new GameObject(label);
        obj.transform.SetParent(transform, false);
        var ps = obj.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.maxParticles = streak ? 192 : 512;
        main.gravityModifier = streak ? 1f : 0f;
        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, streak
            ? AnimationCurve.Linear(0, 1, 1, 0) : AnimationCurve.Linear(0, 0.3f, 1, 1));
        var color = ps.colorOverLifetime;
        color.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
            new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0, 1) });
        color.color = gradient;
        var renderer = obj.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (streak)
        {
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 1.8f;
            renderer.velocityScale = 0.035f;
        }
        ps.Play();
        return ps;
    }

    internal void Impact(Vector3 point, Vector3 normal, float kmh)
    {
        if (sparks == null) return;
        int count = Mathf.Clamp((int)(kmh / 4f), 3, 32);
        for (int i = 0; i < count; i++)
        {
            Vector3 direction = normal + Random.insideUnitSphere + Vector3.up * 0.5f;
            sparks.Emit(new ParticleSystem.EmitParams {
                position = point, velocity = direction * Random.Range(1.5f, 5f),
                startColor = new Color(1f, Random.Range(0.52f, 0.95f), 0.21f),
                startLifetime = Random.Range(0.14f, 0.46f), startSize = Random.Range(0.025f, 0.065f)
            }, 1);
            if (i % 3 == 0)
                plumes.Emit(new ParticleSystem.EmitParams {
                    position = point, velocity = direction, startSize = 1.2f,
                    startColor = new Color(0.6f, 0.52f, 0.45f, 0.45f), startLifetime = 0.65f
                }, 1);
        }
    }

    internal void Smoke(Vector3 point, float condition, float fade)
    {
        if (plumes == null) return;
        float grey = Mathf.Lerp(0.06f, 0.9f, Mathf.InverseLerp(0.24f, 0.53f, condition));
        plumes.Emit(new ParticleSystem.EmitParams {
            position = point + Random.insideUnitSphere * 0.16f,
            velocity = Vector3.up * Random.Range(1.2f, 2.2f) + Random.insideUnitSphere * 0.62f,
            startLifetime = Random.Range(1.2f, 2.3f), startSize = 2.3f - condition * 1.8f,
            rotation = Random.Range(0f, 360f),
            startColor = new Color(grey, grey, grey, fade * (0.8f - 0.65f * condition))
        }, 1);
    }

    private void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (ScuffMaterial != null) Destroy(ScuffMaterial);
    }
}
