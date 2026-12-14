using System.Collections.Generic;
using UnityEngine;

// Imported vegetation is visual-only. This builds inexpensive trunk capsules
// for individual trees inside the approved gameplay regions so players and
// NPC CharacterControllers cannot pass through them.
[DisallowMultipleComponent]
public sealed class CampusObstacleProxyNetwork : MonoBehaviour
{
    public const string RuntimeRootName = "Campus Tree Collision Proxies";
    public int ProxyCount { get; private set; }

    public void Build(Transform campus, Transform parent)
    {
        if (ProxyCount > 0 || campus == null) return;
        Transform old = parent != null ? parent.Find(RuntimeRootName) : null;
        if (old != null) Destroy(old.gameObject);

        var root = new GameObject(RuntimeRootName);
        root.hideFlags = HideFlags.DontSave;
        if (parent != null) root.transform.SetParent(parent, false);

        var occupied = new HashSet<Vector2Int>();
        MeshRenderer[] renderers = campus.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer renderer = renderers[i];
            if (!LooksLikeIndividualTree(renderer.name, renderer.bounds)) continue;
            Bounds bounds = renderer.bounds;
            Vector3 center = bounds.center;
            if (!CampusPlayableArea.IsAllowed(center, 1.5f)) continue;

            var key = new Vector2Int(Mathf.RoundToInt(center.x * 0.8f),
                Mathf.RoundToInt(center.z * 0.8f));
            if (!occupied.Add(key)) continue;

            float expectedY = Mathf.Min(bounds.min.y + 0.2f, center.y);
            var query = new Vector3(center.x, expectedY, center.z);
            if (!CampusWalkableSurface.TryFindGround(query, 6f, 12f, 8f, out RaycastHit ground))
                continue;

            float horizontal = Mathf.Min(bounds.size.x, bounds.size.z);
            float radius = Mathf.Clamp(horizontal * 0.075f, 0.22f, 0.62f);
            float height = Mathf.Clamp(bounds.size.y * 0.48f, 2.1f, 4.5f);
            var proxy = new GameObject("Tree Trunk Collision - " + renderer.name);
            proxy.transform.SetParent(root.transform, false);
            proxy.transform.position = new Vector3(center.x, ground.point.y, center.z);
            var capsule = proxy.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.radius = radius;
            capsule.height = Mathf.Max(height, radius * 2f);
            capsule.center = Vector3.up * (capsule.height * 0.5f);
            ProxyCount++;
        }
        Physics.SyncTransforms();
        Debug.Log("CAMPUS_TREE_COLLISION_PROXIES count=" + ProxyCount, this);
    }

    private static bool LooksLikeIndividualTree(string name, Bounds bounds)
    {
        bool tree = name.Contains("树") || name.Contains("乔木") || name.Contains("樱花")
            || name.Contains("果木") || name.Contains("木棉");
        if (!tree || name.Contains("树影") || name.Contains("树林地") || name.Contains("树池"))
            return false;
        float width = Mathf.Max(bounds.size.x, bounds.size.z);
        return bounds.size.y >= 1.8f && bounds.size.y <= 32f && width >= 0.35f && width <= 16f;
    }
}
