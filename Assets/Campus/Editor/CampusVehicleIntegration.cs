#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class CampusVehicleIntegration
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string PrefabRoot = "Assets/GeneratedVehicleShowcase/Prefabs/";

    private sealed class DefinitionSpec
    {
        public string file;
        public string name;
        public CampusVehicleWheelLayout layout;
        public float mass, speed, motor, brake, steer;
        public int steeringAxles;
        public bool awd;
    }

    private sealed class Slot
    {
        public Transform transform;
        public Vector3 position;
        public Quaternion rotation;
        public string path;
    }

    private static readonly DefinitionSpec[] Specs =
    {
        Tactical("01_T100_Tactical_Tan.prefab", "T100 Tactical Tan"),
        Tactical("02_T100_Dark_Camo.prefab", "T100 Dark Camo"),
        Tactical("03_T100_Desert_Camo.prefab", "T100 Desert Camo"),
        Tactical("04_T100_Forest_Camo.prefab", "T100 Forest Camo"),
        Tactical("05_T100_Olive_Drab.prefab", "T100 Olive Drab"),
        S("06_BTR-80.prefab", "BTR-80", CampusVehicleWheelLayout.BtrEightWheel,
            13600f, 82f, 16800f, 24000f, 23f, 2, true),
        S("07_Free_Pickup.prefab", "Free Pickup", CampusVehicleWheelLayout.Pickup,
            2280f, 145f, 3300f, 5600f, 31f, 1, true),
        Bolide("08_Bolide_347_Stock.prefab", "Bolide 347 Stock"),
        Bolide("09_Bolide_347_Tuning_A.prefab", "Bolide 347 Tuning A"),
        Bolide("10_Bolide_347_Tuning_B.prefab", "Bolide 347 Tuning B"),
        Bolide("11_Bolide_347_Tuning_C.prefab", "Bolide 347 Tuning C"),
        Bolide("12_Bolide_347_Tuning_D.prefab", "Bolide 347 Tuning D"),
        Bolide("13_Bolide_347_Tuning_F.prefab", "Bolide 347 Tuning F"),
        S("14_Super_Mini.prefab", "Super Mini", CampusVehicleWheelLayout.SuperMini,
            1240f, 155f, 2050f, 4300f, 32f, 1, false),
        Rm("15_RM_Car_26_A.prefab", "RM Car 26 A"),
        Rm("16_RM_Car_26_B.prefab", "RM Car 26 B"),
        Rm("17_RM_Car_26_C.prefab", "RM Car 26 C"),
        Rm("18_RM_Car_26_D.prefab", "RM Car 26 D"),
        S("19_Prometheus.prefab", "Prometheus", CampusVehicleWheelLayout.Prometheus,
            1480f, 190f, 2850f, 5000f, 31f, 1, false)
    };

    [MenuItem("Campus/Vehicles/4 - Integrate 57 Approved Vehicles")]
    public static void Integrate()
    {
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != ScenePath)
        {
            Debug.LogError("Open " + ScenePath + " before integrating vehicles.");
            return;
        }

        GameObject campus = GameObject.Find("FullCampus");
        if (campus == null) throw new InvalidOperationException("FullCampus root is missing.");
        CampusVehicleDefinition[] definitions = BuildDefinitions();
        List<Slot> candidates = CollectApprovedSlots(campus);
        if (candidates.Count < CampusVehicleDirector.VehicleCount)
            throw new InvalidOperationException("Only " + candidates.Count
                + " approved old parking positions were found; 57 are required.");
        List<Slot> selected = SelectDistributedSlots(candidates,
            CampusVehicleDirector.VehicleCount);
        CampusVehicleSpawn[] spawns = BuildSpawns(selected);

        GameObject system = GameObject.Find("Campus Vehicle System");
        if (system == null) system = new GameObject("Campus Vehicle System");
        CampusVehicleDirector director = system.GetComponent<CampusVehicleDirector>();
        if (director == null) director = system.AddComponent<CampusVehicleDirector>();
        Undo.RecordObject(director, "Configure campus vehicle network");
        director.Configure(definitions, spawns);
        EditorUtility.SetDirty(director);
        EditorSceneManager.MarkSceneDirty(system.scene);
        EditorSceneManager.SaveScene(system.scene);
        AssetDatabase.SaveAssets();

        WriteAudit(campus, definitions, candidates, spawns);
        Debug.Log("CAMPUS_VEHICLE_INTEGRATION PASS definitions=19 vehicles=57 each=3");
    }

    // Centralized wrappers live in a menu class already verified by Unity.
    // They expose the existing regression suites for interactive runs.
    [MenuItem("Campus/Audit/1 - Runtime Integration")]
    private static void RunRuntimeAudit() => CampusRuntimeIntegrationAudit.RunAndExit();

    [MenuItem("Campus/Audit/2 - Grass Traversal")]
    private static void RunGrassAudit() => CampusGrassTraversalAudit.Run();

    [MenuItem("Campus/Audit/3 - Road And Lawn Patrol")]
    private static void RunRoadAudit() => CampusRoadLawnAudit.RunAndExit();

    [MenuItem("Campus/Audit/4 - Combat And Collision")]
    private static void RunCombatAudit() => CampusCombatCollisionAudit.RunAndExit();

    private static CampusVehicleDefinition[] BuildDefinitions()
    {
        var result = new CampusVehicleDefinition[Specs.Length];
        for (int i = 0; i < Specs.Length; i++)
        {
            DefinitionSpec spec = Specs[i];
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabRoot + spec.file);
            if (prefab == null) throw new FileNotFoundException("Approved vehicle prefab missing",
                PrefabRoot + spec.file);
            int renderers = prefab.GetComponentsInChildren<Renderer>(true).Length;
            int badMaterials = prefab.GetComponentsInChildren<Renderer>(true)
                .SelectMany(value => value.sharedMaterials)
                .Count(value => !CampusVehicleMaterialRepair.IsUrpMaterial(value));
            if (renderers == 0 || badMaterials != 0)
                throw new InvalidOperationException(spec.name + " has invalid render materials.");
            result[i] = new CampusVehicleDefinition
            {
                prefab = prefab,
                displayName = spec.name,
                wheelLayout = spec.layout,
                mass = spec.mass,
                maxSpeedKmh = spec.speed,
                motorTorque = spec.motor,
                brakeTorque = spec.brake,
                maxSteerAngle = spec.steer,
                steeringAxles = spec.steeringAxles,
                allWheelDrive = spec.awd
            };
        }
        return result;
    }

    private static List<Slot> CollectApprovedSlots(GameObject campus)
    {
        Vector3 playerSpawn = GameObject.Find("FullCampusPlayer") != null
            ? GameObject.Find("FullCampusPlayer").transform.position : new Vector3(205f, 0f, -175f);
        var slots = new List<Slot>();
        foreach (Transform child in campus.transform)
        {
            if (!CampusVehicleAssetAudit.IsLegacyParkedCarName(child.name)) continue;
            Vector3 position = child.position;
            if (!CampusPlayableArea.IsAllowed(position, 0.75f)) continue;
            if (Vector3.ProjectOnPlane(position - playerSpawn, Vector3.up).sqrMagnitude < 100f)
                continue;
            slots.Add(new Slot
            {
                transform = child,
                position = position,
                rotation = Quaternion.Euler(0f, child.eulerAngles.y, 0f),
                path = child.name
            });
        }
        return slots.OrderBy(value => value.path, StringComparer.Ordinal).ToList();
    }

    // Greedy farthest-point sampling makes the finite fleet cover every
    // approved parking district while retaining the source bay's exact yaw.
    private static List<Slot> SelectDistributedSlots(List<Slot> candidates, int count)
    {
        var selected = new List<Slot>(count);
        Vector3 centre = new Vector3(-120f, 0f, 260f);
        Slot first = candidates.OrderBy(value =>
            Vector3.ProjectOnPlane(value.position - centre, Vector3.up).sqrMagnitude).First();
        selected.Add(first);
        while (selected.Count < count)
        {
            Slot best = null;
            float bestDistance = float.NegativeInfinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                Slot candidate = candidates[i];
                if (selected.Contains(candidate)) continue;
                float nearest = float.PositiveInfinity;
                for (int s = 0; s < selected.Count; s++)
                {
                    float distance = Vector3.ProjectOnPlane(candidate.position
                        - selected[s].position, Vector3.up).sqrMagnitude;
                    nearest = Mathf.Min(nearest, distance);
                }
                if (nearest < bestDistance) continue;
                bestDistance = nearest;
                best = candidate;
            }
            if (best == null) throw new InvalidOperationException("Vehicle slot selection stalled.");
            selected.Add(best);
        }
        return selected;
    }

    private static CampusVehicleSpawn[] BuildSpawns(List<Slot> selected)
    {
        // Three broad passes keep the three copies of a model far apart.  The
        // farthest-point order also gives the BTR's three bays large clearance.
        var result = new CampusVehicleSpawn[CampusVehicleDirector.VehicleCount];
        int output = 0;
        for (int copy = 0; copy < CampusVehicleDirector.InstancesPerDefinition; copy++)
        for (int definition = 0; definition < CampusVehicleDirector.DefinitionCount; definition++)
        {
            int slotIndex = definition + copy * CampusVehicleDirector.DefinitionCount;
            Slot slot = selected[slotIndex];
            result[output++] = new CampusVehicleSpawn
            {
                definitionIndex = definition,
                position = slot.position,
                rotation = slot.rotation,
                sourceSlot = slot.path
            };
        }
        return result;
    }

    private static void WriteAudit(GameObject campus, CampusVehicleDefinition[] definitions,
        List<Slot> candidates, CampusVehicleSpawn[] spawns)
    {
        int activeLegacy = 0;
        int renderedLegacy = 0;
        foreach (Transform child in campus.transform)
        {
            if (!CampusVehicleAssetAudit.IsLegacyParkedCarName(child.name)) continue;
            if (child.gameObject.activeInHierarchy) activeLegacy++;
            renderedLegacy += child.GetComponentsInChildren<Renderer>(true)
                .Count(value => value.enabled && value.gameObject.activeInHierarchy);
        }

        int[] counts = new int[CampusVehicleDirector.DefinitionCount];
        int outside = 0;
        float minimumSpacing = float.PositiveInfinity;
        for (int i = 0; i < spawns.Length; i++)
        {
            counts[spawns[i].definitionIndex]++;
            if (!CampusPlayableArea.IsAllowed(spawns[i].position, 0.75f)) outside++;
            for (int other = i + 1; other < spawns.Length; other++)
                minimumSpacing = Mathf.Min(minimumSpacing, Vector3.ProjectOnPlane(
                    spawns[i].position - spawns[other].position, Vector3.up).magnitude);
        }
        bool exact = definitions.Length == 19 && spawns.Length == 57
            && counts.All(value => value == 3);
        bool pass = exact && outside == 0 && activeLegacy == 0 && renderedLegacy == 0
            && minimumSpacing >= 3.8f;

        var report = new StringBuilder();
        report.AppendLine("SDU Qingdao approved campus vehicle integration audit");
        report.AppendLine("definitions=" + definitions.Length);
        report.AppendLine("vehicles=" + spawns.Length);
        report.AppendLine("copiesPerDefinition=" + string.Join(",", counts));
        report.AppendLine("approvedLegacySlotsAvailable=" + candidates.Count);
        report.AppendLine("outsidePlayableArea=" + outside);
        report.AppendLine("activeLegacyVehicles=" + activeLegacy);
        report.AppendLine("renderedLegacyVehicles=" + renderedLegacy);
        report.AppendLine("minimumVehicleSpacing=" + minimumSpacing.ToString("F3",
            CultureInfo.InvariantCulture));
        report.AppendLine("result=" + (pass ? "PASS" : "FAIL"));
        report.AppendLine("index\tdefinition\tvehicle\tsourceSlot\tx\ty\tz\tyaw");
        for (int i = 0; i < spawns.Length; i++)
        {
            CampusVehicleSpawn spawn = spawns[i];
            Vector3 euler = spawn.rotation.eulerAngles;
            report.Append(i + 1).Append('\t').Append(spawn.definitionIndex + 1).Append('\t')
                .Append(definitions[spawn.definitionIndex].displayName).Append('\t')
                .Append(spawn.sourceSlot).Append('\t')
                .Append(spawn.position.x.ToString("F3", CultureInfo.InvariantCulture)).Append('\t')
                .Append(spawn.position.y.ToString("F3", CultureInfo.InvariantCulture)).Append('\t')
                .Append(spawn.position.z.ToString("F3", CultureInfo.InvariantCulture)).Append('\t')
                .Append(euler.y.ToString("F2", CultureInfo.InvariantCulture)).AppendLine();
        }
        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/CampusVehiclePlacementAudit.txt"));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        File.WriteAllText(output, report.ToString(), new UTF8Encoding(false));
        if (!pass) throw new InvalidOperationException("Vehicle placement audit failed; see " + output);
    }

    private static DefinitionSpec Tactical(string file, string name)
    {
        return S(file, name, CampusVehicleWheelLayout.Tactical, 3400f, 118f, 4600f,
            7600f, 28f, 1, true);
    }

    private static DefinitionSpec Bolide(string file, string name)
    {
        return S(file, name, CampusVehicleWheelLayout.Bolide, 980f, 178f, 2250f,
            4400f, 33f, 1, false);
    }

    private static DefinitionSpec Rm(string file, string name)
    {
        return S(file, name, CampusVehicleWheelLayout.RealisticMobileCar26, 1920f, 205f,
            3550f, 5600f, 31f, 1, false);
    }

    private static DefinitionSpec S(string file, string name, CampusVehicleWheelLayout layout,
        float mass, float speed, float motor, float brake, float steer, int axles, bool awd)
    {
        return new DefinitionSpec
        {
            file = file, name = name, layout = layout, mass = mass, speed = speed,
            motor = motor, brake = brake, steer = steer, steeringAxles = axles, awd = awd
        };
    }
}
#endif
