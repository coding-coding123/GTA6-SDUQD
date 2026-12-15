#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Rebuildable Unity-side detail layer for the first map acceptance zone:
// west gate -> Yuxian Square -> library. Coordinates are surveyed against the
// imported reference campus and the bundled west-gate aerial photograph.
internal static class WestGateRealismSetup
{
    private const string RootName = "Map Detail · West Gate–Yuxian–Library";
    private const string MaterialFolder = "Assets/Campus/Materials/WestGateDetail";

    public static void ApplyToScene(Scene scene)
    {
        EnsureFolder("Assets/Campus/Materials", "WestGateDetail");

        var old = GameObject.Find(RootName);
        if (old != null) Object.DestroyImmediate(old);
        var root = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(root, scene);

        var white = Material("RoadMarking", new Color(0.88f, 0.89f, 0.87f), 0.28f, 0f);
        var trafficRed = Material("TrafficRed", new Color(0.66f, 0.055f, 0.045f), 0.28f, 0f);
        var metal = Material("BrushedMetal", new Color(0.48f, 0.51f, 0.51f), 0.52f, 0.48f);
        var darkMetal = Material("DarkMetal", new Color(0.12f, 0.15f, 0.16f), 0.46f, 0.36f);
        var boothStone = Material("BoothStone", new Color(0.72f, 0.73f, 0.70f), 0.25f, 0f);
        var paving = Material("YuxianWarmPaving", new Color(0.72f, 0.68f, 0.60f), 0.20f, 0f);
        var pavingJoint = Material("PavingJoint", new Color(0.31f, 0.32f, 0.30f), 0.12f, 0f);
        var wood = Material("BenchWood", new Color(0.28f, 0.12f, 0.055f), 0.32f, 0f);
        var lampBlack = Material("LampBlack", new Color(0.055f, 0.065f, 0.065f), 0.42f, 0.35f);
        var roofRed = Material("LibraryRoofRed", new Color(0.45f, 0.075f, 0.048f), 0.27f, 0.02f);
        var transparentGlass = TransparentMaterial("ClearBoothGlass",
            new Color(0.18f, 0.30f, 0.34f, 0.42f), 0.82f);
        var guardBlue = Material("GuardShelterBlue", new Color(0.045f, 0.17f, 0.31f), 0.22f, 0.02f);
        var controlMint = Material("GateControlMint", new Color(0.20f, 0.68f, 0.66f), 0.30f, 0.05f);
        var signPhoto = TexturedMaterial("WestGateArtificialPassagePhoto",
            "Assets/Campus/Textures/Reference/WestGate_ArtificialPassage.png", 0.18f);
        var gateStone = ExistingMaterial(
            "Assets/Campus/Materials/Original/0060_校门·建筑石材·c7c1b4.mat", boothStone);
        var libraryStone = ExistingMaterial(
            "Assets/Campus/Materials/Original/0803_图书馆·建筑石材·d2b89b.mat", boothStone);
        var librarySignPhoto = TexturedMaterial("LibrarySignPhoto",
            "Assets/Campus/Textures/Reference/LibrarySign_Photo.png", 0.24f);

        AddApproachMarkings(root.transform, white);
        AddGateControlEquipment(root.transform, gateStone, transparentGlass, darkMetal,
            metal, white, trafficRed, guardBlue, controlMint, signPhoto);
        AddWestGateFurniture(root.transform, gateStone, metal, white, trafficRed);
        AddYuxianSquareDetails(root.transform, paving, pavingJoint, wood, darkMetal, lampBlack);
        AddLibraryEntranceDetails(root.transform, libraryStone, librarySignPhoto,
            metal, darkMetal, lampBlack, wood);
        AddLibraryRoofDetails(root.transform, libraryStone, roofRed, darkMetal);
        AddLibraryNightLights(root.transform);

        CampusDetailGrounding.Align(root.transform);

        foreach (var renderer in root.GetComponentsInChildren<Renderer>())
        {
            renderer.receiveShadows = true;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            GameObjectUtility.SetStaticEditorFlags(renderer.gameObject,
                StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic);
        }
        // Hundreds of small evidence-backed rails, markings and furniture
        // pieces share a handful of materials. Static batching preserves their
        // colliders and appearance while collapsing their submission cost.
        StaticBatchingUtility.Combine(root);

        EditorUtility.SetDirty(root);
    }

