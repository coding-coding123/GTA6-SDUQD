using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public enum CampusVehicleWheelLayout
{
    Tactical,
    BtrEightWheel,
    Pickup,
    Bolide,
    SuperMini,
    RealisticMobileCar26,
    Prometheus
}

[Serializable]
public sealed class CampusVehicleDefinition
{
    public GameObject prefab;
    public string displayName;
    public CampusVehicleWheelLayout wheelLayout;
    public float mass = 1500f;
    public float maxSpeedKmh = 140f;
    public float motorTorque = 1900f;
    public float brakeTorque = 4200f;
    public float maxSteerAngle = 31f;
    public int steeringAxles = 1;
    public bool allWheelDrive;
}

[Serializable]
public struct CampusVehicleSpawn
{
    public int definitionIndex;
    public Vector3 position;
    public Quaternion rotation;
    public string sourceSlot;
}

// Spawns exactly three instances of each approved vehicle. The authored spawn
// list is generated from real parking bays after all Blender placeholder cars
// have been disabled, so it remains deterministic and reviewable in the scene.
[DefaultExecutionOrder(60)]
[DisallowMultipleComponent]
public sealed class CampusVehicleDirector : MonoBehaviour
{
    public const int DefinitionCount = 19;
    public const int InstancesPerDefinition = 3;
    public const int VehicleCount = DefinitionCount * InstancesPerDefinition;

    [SerializeField] private CampusVehicleDefinition[] definitions =
        Array.Empty<CampusVehicleDefinition>();
    [SerializeField] private CampusVehicleSpawn[] spawns = Array.Empty<CampusVehicleSpawn>();
    [SerializeField, Min(80f)] private float maximumVisibleDistance = 150f;
    [SerializeField, Min(0.05f)] private float visibilityUpdateInterval = 0.15f;

    private readonly List<CampusVehicleController> vehicles =
        new List<CampusVehicleController>(VehicleCount);
    private Transform playerTransform;
    private CampusVehicleInteraction playerInteraction;
    private float nextVisibilityUpdate;

    public IReadOnlyList<CampusVehicleController> Vehicles => vehicles;
    public CampusVehicleDefinition[] Definitions => definitions;
    public CampusVehicleSpawn[] Spawns => spawns;

    public void Configure(CampusVehicleDefinition[] approvedDefinitions,
        CampusVehicleSpawn[] approvedSpawns)
    {
        definitions = approvedDefinitions ?? Array.Empty<CampusVehicleDefinition>();
        spawns = approvedSpawns ?? Array.Empty<CampusVehicleSpawn>();
    }

    private void Start()
    {
        maximumVisibleDistance = Mathf.Clamp(maximumVisibleDistance, 100f, 150f);
        if (definitions.Length != DefinitionCount || spawns.Length != VehicleCount)
        {
            Debug.LogError("Campus vehicle setup requires 19 definitions and 57 spawns.", this);
            enabled = false;
            return;
        }

        Transform old = transform.Find("Campus Approved Vehicles");
        if (old != null) Destroy(old.gameObject);
        var root = new GameObject("Campus Approved Vehicles");
        root.transform.SetParent(transform, false);

        var effects = root.AddComponent<CampusVehicleEffects>();
        int[] counts = new int[DefinitionCount];
        for (int i = 0; i < spawns.Length; i++)
        {
            CampusVehicleSpawn spawn = spawns[i];
            if (spawn.definitionIndex < 0 || spawn.definitionIndex >= definitions.Length)
            {
                Debug.LogError("Invalid vehicle definition index at spawn " + i, this);
                continue;
            }
            CampusVehicleDefinition definition = definitions[spawn.definitionIndex];
            if (definition == null || definition.prefab == null)
            {
                Debug.LogError("Missing vehicle prefab at definition " + spawn.definitionIndex, this);
                continue;
            }

            Vector3 position = spawn.position;
            if (CampusWalkableSurface.TryFindGround(position, 8f, 20f, 14f,
                    out RaycastHit ground))
                position.y = ground.point.y + 0.16f;

            GameObject instance = Instantiate(definition.prefab, position,
                spawn.rotation, root.transform);
            StripLegacyRuntimeComponents(instance);
            counts[spawn.definitionIndex]++;
            instance.name = "Campus Vehicle " + (i + 1).ToString("00",
                CultureInfo.InvariantCulture) + " - " + definition.displayName;

            Rigidbody body = instance.AddComponent<Rigidbody>();
            body.mass = definition.mass;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.maxAngularVelocity = 8f;
            body.linearDamping = 0.025f;
            body.angularDamping = 0.20f;

            CampusVehicleController controller =
                instance.AddComponent<CampusVehicleController>();
            controller.Configure(definition, position, spawn.rotation);
            controller.Effects = effects;
            vehicles.Add(controller);
        }

        bool exact = vehicles.Count == VehicleCount;
        for (int i = 0; i < counts.Length; i++) exact &= counts[i] == InstancesPerDefinition;
        if (!exact)
        {
            Debug.LogError("Campus vehicle population failed its 19 x 3 invariant.", this);
            return;
        }

        FullCampusWalk player = FindAnyObjectByType<FullCampusWalk>();
        if (player != null)
        {
            playerTransform = player.transform;
            if (player.GetComponent<CampusVehicleInteraction>() == null)
                player.gameObject.AddComponent<CampusVehicleInteraction>();
            playerInteraction = player.GetComponent<CampusVehicleInteraction>();
        }
        Debug.Log("CAMPUS_VEHICLE_NETWORK CREATED vehicles=57 models=19 each=3");
    }

