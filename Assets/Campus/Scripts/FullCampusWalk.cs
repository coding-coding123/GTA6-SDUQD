using UnityEngine;
using UnityEngine.Rendering;

// Keeps campus-specific scene setup separate from the shared walking controls.
public sealed class FullCampusWalk : CampusFirstPerson
{
    [Min(30f)] public float buildingViewDistance = 420f;
    [Min(10f)] public float treeViewDistance = 125f;
    [Min(5f)] public float detailViewDistance = 45f;
    [Min(100f)] public float contextViewDistance = 1100f;
    [Min(10f)] public float buildingShadowDistance = 70f;
    [Min(5f)] public float foliageShadowDistance = 32f;
    [Min(0.05f)] public float cullingUpdateInterval = 0.16f;
    [Header("Population")]
    [Tooltip("Keep disabled while the replacement NPC cast and routes are under review.")]
    public bool enablePedestrians;

    private struct Section
    {
        public MeshRenderer renderer;
        public Bounds bounds;
        public float viewRangeSquared;
        public float shadowRangeSquared;
        public bool solid;
        public bool permanentlyWalkable;
        public bool castsShadow;
        public MeshCollider collider;
    }

    private Section[] sections;
    private Vector3 previousPosition;
    private Vector3 previousPreloadPosition;
    private float nextCullingUpdate;
    private CampusVehicleInteraction vehicleInteraction;