    private static void AddApproachMarkings(Transform root, Material white)
    {
        const float y = -1.405f;
        // Each remaining divider separates the pedestrian approach from traffic.
        foreach (float z in new[] { -83.7f, -51.2f })
        {
            for (int dash = 0; dash < 6; dash++)
                Box(root, "Approach lane dash", new Vector3(204.0f + dash * 6.2f, y, z),
                    new Vector3(3.35f, 0.026f, 0.16f), white, false);
        }

        foreach (float z in new[] { -88.0f, -79.1f })
            AddArrow(root, "North gate lane arrow", new Vector3(223f, y + 0.004f, z), -1f, white);
        foreach (float z in new[] { -55.8f, -46.8f })
            AddArrow(root, "South gate lane arrow", new Vector3(223f, y + 0.004f, z), 1f, white);

        foreach (float z in new[] { -88.0f, -79.1f, -55.8f, -46.8f })
            Box(root, "Barrier stop line", new Vector3(195.0f, y + 0.01f, z),
                new Vector3(0.22f, 0.027f, 7.0f), white, false);
    }

    private static void AddArrow(Transform root, string name, Vector3 center, float direction, Material material)
    {
        Box(root, name + " stem", center, new Vector3(3.7f, 0.03f, 0.30f), material, false);
        float tipX = center.x + direction * 2.55f;
        Box(root, name + " head A", new Vector3(tipX - direction * 0.62f, center.y, center.z - 0.62f),
            new Vector3(1.72f, 0.031f, 0.30f), material, false, Quaternion.Euler(0, direction > 0 ? -45f : 45f, 0));
        Box(root, name + " head B", new Vector3(tipX - direction * 0.62f, center.y, center.z + 0.62f),
            new Vector3(1.72f, 0.031f, 0.30f), material, false, Quaternion.Euler(0, direction > 0 ? 45f : -45f, 0));
    }

    private static void AddGateControlEquipment(Transform root, Material stone, Material glass,
        Material darkMetal, Material metal, Material white, Material red, Material guardBlue,
        Material controlMint, Material signPhoto)
    {
        // The photos show two narrow stainless access kiosks beside the median,
        // not four identical cabins.  The two larger staffed shelters at the
        // outer towers deliberately have different silhouettes because that is
        // how they exist on site.
        AddCentralAccessKiosk(root, new Vector3(188.3f, 0f, -76.5f), stone,
            glass, darkMetal, metal, controlMint);
        AddCentralAccessKiosk(root, new Vector3(188.3f, 0f, -58.4f), stone,
            glass, darkMetal, metal, controlMint);
        AddStaffedShelter(root, new Vector3(185.3f, 0f, -104.2f), 1f,
            stone, glass, darkMetal, white, guardBlue, false);
        AddStaffedShelter(root, new Vector3(185.3f, 0f, -30.7f), -1f,
            stone, glass, darkMetal, white, guardBlue, true);

        // Keep vehicle IDs stable when rebuilding. The old outer gates (1 and 6)
        // occupied the lawns and are no longer part of the pedestrian approach.
        AddBarrier(root, "West gate vehicle barrier 2", new Vector3(194.3f, -0.35f, -91.55f),
            1f, white, red, metal, true);
        AddBarrier(root, "West gate vehicle barrier 3", new Vector3(194.3f, -0.35f, -82.65f),
            1f, white, red, metal, false);
        AddBarrier(root, "West gate vehicle barrier 4", new Vector3(194.3f, -0.35f, -52.25f),
            -1f, white, red, metal, false);
        AddBarrier(root, "West gate vehicle barrier 5", new Vector3(194.3f, -0.35f, -43.25f),
            -1f, white, red, metal, true);

        // Both photographic arrows point down and right when approaching the gate.
        AddPassageSign(root, new Vector3(199.8f, -1.755f, -87.27f), signPhoto, white, 1f);
        AddPassageSign(root, new Vector3(199.8f, -1.755f, -50.72f), signPhoto, white, -1f);
    }