    private static void StripLegacyRuntimeComponents(GameObject instance)
    {
        // The approved display prefabs are assembled from several Asset Store
        // packages. Some nested source prefabs bring their own colliders,
        // rigidbodies and controllers; keeping them alongside the unified
        // campus controller created tens of thousands of active colliders and
        // multiple per-car Update loops. Preserve meshes/materials/transforms,
        // but make this one controller the sole physics authority.
        foreach (MonoBehaviour behaviour in instance.GetComponentsInChildren<MonoBehaviour>(true))
        {
            behaviour.enabled = false;
            Destroy(behaviour);
        }
        foreach (Joint joint in instance.GetComponentsInChildren<Joint>(true))
            Destroy(joint);
        foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
        {
            collider.enabled = false;
            Destroy(collider);
        }
        foreach (Rigidbody legacyBody in instance.GetComponentsInChildren<Rigidbody>(true))
        {
            legacyBody.isKinematic = true;
            legacyBody.detectCollisions = false;
            Destroy(legacyBody);
        }
        foreach (Animator legacyAnimator in instance.GetComponentsInChildren<Animator>(true))
            legacyAnimator.enabled = false;
        foreach (AudioSource source in instance.GetComponentsInChildren<AudioSource>(true))
        {
            source.Stop();
            source.enabled = false;
            Destroy(source);
        }
        foreach (Light light in instance.GetComponentsInChildren<Light>(true))
            light.enabled = false;
        foreach (ParticleSystem particles in instance.GetComponentsInChildren<ParticleSystem>(true))
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    private void Update()
    {
        if (Time.unscaledTime < nextVisibilityUpdate) return;
        nextVisibilityUpdate = Time.unscaledTime + visibilityUpdateInterval;
        if (playerTransform == null)
        {
            FullCampusWalk player = FindAnyObjectByType<FullCampusWalk>();
            if (player == null) return;
            playerTransform = player.transform;
        }

        Vector3 focusPosition = playerTransform.position;
        Vector3 preloadPosition = focusPosition;
        if (playerInteraction == null)
            playerInteraction = playerTransform.GetComponent<CampusVehicleInteraction>();
        if (playerInteraction != null && playerInteraction.IsDriving
            && playerInteraction.CurrentVehicle != null)
        {
            CampusVehicleController driven = playerInteraction.CurrentVehicle;
            focusPosition = driven.transform.position;
            Vector3 planarVelocity = Vector3.ProjectOnPlane(driven.VisibilityVelocity, Vector3.up);
            preloadPosition = focusPosition
                + Vector3.ClampMagnitude(planarVelocity * 1.2f, 70f);
        }
        float distanceLimit = maximumVisibleDistance * maximumVisibleDistance;
        for (int i = 0; i < vehicles.Count; i++)
        {
            CampusVehicleController vehicle = vehicles[i];
            if (vehicle == null) continue;
            if (vehicle.IsWrecked) vehicle.TryRestoreWreck(focusPosition);
            bool visible = vehicle.HasDriver
                || (vehicle.transform.position - focusPosition).sqrMagnitude <= distanceLimit
                || (vehicle.transform.position - preloadPosition).sqrMagnitude <= distanceLimit;
            vehicle.SetPresentationVisible(visible);
        }
    }
}

[RequireComponent(typeof(Rigidbody))]
[DisallowMultipleComponent]
[DefaultExecutionOrder(70)]
public sealed partial class CampusVehicleController : MonoBehaviour
{
    private sealed class WheelRuntime
    {
        public WheelCollider collider;
        public Transform visualPivot;
        public bool steering;
        public bool driven;
        public float steeringFactor;
        public float axleZ;
    }

    private sealed class WheelSeed
    {
        public Transform visual;
        public Vector3 localCenter;
        public float radius;
    }

    private static readonly List<CampusVehicleController> ActiveVehicles =
        new List<CampusVehicleController>(CampusVehicleDirector.VehicleCount);
    private readonly List<WheelRuntime> wheels = new List<WheelRuntime>(8);

    private CampusVehicleDefinition settings;
    private Rigidbody body;
    private BoxCollider bodyCollider;
    private Vector3 spawnPosition;
    private Quaternion spawnRotation;
    private CampusVehicleInteraction driver;
    private Bounds visualBounds;
    private bool simulatedInputEnabled;
    private float simulatedThrottle;
    private float simulatedSteering;
    private bool simulatedBrake;
    private Renderer[] presentationRenderers = Array.Empty<Renderer>();
    private bool[] presentationRendererDefaults = Array.Empty<bool>();
    private bool presentationVisible = true;
    private int drivenWheelCount = 1;
    private float surfaceRootOffset = 0.55f;
    private readonly Collider[] pedestrianImpactHits = new Collider[24];
    private bool visibilityVelocityOverridden;
    private Vector3 visibilityVelocityOverride;