    protected override void Awake()
    {
        var campus = GameObject.Find("FullCampus");
        if (campus == null)
        {
            Debug.LogError("FullCampusWalk requires the FullCampus model in the scene.", this);
            enabled = false;
            return;
        }

        // Retain the complete campus skyline, but cap expensive local geometry
        // and shadow ranges.  Serialized values from the old showcase pass are
        // deliberately clamped so an older scene cannot silently restore the
        // 1.6 km / 150 m high-cost rendering profile.
        buildingViewDistance = Mathf.Clamp(buildingViewDistance, 250f, 420f);
        treeViewDistance = Mathf.Clamp(treeViewDistance, 90f, 125f);
        detailViewDistance = Mathf.Clamp(detailViewDistance, 25f, 45f);
        contextViewDistance = Mathf.Clamp(contextViewDistance, 800f, 1100f);
        buildingShadowDistance = Mathf.Clamp(buildingShadowDistance, 45f, 70f);
        foliageShadowDistance = Mathf.Clamp(foliageShadowDistance, 20f, 32f);

        var renderers = campus.GetComponentsInChildren<MeshRenderer>();
        sections = new Section[renderers.Length];
        Renderer gate = null;
        Renderer library = null;
        for (int i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            var bounds = renderer.bounds;
            var name = renderer.name;
            if (name == "西门（礼仪正门）") gate = renderer;
            if (name == "青岛校区图书馆") library = renderer;
            bool foliage = name.Contains("草叶") || name.Contains("草丛") || name.Contains("低草")
                || name.Contains("花丛") || name.Contains("春草") || name.Contains("树")
                || name.Contains("樱花") || name.Contains("绿篱") || name.Contains("灌木");
            bool water = IsWater(name);
            bool ground = IsWalkableSurface(name, bounds);
            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            float distance = width > 650f ? contextViewDistance
                : foliage || width < 2f ? detailViewDistance
                : width < 14f ? treeViewDistance : buildingViewDistance;
            float shadowDistance = foliage || width < 14f
                ? foliageShadowDistance : buildingShadowDistance;
            sections[i] = new Section { renderer = renderer, bounds = bounds,
                viewRangeSquared = distance * distance,
                shadowRangeSquared = shadowDistance * shadowDistance,
                solid = !foliage && !water,
                permanentlyWalkable = ground,
                castsShadow = !water && !ground };
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;

            // Roads, plazas, stairs and sports surfaces must never lose their
            // collider when the player crosses a streaming boundary.  The old
            // 18 m on/off collider band was the source of intermittent falls.
            // The flag platform and its stairs are part of the library FBX mesh.
            // Keep collision resident, but only accept hits on the platform.
            if (renderer == library)
            {
                sections[i].collider = EnsureMeshCollider(renderer);
                if (sections[i].collider != null)
                {
                    sections[i].permanentlyWalkable = true;
                    if (!renderer.TryGetComponent(out CampusWalkableSurface surface))
                        surface = renderer.gameObject.AddComponent<CampusWalkableSurface>();
                    surface.FlagPlatformOnly = true;
                }
            }
            else if (ground)
            {
                sections[i].collider = EnsureMeshCollider(renderer);
                if (sections[i].collider != null
                    && sections[i].collider.GetComponent<CampusWalkableSurface>() == null)
                    sections[i].collider.gameObject.AddComponent<CampusWalkableSurface>();
                if (sections[i].collider != null && IsNpcRoadSurface(renderer)
                    && sections[i].collider.GetComponent<CampusRoadSurface>() == null)
                    sections[i].collider.gameObject.AddComponent<CampusRoadSurface>();
            }
        }
        Physics.SyncTransforms();
        // Preserve the campus model's original authored grass colours.  The
        // continuous no-fall safety mesh below is collision-only and does not
        // require every lawn to share one visual material.

        // Both landmarks lie on the east-west axis. Use their imported transforms
        // so a change in the FBX axis convention does not mirror the spawn point.
        if (gate != null && library != null)
        {
            var heading = library.bounds.center - gate.bounds.center;
            heading.y = 0f;
            if (heading.sqrMagnitude > 1f)
            {
                heading.Normalize();
                // Spawn outside the photographed west-gate median, in the
                // unobstructed south middle lane.  Using renderer bounds avoids
                // the FBX pivot ambiguity that previously placed the player on
                // the planted island.
                // The measured centre of the raised south-middle barrier lane
                // is z=-46.8.  The former 14.5 m approximation put the player
                // between lanes and visually aligned the avatar with a lane
                // divider.  Project the surveyed lane centre onto the gate's
                // lateral axis so the spawn remains centred in the open lane.
                Vector3 lateral = Vector3.Cross(Vector3.up, heading).normalized;
                Vector3 surveyedSouthMiddleLane = new Vector3(
                    gate.bounds.center.x, gate.bounds.center.y, -46.8f);
                float laneOffsetDistance = Vector3.Dot(
                    surveyedSouthMiddleLane - gate.bounds.center, lateral);
                var laneOffset = lateral * laneOffsetDistance;
                float exteriorOffset = Mathf.Abs(Vector3.Dot(gate.bounds.extents, heading)) + 12f;
                Vector3 spawn = gate.bounds.center - heading * exteriorOffset + laneOffset;
                spawn.y = gate.bounds.min.y + 3f;
                transform.SetPositionAndRotation(spawn, Quaternion.LookRotation(heading));
            }
        }
        var playableArea = campus.GetComponent<CampusPlayableArea>();
        if (playableArea == null) playableArea = campus.AddComponent<CampusPlayableArea>();
        // Build after every permanent walkable mesh has received its collider.
        // The invisible safety mesh samples the real terrain and sits slightly
        // underneath it, bridging every imported lawn hole without changing
        // the rendered campus.
        playableArea.BuildRuntimeProtection(transform.parent);
        var obstacleNetwork = campus.GetComponent<CampusObstacleProxyNetwork>();
        if (obstacleNetwork == null) obstacleNetwork = campus.AddComponent<CampusObstacleProxyNetwork>();
        obstacleNetwork.Build(campus.transform, transform.parent);
        RefreshSections();
        Physics.SyncTransforms();
        var controller = GetComponent<CharacterController>();
        controller.enabled = false;
        if (CampusWalkableSurface.TryFindGround(transform.position, 2f, 8f, 6f, out var hit))
            transform.position = hit.point + Vector3.up * 0.08f;
        else
            Debug.LogWarning("West gate spawn did not hit the road.", this);
        controller.enabled = true;
        if (GetComponent<CampusPlayerAvatar>() == null)
            gameObject.AddComponent<CampusPlayerAvatar>();
        var playerCombat = GetComponent<CampusCombatant>();
        if (playerCombat == null) playerCombat = gameObject.AddComponent<CampusCombatant>();
        playerCombat.ConfigureAsPlayer();
        if (enablePedestrians)
        {
            if (campus.GetComponent<CampusPedestrianDirector>() == null)
                campus.AddComponent<CampusPedestrianDirector>();
        }
        else
        {
            // The current campus review intentionally contains only the player.
            // Keep the director available for the later approved population pass,
            // but never create pedestrians while this switch is off.
            var director = campus.GetComponent<CampusPedestrianDirector>();
            if (director != null) Destroy(director);
            var network = campus.transform.Find("Campus Pedestrian Network");
            if (network != null) Destroy(network.gameObject);
        }
        base.Awake();
        var args = System.Environment.GetCommandLineArgs();
        if ((!Application.isBatchMode || System.Array.IndexOf(args, "-testIntro") >= 0)
            && System.Array.IndexOf(args, "-campusPerformanceAudit") < 0)
            gameObject.AddComponent<CampusIntro>();
    }

