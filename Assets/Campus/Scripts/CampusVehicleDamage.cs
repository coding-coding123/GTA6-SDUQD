using System.Collections.Generic;
using UnityEngine;

public sealed partial class CampusVehicleController
{
    public float MaximumDurability { get; private set; }
    public float Durability { get; private set; }
    public float Condition => MaximumDurability > 0f ? Durability / MaximumDurability : 1f;
    public bool IsWrecked => Condition <= 0f;
    internal CampusVehicleEffects Effects { get; set; }
    private float damageWindowEnd, windowLoss, wreckTime, nextSmoke, nextScrape;
    private float downwardSpeed, nextRestoreCheck;
    private List<Dent> dents;
    private Dent markedPanel;
    private Matrix4x4 vehicleToMark;
    private MaterialPropertyBlock markProperties;

    private static float Capacity(CampusVehicleWheelLayout layout)
    {
        switch (layout)
        {
            case CampusVehicleWheelLayout.SuperMini:
            case CampusVehicleWheelLayout.Bolide: return 100f;
            case CampusVehicleWheelLayout.RealisticMobileCar26: return 150f;
            case CampusVehicleWheelLayout.Pickup: return 180f;
            case CampusVehicleWheelLayout.Tactical:
            case CampusVehicleWheelLayout.BtrEightWheel: return 300f;
            default: return 120f;
        }
    }

    private float SpeedFactor => Performance(0.35f, 0.60f, 0.80f);
    private float TorqueFactor => Performance(0.25f, 0.50f, 0.75f);

    private float Performance(float critical, float poor, float fair)
    {
        float c = Condition;
        if (c <= 0f) return 0f;
        if (c <= 0.2f) return critical;
        if (c <= 0.4f) return Mathf.Lerp(critical, poor, (c - 0.2f) * 5f);
        if (c <= 0.6f) return Mathf.Lerp(poor, fair, (c - 0.4f) * 5f);
        if (c < 0.8f) return Mathf.Lerp(fair, 1f, (c - 0.6f) * 5f);
        return 1f;
    }

    // Piecewise interpolation keeps the authored impact values exact.
    private static readonly float[] LossBySpeed = { 0, 2, 10, 25, 50, 85, 120 };
    internal static float ImpactLoss(float kmh)
    {
        if (kmh <= 10f) return 0f;
        if (kmh < 20f) return (kmh - 10f) * 0.2f;
        if (kmh >= 120f) return 120f + (kmh - 120f) * 2f;
        int i = (int)(kmh / 20f);
        return Mathf.Lerp(LossBySpeed[i], LossBySpeed[i + 1], kmh / 20f - i);
    }

    private void ApplyImpact(float kmh, Vector3 point, Vector3 normal)
    {
        if (settings == null || kmh <= 6f) return;
        if (HasDriver)
        {
            driver.Sounds?.Crash(kmh / 3.6f, point);
            driver.GetComponent<CampusCombatant>()?.ReceiveCrash(kmh);
        }
        DamageBody(kmh, point, normal);
    }

    private void DamageBody(float kmh, Vector3 point, Vector3 normal)
    {
        if (IsWrecked) return;
        float loss = ImpactLoss(kmh);
        if (loss <= 0f) return;
        if (Time.time >= damageWindowEnd)
        {
            damageWindowEnd = Time.time + 0.45f;
            windowLoss = 0f;
        }
        if (loss <= windowLoss) return;
        float delta = loss - windowLoss;
        windowLoss = loss;
        Durability = Mathf.Max(0f, Durability - delta);
        if (IsWrecked)
        {
            wreckTime = Time.time;
            nextRestoreCheck = wreckTime + 60f;
            foreach (var wheel in wheels) wheel.collider.motorTorque = 0f;
            if (HasDriver) driver.Sounds?.EngineStop();
        }
        if (presentationVisible && Effects != null) Effects.Impact(point, normal, kmh);
        if (delta >= 0.5f) Deform(point, normal, delta);
    }

    private void OnCollisionStay(Collision collision)
    {
        if (!HasDriver || IsWrecked || Time.time < nextScrape || collision.contactCount == 0) return;
        ContactPoint hit = collision.GetContact(0);
        if (Mathf.Abs(hit.normal.y) > 0.6f ||
            collision.collider.GetComponentInParent<CampusCombatant>() != null) return;
        float slide = Vector3.ProjectOnPlane(collision.relativeVelocity, hit.normal).magnitude;
        if (slide < 4f) return;
        nextScrape = Time.time + 0.55f;
        driver.Sounds?.Scrape(hit.point);
        DamageBody(Mathf.Clamp(10f + slide * 0.3f, 11f, 18f), hit.point, hit.normal);
    }

    // Wheel suspension can absorb a landing without a chassis collision callback.
    private void CheckLanding()
    {
        float falling = -body.linearVelocity.y;
        if (downwardSpeed > 4f || falling > 4f)
        {
            if (GroundedWheelCount == 0)
            {
                downwardSpeed = Mathf.Max(downwardSpeed, falling);
                return;
            }
            if (downwardSpeed > 4f && falling < downwardSpeed)
                ApplyImpact(downwardSpeed * 3.6f, bodyCollider.bounds.center -
                    Vector3.up * bodyCollider.bounds.extents.y, Vector3.up);
            else if (downwardSpeed > 4f) return;
        }
        downwardSpeed = 0f;
    }