    public static IReadOnlyList<CampusVehicleController> AllVehicles => ActiveVehicles;
    public string DisplayName => settings != null ? settings.displayName : name;
    public bool HasDriver => driver != null;
    public Rigidbody Body => body;
    public BoxCollider BodyCollider => bodyCollider;
    public int WheelCount => wheels.Count;
    public int DrivenWheelCount => wheels.Count(value => value.driven);
    public int SteeringWheelCount => wheels.Count(value => value.steering);
    public int GroundedWheelCount => wheels.Count(value => value.collider.GetGroundHit(out _));
    public float MaximumAppliedMotorTorque => wheels.Count == 0 ? 0f
        : wheels.Max(value => Mathf.Abs(value.collider.motorTorque));
    public float MaximumAppliedSteerAngle => wheels.Count == 0 ? 0f
        : wheels.Max(value => Mathf.Abs(value.collider.steerAngle));
    public float SpeedKmh => body != null ? body.linearVelocity.magnitude * 3.6f : 0f;
    internal float AudioThrottle { get; private set; }
    internal bool AudioBraking { get; private set; }
    public float MaximumSpeedKmh => settings != null ? settings.maxSpeedKmh : 0f;
    public float SurfaceRootOffset => surfaceRootOffset;
    public Vector3 VisibilityVelocity => visibilityVelocityOverridden
        ? visibilityVelocityOverride : body != null ? body.linearVelocity : Vector3.zero;
    public Vector3 DriverAnchor => transform.TransformPoint(new Vector3(0f,
        Mathf.Max(1.1f, visualBounds.size.y * 0.72f), 0.1f));
    public Bounds WorldVisualBounds => RendererBounds(gameObject);

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        ActiveVehicles.Add(this);
    }

    public void Configure(CampusVehicleDefinition definition, Vector3 spawn,
        Quaternion rotation)
    {
        settings = definition;
        Durability = MaximumDurability = Capacity(definition.wheelLayout);
        spawnPosition = spawn;
        spawnRotation = rotation;
        // Unity 6 clamps Rigidbody motion to maxLinearVelocity during the
        // physics step. Leaving its conservative default made the HUD/input
        // report high speed while the car physically covered only ~7 m/s.
        // Give every model enough headroom to reach its authored top speed.
        body.maxLinearVelocity = Mathf.Max(45f,
            settings.maxSpeedKmh / 3.6f * 1.15f);
        BuildWheelPhysics();
        BuildBodyCollider();
        drivenWheelCount = Mathf.Max(1, wheels.Count(value => value.driven));
        if (wheels.Count > 0)
        {
            float minimumWheelBottom = wheels.Min(value =>
                value.collider.transform.localPosition.y - value.collider.radius);
            surfaceRootOffset = Mathf.Clamp(-minimumWheelBottom + 0.035f, 0.08f, 2.5f);
        }
        presentationRenderers = GetComponentsInChildren<Renderer>(true);
        presentationRendererDefaults = presentationRenderers.Select(value => value.enabled).ToArray();
        if (wheels.Count > 0)
        {
            float wheelY = wheels.Average(value => value.collider.transform.localPosition.y);
            body.centerOfMass = new Vector3(0f, wheelY + 0.10f, 0f);
        }
        if (CampusWalkableSurface.TryFindGround(transform.position, 8f, 20f, 14f,
                out RaycastHit supportingGround))
        {
            Vector3 grounded = PositionForSurface(supportingGround.point);
            transform.position = grounded;
            body.position = grounded;
            spawnPosition = grounded;
        }
        body.isKinematic = true;
    }

    public Vector3 PositionForSurface(Vector3 surfacePoint, float extraLift = 0f)
    {
        surfacePoint.y += surfaceRootOffset + Mathf.Max(0f, extraLift);
        return surfacePoint;
    }

    public void SetVisibilityVelocityOverride(Vector3 velocity)
    {
        visibilityVelocityOverridden = true;
        visibilityVelocityOverride = velocity;
    }

    public void ClearVisibilityVelocityOverride()
    {
        visibilityVelocityOverridden = false;
        visibilityVelocityOverride = Vector3.zero;
    }

    public bool TryEnter(CampusVehicleInteraction candidate)
    {
        if (IsWrecked || candidate == null || driver != null || settings == null || wheels.Count == 0)
            return false;
        driver = candidate;
        SetPresentationVisible(true);
        body.isKinematic = false;
        body.WakeUp();
        return true;
    }

    public void Exit(CampusVehicleInteraction candidate)
    {
        if (driver != candidate) return;
        driver = null;
    }

    public void SetPresentationVisible(bool visible)
    {
        if (presentationVisible == visible || presentationRenderers.Length == 0) return;
        presentationVisible = visible;
        for (int i = 0; i < presentationRenderers.Length; i++)
            if (presentationRenderers[i] != null)
                presentationRenderers[i].enabled = visible && presentationRendererDefaults[i];
        // Keep the unified body and wheel colliders alive. There are only five
        // (nine for the BTR) per car, they make parked cars solid at speed, and
        // unlike the stripped legacy colliders they do not burden the broad
        // phase. Visual distance culling is independent of vehicle physics.
    }

    private void Update()
    {
        UpdateSmoke();
        if (HasDriver && !IsWrecked && ReadResetPressed()) ResetUpright();
        else if (transform.position.y < -12f) ResetUpright();
    }

