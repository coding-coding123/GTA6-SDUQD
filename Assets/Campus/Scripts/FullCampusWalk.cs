using UnityEngine;
using UnityEngine.Rendering;

// Keeps campus-specific scene setup separate from the shared walking controls.
public sealed class FullCampusWalk : CampusFirstPerson
{
    [Min(30f)] public float buildingViewDistance = 160f;
    [Min(10f)] public float treeViewDistance = 45f;
    [Min(5f)] public float detailViewDistance = 18f;

    private struct Section
    {
        public MeshRenderer renderer;
        public Bounds bounds;
        public float viewRangeSquared;
        public bool solid;
        public MeshCollider collider;
    }

    private Section[] sections;
    private Vector3 previousPosition;

    protected override void Awake()
    {
        var campus = GameObject.Find("FullCampus");
        if (campus == null)
        {
            Debug.LogError("FullCampusWalk requires the FullCampus model in the scene.", this);
            enabled = false;
            return;
        }

        var renderers = campus.GetComponentsInChildren<MeshRenderer>();
        sections = new Section[renderers.Length];
        Transform gate = null;
        Transform library = null;
        for (int i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            var bounds = renderer.bounds;
            var name = renderer.name;
            if (name == "西门（礼仪正门）") gate = renderer.transform;
            if (name == "青岛校区图书馆") library = renderer.transform;
            bool foliage = name.Contains("草叶") || name.Contains("草丛") || name.Contains("低草")
                || name.Contains("花丛") || name.Contains("春草");
            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            float distance = foliage || width < 2f ? detailViewDistance
                : width < 14f ? treeViewDistance : buildingViewDistance;
            sections[i] = new Section { renderer = renderer, bounds = bounds,
                viewRangeSquared = distance * distance, solid = !foliage };
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        // Both landmarks lie on the east-west axis. Use their imported transforms
        // so a change in the FBX axis convention does not mirror the spawn point.
        if (gate != null && library != null)
        {
            var heading = library.position - gate.position;
            heading.y = 0f;
            if (heading.sqrMagnitude > 1f)
            {
                heading.Normalize();
                transform.SetPositionAndRotation(gate.position - heading * 22f + Vector3.up,
                    Quaternion.LookRotation(heading));
            }
        }
        RefreshSections();
        Physics.SyncTransforms();
        var controller = GetComponent<CharacterController>();
        controller.enabled = false;
        if (Physics.Raycast(transform.position + Vector3.up, Vector3.down, out var hit, 6f))
            transform.position = hit.point + Vector3.up * 0.08f;
        else
            Debug.LogWarning("West gate spawn did not hit the road.", this);
        controller.enabled = true;
        base.Awake();
    }

    private void LateUpdate()
    {
        if ((transform.position - previousPosition).sqrMagnitude > 16f)
            RefreshSections();
    }

    private void RefreshSections()
    {
        previousPosition = transform.position;
        for (int i = 0; i < sections.Length; i++)
        {
            ref var section = ref sections[i];
            float distance = section.bounds.SqrDistance(previousPosition);
            bool visible = distance <= section.viewRangeSquared;
            if (section.renderer.enabled != visible) section.renderer.enabled = visible;
            if (!section.solid) continue;

            // Prepare nearby ground and obstacles before the player reaches them.
            // Include overhead roofs in the local weather collision footprint.
            var columnPoint = previousPosition;
            columnPoint.y = section.bounds.center.y;
            bool nearby = section.bounds.SqrDistance(columnPoint) <= 18f * 18f;
            if (nearby && section.collider == null)
            {
                var filter = section.renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                section.collider = filter.gameObject.AddComponent<MeshCollider>();
                if (section.collider.sharedMesh != filter.sharedMesh)
                    section.collider.sharedMesh = filter.sharedMesh;
            }
            if (section.collider != null && section.collider.enabled != nearby)
                section.collider.enabled = nearby;
        }
    }
}
