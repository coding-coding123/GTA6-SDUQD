using System;
using System.Collections.Generic;
using UnityEngine;

// Creates the approved 60-person campus population. Every character has a
// separate loop; five people share each of twelve appearances. Distance
// culling is global only: characters are never hidden merely because another
// NPC with the same appearance happens to be visible.
[DefaultExecutionOrder(40)]
public sealed class CampusPedestrianDirector : MonoBehaviour
{
    public const int PedestrianCount = 60;
    public const int AppearanceCount = 12;

    [Min(40f)] public float maximumVisibleDistance = 165f;
    [Min(0.05f)] public float visibilityUpdateInterval = 0.15f;

    public readonly struct RouteSpec
    {
        public readonly string name;
        public readonly Vector3[] points;
        public readonly bool running;

        public RouteSpec(string routeName, bool isRunning, Vector3[] routePoints)
        {
            name = routeName;
            running = isRunning;
            points = routePoints;
        }
    }

    private const string ModelRoot = "npc_casual_set_00/Prefabs/";
    private static readonly string[] Models =
    {
        ModelRoot + "npc_csl_00_character_01m_01",
        ModelRoot + "npc_csl_00_character_01m_02",
        ModelRoot + "npc_csl_00_character_01m_03",
        ModelRoot + "npc_csl_00_character_02m_01",
        ModelRoot + "npc_csl_00_character_02m_02",
        ModelRoot + "npc_csl_00_character_02m_03",
        ModelRoot + "npc_csl_00_character_01f_01",
        ModelRoot + "npc_csl_00_character_01f_02",
        ModelRoot + "npc_csl_00_character_01f_03",
        ModelRoot + "npc_csl_00_character_02f_01",
        ModelRoot + "npc_csl_00_character_02f_02",
        ModelRoot + "npc_csl_00_character_02f_03"
    };

    private readonly List<CampusPedestrian> pedestrians = new List<CampusPedestrian>(PedestrianCount);
    private Transform player;
    private CampusVehicleInteraction playerVehicleInteraction;
    private float nextVisibilityUpdate;

    public IReadOnlyList<CampusPedestrian> Pedestrians => pedestrians;
    public static string ModelResource(int appearanceGroup) => Models[appearanceGroup];

    private void Start()
    {
        RouteSpec[] routes = BuildRouteSpecs();
        if (routes.Length != PedestrianCount)
            throw new InvalidOperationException("Campus population must define exactly 60 routes.");

        var oldNetwork = transform.Find("Campus Pedestrian Network");
        if (oldNetwork != null) Destroy(oldNetwork.gameObject);
        var root = new GameObject("Campus Pedestrian Network");
        root.transform.SetParent(transform, false);

        int[] occurrences = new int[AppearanceCount];
        for (int index = 0; index < routes.Length; index++)
        {
            RouteSpec route = routes[index];
            if (!CampusPlayableArea.IsNpcRouteAllowed(route.points))
                throw new InvalidOperationException("NPC route leaves the campus interior: "
                    + route.name);

            int group = index % AppearanceCount;
            int occurrence = occurrences[group]++;
            float phase = occurrence * 0.20f;
            float speed = route.running
                ? 3.15f + 0.18f * ((index * 5) % 4)
                : 1.25f + 0.09f * ((index * 7) % 4);

            var pedestrianObject = new GameObject($"NPC {index + 1:00} - {route.name}");
            pedestrianObject.transform.SetParent(root.transform, false);
            var pedestrian = pedestrianObject.AddComponent<CampusPedestrian>();
            pedestrian.Configure(Models[group], route.points, speed, phase, group, route.running);
            var combatant = pedestrianObject.AddComponent<CampusCombatant>();
            combatant.ConfigureAsNpc();
            pedestrians.Add(pedestrian);
        }

        // NPC capsules remain solid to the player, trees and buildings, but do
        // not deadlock one another when two independent patrols meet on a
        // narrow footpath.  The movement query below also treats fellow NPCs
        // as dynamic pass-through traffic while still avoiding the player.
        for (int first = 0; first < pedestrians.Count; first++)
        for (int second = first + 1; second < pedestrians.Count; second++)
            Physics.IgnoreCollision(pedestrians[first].GetComponent<CharacterController>(),
                pedestrians[second].GetComponent<CharacterController>(), true);

        var playerController = FindAnyObjectByType<FullCampusWalk>();
        if (playerController != null) player = playerController.transform;
        Debug.Log("CAMPUS_NPC_NETWORK CREATED count=60 appearances=12 perAppearance=5 "
            + "walkers=40 runners=20 approvedRoutes=60");
    }