    private void FixedUpdate()
    {
        if (settings == null || wheels.Count == 0 || body.isKinematic) return;

        CheckLanding();
        float throttle = simulatedInputEnabled ? simulatedThrottle
            : HasDriver ? ReadAxis(KeyCode.W, KeyCode.UpArrow,
                KeyCode.S, KeyCode.DownArrow) : 0f;
        float steering = simulatedInputEnabled ? simulatedSteering
            : HasDriver ? ReadAxis(KeyCode.D, KeyCode.RightArrow,
                KeyCode.A, KeyCode.LeftArrow) : 0f;
        bool brake = simulatedInputEnabled ? simulatedBrake : !HasDriver || ReadBrakeHeld();
        if (IsWrecked) throttle = 0f;
        Vector3 localVelocity = transform.InverseTransformDirection(body.linearVelocity);
        float forwardKmh = localVelocity.z * 3.6f;
        float absoluteKmh = body.linearVelocity.magnitude * 3.6f;
        bool opposing = Mathf.Abs(forwardKmh) > 1.5f && Mathf.Abs(throttle) > 0.01f
            && Mathf.Sign(throttle) != Mathf.Sign(forwardKmh);
        bool serviceBrake = brake || opposing;
        AudioThrottle = serviceBrake ? 0f : Mathf.Abs(throttle);
        AudioBraking = serviceBrake;
        float limit = MaximumSpeedKmh * SpeedFactor;
        float speedRatio = Mathf.Clamp01(absoluteKmh / Mathf.Max(1f, limit));
        float steeringAtSpeed = Mathf.Lerp(1f, 0.34f,
            Mathf.Clamp01(absoluteKmh / 110f));
        float motor = serviceBrake ? 0f : throttle * settings.motorTorque * TorqueFactor
            * Mathf.Lerp(1f, 0.10f, speedRatio) / drivenWheelCount;
        if (Mathf.Abs(forwardKmh) >= limit
            && Mathf.Sign(throttle) == Mathf.Sign(forwardKmh)) motor = 0f;

        for (int i = 0; i < wheels.Count; i++)
        {
            WheelRuntime wheel = wheels[i];
            wheel.collider.steerAngle = wheel.steering
                ? steering * settings.maxSteerAngle * steeringAtSpeed * wheel.steeringFactor
                : 0f;
            wheel.collider.motorTorque = wheel.driven ? motor : 0f;
            wheel.collider.brakeTorque = serviceBrake ? settings.brakeTorque : 0f;
        }

        ApplyAntiRoll();
        body.AddForce(-transform.up * body.linearVelocity.magnitude * 17f, ForceMode.Force);
        DetectPedestrianImpact(absoluteKmh);
    }