    private void UpdateSmoke()
    {
        if (!presentationVisible || Condition > 0.6f || Effects == null || Time.time < nextSmoke) return;
        float fade = IsWrecked ? Mathf.Clamp01(1f - (Time.time - wreckTime) / 35f) : 1f;
        if (fade <= 0f) return;
        nextSmoke = Time.time + Mathf.Lerp(0.055f, 0.18f, Condition / 0.6f);
        Vector3 hood = bodyCollider.center + Vector3.Scale(bodyCollider.size, new Vector3(0, 0.2f, 0.37f));
        Effects.Smoke(transform.TransformPoint(hood), Condition, fade);
    }

    private sealed class Dent
    {
        internal MeshFilter filter;
        internal Mesh original, copy;
        internal Vector3[] rest, vertices;
    }

    private void Deform(Vector3 point, Vector3 inward, float delta)
    {
        float radius = Mathf.Lerp(0.55f, 1.65f, Mathf.Clamp01(delta / 75f));
        float depth = Mathf.Min(0.38f, 0.035f * Mathf.Sqrt(delta));
        float largestPanel = 0f;
        foreach (var filter in GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh source = filter.sharedMesh;
            if (source == null || !source.isReadable || !filter.TryGetComponent(out MeshRenderer renderer)
                || renderer.bounds.SqrDistance(point) > radius * radius) continue;
            bool wheelMesh = false;
            foreach (var wheel in wheels)
                if (filter.transform.IsChildOf(wheel.visualPivot)) { wheelMesh = true; break; }
            if (wheelMesh) continue;
            Dent dent = dents?.Find(item => item.filter == filter);
            Vector3[] vertices = dent == null ? source.vertices : dent.vertices;
            Matrix4x4 toWorld = filter.transform.localToWorldMatrix;
            Matrix4x4 toLocal = filter.transform.worldToLocalMatrix;
            bool changed = false;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 world = toWorld.MultiplyPoint3x4(vertices[i]);
                float t = 1f - (world - point).sqrMagnitude / (radius * radius);
                if (t <= 0f) continue;
                if (dent == null)
                {
                    dent = new Dent { filter = filter, original = source, copy = Instantiate(source),
                        rest = source.vertices, vertices = vertices };
                    filter.sharedMesh = dent.copy;
                    (dents ??= new List<Dent>()).Add(dent);
                }
                Vector3 rest = toWorld.MultiplyPoint3x4(dent.rest[i]);
                Vector3 offset = Vector3.ClampMagnitude(world - rest + inward * (depth * t * t), 0.45f);
                vertices[i] = toLocal.MultiplyPoint3x4(rest + offset);
                changed = true;
            }
            if (!changed) continue;
            dent.copy.vertices = vertices;
            dent.copy.RecalculateNormals();
            dent.copy.RecalculateBounds();
            float panelSize = renderer.bounds.size.sqrMagnitude;
            if (panelSize <= largestPanel || Mathf.Abs(inward.y) > 0.85f) continue;
            largestPanel = panelSize;
            markedPanel = dent;
            vehicleToMark = Matrix4x4.TRS(point, Quaternion.LookRotation(inward, Vector3.up),
                Vector3.one).inverse * transform.localToWorldMatrix;
        }
    }

    // Project the latest scrape onto just the largest affected panel.
    private void DrawScuff()
    {
        if (markedPanel == null || !presentationVisible || Effects == null || Effects.ScuffMaterial == null)
            return;
        Camera camera = Camera.main;
        if (camera == null || (camera.transform.position - transform.position).sqrMagnitude > 35f * 35f)
            return;
        markProperties ??= new MaterialPropertyBlock();
        markProperties.SetMatrix("_WorldToMark", vehicleToMark * transform.worldToLocalMatrix);
        var parameters = new RenderParams(Effects.ScuffMaterial)
        {
            camera = camera, matProps = markProperties,
            shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off,
            receiveShadows = false
        };
        for (int i = 0; i < markedPanel.copy.subMeshCount; i++)
            Graphics.RenderMesh(parameters, markedPanel.copy, i, markedPanel.filter.transform.localToWorldMatrix);
    }

    private void RestoreMeshes()
    {
        if (dents == null) return;
        foreach (Dent d in dents)
        {
            if (d.filter != null) d.filter.sharedMesh = d.original;
            if (d.copy != null) Destroy(d.copy);
        }
        dents = null;
        markedPanel = null;
    }

    internal void TryRestoreWreck(Vector3 focus)
    {
        if (!IsWrecked || HasDriver || Time.time < nextRestoreCheck) return;
        nextRestoreCheck = Time.time + 2f;
        if ((focus - transform.position).sqrMagnitude < 80f * 80f ||
            (focus - spawnPosition).sqrMagnitude < 80f * 80f) return;
        Vector3 scale = transform.lossyScale;
        Vector3 center = spawnPosition + spawnRotation * Vector3.Scale(scale, bodyCollider.center);
        Vector3 half = Vector3.Scale(scale, bodyCollider.size) * 0.5f;
        Camera camera = Camera.main;
        if (camera != null)
        {
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            if (GeometryUtility.TestPlanesAABB(planes, bodyCollider.bounds) ||
                GeometryUtility.TestPlanesAABB(planes, new Bounds(center, Vector3.one * (2f * half.magnitude))))
                return;
        }
        foreach (var hit in Physics.OverlapBox(center, half, spawnRotation, ~0, QueryTriggerInteraction.Ignore))
            if (hit.attachedRigidbody != body && hit.GetComponentInParent<CampusVehicleController>() != null)
                return;
        if (!body.isKinematic) EndSimulatedInput(true);
        body.position = spawnPosition;
        body.rotation = spawnRotation;
        RestoreMeshes();
        Durability = MaximumDurability;
        downwardSpeed = windowLoss = damageWindowEnd = 0f;
    }
}
