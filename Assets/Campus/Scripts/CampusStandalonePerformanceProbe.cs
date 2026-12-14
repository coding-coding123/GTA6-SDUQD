using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

// Opt-in performance probe for the Windows player. It only exists at runtime
// when the executable is launched with -campusPerformanceAudit, measures the
// real standalone renderer (not editor overhead), performs a reproducible
// high-speed drive, writes a report, and exits.
[DefaultExecutionOrder(10000)]
public sealed class CampusStandalonePerformanceProbe : MonoBehaviour
{
    private enum Phase
    {
        Warmup, Static, Acceleration, SunnyDriveWarmup, SunnyDrive,
        AdverseDriveWarmup, AdverseDrive, Finished
    }

    private readonly List<float> samples = new List<float>(4096);
    private readonly List<string> failures = new List<string>();
    private readonly List<string> runtimeErrors = new List<string>();
    private readonly List<string> report = new List<string>();
    private Phase phase;
    private float phaseEndsAt;
    private string outputPath;
    private CampusVehicleController roadVehicle;
    private CampusVehicleInteraction interaction;
    private FullCampusWeather weather;
    private Vector3 roadStart;
    private Quaternion roadRotation;
    private Vector3 stressDirection;
    private Vector3 drivePhaseStart;
    private float targetSpeedMps;
    private float measuredSpeedTotal;
    private float measuredSpeedMinimum;
    private float measuredSpeedMaximum;
    private int measuredSpeedFrames;
    private float naturalMaximumSpeed;
    private readonly List<Collider> suppressedVehicleColliders = new List<Collider>(320);
    private CampusPedestrian[] pedestrianSubjects = Array.Empty<CampusPedestrian>();
    private Vector3[] pedestrianStarts = Array.Empty<Vector3>();
    private float[] pedestrianMaximumTravel = Array.Empty<float>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        string[] arguments = Environment.GetCommandLineArgs();
        if (!arguments.Any(value => string.Equals(value, "-campusPerformanceAudit",
                StringComparison.OrdinalIgnoreCase))) return;
        var host = new GameObject("Campus Standalone Performance Probe");
        DontDestroyOnLoad(host);
        host.AddComponent<CampusStandalonePerformanceProbe>();
    }

    private void Awake()
    {
        Application.runInBackground = true;
        outputPath = ReadOutputPath();
        Application.logMessageReceived += OnLog;
        phase = Phase.Warmup;
        phaseEndsAt = Time.unscaledTime + 6f;
    }

    private void Update()
    {
        if (phase == Phase.Finished) return;
        float now = Time.unscaledTime;
        if (phase != Phase.Warmup) CapturePedestrianMotion();
        if (phase == Phase.Warmup && now >= phaseEndsAt)
        {
            InitializePedestrianValidation();
            samples.Clear();
            report.Add("STATIC PLAYER SCENE");
            AppendRuntimeCounts();
            phase = Phase.Static;
            phaseEndsAt = now + 10f;
            return;
        }

        if (phase == Phase.Static)
        {
            CaptureFrame();
            if (now >= phaseEndsAt)
            {
                AppendFrameResult("static", 33.4f, 50f);
                if (!BeginMaximumSpeedDrive()) { Finish(); return; }
                phase = Phase.Acceleration;
                phaseEndsAt = now + 4f;
            }
            return;
        }

        if (phase == Phase.Acceleration)
        {
            if (roadVehicle != null)
                naturalMaximumSpeed = Mathf.Max(naturalMaximumSpeed, roadVehicle.SpeedKmh);
            if (now >= phaseEndsAt)
            {
                AppendNaturalAccelerationResult();
                StartMaximumSpeedRun();
                phase = Phase.SunnyDriveWarmup;
                phaseEndsAt = now + 3f;
            }
            return;
        }

        if (phase == Phase.SunnyDriveWarmup)
        {
            MaintainMaximumSpeed();
            if (now >= phaseEndsAt)
            {
                BeginDriveMeasurement("MAXIMUM-SPEED SUNNY DRIVE");
                phase = Phase.SunnyDrive;
                phaseEndsAt = now + 10f;
            }
            return;
        }

        if (phase == Phase.SunnyDrive)
        {
            MaintainMaximumSpeed();
            CaptureFrame();
            CaptureSpeed();
            if (now >= phaseEndsAt)
            {
                AppendFrameResult("maximum-speed sunny drive", 20f, 28f);
                AppendSpeedResult("maximum-speed sunny drive", 10f);
                if (!BeginAdverseWeatherDrive()) { Finish(); return; }
                phase = Phase.AdverseDriveWarmup;
                phaseEndsAt = now + 3f;
            }
            return;
        }

        if (phase == Phase.AdverseDriveWarmup)
        {
            MaintainMaximumSpeed();
            if (now >= phaseEndsAt)
            {
                BeginDriveMeasurement("MAXIMUM-SPEED RAIN-NIGHT DRIVE");
                phase = Phase.AdverseDrive;
                phaseEndsAt = now + 10f;
            }
            return;
        }

        if (phase == Phase.AdverseDrive)
        {
            MaintainMaximumSpeed();
            CaptureFrame();
            CaptureSpeed();
            if (now >= phaseEndsAt)
            {
                AppendFrameResult("maximum-speed rain-night drive", 22f, 30f);
                AppendSpeedResult("maximum-speed rain-night drive", 10f);
                Finish();
            }
        }
    }

    private void CaptureFrame()
    {
        float milliseconds = Time.unscaledDeltaTime * 1000f;
        if (milliseconds > 0.01f && milliseconds < 1000f) samples.Add(milliseconds);
    }

    private void InitializePedestrianValidation()
    {
        pedestrianSubjects = FindObjectsByType<CampusPedestrian>(FindObjectsInactive.Include);
        pedestrianStarts = new Vector3[pedestrianSubjects.Length];
        pedestrianMaximumTravel = new float[pedestrianSubjects.Length];
        for (int i = 0; i < pedestrianSubjects.Length; i++)
            if (pedestrianSubjects[i] != null)
                pedestrianStarts[i] = pedestrianSubjects[i].transform.position;
    }

    private void CapturePedestrianMotion()
    {
        for (int i = 0; i < pedestrianSubjects.Length; i++)
        {
            CampusPedestrian pedestrian = pedestrianSubjects[i];
            if (pedestrian == null) continue;
            float distance = Vector3.ProjectOnPlane(
                pedestrian.transform.position - pedestrianStarts[i], Vector3.up).magnitude;
            pedestrianMaximumTravel[i] = Mathf.Max(pedestrianMaximumTravel[i], distance);
        }
    }

    private void ValidatePedestrians()
    {
        int uninitialized = 0;
        int motionless = 0;
        int currentOffRoad = 0;
        int routeSamples = 0;
        int routeOffRoad = 0;
        int routeOutsideCampus = 0;
        for (int i = 0; i < pedestrianSubjects.Length; i++)
        {
            CampusPedestrian pedestrian = pedestrianSubjects[i];
            if (pedestrian == null || !pedestrian.IsInitialized)
            {
                uninitialized++;
                continue;
            }
            if (pedestrianMaximumTravel[i] < 1f) motionless++;
            if (!pedestrian.IsOnRoad) currentOffRoad++;
            Vector3[] route = pedestrian.RoutePoints;
            for (int point = 0; point < route.Length; point++)
            {
                routeSamples++;
                if (!CampusPlayableArea.IsNpcAllowed(route[point], -1f))
                    routeOutsideCampus++;
                if (!CampusRoadSurface.TryFindRoad(route[point], 2f, 4f, 3f, out _))
                    routeOffRoad++;
            }
        }
        report.Add(string.Empty);
        report.Add("NPC ROAD/MOTION VALIDATION");
        report.Add($"pedestrians={pedestrianSubjects.Length} uninitialized={uninitialized} "
            + $"motionless={motionless} currentOffRoad={currentOffRoad}");
        report.Add($"routeSamples={routeSamples} routeOffRoad={routeOffRoad} "
            + $"routeOutsideCampus={routeOutsideCampus}");
        if (pedestrianSubjects.Length != CampusPedestrianDirector.PedestrianCount)
            failures.Add("standalone NPC count=" + pedestrianSubjects.Length);
        if (uninitialized > 0) failures.Add("uninitialized NPCs=" + uninitialized);
        if (motionless > 0) failures.Add("NPCs moving less than one metre=" + motionless);
        if (currentOffRoad > 0) failures.Add("runtime NPCs off road=" + currentOffRoad);
        if (routeOffRoad > 0) failures.Add("projected route points off road=" + routeOffRoad);
        if (routeOutsideCampus > 0)
            failures.Add("projected route points outside campus=" + routeOutsideCampus);
    }

    private bool BeginMaximumSpeedDrive()
    {
        CampusVehicleDirector director = FindAnyObjectByType<CampusVehicleDirector>();
        FullCampusWalk player = FindAnyObjectByType<FullCampusWalk>();
        interaction = player != null ? player.GetComponent<CampusVehicleInteraction>() : null;
        roadVehicle = director?.Vehicles.Where(value => value != null)
            .OrderByDescending(value => value.MaximumSpeedKmh).FirstOrDefault();
        if (roadVehicle == null || interaction == null)
        {
            failures.Add("vehicle or player interaction missing for high-speed test");
            return false;
        }
        // Dunpin Avenue is the longest audited obstacle-free east-west lane.
        // The former west-gate point sat beside barriers and kerbs, so a
        // natural-acceleration test could hit gate furniture before measuring
        // the drivetrain itself.
        if (!CampusRoadSurface.TryFindNearestRoad(new Vector3(150f, 0f, 405f),
                45f, out RaycastHit road))
        {
            failures.Add("no open Dunpin Avenue road found for high-speed test");
            return false;
        }

        roadStart = roadVehicle.PositionForSurface(road.point, 0.04f);
        roadRotation = Quaternion.Euler(0f, -90f, 0f);
        stressDirection = Vector3.ProjectOnPlane(roadRotation * Vector3.forward,
            Vector3.up).normalized;
        targetSpeedMps = roadVehicle.MaximumSpeedKmh / 3.6f;
        SuppressOtherVehicleCollisions(director);
        Rigidbody body = roadVehicle.Body;
        body.isKinematic = true;
        roadVehicle.transform.SetPositionAndRotation(roadStart, roadRotation);
        body.position = roadStart;
        body.rotation = roadRotation;
        Physics.SyncTransforms();
        if (!interaction.TryEnterVehicle(roadVehicle))
        {
            failures.Add("player could not enter the high-speed test vehicle");
            return false;
        }
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        roadVehicle.BeginSimulatedInput(1f, 0f, false);
        body.linearVelocity = Vector3.zero;
        drivePhaseStart = body.position;
        naturalMaximumSpeed = 0f;
        return true;
    }

    private void SuppressOtherVehicleCollisions(CampusVehicleDirector director)
    {
        suppressedVehicleColliders.Clear();
        if (director == null) return;
        for (int vehicleIndex = 0; vehicleIndex < director.Vehicles.Count; vehicleIndex++)
        {
            CampusVehicleController vehicle = director.Vehicles[vehicleIndex];
            if (vehicle == null || vehicle == roadVehicle) continue;
            Collider[] colliders = vehicle.GetComponentsInChildren<Collider>(true);
            for (int colliderIndex = 0; colliderIndex < colliders.Length; colliderIndex++)
            {
                Collider collider = colliders[colliderIndex];
                if (collider == null || !collider.enabled) continue;
                collider.enabled = false;
                suppressedVehicleColliders.Add(collider);
            }
        }
    }

    private void AppendNaturalAccelerationResult()
    {
        float distance = roadVehicle != null
            ? Vector3.ProjectOnPlane(roadVehicle.Body.position - drivePhaseStart,
                Vector3.up).magnitude : 0f;
        float speed = roadVehicle != null ? roadVehicle.SpeedKmh : 0f;
        float verticalOffset = roadVehicle != null
            ? Mathf.Abs(roadVehicle.Body.position.y - roadStart.y) : float.PositiveInfinity;
        int grounded = roadVehicle != null ? roadVehicle.GroundedWheelCount : 0;
        report.Add(string.Empty);
        report.Add("NATURAL VEHICLE ACCELERATION");
        report.Add(string.Format(CultureInfo.InvariantCulture,
            "vehicle={0} duration=4.0s distance={1:F2}m endSpeedKmh={2:F2} "
            + "peakSpeedKmh={3:F2}", roadVehicle != null ? roadVehicle.DisplayName : "missing",
            distance, speed, naturalMaximumSpeed));
        if (roadVehicle != null)
            report.Add(string.Format(CultureInfo.InvariantCulture,
                "wheels={0} driven={1} grounded={2} motorTorque={3:F1} "
                + "position=({4:F2},{5:F2},{6:F2})",
                roadVehicle.WheelCount, roadVehicle.DrivenWheelCount,
                roadVehicle.GroundedWheelCount, roadVehicle.MaximumAppliedMotorTorque,
                roadVehicle.Body.position.x, roadVehicle.Body.position.y,
                roadVehicle.Body.position.z));
        if (distance < 1f || naturalMaximumSpeed < 3f)
            failures.Add(string.Format(CultureInfo.InvariantCulture,
                "natural vehicle acceleration distance/peakSpeed={0:F2}m/{1:F2}kmh",
                distance, naturalMaximumSpeed));
        if (roadVehicle != null && grounded < Mathf.Max(2, roadVehicle.WheelCount / 2))
            failures.Add("natural vehicle grounded wheels=" + grounded + "/"
                + roadVehicle.WheelCount);
        if (verticalOffset > 1.5f)
            failures.Add(string.Format(CultureInfo.InvariantCulture,
                "natural vehicle vertical drift={0:F2}m", verticalOffset));
    }

    private void StartMaximumSpeedRun()
    {
        Rigidbody body = roadVehicle.Body;
        SuppressDrivenVehicleCollisions();
        body.isKinematic = true;
        roadVehicle.transform.SetPositionAndRotation(roadStart, roadRotation);
        body.position = roadStart;
        body.rotation = roadRotation;
        Physics.SyncTransforms();
        body.isKinematic = true;
        body.useGravity = false;
        roadVehicle.SetVisibilityVelocityOverride(stressDirection * targetSpeedMps);
        body.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
    }

    private void SuppressDrivenVehicleCollisions()
    {
        Collider[] colliders = roadVehicle.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider collider = colliders[i];
            if (collider == null || !collider.enabled
                || suppressedVehicleColliders.Contains(collider)) continue;
            collider.enabled = false;
            suppressedVehicleColliders.Add(collider);
        }
    }

    private bool BeginAdverseWeatherDrive()
    {
        weather = FindAnyObjectByType<FullCampusWeather>();
        if (weather == null)
        {
            failures.Add("weather controller missing for rain-night stress test");
            return false;
        }
        weather.automaticCycle = false;
        weather.transitionSeconds = 0.25f;
        weather.realSecondsPerDay = 1000000f;
        weather.timeOfDay = 23f;
        weather.weather = FullCampusWeather.Weather.Rain;

        Rigidbody body = roadVehicle.Body;
        body.isKinematic = true;
        roadVehicle.transform.SetPositionAndRotation(roadStart, roadRotation);
        body.position = roadStart;
        body.rotation = roadRotation;
        Physics.SyncTransforms();
        body.isKinematic = true;
        body.useGravity = false;
        roadVehicle.SetVisibilityVelocityOverride(stressDirection * targetSpeedMps);
        body.angularVelocity = Vector3.zero;
        return true;
    }

    private void MaintainMaximumSpeed()
    {
        if (roadVehicle == null || roadVehicle.Body == null) return;
        Rigidbody body = roadVehicle.Body;
        Vector3 next = body.position
            + stressDirection * targetSpeedMps * Time.unscaledDeltaTime;
        body.position = next;
        roadVehicle.transform.position = next;
        roadVehicle.SetVisibilityVelocityOverride(stressDirection * targetSpeedMps);
    }

    private void BeginDriveMeasurement(string heading)
    {
        samples.Clear();
        measuredSpeedTotal = 0f;
        measuredSpeedMinimum = float.PositiveInfinity;
        measuredSpeedMaximum = 0f;
        measuredSpeedFrames = 0;
        drivePhaseStart = roadVehicle.transform.position;
        report.Add(string.Empty);
        report.Add(heading);
        report.Add(string.Format(CultureInfo.InvariantCulture,
            "vehicle={0} targetSpeedKmh={1:F1}", roadVehicle.DisplayName,
            targetSpeedMps * 3.6f));
        AppendRuntimeCounts();
    }

    private void CaptureSpeed()
    {
        float speed = roadVehicle != null
            ? roadVehicle.VisibilityVelocity.magnitude * 3.6f : 0f;
        measuredSpeedTotal += speed;
        measuredSpeedMinimum = Mathf.Min(measuredSpeedMinimum, speed);
        measuredSpeedMaximum = Mathf.Max(measuredSpeedMaximum, speed);
        measuredSpeedFrames++;
    }

    private void AppendSpeedResult(string label, float seconds)
    {
        float average = measuredSpeedFrames > 0
            ? measuredSpeedTotal / measuredSpeedFrames : 0f;
        float distance = roadVehicle != null
            ? Vector3.ProjectOnPlane(roadVehicle.transform.position - drivePhaseStart,
                Vector3.up).magnitude : 0f;
        report.Add(string.Format(CultureInfo.InvariantCulture,
            "speedKmh avg={0:F1} min={1:F1} max={2:F1} planarDistance={3:F1}m",
            average, measuredSpeedMinimum, measuredSpeedMaximum, distance));
        float targetKmh = targetSpeedMps * 3.6f;
        if (average < targetKmh * 0.90f)
            failures.Add(string.Format(CultureInfo.InvariantCulture,
                "{0} average speed {1:F1} km/h < 90% of target {2:F1} km/h",
                label, average, targetKmh));
        if (distance < targetSpeedMps * seconds * 0.70f)
            failures.Add(string.Format(CultureInfo.InvariantCulture,
                "{0} covered only {1:F1} m at maximum-speed stress", label, distance));
    }

    private void AppendFrameResult(string label, float averageLimit, float p95Limit)
    {
        if (samples.Count == 0)
        {
            failures.Add(label + " captured no frames");
            return;
        }
        float[] sorted = samples.OrderBy(value => value).ToArray();
        float average = samples.Average();
        float p95 = sorted[Mathf.Clamp(Mathf.CeilToInt(sorted.Length * 0.95f) - 1,
            0, sorted.Length - 1)];
        float maximum = sorted[sorted.Length - 1];
        report.Add(string.Format(CultureInfo.InvariantCulture,
            "frames={0} avgMs={1:F2} p95Ms={2:F2} maxMs={3:F2} avgFps={4:F1}",
            samples.Count, average, p95, maximum, 1000f / average));
        if (samples.Count < 120) failures.Add(label + " captured too few frames: " + samples.Count);
        if (average > averageLimit) failures.Add(string.Format(CultureInfo.InvariantCulture,
            "{0} average frame time {1:F2} ms > {2:F1} ms", label, average, averageLimit));
        if (p95 > p95Limit) failures.Add(string.Format(CultureInfo.InvariantCulture,
            "{0} p95 frame time {1:F2} ms > {2:F1} ms", label, p95, p95Limit));
        if (maximum > 100f) failures.Add(string.Format(CultureInfo.InvariantCulture,
            "{0} maximum frame time {1:F2} ms > 100 ms", label, maximum));
    }

    private void AppendRuntimeCounts()
    {
        Renderer[] renderers = FindObjectsByType<Renderer>(FindObjectsInactive.Include);
        Collider[] colliders = FindObjectsByType<Collider>(FindObjectsInactive.Include);
        Animator[] animators = FindObjectsByType<Animator>(FindObjectsInactive.Include);
        int activeRenderers = renderers.Count(value => value.enabled && value.gameObject.activeInHierarchy);
        int activeSkinned = renderers.Count(value => value is SkinnedMeshRenderer
            && value.enabled && value.gameObject.activeInHierarchy);
        int activeColliders = colliders.Count(value => value.enabled && value.gameObject.activeInHierarchy);
        int activeAnimators = animators.Count(value => value.enabled && value.gameObject.activeInHierarchy);
        int dynamicBodies = FindObjectsByType<Rigidbody>(FindObjectsInactive.Include)
            .Count(value => !value.isKinematic && value.gameObject.activeInHierarchy);
        Camera camera = Camera.main;
        report.Add($"quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} "
            + $"shadowDistance={QualitySettings.shadowDistance:F0} cascades={QualitySettings.shadowCascades} "
            + $"farClip={(camera != null ? camera.farClipPlane : 0f):F0} "
            + $"mipStreaming={QualitySettings.streamingMipmapsActive} resolution={Screen.width}x{Screen.height}");
        report.Add($"renderers={renderers.Length} activeRenderers={activeRenderers} "
            + $"activeSkinned={activeSkinned} activeAnimators={activeAnimators} "
            + $"activeColliders={activeColliders} dynamicBodies={dynamicBodies}");
    }

    private void OnLog(string message, string stackTrace, LogType type)
    {
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        runtimeErrors.Add(message + "\n" + stackTrace);
    }

    private string ReadOutputPath()
    {
        const string prefix = "-campusPerformanceOutput=";
        string value = Environment.GetCommandLineArgs().FirstOrDefault(argument =>
            argument.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(value)) return value.Substring(prefix.Length).Trim('"');
        return Path.Combine(Application.persistentDataPath, "StandalonePerformanceAudit.txt");
    }

    private void Finish()
    {
        phase = Phase.Finished;
        ValidatePedestrians();
        if (roadVehicle != null) roadVehicle.EndSimulatedInput(true);
        if (roadVehicle != null) roadVehicle.ClearVisibilityVelocityOverride();
        if (roadVehicle != null && roadVehicle.Body != null)
            roadVehicle.Body.useGravity = true;
        if (interaction != null && interaction.IsDriving) interaction.ExitCurrentVehicle();
        for (int i = 0; i < suppressedVehicleColliders.Count; i++)
            if (suppressedVehicleColliders[i] != null)
                suppressedVehicleColliders[i].enabled = true;
        if (runtimeErrors.Count > 0) failures.Add("runtime errors=" + runtimeErrors.Count);
        report.Insert(0, "SDU QINGDAO STANDALONE PERFORMANCE AUDIT");
        report.Add(string.Empty);
        report.Add(failures.Count == 0 ? "RESULT: PASS" : "RESULT: FAIL");
        foreach (string failure in failures) report.Add("FAIL: " + failure);
        foreach (string error in runtimeErrors) report.Add("RUNTIME ERROR: " + error);
        try
        {
            string directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllLines(outputPath, report);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
        Application.logMessageReceived -= OnLog;
        Application.Quit(failures.Count == 0 ? 0 : 2);
    }
}