    private static void AddCentralAccessKiosk(Transform root, Vector3 position, Material stone,
        Material glass, Material darkMetal, Material metal, Material controlMint)
    {
        var kiosk = new GameObject("West gate central access kiosk");
        kiosk.transform.SetParent(root, false);
        kiosk.transform.position = position;
        Box(kiosk.transform, "Kiosk plinth", new Vector3(0, -1.34f, 0),
            new Vector3(1.55f, 0.20f, 1.45f), stone, true, Quaternion.identity, true, true);
        Box(kiosk.transform, "Stainless lower cabinet", new Vector3(0, -0.78f, 0),
            new Vector3(1.30f, 0.95f, 1.20f), metal, true, Quaternion.identity, true, true);
        Box(kiosk.transform, "Dark glazed cabin", new Vector3(0, 0.03f, 0),
            new Vector3(1.25f, 0.90f, 1.15f), darkMetal, true, Quaternion.identity, true, true);
        Box(kiosk.transform, "Front glass", new Vector3(0.64f, 0.04f, 0),
            new Vector3(0.025f, 0.76f, 0.92f), glass, false, Quaternion.identity, true);
        Box(kiosk.transform, "Mint access controller", new Vector3(0.72f, -0.70f, 0.56f),
            new Vector3(0.28f, 0.64f, 0.30f), controlMint, true, Quaternion.identity, true);
        Box(kiosk.transform, "Curved canopy centre", new Vector3(0, 0.64f, 0),
            new Vector3(1.68f, 0.12f, 1.70f), metal, true, Quaternion.identity, true, true);
        Box(kiosk.transform, "Canopy rolled edge north", new Vector3(0, 0.58f, 0.87f),
            new Vector3(1.68f, 0.16f, 0.12f), stone, true, Quaternion.identity, true);
        Box(kiosk.transform, "Canopy rolled edge south", new Vector3(0, 0.58f, -0.87f),
            new Vector3(1.68f, 0.16f, 0.12f), stone, true, Quaternion.identity, true);
    }

    private static void AddStaffedShelter(Transform root, Vector3 position, float side,
        Material stone, Material glass, Material darkMetal, Material white,
        Material guardBlue, bool enclosed)
    {
        var shelter = new GameObject("West gate staffed shelter");
        shelter.transform.SetParent(root, false);
        shelter.transform.position = position;
        Box(shelter.transform, "Shelter floor", new Vector3(0, -1.32f, 0),
            new Vector3(3.8f, 0.18f, 4.9f), stone, true, Quaternion.identity, true, true);
        Box(shelter.transform, "White rear wall", new Vector3(-0.68f, -0.22f, side * 2.26f),
            new Vector3(2.55f, 1.98f, 0.16f), white, true, Quaternion.identity, true, true);
        Box(shelter.transform, "Blue lower belt", new Vector3(0, -0.93f, 0),
            new Vector3(3.60f, 0.48f, 4.55f), guardBlue, true, Quaternion.identity, true, true);
        Box(shelter.transform, "White roof", new Vector3(0, 0.88f, 0),
            new Vector3(4.15f, 0.18f, 5.15f), white, true, Quaternion.identity, true, true);
        foreach (float z in new[] { -2.24f, 2.24f })
            foreach (float x in new[] { -1.70f, 1.70f })
                Box(shelter.transform, "Shelter corner post", new Vector3(x, -0.14f, z),
                    new Vector3(0.10f, 2.05f, 0.10f), darkMetal, true, Quaternion.identity, true, true);
        if (enclosed)
        {
            Box(shelter.transform, "Road-facing windows", new Vector3(1.82f, -0.18f, 0),
                new Vector3(0.035f, 1.18f, 3.75f), glass, false, Quaternion.identity, true);
            Box(shelter.transform, "Outer windows", new Vector3(-0.02f, -0.18f, -side * 2.34f),
                new Vector3(3.20f, 1.18f, 0.035f), glass, false, Quaternion.identity, true);
        }
    }

