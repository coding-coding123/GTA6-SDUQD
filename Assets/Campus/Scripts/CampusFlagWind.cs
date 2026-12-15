using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class CampusFlagWind : MonoBehaviour
{
    private Mesh cloth;
    private MeshFilter filter;
    private Mesh source;
    private Vector3[] rest, points;
    private Vector2[] uv;
    private float[] lengths;

    private void Awake()
    {
        filter = GetComponent<MeshFilter>();
        source = filter.sharedMesh;
        cloth = filter.mesh;
        cloth.MarkDynamic();
        rest = source.vertices;
        points = cloth.vertices;
        uv = source.uv;
        lengths = new float[rest.Length];
        // Each horizontal strip starts at U=0 on its own pole.
        for (int i = 1; i < rest.Length; i++)
            if (uv[i].x > 0f) lengths[i] = Vector3.Distance(rest[i], rest[i - 1]);
        Animate(Time.time);
    }

    private void LateUpdate()
    {
        Animate(Time.time);
    }

    private void Animate(float time)
    {
        float gust = 0.78f + 0.14f * Mathf.Sin(time * 1.3f) + 0.08f * Mathf.Sin(time * 2.37f);
        float drift = 0.18f * Mathf.Sin(time * 0.86f);
        float phase = 0f;
        for (int i = 0; i < points.Length; i++)
        {
            float u = uv[i].x;
            if (u == 0f)
            {
                phase = rest[i].z * 0.52f + rest[i].y * 0.64f - time * 6.2f;
                continue;
            }
            // Integrate the fabric direction along each row so a gust bends
            // the cloth without stretching the printed design along the wind.
            float wave = phase + u * 7.4f;
            float ripple = Mathf.Sin(wave * 2.3f + time * 1.6f + rest[i].y);
            float sway = drift + gust * ((0.22f + 0.43f * u) * Mathf.Sin(wave) + 0.21f * u * ripple);
            float lift = -0.35f + 0.32f * gust + 0.14f * Mathf.Cos(wave) + 0.09f * u * ripple;
            points[i] = points[i - 1] + new Vector3(sway, lift, 1f).normalized * lengths[i];
        }
        cloth.vertices = points;
        cloth.RecalculateNormals();
        cloth.RecalculateTangents();
    }

    private void OnDestroy()
    {
        if (filter && filter.sharedMesh == cloth) filter.sharedMesh = source;
        if (cloth) Destroy(cloth);
    }
}
