#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusVehicleRuntimeAudit
{
    private const string Marker = "Library/CampusVehicleRuntimeAudit.once";
    private static readonly StringBuilder Report = new StringBuilder();
    private static readonly List<string> Failures = new List<string>();
    private static readonly List<string> RuntimeErrors = new List<string>();
    private static readonly List<CampusVehicleController> Models =
        new List<CampusVehicleController>(CampusVehicleDirector.DefinitionCount);
    private static readonly Dictionary<CampusVehicleController, Vector3> OriginalPositions =
        new Dictionary<CampusVehicleController, Vector3>();
    private static readonly Dictionary<CampusVehicleController, Quaternion> OriginalRotations =
        new Dictionary<CampusVehicleController, Quaternion>();

    private static CampusVehicleDirector director;
    private static CampusVehicleInteraction interaction;
    private static CampusFirstPerson player;
    private static CampusCombatant playerCombat;
    private static CampusVehicleController currentModel;
    private static CampusVehicleController roadVehicle;
    private static CampusPedestrian impactNpc;
    private static CampusCombatant impactCombat;
    private static Transform impactHips;
    private static Vector3 impactHipsStart;
    private static double impactRespawnDeadlineAt;
    private static Vector3 roadStart;
    private static float roadYawStart;
    private static float speedBeforeBrake;
    private static int modelIndex;
    private static int phase;
    private static double nextPhaseAt;

    static CampusVehicleRuntimeAudit()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    [MenuItem("Campus/Audit/5 - Vehicle Runtime")]
    public static void RunAndExit()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(Marker)) return;
        Report.Clear();
        Failures.Clear();
        RuntimeErrors.Clear();
        Models.Clear();
        OriginalPositions.Clear();
        OriginalRotations.Clear();
        File.WriteAllText(Marker, "vehicle runtime audit");
        CampusGameplayAreaSetup.Apply();
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        if (!File.Exists(Marker)) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (message.StartsWith("SDU Qingdao vehicle runtime audit")) return;
        RuntimeErrors.Add(message + "\n" + stackTrace);
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        phase = 0;
        nextPhaseAt = EditorApplication.timeSinceStartup + 5.0;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorApplication.update -= Tick;
            return;
        }
        if (EditorApplication.timeSinceStartup < nextPhaseAt) return;
        try
        {
            switch (phase)
            {
                case 0: InspectStaticStateAndBeginModelSweep(); break;
                case 1: InspectModelControllerOutput(); break;
                case 2: InspectRoadAccelerationAndBeginSteering(); break;
                case 3: InspectSteeringAndBeginBraking(); break;
                case 4: InspectBrakingAndBeginImpact(); break;
                case 5: InspectVehicleImpact(); break;
                case 6: InspectImpactRespawnAndFinish(); break;
            }
        }
        catch (Exception exception)
        {
            Failures.Add("audit exception=" + exception);
            Finish();
        }
    }

    private static void InspectStaticStateAndBeginModelSweep()
    {
        director = UnityEngine.Object.FindAnyObjectByType<CampusVehicleDirector>();
        player = UnityEngine.Object.FindAnyObjectByType<CampusFirstPerson>();
        interaction = player != null ? player.GetComponent<CampusVehicleInteraction>() : null;
        playerCombat = player != null ? player.GetComponent<CampusCombatant>() : null;
        Check(director != null, "vehicle director exists", "vehicle director missing");
        Check(player != null && interaction != null, "player vehicle interaction exists",
            "player vehicle interaction missing");
        Check(playerCombat != null && playerCombat.MaximumHealth == 100f,
            "player has 100 maximum HP", "missing player health or incorrect maximum");
        if (director == null || player == null || interaction == null || playerCombat == null)
        { Finish(); return; }

        IReadOnlyList<CampusVehicleController> vehicles = director.Vehicles;
        Check(director.Definitions.Length == CampusVehicleDirector.DefinitionCount,
            "19 approved vehicle definitions", "definitions=" + director.Definitions.Length);
        Check(director.Spawns.Length == CampusVehicleDirector.VehicleCount,
            "57 authored vehicle spawns", "spawns=" + director.Spawns.Length);
        Check(vehicles.Count == CampusVehicleDirector.VehicleCount,
            "57 runtime vehicles", "vehicles=" + vehicles.Count);

        int[] copies = new int[CampusVehicleDirector.DefinitionCount];
        int outside = 0;
        for (int i = 0; i < director.Spawns.Length; i++)
        {
            CampusVehicleSpawn spawn = director.Spawns[i];
            if (spawn.definitionIndex >= 0 && spawn.definitionIndex < copies.Length)
                copies[spawn.definitionIndex]++;
            else Failures.Add("invalid definition index at spawn " + i);
            if (!CampusPlayableArea.IsAllowed(spawn.position, 0.75f)) outside++;
        }
        Check(copies.All(value => value == 3), "each vehicle model has exactly three copies",
            "copies=" + string.Join(",", copies));
        Check(outside == 0, "all vehicles start inside the approved playable area",
            "outside approved area=" + outside);

        int invalidPhysics = 0;
        int invalidCondition = 0;
        int invalidMaterials = 0;
        int unsafeExits = 0;
        var countsByName = new Dictionary<string, int>(StringComparer.Ordinal);
        var firstByName = new Dictionary<string, CampusVehicleController>(StringComparer.Ordinal);
        for (int i = 0; i < vehicles.Count; i++)
        {
            CampusVehicleController vehicle = vehicles[i];
            if (vehicle == null) { invalidPhysics++; continue; }
            if (vehicle.MaximumDurability <= 0f || vehicle.Durability != vehicle.MaximumDurability
                || vehicle.IsWrecked) invalidCondition++;
            if (!countsByName.TryAdd(vehicle.DisplayName, 1)) countsByName[vehicle.DisplayName]++;
            if (!firstByName.ContainsKey(vehicle.DisplayName)) firstByName.Add(vehicle.DisplayName, vehicle);
            OriginalPositions[vehicle] = vehicle.transform.position;
            OriginalRotations[vehicle] = vehicle.transform.rotation;
            CampusVehicleDefinition definition = Array.Find(director.Definitions,
                value => value != null && value.displayName == vehicle.DisplayName);
            int expectedWheels = definition != null
                && definition.wheelLayout == CampusVehicleWheelLayout.BtrEightWheel ? 8 : 4;
            Rigidbody body = vehicle.Body;
            BoxCollider collider = vehicle.BodyCollider;
            if (definition == null || body == null || collider == null || collider.isTrigger
                || vehicle.WheelCount != expectedWheels || vehicle.DrivenWheelCount < 2
                || vehicle.SteeringWheelCount < 2
                || body.collisionDetectionMode != CollisionDetectionMode.ContinuousDynamic
                || collider.bounds.size.x < 0.7f || collider.bounds.size.z < 1.2f)
                invalidPhysics++;
            Renderer[] renderers = vehicle.GetComponentsInChildren<Renderer>(true);
            for (int renderer = 0; renderer < renderers.Length; renderer++)
            foreach (Material material in renderers[renderer].sharedMaterials)
                if (!CampusVehicleMaterialRepair.IsUrpMaterial(material)) invalidMaterials++;
            if (!vehicle.TryGetSafeExit(out Vector3 exit)
                || !CampusPlayableArea.IsAllowed(exit, -0.25f)
                || !CampusWalkableSurface.TryFindGround(exit, 1.5f, 3f, 2f, out _)) unsafeExits++;
        }
        Check(invalidCondition == 0, "all vehicles spawn at full durability",
            "invalid initial vehicle durability=" + invalidCondition);
        Check(firstByName.Count == CampusVehicleDirector.DefinitionCount
            && countsByName.Values.All(value => value == 3),
            "runtime fleet preserves 19 x 3 identity",
            "runtime model groups=" + firstByName.Count);
        Check(invalidPhysics == 0, "every model has complete non-trigger continuous vehicle physics",
            "invalid vehicle physics=" + invalidPhysics);
        Check(invalidMaterials == 0, "all runtime vehicle materials have supported shaders",
            "invalid runtime material slots=" + invalidMaterials);
        Check(unsafeExits == 0, "all 57 parked vehicles have a safe grounded exit point",
            "vehicles without safe exit=" + unsafeExits);
        AuditLegacyCars();

        CampusVehicleController entryVehicle = firstByName.Values.FirstOrDefault();
        bool entered = interaction.TryEnterVehicle(entryVehicle);
        Check(entered && interaction.IsDriving && entryVehicle != null && entryVehicle.HasDriver
            && player.IsInVehicle && !player.GetComponent<CharacterController>().enabled,
            "actual enter flow transfers control and disables the walking collider",
            "vehicle enter state was incomplete");
        float parkedHealth = playerCombat.Health;
        bool exited = interaction.ExitCurrentVehicle();
        Check(playerCombat.Health == parkedHealth, "parked exit is safe", "parked exit cost health");
        Check(exited && !interaction.IsDriving && entryVehicle != null && !entryVehicle.HasDriver
            && !player.IsInVehicle && player.GetComponent<CharacterController>().enabled,
            "actual exit flow restores the grounded player controller",
            "vehicle exit state was incomplete");

        Models.AddRange(firstByName.Values.OrderBy(value => value.DisplayName,
            StringComparer.Ordinal));
        modelIndex = 0;
        BeginCurrentModelOutput();
    }

    private static void BeginCurrentModelOutput()
    {
        currentModel = Models[modelIndex];
        currentModel.BeginSimulatedInput(0.65f, 0.55f, false);
        phase = 1;
        nextPhaseAt = EditorApplication.timeSinceStartup + 0.28;
    }

    private static void InspectModelControllerOutput()
    {
        Check(currentModel.MaximumAppliedMotorTorque > 1f,
            currentModel.DisplayName + " applies drive torque",
            currentModel.DisplayName + " motor torque=" + F(currentModel.MaximumAppliedMotorTorque));
        Check(currentModel.MaximumAppliedSteerAngle > 1f,
            currentModel.DisplayName + " applies steering angle",
            currentModel.DisplayName + " steer angle=" + F(currentModel.MaximumAppliedSteerAngle));
        RestoreVehicle(currentModel);
        modelIndex++;
        if (modelIndex < Models.Count)
        {
            BeginCurrentModelOutput();
            return;
        }
        BeginRoadDrive();
    }

    private static void BeginRoadDrive()
    {
        roadVehicle = Models.FirstOrDefault(value => value.DisplayName == "Free Pickup")
            ?? Models[0];
        if (!CampusRoadSurface.TryFindNearestRoad(new Vector3(150f, 0f, 405f),
            45f, out RaycastHit road))
        {
            Failures.Add("no open road found for vehicle dynamics test");
            Finish();
            return;
        }
        Rigidbody body = roadVehicle.Body;
        body.isKinematic = true;
        Vector3 roadPose = roadVehicle.PositionForSurface(road.point, 0.04f);
        Quaternion roadHeading = Quaternion.Euler(0f, -90f, 0f);
        roadVehicle.transform.SetPositionAndRotation(roadPose, roadHeading);
        body.position = roadPose;
        body.rotation = roadHeading;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
        // With Rigidbody interpolation enabled, Transform.position can still
        // expose the previous parking pose until the next physics step. Use
        // the authoritative pose just assigned above or the audit can report
        // an impossible hundreds-of-metres jump before the drive begins.
        roadStart = body.position;
        roadVehicle.BeginSimulatedInput(1f, 0f, false);
        phase = 2;
        nextPhaseAt = EditorApplication.timeSinceStartup + 2.0;
    }

    private static void InspectRoadAccelerationAndBeginSteering()
    {
        float distance = PlanarDistance(roadVehicle.transform.position, roadStart);
        Check(distance > 1.0f && roadVehicle.SpeedKmh > 3f,
            "representative vehicle accelerates under wheel physics",
            "drive distance/speed=" + F(distance) + "/" + F(roadVehicle.SpeedKmh));
        Check(roadVehicle.GroundedWheelCount >= Mathf.Max(2, roadVehicle.WheelCount / 2),
            "driving vehicle keeps at least half its wheels grounded",
            "grounded wheels=" + roadVehicle.GroundedWheelCount + "/" + roadVehicle.WheelCount);
        roadYawStart = roadVehicle.transform.eulerAngles.y;
        roadVehicle.BeginSimulatedInput(0.75f, 0.85f, false);
        phase = 3;
        nextPhaseAt = EditorApplication.timeSinceStartup + 1.5;
    }

    private static void InspectSteeringAndBeginBraking()
    {
        float yaw = Mathf.Abs(Mathf.DeltaAngle(roadYawStart, roadVehicle.transform.eulerAngles.y));
        Check(yaw > 1.0f, "representative vehicle changes heading while steering",
            "steering yaw change=" + F(yaw));
        speedBeforeBrake = roadVehicle.SpeedKmh;
        roadVehicle.BeginSimulatedInput(0f, 0f, true);
        phase = 4;
        nextPhaseAt = EditorApplication.timeSinceStartup + 1.4;
    }

    private static void InspectBrakingAndBeginImpact()
    {
        Check(roadVehicle.SpeedKmh < speedBeforeBrake * 0.55f,
            "service brake materially reduces vehicle speed",
            "speed before/after brake=" + F(speedBeforeBrake) + "/" + F(roadVehicle.SpeedKmh));
        BeginImpactTest();
    }

    private static void BeginImpactTest()
    {
        CampusPedestrian[] pedestrians = UnityEngine.Object.FindObjectsByType<CampusPedestrian>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        impactNpc = pedestrians.FirstOrDefault(value => value != null && value.IsInitialized
            && value.HasBirthPoint);
        impactCombat = impactNpc != null ? impactNpc.GetComponent<CampusCombatant>() : null;
        Check(impactNpc != null && impactCombat != null, "vehicle-impact NPC subject exists",
            "vehicle-impact NPC subject missing");
        if (impactNpc == null || impactCombat == null) { Finish(); return; }

        impactNpc.SetVisualVisible(true);
        impactNpc.enabled = false;
        CharacterController npcController = impactNpc.Controller;
        Vector3 start = roadStart;
        if (CampusRoadSurface.TryFindRoad(start, 4f, 10f, 8f, out RaycastHit road))
            start = roadVehicle.PositionForSurface(road.point, 0.04f);
        Rigidbody body = roadVehicle.Body;
        body.isKinematic = true;
        Quaternion impactHeading = Quaternion.Euler(0f, -90f, 0f);
        roadVehicle.transform.SetPositionAndRotation(start, impactHeading);
        body.position = start;
        body.rotation = impactHeading;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        Vector3 npcPosition = start + impactHeading * Vector3.forward * 5.2f;
        if (CampusWalkableSurface.TryFindGround(npcPosition, 5f, 12f, 8f,
            out RaycastHit ground)) npcPosition.y = ground.point.y + 0.03f;
        Teleport(npcController, npcPosition);
        impactHips = impactNpc.GetComponentInChildren<Animator>()?.GetBoneTransform(HumanBodyBones.Hips);
        impactHipsStart = impactHips != null ? impactHips.position : npcPosition + Vector3.up;
        Physics.SyncTransforms();
        roadVehicle.BeginSimulatedInput(0f, 0f, false);
        body.linearVelocity = roadVehicle.transform.forward * 13f;
        phase = 5;
        nextPhaseAt = EditorApplication.timeSinceStartup + 1.25;
    }

    private static void InspectVehicleImpact()
    {
        roadVehicle.EndSimulatedInput(true);
        Check(impactCombat.IsDefeated && impactNpc.IsDefeated,
            "physical vehicle collision defeats the NPC",
            "NPC was not defeated by physical vehicle collision");
        Check(impactNpc.IsVehicleRagdoll && impactNpc.Controller != null
            && !impactNpc.Controller.enabled,
            "vehicle impact switches the NPC to a disabled-controller ragdoll",
            "vehicle ragdoll/controller state invalid");
        Rigidbody[] bodies = impactNpc.GetComponentsInChildren<Rigidbody>(true);
        int dynamicBodies = bodies.Count(value => value != null && !value.isKinematic);
        float hipsTravel = impactHips != null
            ? Vector3.Distance(impactHipsStart, impactHips.position) : 0f;
        Check(dynamicBodies >= 8, "vehicle ragdoll has articulated dynamic body parts",
            "dynamic ragdoll bodies=" + dynamicBodies);
        Check(hipsTravel > 0.45f, "vehicle impact visibly launches the NPC body",
            "ragdoll hip travel=" + F(hipsTravel));

        float playerHealth = playerCombat.Health;
        playerCombat.ReceiveVehicleImpact(Vector3.forward * 18f, player.transform.position);
        float afterHit = playerCombat.Health;
        playerCombat.ReceiveVehicleImpact(Vector3.forward * 18f, player.transform.position);
        Check(!playerCombat.IsDefeated && afterHit < playerHealth && playerCombat.Health == afterHit,
            "one road impact damages the player once", "unexpected player road impact damage");

        phase = 6;
        nextPhaseAt = EditorApplication.timeSinceStartup + 0.35;
        impactRespawnDeadlineAt = EditorApplication.timeSinceStartup + 75.0;
    }

    private static void InspectImpactRespawnAndFinish()
    {
        // RecoveryTimeRemaining is game time. Under a heavily throttled
        // editor it can advance much more slowly than wall time, so poll until
        // the actual combat state recovers (with a generous fail-safe).
        if ((impactCombat.IsDefeated || impactNpc.IsDefeated)
            && EditorApplication.timeSinceStartup < impactRespawnDeadlineAt)
        {
            nextPhaseAt = EditorApplication.timeSinceStartup + 0.35;
            return;
        }
        float birthError = Vector3.Distance(impactNpc.transform.position, impactNpc.BirthPosition);
        Check(!impactCombat.IsDefeated && !impactNpc.IsDefeated,
            "vehicle-killed NPC exits defeated state after its corpse delay",
            "vehicle-killed NPC remained defeated");
        Check(Mathf.Abs(impactCombat.Health - impactCombat.MaximumHealth) < 0.01f,
            "vehicle-killed NPC restores full health", "NPC health=" + F(impactCombat.Health));
        Check(birthError < 0.75f && impactNpc.Controller.enabled && impactNpc.IsOnRoad,
            "vehicle-killed NPC respawns at its own road birth point",
            "impact respawn error/controller/road=" + F(birthError) + "/"
                + impactNpc.Controller.enabled + "/" + impactNpc.IsOnRoad);
        Check(!impactNpc.IsVehicleRagdoll
            && impactNpc.GetComponentsInChildren<Rigidbody>(true).Length == 0,
            "temporary vehicle ragdoll is completely removed on respawn",
            "ragdoll components remained after respawn");
        impactNpc.enabled = true;
        RestoreVehicle(roadVehicle);
        float slow = MeasureExitDamage(30f);
        float fast = MeasureExitDamage(60f);
        Check(slow > 0f && fast > slow, "moving exit damage increases with speed",
            "exit damage at 30/60 km/h=" + F(slow) + "/" + F(fast));
        Finish();
    }

    private static float MeasureExitDamage(float kmh)
    {
        if (!interaction.TryEnterVehicle(roadVehicle)) return -1f;
        float before = playerCombat.Health;
        roadVehicle.Body.linearVelocity = roadVehicle.transform.forward * (kmh / 3.6f);
        interaction.ExitCurrentVehicle();
        roadVehicle.Body.linearVelocity = Vector3.zero;
        return before - playerCombat.Health;
    }

    private static void AuditLegacyCars()
    {
        GameObject campus = GameObject.Find("FullCampus");
        int found = 0, active = 0, rendered = 0;
        if (campus != null)
        foreach (Transform child in campus.transform)
        {
            if (!CampusVehicleAssetAudit.IsLegacyParkedCarName(child.name)) continue;
            found++;
            if (child.gameObject.activeInHierarchy) active++;
            rendered += child.GetComponentsInChildren<Renderer>(true)
                .Count(value => value.enabled && value.gameObject.activeInHierarchy);
        }
        Check(found == 178 && active == 0 && rendered == 0,
            "all 178 legacy vehicle models remain disabled",
            "legacy found/active/rendered=" + found + "/" + active + "/" + rendered);
    }

    private static void RestoreVehicle(CampusVehicleController vehicle)
    {
        if (vehicle == null) return;
        vehicle.EndSimulatedInput(true);
        if (!OriginalPositions.TryGetValue(vehicle, out Vector3 position)
            || !OriginalRotations.TryGetValue(vehicle, out Quaternion rotation)) return;
        Rigidbody body = vehicle.Body;
        body.isKinematic = true;
        body.position = position;
        body.rotation = rotation;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
    }

    private static void Teleport(CharacterController controller, Vector3 position)
    {
        controller.enabled = false;
        controller.transform.position = position;
        controller.enabled = true;
    }

    private static float PlanarDistance(Vector3 first, Vector3 second) =>
        Vector3.Distance(Vector3.ProjectOnPlane(first, Vector3.up),
            Vector3.ProjectOnPlane(second, Vector3.up));

    private static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static void Check(bool condition, string pass, string fail)
    {
        if (condition) Report.AppendLine("PASS " + pass);
        else Failures.Add(fail);
    }

    private static void Finish()
    {
        if (RuntimeErrors.Count > 0)
            Failures.Add("runtime errors=" + RuntimeErrors.Count + " first=" + RuntimeErrors[0]);
        Report.Insert(0, "SDU Qingdao vehicle runtime audit\n");
        Report.AppendLine("modelsTested=" + Models.Count);
        Report.AppendLine("runtimeErrors=" + RuntimeErrors.Count);
        Report.AppendLine("failures=" + Failures.Count);
        for (int i = 0; i < Failures.Count; i++) Report.AppendLine("FAIL " + Failures[i]);
        Report.AppendLine("result=" + (Failures.Count == 0 ? "PASS" : "FAIL"));
        string output = Path.GetFullPath(Path.Combine(Application.dataPath,
            "../Logs/VehicleRuntimeAudit.txt"));
        File.WriteAllText(output, Report.ToString());
        if (Failures.Count == 0) Debug.Log(Report.ToString()); else Debug.LogError(Report.ToString());
        if (File.Exists(Marker)) File.Delete(Marker);
        EditorApplication.update -= Tick;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        int exitCode = Failures.Count == 0 ? 0 : 2;
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(exitCode);
    }
}
#endif