    private static void AddPassageSign(Transform root, Vector3 ground, Material sign,
        Material white, float side)
    {
        var parent = new GameObject("West gate artificial-passage sign");
        parent.transform.SetParent(root, false);
        parent.transform.position = ground;
        Cylinder(parent.transform, "Sign post", new Vector3(0, 1.45f, 0),
            0.055f, 2.90f, white, true, true);
        Box(parent.transform, "Photographic sign face", new Vector3(0.08f, 3.25f, side * 0.015f),
            new Vector3(0.05f, 1.90f, 0.95f), sign, false, Quaternion.identity, true);
    }

    // At the south passage the asphalt edge runs from (198.7094, -46.4672)
    // to (222.7094, -47.4672). Keep a constant setback along this taper.
    internal static float SouthCurbFenceZ(float x) => -46.4672f - (x - 198.7094f) / 24f - 0.665f;

    private static void AddWestGateFurniture(Transform root, Material stone, Material metal,
        Material white, Material red)
    {
        // Leave the whole zebra crossing (x = 204.26..208.56) open. The
        // asphalt slopes in opposite directions beyond x = 210 on the two sides.
        int module = 1;
        float[] stations = { 202f, 210.7f, 214.55f };
        foreach (float z in new[] { -87.27f, -84.15f, -50.72f })
            foreach (float x in stations)
                AddFenceModule(root, new Vector3(x, FenceBaseY(x, z), z), white, module++);

        float yaw = Mathf.Atan(1f / 24f) * Mathf.Rad2Deg;
        foreach (float x in stations)
        {
            float z = SouthCurbFenceZ(x);
            AddFenceModule(root, new Vector3(x, FenceBaseY(x, z), z), white, module++, yaw);
        }

        int delineator = 1;
        foreach (float z in new[] { -74.8f, -60.1f })
            for (int i = 0; i < 11; i++)
            {
                float x = 197.0f + i * 1.35f;
                var marker = new GameObject("West gate flexible delineator " + delineator++);
                marker.transform.SetParent(root, false);
                marker.transform.position = new Vector3(x, -1.28f, z);
                Cylinder(marker.transform, "Flexible red post", new Vector3(0, 0.46f, 0),
                    0.055f, 0.92f, red, true);
                Box(marker.transform, "Reflective band", new Vector3(0, 0.68f, 0),
                    new Vector3(0.125f, 0.08f, 0.125f), white, false,
                    Quaternion.identity, true);
            }

        foreach (float z in new[] { -74.1f, -60.8f })
        {
            var cabinet = new GameObject("West gate equipment cabinet");
            cabinet.transform.SetParent(root, false);
            cabinet.transform.position = new Vector3(187.0f, -1.40f, z);
            Box(cabinet.transform, "Equipment cabinet body", new Vector3(0, 0.76f, 0),
                new Vector3(0.72f, 1.52f, 0.92f), stone, true,
                Quaternion.identity, true, true);
            Box(cabinet.transform, "Equipment cabinet door", new Vector3(0.37f, 0.78f, 0),
                new Vector3(0.025f, 1.18f, 0.68f), metal, false,
                Quaternion.identity, true);
        }
    }