    private void LateUpdate()
    {
        DrawScuff();
        for (int i = 0; i < wheels.Count; i++)
        {
            WheelRuntime wheel = wheels[i];
            wheel.collider.GetWorldPose(out Vector3 position, out Quaternion rotation);
            wheel.visualPivot.SetPositionAndRotation(position, rotation);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (collision.contactCount == 0) return;
        var target = collision.collider.GetComponentInParent<CampusCombatant>();
        if (target == null)
        {
            var contact = collision.GetContact(0);
            Vector3 relative = collision.relativeVelocity;
            float impact = Mathf.Abs(Vector3.Dot(relative, contact.normal));
            for (int i = 1; i < collision.contactCount; i++)
            {
                var other = collision.GetContact(i);
                float speed = Mathf.Abs(Vector3.Dot(relative, other.normal));
                if (speed <= impact) continue;
                impact = speed;
                contact = other;
            }
            ApplyImpact(impact * 3.6f, contact.point, contact.normal);
            // Parked vehicles are kinematic. Both callbacks share the same damage window.
            if (collision.rigidbody != null && collision.rigidbody.isKinematic
                && collision.rigidbody.TryGetComponent(out CampusVehicleController parked))
                parked.ApplyImpact(impact * 3.6f, contact.point, -contact.normal);
        }
        if (body != null && target != null)
            target.ReceiveVehicleImpact(body.linearVelocity, collision.GetContact(0).point);
    }

    private void DetectPedestrianImpact(float speedKmh)
    {
        if (speedKmh < 12f || bodyCollider == null) return;
        Vector3 center = transform.TransformPoint(bodyCollider.center);
        Vector3 half = Vector3.Scale(bodyCollider.size * 0.51f, transform.lossyScale);
        int hitCount = Physics.OverlapBoxNonAlloc(center, half, pedestrianImpactHits,
            transform.rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hitCount; i++)
        {
            Collider hit = pedestrianImpactHits[i];
            if (hit == null) continue;
            var target = hit.GetComponentInParent<CampusCombatant>();
            if (target == null || target.IsDefeated) continue;
            Vector3 contact = hit.ClosestPoint(center);
            target.ReceiveVehicleImpact(body.linearVelocity, contact);
            if (HasDriver && target.IsDefeated)
                driver.Sounds?.Crash(body.linearVelocity.magnitude, contact);
        }
    }

    public bool TryGetSafeExit(out Vector3 exit)
    {
        visualBounds = RendererBounds(gameObject);
        float lateral = Mathf.Max(1.25f, visualBounds.extents.x + 0.85f);
        Vector3[] offsets =
        {
            transform.right * lateral, -transform.right * lateral,
            -transform.forward * (visualBounds.extents.z + 1.0f),
            transform.forward * (visualBounds.extents.z + 1.0f)
        };
        for (int i = 0; i < offsets.Length; i++)
        {
            Vector3 candidate = transform.position + offsets[i] + Vector3.up * 0.5f;
            if (!CampusPlayableArea.IsAllowed(candidate, -0.25f)) continue;
            if (!CampusWalkableSurface.TryFindGround(candidate, 4f, 10f, 7f,
                    out RaycastHit ground)) continue;
            candidate = ground.point + Vector3.up * 0.04f;
            Vector3 bottom = candidate + Vector3.up * 0.32f;
            Vector3 top = candidate + Vector3.up * 1.48f;
            Collider[] blocked = Physics.OverlapCapsule(bottom, top, 0.31f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            bool clear = true;
            for (int hit = 0; hit < blocked.Length; hit++)
            {
                Collider collider = blocked[hit];
                if (collider == null || collider.transform.IsChildOf(transform)
                    || CampusWalkableSurface.IsWalkable(collider)) continue;
                clear = false;
                break;
            }
            if (!clear) continue;
            exit = candidate;
            return true;
        }
        exit = transform.position - transform.forward
            * (visualBounds.extents.z + 1.3f) + Vector3.up * 0.2f;
        return false;
    }

    public void ResetUpright()
    {
        if (body == null) return;
        Vector3 position = transform.position;
        if (!CampusWalkableSurface.TryFindGround(position, 8f, 24f, 18f,
                out RaycastHit ground)) position = spawnPosition;
        else position = PositionForSurface(ground.point, 0.12f);
        float yaw = transform.eulerAngles.y;
        body.position = position;
        body.rotation = Quaternion.Euler(0f, yaw, 0f);
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        Physics.SyncTransforms();
    }

    // Deterministic input injection used by the in-project vehicle regression
    // suite. Normal gameplay never enables it; keyboard input remains the
    // authority whenever the override is off.
    public void BeginSimulatedInput(float throttle, float steering, bool brake)
    {
        SetPresentationVisible(true);
        simulatedInputEnabled = true;
        simulatedThrottle = Mathf.Clamp(throttle, -1f, 1f);
        simulatedSteering = Mathf.Clamp(steering, -1f, 1f);
        simulatedBrake = brake;
        if (body != null)
        {
            body.isKinematic = false;
            body.WakeUp();
        }
    }

    public void EndSimulatedInput(bool parkVehicle)
    {
        simulatedInputEnabled = false;
        simulatedThrottle = 0f;
        simulatedSteering = 0f;
        simulatedBrake = true;
        for (int i = 0; i < wheels.Count; i++)
        {
            wheels[i].collider.motorTorque = 0f;
            wheels[i].collider.steerAngle = 0f;
            wheels[i].collider.brakeTorque = settings != null ? settings.brakeTorque : 0f;
        }
        if (parkVehicle && body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
        }
    }

    private void BuildWheelPhysics()
    {
        visualBounds = RendererBounds(gameObject);
        List<Transform> roots = FindWheelVisualRoots(settings.wheelLayout, transform);
        var seeds = new List<WheelSeed>(roots.Count);
        for (int i = 0; i < roots.Count; i++)
        {
            Bounds bounds = RendererBounds(roots[i].gameObject);
            if (bounds.size.sqrMagnitude < 0.0001f) continue;
            seeds.Add(new WheelSeed
            {
                visual = roots[i],
                localCenter = transform.InverseTransformPoint(bounds.center),
                radius = Mathf.Clamp(bounds.size.y * 0.49f, 0.18f, 0.95f)
            });
        }
        seeds = seeds.OrderByDescending(seed => seed.localCenter.z)
            .ThenBy(seed => seed.localCenter.x).ToList();
        var axles = new List<float>();
        for (int i = 0; i < seeds.Count; i++)
            if (!axles.Any(value => Mathf.Abs(value - seeds[i].localCenter.z) < 0.35f))
                axles.Add(seeds[i].localCenter.z);
        axles.Sort((a, b) => b.CompareTo(a));
        int steerAxles = Mathf.Clamp(settings.steeringAxles, 1, Mathf.Max(1, axles.Count));
        float rearThreshold = axles.Count > 1 ? (axles[0] + axles[axles.Count - 1]) * 0.5f : 0f;

        for (int i = 0; i < seeds.Count; i++)
        {
            WheelSeed seed = seeds[i];
            int axle = FindClosestAxle(seed.localCenter.z, axles);
            bool steering = axle < steerAxles;
            bool driven = settings.allWheelDrive || seed.localCenter.z <= rearThreshold;
            var pivot = new GameObject("Animated Wheel Pivot " + (i + 1).ToString("00",
                CultureInfo.InvariantCulture));
            pivot.transform.SetParent(transform, false);
            pivot.transform.localPosition = seed.localCenter;
            seed.visual.SetParent(pivot.transform, true);

            var colliderObject = new GameObject("WheelCollider " + (i + 1).ToString("00",
                CultureInfo.InvariantCulture));
            colliderObject.transform.SetParent(transform, false);
            colliderObject.transform.localPosition = seed.localCenter;
            WheelCollider wheel = colliderObject.AddComponent<WheelCollider>();
            wheel.radius = seed.radius;
            wheel.mass = Mathf.Clamp(settings.mass / seeds.Count * 0.075f, 18f, 95f);
            wheel.suspensionDistance = Mathf.Clamp(seed.radius * 0.42f, 0.16f, 0.34f);
            wheel.forceAppPointDistance = seed.radius * 0.08f;
            wheel.wheelDampingRate = 0.7f;
            JointSpring spring = wheel.suspensionSpring;
            spring.spring = settings.mass * Physics.gravity.magnitude / seeds.Count
                / wheel.suspensionDistance * 2.15f;
            spring.damper = 2f * Mathf.Sqrt(spring.spring * wheel.mass) * 0.72f;
            spring.targetPosition = 0.48f;
            wheel.suspensionSpring = spring;
            WheelFrictionCurve forward = wheel.forwardFriction;
            forward.extremumSlip = 0.35f;
            forward.asymptoteSlip = 0.8f;
            forward.asymptoteValue = 0.72f;
            forward.stiffness = 1.65f;
            wheel.forwardFriction = forward;
            WheelFrictionCurve sideways = wheel.sidewaysFriction;
            sideways.extremumSlip = 0.28f;
            sideways.asymptoteSlip = 0.62f;
            sideways.asymptoteValue = 0.78f;
            sideways.stiffness = settings.wheelLayout == CampusVehicleWheelLayout.BtrEightWheel
                ? 1.55f : 1.85f;
            wheel.sidewaysFriction = sideways;
            wheels.Add(new WheelRuntime
            {
                collider = wheel,
                visualPivot = pivot.transform,
                steering = steering,
                driven = driven,
                steeringFactor = steering
                    ? Mathf.Lerp(1f, 0.62f, axle / Mathf.Max(1f, steerAxles - 1f)) : 0f,
                axleZ = axles.Count > 0 ? axles[axle] : 0f
            });
        }

        if (wheels.Count == 0)
            Debug.LogError("No wheel visuals detected for " + DisplayName, this);
    }

    private void BuildBodyCollider()
    {
        visualBounds = RendererBounds(gameObject);
        Vector3 localCenter = transform.InverseTransformPoint(visualBounds.center);
        Vector3 localSize = transform.InverseTransformVector(visualBounds.size);
        localSize = new Vector3(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y),
            Mathf.Abs(localSize.z));
        float averageRadius = wheels.Count == 0 ? 0.4f
            : wheels.Average(value => value.collider.radius);
        float wheelY = wheels.Count == 0 ? localCenter.y - localSize.y * 0.5f + averageRadius
            : wheels.Average(value => value.collider.transform.localPosition.y);
        float bottom = wheelY + averageRadius * 0.18f;
        float top = Mathf.Max(bottom + 0.42f,
            localCenter.y + localSize.y * 0.5f - localSize.y * 0.08f);
        bodyCollider = gameObject.AddComponent<BoxCollider>();
        bodyCollider.center = new Vector3(localCenter.x, (bottom + top) * 0.5f,
            localCenter.z);
        bodyCollider.size = new Vector3(Mathf.Max(0.75f, localSize.x * 0.88f),
            top - bottom, Mathf.Max(1.25f, localSize.z * 0.86f));
    }

    private void ApplyAntiRoll()
    {
        foreach (IGrouping<float, WheelRuntime> axle in wheels.GroupBy(value => value.axleZ))
        {
            WheelRuntime left = axle.OrderBy(value => value.collider.transform.localPosition.x)
                .FirstOrDefault();
            WheelRuntime right = axle.OrderByDescending(value => value.collider.transform.localPosition.x)
                .FirstOrDefault();
            if (left == null || right == null || left == right) continue;
            float leftTravel = 1f, rightTravel = 1f;
            bool leftGrounded = left.collider.GetGroundHit(out WheelHit leftHit);
            bool rightGrounded = right.collider.GetGroundHit(out WheelHit rightHit);
            if (leftGrounded)
                leftTravel = (-left.collider.transform.InverseTransformPoint(leftHit.point).y
                    - left.collider.radius) / left.collider.suspensionDistance;
            if (rightGrounded)
                rightTravel = (-right.collider.transform.InverseTransformPoint(rightHit.point).y
                    - right.collider.radius) / right.collider.suspensionDistance;
            float force = (leftTravel - rightTravel) * settings.mass * 2.4f;
            if (leftGrounded) body.AddForceAtPosition(left.collider.transform.up * -force,
                left.collider.transform.position);
            if (rightGrounded) body.AddForceAtPosition(right.collider.transform.up * force,
                right.collider.transform.position);
        }
    }

    private static List<Transform> FindWheelVisualRoots(CampusVehicleWheelLayout layout,
        Transform root)
    {
        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        switch (layout)
        {
            case CampusVehicleWheelLayout.Tactical:
                return all.Where(value => value.name == "SM_Wheel_1"
                    || value.name == "SM_Wheel_2" || value.name == "SM_Wheel_3"
                    || value.name == "SM_Wheel_4").ToList();
            case CampusVehicleWheelLayout.BtrEightWheel:
                string[] btr = { "Wheel", "Wheel 1", "Wheel 2", "Wheel 3",
                    "Wheel001", "Wheel002", "Wheel003", "Wheel004" };
                return all.Where(value => btr.Contains(value.name)).ToList();
            case CampusVehicleWheelLayout.Pickup:
                string[] pickup = { "FL_Mesh", "FR_Mesh", "BL_Mesh", "BR_Mesh" };
                return all.Where(value => pickup.Contains(value.name)).ToList();
            case CampusVehicleWheelLayout.Bolide:
                string[] bolide = { "wheelFL", "wheelFR", "wheelBL", "wheelBR" };
                return all.Where(value => bolide.Contains(value.name)).ToList();
            case CampusVehicleWheelLayout.SuperMini:
                string[] mini = { "tire_FR", "trire_FL", "tire_RL", "tire_RR" };
                return all.Where(value => mini.Contains(value.name)).ToList();
            case CampusVehicleWheelLayout.RealisticMobileCar26:
                string[] rm = { "RMCar26_WheelFrontLeft", "RMCar26_WheelFrontRight",
                    "RMCar26_WheelRearLeft", "RMCar26_WheelRearRight" };
                return all.Where(value => rm.Contains(value.name)).ToList();
            case CampusVehicleWheelLayout.Prometheus:
                string[] prometheus = { "FrontLeftWheel", "FrontRightWheel",
                    "RearLeftWheel", "RearRightWheel" };
                return all.Where(value => value.parent != null && value.parent.name == "Meshes"
                    && prometheus.Contains(value.name)).ToList();
            default:
                return new List<Transform>();
        }
    }

    public static Bounds RendererBounds(GameObject root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true)
            .Where(value => !(value is ParticleSystemRenderer)
                && !(value is TrailRenderer)).ToArray();
        if (renderers.Length == 0) return new Bounds(root.transform.position, Vector3.zero);
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    private static int FindClosestAxle(float z, List<float> axles)
    {
        if (axles.Count == 0) return 0;
        int index = 0;
        float distance = float.PositiveInfinity;
        for (int i = 0; i < axles.Count; i++)
        {
            float candidate = Mathf.Abs(axles[i] - z);
            if (candidate >= distance) continue;
            distance = candidate;
            index = i;
        }
        return index;
    }

    private static float ReadAxis(KeyCode positive, KeyCode positiveAlternate,
        KeyCode negative, KeyCode negativeAlternate)
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        float p = Input.GetKey(positive) || Input.GetKey(positiveAlternate) ? 1f : 0f;
        float n = Input.GetKey(negative) || Input.GetKey(negativeAlternate) ? 1f : 0f;
        return p - n;
#elif ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return 0f;
        float p = keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f;
        float n = keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f;
        if (positive == KeyCode.D)
        {
            p = keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f;
            n = keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f;
        }
        return p - n;
#else
        return 0f;
#endif
    }