    private void Update()
    {
        if (Time.unscaledTime < nextVisibilityUpdate) return;
        nextVisibilityUpdate = Time.unscaledTime + visibilityUpdateInterval;
        if (player == null)
        {
            var controller = FindAnyObjectByType<FullCampusWalk>();
            if (controller == null) return;
            player = controller.transform;
            playerVehicleInteraction = controller.GetComponent<CampusVehicleInteraction>();
        }

        Vector3 focusPosition = player.position;
        Vector3 preloadPosition = focusPosition;
        if (playerVehicleInteraction == null)
            playerVehicleInteraction = player.GetComponent<CampusVehicleInteraction>();
        if (playerVehicleInteraction != null && playerVehicleInteraction.IsDriving
            && playerVehicleInteraction.CurrentVehicle != null)
        {
            CampusVehicleController vehicle = playerVehicleInteraction.CurrentVehicle;
            focusPosition = vehicle.transform.position;
            Vector3 planarVelocity = Vector3.ProjectOnPlane(vehicle.VisibilityVelocity, Vector3.up);
            preloadPosition = focusPosition
                + Vector3.ClampMagnitude(planarVelocity * 1.2f, 70f);
        }
        float distanceLimit = maximumVisibleDistance * maximumVisibleDistance;
        for (int i = 0; i < pedestrians.Count; i++)
        {
            CampusPedestrian pedestrian = pedestrians[i];
            if (pedestrian != null && pedestrian.IsInitialized)
                pedestrian.SetVisualVisible(
                    (pedestrian.transform.position - focusPosition).sqrMagnitude <= distanceLimit
                    || (pedestrian.transform.position - preloadPosition).sqrMagnitude <= distanceLimit);
        }
    }