    private static void AddYuxianSquareDetails(Transform root, Material paving, Material pavingJoint,
        Material wood, Material metal, Material lampBlack)
    {
        // Grey border courses and expansion joints observed along both sides of
        // the long rectangular lawns. They sit millimetres above the imported
        // walk mesh and therefore remain visual-only.
        foreach (float z in new[] { -106.0f, -99.0f, -35.8f, -28.8f })
            Box(root, "Yuxian granite border course", new Vector3(75f, -1.39f, z),
                new Vector3(154f, 0.018f, 0.34f), pavingJoint, false);
        foreach (float x in new[] { 4f, 20f, 36f, 52f, 68f, 84f, 100f, 116f, 132f, 148f })
            foreach (float z in new[] { -102.5f, -32.3f })
                Box(root, "Yuxian paving expansion joint", new Vector3(x, -1.382f, z),
                    new Vector3(0.055f, 0.019f, 6.45f), pavingJoint, false);

        // The FBX already supplies the square planting.  Do not cover it with
        // hundreds of red/green sphere primitives: the photographed seasonal
        // planting is better represented by the source material at this scale.

        foreach (float x in new[] { 18f, 45f, 112f, 139f })
        {
            AddBench(root, new Vector3(x, -1.32f, -24.8f), wood, metal, Quaternion.Euler(0, 180f, 0));
            AddBench(root, new Vector3(x, -1.32f, -110.1f), wood, metal, Quaternion.identity);
        }
        foreach (float x in new[] { 7f, 34f, 61f, 105f, 132f, 159f })
        {
            AddLamp(root, new Vector3(x, -1.43f, -22.7f), lampBlack, paving, true);
            AddLamp(root, new Vector3(x, -1.43f, -112.2f), lampBlack, paving, true);
        }
    }

    private static void AddLibraryEntranceDetails(Transform root, Material stone,
        Material signPhoto, Material metal, Material darkMetal,
        Material lampBlack, Material wood)
    {
        // The photographed tablet is centred on the west entrance axis. Its
        // inscription is a historic right-to-left calligraphic design, so the
        // rectified photograph is used as the face instead of substituting a
        // modern system font or reversing the three characters.
        var tablet = Wedge(root, "Library inclined identification tablet",
            new Vector3(-38.4f, -1.18f, -67.47f), new Vector3(2.55f, 0.72f, 7.25f), stone, true);
        tablet.transform.rotation = Quaternion.identity;
        var label = tablet.AddComponent<CampusLandmarkLabel>();
        label.text = string.Empty;
        label.Rebuild();
        AddWedgeTopDecal(tablet.transform, "Library photographic inscription decal",
            new Vector3(2.55f, 0.72f, 7.25f), signPhoto);

        // Bicycle racks observed at the south side of the entry apron.
        for (int i = 0; i < 9; i++)
            AddBikeRack(root, new Vector3(-50.2f - (i % 3) * 1.45f, -1.39f,
                -44.0f + (i / 3) * 2.0f), metal);

        AddBench(root, new Vector3(-43.5f, -1.32f, -104.0f), wood, darkMetal, Quaternion.identity);
        AddBench(root, new Vector3(-43.5f, -1.32f, -30.9f), wood, darkMetal,
            Quaternion.Euler(0, 180f, 0));
        AddLamp(root, new Vector3(-46.0f, -1.43f, -101.5f), lampBlack, stone, true);
        AddLamp(root, new Vector3(-46.0f, -1.43f, -33.4f), lampBlack, stone, true);
    }

    private static void AddLibraryRoofDetails(Transform root, Material stone, Material roofRed,
        Material darkMetal)
    {
        // The new drone frames confirmed that the FBX already contains the
        // complete glazed courtyard, red folded roof, louvres, service blocks
        // and perimeter screens. Adding another procedural roof produced a
        // floating rectangular frame, so the evidence-based layer deliberately
        // leaves that high-quality source geometry untouched.
    }