    private static bool ReadBrakeHeld()
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKey(KeyCode.Space);
#elif ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
#else
        return false;
#endif
    }

    private static bool ReadResetPressed()
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.R);
#elif ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
#else
        return false;
#endif
    }

    private void OnDestroy()
    {
        RestoreMeshes();
        ActiveVehicles.Remove(this);
    }
}

[DefaultExecutionOrder(150)]
[DisallowMultipleComponent]
public sealed class CampusVehicleInteraction : MonoBehaviour
{
    [Min(1.5f)] public float interactionDistance = 3.2f;
    [Min(2f)] public float cameraDistance = 6.8f;
    [Min(0.5f)] public float cameraHeight = 2.0f;

    private CampusFirstPerson player;
    private Camera viewCamera;
    private CampusVehicleController current;
    private CampusVehicleController nearest;
    private float nextToggleTime;
    private float orbitYaw;
    private float orbitPitch = 13f;
    private readonly RaycastHit[] cameraHits = new RaycastHit[24];

    public bool IsDriving => current != null;
    internal CampusAudio Sounds => player != null ? player.Sounds : null;
    public CampusVehicleController CurrentVehicle => current;

    private void Awake()
    {
        player = GetComponent<CampusFirstPerson>();
        viewCamera = player != null ? player.viewCamera : GetComponentInChildren<Camera>();
    }