    protected override void LateUpdate()
    {
        base.LateUpdate();
        if (Time.unscaledTime < nextCullingUpdate) return;
        nextCullingUpdate = Time.unscaledTime + cullingUpdateInterval;
        // Updating every renderer after each four metres caused periodic CPU
        // spikes in fast vehicles. Eight-metre spatial buckets plus a short
        // time gate keep the visible band ahead of the car without per-frame
        // full-campus hierarchy scans.
        Vector3 cullingPosition = transform.position;
        Vector3 preloadPosition = cullingPosition;
        if (vehicleInteraction == null) vehicleInteraction = GetComponent<CampusVehicleInteraction>();
        if (vehicleInteraction != null && vehicleInteraction.IsDriving
            && vehicleInteraction.CurrentVehicle != null)
        {
            CampusVehicleController vehicle = vehicleInteraction.CurrentVehicle;
            cullingPosition = vehicle.transform.position;
            Vector3 planarVelocity = Vector3.ProjectOnPlane(vehicle.VisibilityVelocity, Vector3.up);
            preloadPosition = cullingPosition
                + Vector3.ClampMagnitude(planarVelocity * 1.2f, 70f);
        }
        if ((cullingPosition - previousPosition).sqrMagnitude > 64f
            || (preloadPosition - previousPreloadPosition).sqrMagnitude > 64f)
            RefreshSections(cullingPosition, preloadPosition);
    }

    private void RefreshSections()
    {
        RefreshSections(transform.position, transform.position);
    }

    private void RefreshSections(Vector3 focusPosition)
    {
        RefreshSections(focusPosition, focusPosition);
    }