    // Routes 1-8: west gate, welcome plaza and Qiuxin Road.
    // Routes 9-16: library, east gate, Huiwen buildings and Lixing Road.
    // Routes 17-24: central teaching gardens and landscape paths.
    // Routes 25-32: Gewu/Dunpin perimeter and southern teaching zone.
    // Routes 33-38: long campus avenues linking those districts.
    // Routes 39-44: blue field, parking area and Song Junfu Gym.
    // Routes 45-48: museum approaches and perimeter, north of Minglun Avenue.
    // Routes 49-60: twelve additional road-only running loops, distributed so
    // each repeated appearance receives a different campus district.
    public static RouteSpec[] BuildRouteSpecs()
    {
        return new[]
        {
            R("West Gate North Walk", false, P(205,-170), P(145,-170), P(145,-150), P(205,-150)),
            R("Welcome Plaza West Loop", false, P(215,-112), P(112,-112), P(112,-78), P(215,-78)),
            R("West Gate Arrival Runner", true, P(205,-16), P(38,-16), P(38,4), P(205,4)),
            R("Qiuxin North Garden", false, P(205,42), P(100,42), P(100,82), P(205,82)),
            R("Qiuxin Central Garden", false, P(184,112), P(100,112), P(100,158), P(184,158)),
            R("Qiuxin South Garden", false, P(180,205), P(100,205), P(100,252), P(180,252)),
            R("West Teaching Connector", false, P(125,65), P(98,65), P(98,222), P(125,222)),
            R("Dunpin West Approach", false, P(140,292), P(100,292), P(100,382), P(140,382)),

            R("Library Perimeter", false, P(-232,-138), P(-42,-138), P(-42,-4), P(-232,-4)),
            R("Library East Forecourt", false, P(-315,-172), P(-252,-172), P(-252,-126), P(-315,-126)),
            R("Huiwen North Walk", false, P(-548,-181), P(-326,-181), P(-326,-160), P(-548,-160)),
            R("East Gate North Approach", false, P(-600,-178), P(-565,-178), P(-565,-58), P(-600,-58)),
            R("Huiwen Courtyard", false, P(-525,-96), P(-342,-96), P(-342,-34), P(-525,-34)),
            R("East Gate Central Approach", false, P(-600,35), P(-552,35), P(-552,145), P(-600,145)),
            R("Lixing East Walk", false, P(-472,52), P(-455,52), P(-455,222), P(-472,222)),
            R("Lixing West Walk", false, P(-319,48), P(-312,48), P(-312,218), P(-319,218)),

            R("Central Cherry Path", false, P(-179,55), P(-171,55), P(-171,238), P(-179,238)),
            R("Central Library South Path", false, P(-82,48), P(-52,48), P(-52,242), P(-82,242)),
            R("Central West Vertical", false, P(100,55), P(122,55), P(122,250), P(100,250)),
            R("Central East Vertical", false, P(-318,42), P(-312,42), P(-312,238), P(-318,238)),
            R("Ganchang Garden Loop", false, P(-475,52), P(-455,52), P(-455,238), P(-475,238)),
            R("Gewu East Vertical", false, P(-565,112), P(-545,112), P(-545,338), P(-565,338)),
            R("Central South Promenade", false, P(-455,318), P(-175,318), P(-175,336), P(-455,336)),
            // The northern edge of Dunpin Avenue is the only continuous east-west
            // lane here that does not clip the two southern teaching buildings.
            R("Dunpin Central Runner", true, P(-590,404), P(176,404), P(176,406), P(-590,406)),

            R("Gewu East Garden", false, P(-608,208), P(-540,208), P(-540,392), P(-608,392)),
            R("South Teaching East Loop", false, P(-462,238), P(-452,238), P(-452,405), P(-462,405)),
            R("South Teaching Mid Loop", false, P(-318,238), P(-311,238), P(-311,405), P(-318,405)),
            R("South Teaching West Loop", false, P(-102,238), P(-82,238), P(-82,405), P(-102,405)),
            R("Dunpin Central West Loop", false, P(-66,238), P(-44,238), P(-44,405), P(-66,405)),
            R("Dunpin West Loop", false, P(100,238), P(140,238), P(140,405), P(100,405)),
            R("Gewu Horizontal Walk", false, P(-600,212), P(-470,212), P(-470,232), P(-600,232)),
            R("Gewu South Connector", false, P(-600,218), P(-475,218), P(-475,228), P(-600,228)),

            R("Chongshi Avenue Long Walk", false, P(205,-182), P(-600,-182), P(-600,-158), P(205,-158)),
            R("Campus Axis Runner", true, P(200,38), P(-600,38), P(-600,52), P(200,52)),
            R("Southern Cross Campus Runner", true, P(180,218), P(-600,218), P(-600,238), P(180,238)),
            R("Southern Teaching Connector", false, P(-460,322), P(-175,322), P(-175,334), P(-460,334)),
            R("Qiuxin Full Length Runner", true, P(176,-176), P(176,400), P(180,400), P(180,-176)),
            R("Central Full Length Walk", false, P(-318,-176), P(-318,400), P(-312,400), P(-312,-176)),

            R("Blue Athletics Track Runner", true, P(140,430), P(222,430), P(222,598), P(140,598)),
            R("Sports Courts Runner", true, P(252,430), P(330,430), P(330,650), P(252,650)),
            R("Song Junfu Gym Perimeter", false, P(52,842), P(164,842), P(164,890), P(52,890)),
            R("Sports Parking Loop", false, P(258,668), P(372,668), P(372,894), P(258,894)),
            R("Sports West Runner", true, P(345,452), P(376,452), P(376,906), P(345,906)),
            R("Sports North Connector", false, P(48,418), P(116,418), P(116,454), P(48,454)),

            R("Museum North Approach", false, P(-178,418), P(-18,418), P(-18,452), P(-178,452)),
            R("Museum East Perimeter", false, P(-178,458), P(-142,458), P(-142,575), P(-178,575)),
            R("Museum Minglun Boundary Walk", false, P(-132,576), P(-12,576), P(-12,582), P(-132,582)),
            R("Museum West Perimeter", false, P(-8,418), P(-2,418), P(-2,466), P(-8,466)),

            R("Chongshi East West Runner B", true, P(195,-170), P(-590,-170), P(-590,-164), P(195,-164)),
            R("Welcome Qiuxin Runner", true, P(190,-92), P(92,-92), P(92,26), P(190,26)),
            R("Huiwen East West Runner", true, P(-585,-104), P(-345,-104), P(-345,-100), P(-585,-100)),
            R("Lixing North South Runner", true, P(-480,42), P(-480,238), P(-476,238), P(-476,42)),
            R("Central Cherry Runner", true, P(-179,46), P(-179,244), P(-171,244), P(-171,46)),
            R("Dunpin East West Runner B", true, P(195,240), P(-585,240), P(-585,244), P(195,244)),
            R("Gewu North South Runner", true, P(-585,58), P(-585,352), P(-570,352), P(-570,58)),
            R("Teaching Gardens Runner", true, P(-317,238), P(-317,405), P(-313,405), P(-313,238)),
            // Keep this second track runner on a separate inner lane.  The old
            // x=128/z=424 outer-edge anchors rasterized onto the lower safety
            // ground beside the imported track, leaving the controller and
            // both feet about 0.38 m below the visible blue surface.
            R("Blue Track Inner Runner", true, P(150,442), P(212,442), P(212,586), P(150,586)),
            // Stay inside the single-level centre of the parking road. The old
            // z=902 / x=360 outer kerb could project the controller onto the
            // lower fallback slab, leaving its root about 0.21 m below paving.
            R("Sports Parking Runner", true, P(284,690), P(336,690), P(336,840), P(284,840)),
            R("Museum Approach Runner", true, P(-170,424), P(-22,424), P(-22,442), P(-170,442)),
            // Keep the fifth copy of appearance 12 away from the museum copy
            // and off the museum's split-level kerb, where its controller could
            // settle about 0.4 m below the visible paving. The sports parking
            // loop is a broad, continuously grounded road-only alternative.
            R("Sports East Parking Runner", true, P(300,680), P(350,680), P(350,880), P(300,880))
        };
    }

    private static RouteSpec R(string name, bool running, params Vector3[] points)
    {
        // Gate-exterior road stubs remain available to the player, but route
        // points in the main district are clamped to the campus side of both
        // gates. Sports and museum additions have their own interior bounds.
        for (int i = 0; i < points.Length; i++)
            if (CampusPlayableArea.MainCampus.Contains(points[i], 0f))
                points[i].x = Mathf.Clamp(points[i].x,
                    CampusPlayableArea.NpcMainCampus.minX + 4f,
                    CampusPlayableArea.NpcMainCampus.maxX - 4f);
        return new RouteSpec(name, running, points);
    }

    private static Vector3 P(float x, float z)
    {
        float y = z <= 450f ? -2f + (z + 100f) * 0.013f : 5.15f + (z - 450f) * 0.028f;
        return new Vector3(x, y, z);
    }
}