    private void Update()
    {
        if (CampusIntro.Active || player == null) return;
        if (current == null) FindNearestVehicle();
        if (Time.time < nextToggleTime || !ReadInteractPressed()) return;
        if (current == null) TryEnterNearest(); else ExitCurrent();
    }

    private void LateUpdate()
    {
        if (current == null || viewCamera == null) return;
        transform.SetPositionAndRotation(current.DriverAnchor,
            Quaternion.Euler(0f, current.transform.eulerAngles.y, 0f));
        ReadLook(out Vector2 look);
        orbitYaw += look.x * 2f;
        orbitPitch = Mathf.Clamp(orbitPitch - look.y * 1.6f, -8f, 54f);
        Quaternion orbit = Quaternion.Euler(orbitPitch,
            current.transform.eulerAngles.y + orbitYaw, 0f);
        Bounds bounds = current.WorldVisualBounds;
        Vector3 pivot = bounds.center + Vector3.up * Mathf.Max(cameraHeight,
            bounds.extents.y * 0.65f);
        Vector3 desired = pivot - orbit * Vector3.forward
            * Mathf.Max(cameraDistance, bounds.extents.z + 3.0f);
        Vector3 ray = desired - pivot;
        float distance = ray.magnitude;
        if (distance > 0.01f)
        {
            int hitCount = Physics.SphereCastNonAlloc(pivot, 0.22f, ray / distance,
                cameraHits, distance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            float nearestDistance = distance;
            for (int i = 0; i < hitCount; i++)
            {
                if (cameraHits[i].collider == null
                    || cameraHits[i].collider.transform.IsChildOf(current.transform)) continue;
                nearestDistance = Mathf.Min(nearestDistance, cameraHits[i].distance - 0.24f);
            }
            desired = pivot + ray.normalized * Mathf.Max(0.45f, nearestDistance);
        }
        viewCamera.transform.SetPositionAndRotation(desired, orbit);
    }

    private void FindNearestVehicle()
    {
        nearest = null;
        float limit = interactionDistance * interactionDistance;
        IReadOnlyList<CampusVehicleController> vehicles = CampusVehicleController.AllVehicles;
        for (int i = 0; i < vehicles.Count; i++)
        {
            CampusVehicleController candidate = vehicles[i];
            if (candidate == null || candidate.HasDriver || candidate.IsWrecked) continue;
            float distance = (candidate.transform.position - transform.position).sqrMagnitude;
            if (distance >= limit) continue;
            limit = distance;
            nearest = candidate;
        }
    }

    private void TryEnterNearest()
    {
        TryEnterVehicle(nearest);
    }

    private void ExitCurrent()
    {
        ExitCurrentVehicle();
    }

    public bool TryEnterVehicle(CampusVehicleController vehicle)
    {
        if (player == null || current != null || vehicle == null
            || GetComponent<CampusCombatant>()?.IsDefeated == true || !vehicle.TryEnter(this))
            return false;
        current = vehicle;
        nearest = null;
        orbitYaw = 0f;
        orbitPitch = 13f;
        player.BeginVehicleMode();
        Sounds?.ChangeVehicle(current);
        nextToggleTime = Time.time + 0.45f;
        return true;
    }

    public bool ExitCurrentVehicle()
    {
        if (current == null) return false;
        CampusVehicleController vehicle = current;
        float exitKmh = vehicle.SpeedKmh;
        vehicle.TryGetSafeExit(out Vector3 exit);
        current = null;
        vehicle.Exit(this);
        Sounds?.ChangeVehicle(null);
        player.EndVehicleMode(exit, Quaternion.Euler(0f,
            vehicle.transform.eulerAngles.y, 0f));
        GetComponent<CampusCombatant>()?.ReceiveMovingExit(exitKmh);
        nextToggleTime = Time.time + 0.45f;
        return true;
    }

    private void OnGUI()
    {
        if (current == null && nearest == null) return;
        using var hud = CampusHudLayout.Begin();
        if (current != null)
        {
            GUI.Box(hud.VehiclePanel,
                current.DisplayName + "    " + current.SpeedKmh.ToString("0", CultureInfo.InvariantCulture)
                + " km/h");
            DrawCondition(hud.VehiclePanel);
        }
        else
        {
            GUI.Box(hud.VehiclePrompt(330f, 38f),
                "Press E to drive " + nearest.DisplayName);
        }
    }

    private void DrawCondition(Rect panel)
    {
        float value = current.Condition;
        Color old = GUI.color;
        Color tint = value > 0.6f ? new Color(0.25f, 0.9f, 0.55f)
            : value > 0.4f ? Color.yellow : value > 0.2f ? new Color(1f, 0.56f, 0.15f)
            : new Color(1f, 0.25f, 0.21f);
        if (value <= 0.2f) tint.a = 0.8f + 0.2f * Mathf.Cos(Time.time * 6f);
        Rect bar = new Rect(panel.x + 14f, panel.y + 48f, panel.width - 28f, 7f);
        GUI.color = new Color(0f, 0f, 0f, 0.8f);
        GUI.DrawTexture(bar, Texture2D.whiteTexture);
        GUI.color = tint;
        bar.width *= value;
        GUI.DrawTexture(bar, Texture2D.whiteTexture);
        GUI.Label(new Rect(panel.x + 12f, panel.y + 24f, panel.width - 24f, 22f),
            current.IsWrecked ? "ENGINE FAILURE     0%" :
            "VEHICLE CONDITION     " + Mathf.CeilToInt(value * 100f) + "%");
        GUI.color = old;
        GUI.Label(new Rect(panel.x + 12f, panel.y + 60f, panel.width - 20f, 24f),
            current.IsWrecked ? "Space: brake     E: exit" :
            "W/S: drive    A/D: steer    Space: brake    E: exit    R: upright");
    }

    private static bool ReadInteractPressed()
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.E);
#elif ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;
#else
        return false;
#endif
    }

    private static void ReadLook(out Vector2 look)
    {
        look = Vector2.zero;
#if ENABLE_LEGACY_INPUT_MANAGER
        look = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
#elif ENABLE_INPUT_SYSTEM
        if (Mouse.current != null) look = Mouse.current.delta.ReadValue() * 0.05f;
#endif
    }
}