    private void RefreshSections(Vector3 focusPosition, Vector3 preloadPosition)
    {
        previousPosition = focusPosition;
        previousPreloadPosition = preloadPosition;
        for (int i = 0; i < sections.Length; i++)
        {
            ref var section = ref sections[i];
            float currentDistance = section.bounds.SqrDistance(previousPosition);
            float distance = Mathf.Min(currentDistance,
                section.bounds.SqrDistance(previousPreloadPosition));
            bool visible = distance <= section.viewRangeSquared;
            if (section.renderer.enabled != visible) section.renderer.enabled = visible;
            var shadowMode = visible && section.castsShadow && distance <= section.shadowRangeSquared
                ? ShadowCastingMode.On : ShadowCastingMode.Off;
            if (section.renderer.shadowCastingMode != shadowMode)
                section.renderer.shadowCastingMode = shadowMode;
            if (section.permanentlyWalkable)
            {
                if (section.collider == null) section.collider = EnsureMeshCollider(section.renderer);
                if (section.collider != null && !section.collider.enabled) section.collider.enabled = true;
                continue;
            }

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

    private static MeshCollider EnsureMeshCollider(MeshRenderer renderer)
    {
        var filter = renderer.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null) return null;
        var collider = filter.GetComponent<MeshCollider>();
        if (collider == null) collider = filter.gameObject.AddComponent<MeshCollider>();
        collider.sharedMesh = filter.sharedMesh;
        collider.convex = false;
        collider.enabled = true;
        return collider;
    }

    private static bool IsWater(string name)
    {
        return name.Contains("水体") || name.Contains("湖") || name.Contains("黄海")
            || name.Contains("海面") || name.Contains("浅浪") || name.Contains("滨水");
    }

    public static bool IsWalkableSurface(string name, Bounds bounds)
    {
        if (IsWater(name)) return false;
        // These are raised blades/flowers scattered over a separate lawn
        // base. Their detailed triangles must never be used as a floor.
        if (name.Contains("叶簇") || name.Contains("草叶") || name.Contains("春草")
            || name.Contains("草丛") || name.Contains("低草") || name.Contains("花丛")
            || name.Contains("地被") || name.Contains("花海") || name.Contains("花坡")
            || name.Contains("绿篱") || name.Contains("灌木") || name.Contains("树")
            || name.Contains("花坛"))
            return false;

        // Broad, shallow roof/foundation submeshes can resemble paving by
        // bounds alone. They must never become a sampled floor.
        string[] overheadOrFoundationWords =
        {
            "屋面", "屋顶", "顶棚", "雨棚", "天花", "楼板", "挑檐", "檐口",
            "女儿墙", "接地基脚", "土基", "挡墙", "下层立面", "墙面", "幕墙"
        };
        for (int i = 0; i < overheadOrFoundationWords.Length; i++)
            if (name.Contains(overheadOrFoundationWords[i])) return false;

        string[] walkableWords =
        {
            "地形", "地面", "道路", "路面", "铺地", "广场", "台阶", "楼梯",
            "沙滩", "停车场", "田径场", "球场", "人行道", "步道", "跑道",
            "车道", "路缘", "庭院", "平台", "看台", "栈道"
        };
        float horizontal = Mathf.Max(bounds.size.x, bounds.size.z);
        bool traversableStructure = name.Contains("台阶") || name.Contains("楼梯")
            || name.Contains("看台") || name.Contains("栈道");
        for (int i = 0; i < walkableWords.Length; i++)
            if (name.Contains(walkableWords[i]) && (traversableStructure
                || bounds.size.y < Mathf.Max(1.25f, horizontal * 0.20f))) return true;

        // Some Blender-authored lawn bases use material-oriented names rather
        // than the usual terrain vocabulary.  Accept only broad, shallow
        // meshes so decorative grass tufts and trees cannot become floors.
        string[] lawnWords = { "草地", "草土", "草皮", "绿地", "草坪" };
        float lawnHorizontal = Mathf.Max(bounds.size.x, bounds.size.z);
        for (int i = 0; i < lawnWords.Length; i++)
            if (name.Contains(lawnWords[i]) && lawnHorizontal > 18f
                && bounds.size.y < Mathf.Max(1.2f, lawnHorizontal * 0.16f)) return true;

        // Catch unnamed imported paving slabs while excluding upright walls.
        return horizontal > 2.5f && bounds.size.y < Mathf.Max(0.75f, horizontal * 0.025f);
    }

    private static bool IsNpcRoadSurface(MeshRenderer renderer)
    {
        MeshFilter filter = renderer.GetComponent<MeshFilter>();
        string identity = renderer.name + " " + (filter != null && filter.sharedMesh != null
            ? filter.sharedMesh.name : string.Empty);
        string[] excluded =
        {
            "接地基脚", "土基", "路缘", "护栏", "路灯", "乔木", "树", "草叶",
            "草坪", "草地", "草土", "草皮", "花丛", "花海", "花坡", "花坛",
            "地被", "灌木", "绿篱", "水体", "湖", "海", "屋面", "屋顶"
        };
        for (int i = 0; i < excluded.Length; i++)
            if (identity.Contains(excluded[i])) return false;

        string[] roadWords =
        {
            "道路", "路面", "人行道", "步行道", "步道", "园路", "花径", "车道",
            "停车铺面", "停车场", "铺地", "广场", "庭院", "通廊", "栈道", "砖径"
        };
        bool namedRoad = false;
        for (int i = 0; i < roadWords.Length; i++)
            if (identity.Contains(roadWords[i])) { namedRoad = true; break; }
        if (!namedRoad) return false;

        Bounds bounds = renderer.bounds;
        float horizontal = Mathf.Max(bounds.size.x, bounds.size.z);
        return horizontal > 2.2f
            && bounds.size.y < Mathf.Max(2.2f, horizontal * 0.22f);
    }

}