    private static void AddLibraryNightLights(Transform root)
    {
        foreach (float z in new[] { -83.0f, -75.2f, -67.47f, -59.7f, -51.9f })
        {
            var lamp = new GameObject("Campus Authored Night Light - Library entrance");
            lamp.transform.SetParent(root, false);
            lamp.transform.position = new Vector3(-59.2f, 6.6f, z);
            var light = lamp.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.73f, 0.43f);
            light.range = 19f;
            light.intensity = 0f;
            light.shadows = LightShadows.None;
            light.enabled = false;
        }
    }

    private static void AddBarrier(Transform root, string name, Vector3 pivot, float zDirection,
        Material white, Material red, Material metal, bool raised)
    {
        var barrier = new GameObject(name);
        barrier.transform.SetParent(root, false);
        barrier.transform.position = new Vector3(pivot.x, 0f, pivot.z);
        Cylinder(barrier.transform, "Barrier pivot", new Vector3(0, -0.73f, 0),
            0.17f, 1.42f, metal, true, true);
        Box(barrier.transform, "Barrier controller", new Vector3(0, -0.70f, 0),
            new Vector3(0.58f, 1.40f, 0.52f), white, true,
            Quaternion.identity, true, true);
        const int segments = 9;
        for (int i = 0; i < segments; i++)
        {
            float distance = 0.45f + i * 0.82f;
            float angle = raised ? 65f * Mathf.Deg2Rad : 0f;
            float z = zDirection * distance * Mathf.Cos(angle);
            float y = pivot.y + distance * Mathf.Sin(angle);
            Box(barrier.transform, "Barrier arm", new Vector3(0, y, z),
                new Vector3(0.16f, 0.16f, 0.80f), (i & 1) == 0 ? white : red, true,
                raised ? Quaternion.Euler(-zDirection * 65f, 0, 0) : Quaternion.identity,
                true, false);
        }
        if (!raised)
        {
            var armCollider = barrier.AddComponent<BoxCollider>();
            armCollider.center = new Vector3(0, pivot.y, zDirection * 3.75f);
            armCollider.size = new Vector3(0.20f, 0.22f, 7.40f);
        }
    }

    private static void AddBench(Transform root, Vector3 groundPosition, Material wood,
        Material metal, Quaternion rotation)
    {
        var bench = new GameObject("Yuxian timber bench");
        bench.transform.SetParent(root, false);
        bench.transform.position = groundPosition;
        bench.transform.rotation = rotation;
        Box(bench.transform, "Bench seat", new Vector3(0, 0.54f, 0),
            new Vector3(2.55f, 0.12f, 0.56f), wood, true, Quaternion.identity, true);
        Box(bench.transform, "Bench back", new Vector3(0, 1.02f, 0.24f),
            new Vector3(2.55f, 0.62f, 0.10f), wood, true,
            Quaternion.Euler(-8f, 0, 0), true);
        foreach (float x in new[] { -0.92f, 0.92f })
        {
            Box(bench.transform, "Bench leg", new Vector3(x, 0.28f, 0),
                new Vector3(0.10f, 0.56f, 0.44f), metal, true, Quaternion.identity, true);
            Box(bench.transform, "Bench foot", new Vector3(x, 0.04f, 0),
                new Vector3(0.52f, 0.08f, 0.10f), metal, true, Quaternion.identity, true);
        }
        var collider = bench.AddComponent<BoxCollider>();
        collider.center = new Vector3(0, 0.62f, 0.04f);
        collider.size = new Vector3(2.62f, 1.24f, 0.66f);
    }

    private static void AddLamp(Transform root, Vector3 groundPosition, Material pole,
        Material diffuser, bool solid)
    {
        Cylinder(root, "Yuxian courtyard lamp pole", groundPosition + Vector3.up * 2.75f,
            0.065f, 5.50f, pole, false, solid);
        Box(root, "Yuxian courtyard lamp arm", groundPosition + new Vector3(0, 5.26f, 0.36f),
            new Vector3(0.10f, 0.10f, 0.72f), pole, true, null, false, false);
        Box(root, "Yuxian courtyard lamp head", groundPosition + new Vector3(0, 5.18f, 0.70f),
            new Vector3(0.48f, 0.18f, 0.62f), pole, true, null, false, false);
        Box(root, "Yuxian courtyard lamp diffuser", groundPosition + new Vector3(0, 5.06f, 0.70f),
            new Vector3(0.38f, 0.035f, 0.50f), diffuser, false);
    }

    private static void AddBikeRack(Transform root, Vector3 groundPosition, Material metal)
    {
        var rack = new GameObject("Library stainless bicycle rack");
        rack.transform.SetParent(root, false);
        rack.transform.position = groundPosition;
        Cylinder(rack.transform, "Rack left post", new Vector3(0, 0.46f, -0.36f),
            0.032f, 0.92f, metal, true, false);
        Cylinder(rack.transform, "Rack right post", new Vector3(0, 0.46f, 0.36f),
            0.032f, 0.92f, metal, true, false);
        Beam(rack.transform, "Rack arch", new Vector3(0, 0.91f, -0.36f),
            new Vector3(0, 0.91f, 0.36f), 0.032f, metal, false, true);
        var collider = rack.AddComponent<BoxCollider>();
        collider.center = new Vector3(0, 0.46f, 0);
        collider.size = new Vector3(0.10f, 0.92f, 0.80f);
    }

    private static float FenceBaseY(float x, float z) =>
        -1.76f + Mathf.Max(0f, x - 210f) * (z < -67f ? -0.005f : 0.0057f);

    private static void AddFenceModule(Transform root, Vector3 groundPosition,
        Material material, int index, float yaw = 0f)
    {
        var module = new GameObject("West gate pedestrian fence module " + index);
        module.transform.SetParent(root, false);
        module.transform.position = groundPosition;
        module.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        var vertices = new List<Vector3>(240);
        var triangles = new List<int>(360);
        AddBoxMesh(vertices, triangles, new Vector3(0, 0.54f, 0),
            new Vector3(3.0f, 0.055f, 0.055f));
        AddBoxMesh(vertices, triangles, new Vector3(0, 0.95f, 0),
            new Vector3(3.0f, 0.055f, 0.055f));
        foreach (float x in new[] { -1.46f, 1.46f })
        {
            AddBoxMesh(vertices, triangles, new Vector3(x, 0.56f, 0),
                new Vector3(0.075f, 1.10f, 0.075f));
            AddBoxMesh(vertices, triangles, new Vector3(x, 0.035f, 0),
                new Vector3(0.40f, 0.07f, 0.24f));
        }
        for (int i = 0; i < 9; i++)
            AddBoxMesh(vertices, triangles, new Vector3(-1.20f + i * 0.30f, 0.55f, 0),
                new Vector3(0.032f, 0.74f, 0.032f));
        var mesh = new Mesh { name = "West gate portable fence mesh" };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        module.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = module.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;
        var collider = module.AddComponent<BoxCollider>();
        collider.center = new Vector3(0, 0.52f, 0);
        collider.size = new Vector3(3.05f, 1.04f, 0.14f);
    }

    private static void AddBoxMesh(List<Vector3> vertices, List<int> triangles,
        Vector3 center, Vector3 size)
    {
        Vector3 h = size * 0.5f;
        int start = vertices.Count;
        vertices.Add(center + new Vector3(-h.x, -h.y, -h.z));
        vertices.Add(center + new Vector3(h.x, -h.y, -h.z));
        vertices.Add(center + new Vector3(h.x, -h.y, h.z));
        vertices.Add(center + new Vector3(-h.x, -h.y, h.z));
        vertices.Add(center + new Vector3(-h.x, h.y, -h.z));
        vertices.Add(center + new Vector3(h.x, h.y, -h.z));
        vertices.Add(center + new Vector3(h.x, h.y, h.z));
        vertices.Add(center + new Vector3(-h.x, h.y, h.z));
        int[] local =
        {
            0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6,
            0, 5, 1, 0, 4, 5, 1, 6, 2, 1, 5, 6,
            2, 7, 3, 2, 6, 7, 3, 4, 0, 3, 7, 4
        };
        foreach (int triangle in local) triangles.Add(start + triangle);
    }

    private static GameObject Beam(Transform parent, string name, Vector3 start, Vector3 end,
        float radius, Material material, bool solid, bool local = false)
    {
        Vector3 direction = end - start;
        var beam = Cylinder(parent, name, (start + end) * 0.5f, radius,
            direction.magnitude, material, local, solid);
        if (local) beam.transform.localRotation = Quaternion.FromToRotation(Vector3.up, direction.normalized);
        else beam.transform.rotation = Quaternion.FromToRotation(Vector3.up, direction.normalized);
        return beam;
    }

    private static GameObject Wedge(Transform parent, string name, Vector3 position,
        Vector3 size, Material material, bool solid)
    {
        float hx = size.x * 0.5f;
        float hy = size.y;
        float hz = size.z * 0.5f;
        var mesh = new Mesh { name = name + " Mesh" };
        mesh.vertices = new[]
        {
            new Vector3(-hx, 0, -hz), new Vector3(-hx, 0, hz),
            new Vector3(hx, 0, -hz), new Vector3(hx, 0, hz),
            new Vector3(-hx, hy, -hz), new Vector3(-hx, hy, hz)
        };
        mesh.triangles = new[]
        {
            0, 2, 3, 0, 3, 1,
            0, 4, 2, 1, 3, 5,
            0, 1, 5, 0, 5, 4,
            2, 4, 5, 2, 5, 3
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        var filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.On;
        renderer.receiveShadows = true;
        if (solid)
        {
            var collider = go.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            collider.convex = true;
        }
        return go;
    }

    private static void AddWedgeTopDecal(Transform parent, string name,
        Vector3 size, Material material)
    {
        float hx = size.x * 0.5f;
        float hy = size.y;
        float hz = size.z * 0.5f;
        const float lift = 0.014f;
        var mesh = new Mesh { name = name + " Mesh" };
        mesh.vertices = new[]
        {
            new Vector3(-hx, hy + lift, -hz),
            new Vector3(-hx, hy + lift, hz),
            new Vector3(hx, lift, -hz),
            new Vector3(hx, lift, hz)
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(0f, 0f), new Vector2(1f, 0f)
        };
        mesh.triangles = new[] { 0, 1, 3, 0, 3, 2 };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = true;
    }

    private static Material Material(string name, Color color, float smoothness, float metallic)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new System.InvalidOperationException("URP Lit shader is unavailable.");
        if (material == null)
        {
            material = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(material, path);
        }
        else material.shader = shader;
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", metallic);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material TransparentMaterial(string name, Color color, float smoothness)
    {
        var material = Material(name, color, smoothness, 0f);
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_AlphaClip", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHATEST_ON");
        material.renderQueue = (int)RenderQueue.Transparent;
        material.SetShaderPassEnabled("ShadowCaster", false);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material TexturedMaterial(string name, string texturePath, float smoothness)
    {
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        if (texture == null)
            throw new System.InvalidOperationException("Required landmark texture is missing: " + texturePath);
        var material = Material(name, Color.white, smoothness, 0f);
        material.SetTexture("_BaseMap", texture);
        material.SetTexture("_MainTex", texture);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material ExistingMaterial(string assetPath, Material fallback)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        return material != null ? material : fallback;
    }

    private static GameObject Box(Transform parent, string name, Vector3 position, Vector3 scale,
        Material material, bool shadows, Quaternion? rotation = null, bool local = false,
        bool solid = false)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        if (local) go.transform.localPosition = position;
        else go.transform.position = position;
        go.transform.localRotation = rotation ?? Quaternion.identity;
        go.transform.localScale = scale;
        if (!solid) Object.DestroyImmediate(go.GetComponent<Collider>());
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        renderer.receiveShadows = true;
        return go;
    }

    private static GameObject Cylinder(Transform parent, string name, Vector3 position, float radius,
        float height, Material material, bool local = false, bool solid = false)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        go.transform.SetParent(parent, false);
        if (local) go.transform.localPosition = position;
        else go.transform.position = position;
        go.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
        if (!solid) Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    private static GameObject Sphere(Transform parent, string name, Vector3 localPosition,
        Vector3 localScale, Material material)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = Quaternion.Euler(localPosition.z * 19f, localPosition.x * 27f, 0f);
        go.transform.localScale = localScale;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    private static void Branch(Transform parent, string name, Vector3 start, Vector3 end,
        float radius, Material material)
    {
        Vector3 direction = end - start;
        var branch = Cylinder(parent, name, (start + end) * 0.5f, radius, direction.magnitude, material, true);
        branch.transform.localRotation = Quaternion.FromToRotation(Vector3.up, direction.normalized);
    }

    private static void EnsureFolder(string parent, string child)
    {
        string path = parent + "/" + child;
        if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, child);
    }
}
#endif
