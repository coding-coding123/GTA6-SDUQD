using UnityEngine;

// The reference GLB contains four analytic blend shapes for the 11.2-second
// Aoshan Bay swell.  FBX imports the shapes but does not automatically play the
// glTF animation, so drive the same closed harmonic loop here.
public sealed class CampusWaterAnimator : MonoBehaviour
{
    private const float Period = 11.2f;
    private SkinnedMeshRenderer[] animatedWater;

    private void Awake()
    {
        var candidates = GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var found = new System.Collections.Generic.List<SkinnedMeshRenderer>();
        foreach (var renderer in candidates)
        {
            if (renderer.sharedMesh != null && renderer.sharedMesh.blendShapeCount >= 4
                && renderer.name.Contains("向岸浅浪"))
                found.Add(renderer);
        }
        animatedWater = found.ToArray();
        Apply(0f);
    }

    private void Update()
    {
        Apply(Time.time % Period);
    }

    private void Apply(float seconds)
    {
        if (animatedWater == null) return;
        float phase = Mathf.PI * 2f * seconds / Period;
        float[] weights =
        {
            0.5f + 0.5f * Mathf.Cos(2f * phase),
            0.5f + 0.5f * Mathf.Sin(2f * phase),
            0.5f + 0.5f * Mathf.Cos(3f * phase),
            0.5f + 0.5f * Mathf.Sin(3f * phase)
        };
        foreach (var renderer in animatedWater)
        {
            for (int i = 0; i < 4; i++) renderer.SetBlendShapeWeight(i, weights[i] * 100f);
        }
    }
}
