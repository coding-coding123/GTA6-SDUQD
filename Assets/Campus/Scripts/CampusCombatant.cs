using System.Collections.Generic;
using UnityEngine;

// Deterministic close-range combat shared by the player and every pedestrian.
// Damage is applied exactly once at the authored contact moment of each punch;
// NPCs become hostile, pursue physically, strike back, and later resume patrol.
[DisallowMultipleComponent]
public sealed class CampusCombatant : MonoBehaviour
{
    [SerializeField] private bool playerControlled;
    [SerializeField, Min(1f)] private float maximumHealth = 100f;
    [SerializeField, Min(0.5f)] private float attackRange = 1.55f;
    [SerializeField, Min(1f)] private float disengageDistance = 28f;

    private float health;
    private float nextAttackTime;
    private float pendingHitTime = -1f;
    private float attackingUntil;
    private float hitStunUntil;
    private float recoverAt;
    private float hostileUntil;
    private int punchIndex;
    private bool defeated;
    private bool pendingHit;
    private CampusCombatant hostileTarget;
    private CampusPedestrian pedestrian;
    private CampusPlayerAvatar playerAvatar;
    private CampusFirstPerson playerController;
    private Camera healthBarCamera;

    public bool IsPlayer => playerControlled;
    private bool HighVoice => playerControlled ? playerAvatar != null && playerAvatar.CurrentRoleIndex == 1
        : pedestrian != null && pedestrian.UsesFemaleRig;
    public bool IsDefeated => defeated;
    public bool IsHostile => hostileTarget != null && !defeated;
    public float Health => health;
    public float MaximumHealth => maximumHealth;
    public float RecoveryTimeRemaining => defeated ? Mathf.Max(0f, recoverAt - Time.time) : 0f;
    public float AttackDamage => playerControlled ? 45f : 8f;
    public float AttackCooldown => playerControlled ? 0.52f : 1.05f;
    public float MovementScale => defeated || Time.time < hitStunUntil ? 0f
        : Time.time < attackingUntil ? 0.28f : 1f;
    public bool CanJump => !defeated && Time.time >= hitStunUntil
        && Time.time >= attackingUntil;

    public void ConfigureAsPlayer()
    {
        playerControlled = true;
        maximumHealth = 100f;
        health = maximumHealth;
    }

    public void ConfigureAsNpc()
    {
        playerControlled = false;
        maximumHealth = 100f;
        health = maximumHealth;
    }

    private void Awake()
    {
        pedestrian = GetComponent<CampusPedestrian>();
        playerAvatar = GetComponent<CampusPlayerAvatar>();
        playerController = GetComponent<CampusFirstPerson>();
        if (playerController != null) playerControlled = true;
        health = maximumHealth;
    }

    private void Update()
    {
        if (pendingHit && Time.time >= pendingHitTime)
        {
            pendingHit = false;
            ResolvePunchHit();
        }

        if (defeated)
        {
            if (Time.time >= recoverAt) Recover();
            return;
        }

        if (!playerControlled) UpdateNpcRetaliation();
    }

    public bool RequestAttack()
    {
        if (defeated || Time.time < nextAttackTime || Time.time < hitStunUntil) return false;
        AnimationClip clip = CampusCombatAnimationLibrary.Get((punchIndex++ & 1) == 0
            ? "Punch_Jab" : "Punch_Cross");
        if (clip == null) return false;

        nextAttackTime = Time.time + AttackCooldown;
        attackingUntil = Time.time + Mathf.Min(playerControlled ? 0.44f : 0.58f,
            clip.length * 0.72f);
        pendingHitTime = Time.time + Mathf.Clamp(clip.length * 0.34f, 0.17f, 0.31f);
        pendingHit = true;
        if (playerControlled)
        {
            if (playerAvatar == null) playerAvatar = GetComponent<CampusPlayerAvatar>();
            playerAvatar?.PlayCombatAction(clip);
        }
        else pedestrian?.PlayCombatAction(clip, attackingUntil - Time.time);
        return true;
    }

    public void ReceiveDamage(float amount, CampusCombatant attacker, Vector3 hitDirection)
    {
        if (defeated || amount <= 0f || attacker == this) return;
        health = Mathf.Max(0f, health - amount);
        if (attacker != null)
        {
            var player = playerControlled ? playerController : attacker.playerController;
            if (player != null)
                player.Sounds?.Hit(attacker.transform.position + Vector3.up * 1.5f,
                    transform.position + Vector3.up * 1.3f, attacker.HighVoice, HighVoice);
        }
        bool preservePlayerCounter = playerControlled && pendingHit
            && Time.time < attackingUntil;
        if (!preservePlayerCounter) pendingHit = false;
        if (!playerControlled && attacker != null)
        {
            hostileTarget = attacker;
            hostileUntil = Time.time + 15f;
            pedestrian?.SetCombatTarget(attacker.transform);
        }

        float impulseStrength = playerControlled ? 0.65f : 1.75f;
        Vector3 impulse = Vector3.ProjectOnPlane(hitDirection, Vector3.up).normalized
            * impulseStrength;
        if (playerControlled)
        {
            if (playerController == null) playerController = GetComponent<CampusFirstPerson>();
            playerController?.ApplyImpulse(impulse);
        }
        else pedestrian?.ApplyImpulse(impulse);

        if (health <= 0f)
        {
            Defeat();
            return;
        }

        // A player already committing to a punch completes that punch. This
        // removes the frustrating infinite-stagger loop where every NPC hit
        // cancelled the only possible counterattack.
        if (preservePlayerCounter) return;

        float stun = playerControlled ? 0.16f : 0.46f;
        hitStunUntil = Time.time + stun;
        AnimationClip hit = CampusCombatAnimationLibrary.Get("Hit_Chest");
        if (playerControlled)
        {
            if (playerAvatar == null) playerAvatar = GetComponent<CampusPlayerAvatar>();
            playerAvatar?.PlayCombatAction(hit);
        }
        else pedestrian?.PlayCombatAction(hit, stun);
    }

    private float nextRoadHitTime;
    private float crashWindowEnd;
    private float crashDamage;

    // Quadratic above the safe speed. At lethalKmh a full health bar is lost.
    private float VehicleDamage(float kmh, float safeKmh, float lethalKmh)
    {
        float severity = Mathf.InverseLerp(safeKmh, lethalKmh, kmh);
        return Mathf.Ceil(maximumHealth * severity * severity);
    }

    internal void ReceiveCrash(float impactKmh)
    {
        if (!playerControlled || defeated) return;
        // Multiple colliders can report one crash. Charge only its strongest hit.
        float damage = VehicleDamage(impactKmh, 15f, 120f);
        if (damage <= 0f) return;
        if (Time.time >= crashWindowEnd)
        {
            crashWindowEnd = Time.time + 0.45f;
            crashDamage = 0f;
        }
        if (damage <= crashDamage) return;
        // The avatar is hidden while driving. Avoid queuing a punch reaction.
        health = Mathf.Max(0f, health - (damage - crashDamage));
        crashDamage = damage;
        if (health <= 0f) Defeat();
    }

    internal void ReceiveMovingExit(float kmh)
    {
        if (!playerControlled || defeated) return;
        float damage = VehicleDamage(kmh, 10f, 100f);
        if (damage <= 0f) return;
        nextRoadHitTime = Time.time + 0.5f;
        ReceiveDamage(damage, null, Vector3.zero);
    }

    public void ReceiveVehicleImpact(Vector3 vehicleVelocity, Vector3 contactPoint)
    {
        if (defeated || vehicleVelocity.magnitude < 3.35f) return;
        if (playerControlled)
        {
            if (Time.time < nextRoadHitTime || (playerController != null && playerController.IsInVehicle)) return;
            nextRoadHitTime = Time.time + 0.5f;
            ReceiveDamage(VehicleDamage(vehicleVelocity.magnitude * 3.6f, 12f, 90f), null, vehicleVelocity);
            return;
        }
        if (pedestrian == null) pedestrian = GetComponent<CampusPedestrian>();

        health = 0f;
        pendingHit = false;
        hostileTarget = null;
        bool ragdollStarted = pedestrian != null
            && pedestrian.BeginVehicleRagdoll(vehicleVelocity, contactPoint);
        Defeat(ragdollStarted);
    }

    private void ResolvePunchHit()
    {
        if (defeated) return;
        CampusCombatant target = playerControlled ? FindPlayerPunchTarget() : hostileTarget;
        if (target == null || target.defeated) return;
        Vector3 planar = Vector3.ProjectOnPlane(target.transform.position - transform.position,
            Vector3.up);
        float allowedRange = attackRange + 0.18f;
        if (planar.sqrMagnitude > allowedRange * allowedRange) return;
        Vector3 direction = planar.sqrMagnitude > 0.001f ? planar.normalized : transform.forward;
        if (Vector3.Dot(transform.forward, direction) < 0.12f) return;
        target.ReceiveDamage(AttackDamage, this, direction);
    }

    private CampusCombatant FindPlayerPunchTarget()
    {
        Vector3 center = transform.position + Vector3.up * 0.9f + transform.forward * 0.72f;
        Collider[] overlaps = Physics.OverlapSphere(center, 1.02f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        CampusCombatant nearest = null;
        float nearestDistance = float.PositiveInfinity;
        var visited = new HashSet<CampusCombatant>();
        for (int i = 0; i < overlaps.Length; i++)
        {
            CampusCombatant candidate = overlaps[i].GetComponentInParent<CampusCombatant>();
            if (candidate == null || candidate == this || candidate.playerControlled
                || candidate.defeated || !visited.Add(candidate)) continue;
            Vector3 planar = Vector3.ProjectOnPlane(candidate.transform.position - transform.position,
                Vector3.up);
            if (planar.sqrMagnitude > attackRange * attackRange) continue;
            if (Vector3.Dot(transform.forward, planar.normalized) < 0.12f) continue;
            if (planar.sqrMagnitude >= nearestDistance) continue;
            nearestDistance = planar.sqrMagnitude;
            nearest = candidate;
        }
        return nearest;
    }

    private void UpdateNpcRetaliation()
    {
        if (hostileTarget == null) return;
        if (hostileTarget.defeated)
        {
            StopHostility();
            return;
        }
        Vector3 planar = Vector3.ProjectOnPlane(hostileTarget.transform.position - transform.position,
            Vector3.up);
        float distance = planar.magnitude;
        if (distance > disengageDistance || (Time.time >= hostileUntil && distance > 5f))
        {
            StopHostility();
            return;
        }
        hostileUntil = Mathf.Max(hostileUntil, Time.time + 2f);
        pedestrian?.SetCombatTarget(hostileTarget.transform);
        if (distance <= attackRange && Time.time >= nextAttackTime)
        {
            if (planar.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.LookRotation(planar.normalized, Vector3.up);
            RequestAttack();
        }
    }

    private void StopHostility()
    {
        hostileTarget = null;
        pedestrian?.ClearCombatTarget();
    }

    private void Defeat(bool vehicleRagdoll = false)
    {
        defeated = true;
        if (playerControlled && playerController != null && playerController.IsInVehicle)
            GetComponent<CampusVehicleInteraction>()?.ExitCurrentVehicle();
        pendingHit = false;
        attackingUntil = float.PositiveInfinity;
        hitStunUntil = float.PositiveInfinity;
        AnimationClip death = CampusCombatAnimationLibrary.Get("Death01");
        // Death01 is roughly 2.4 seconds.  Never recover before the entire
        // fall is visible, and leave a short final-pose hold so this reads as a
        // defeat followed by a respawn rather than an in-place animation reset.
        float animationDuration = death != null ? death.length : 2.4f;
        float minimumDefeatedDuration = playerControlled ? 3.5f : 6f;
        float finalPoseHold = playerControlled ? 0.8f : 2.5f;
        recoverAt = Time.time + Mathf.Max(minimumDefeatedDuration,
            animationDuration + finalPoseHold);
        if (playerControlled)
        {
            if (playerAvatar == null) playerAvatar = GetComponent<CampusPlayerAvatar>();
            playerAvatar?.PlayCombatAction(death, true);
        }
        else
        {
            pedestrian?.SetDefeated(true);
            if (!vehicleRagdoll) pedestrian?.PlayCombatAction(death, 99f, true);
        }
    }

    private void Recover()
    {
        // Keep both combat and locomotion in their defeated state until after
        // the teleport.  This prevents a single-frame standing pose or patrol
        // step at the death location.
        StopHostility();
        if (playerControlled)
        {
            playerAvatar?.CancelCombatAction();
            if (playerController == null) playerController = GetComponent<CampusFirstPerson>();
            playerController?.Respawn();
        }
        else
        {
            pedestrian?.CancelCombatAction();
            if (pedestrian == null || !pedestrian.RespawnAtBirthPoint())
                Debug.LogError("NPC could not return to its recorded birth point: " + name, this);
            pedestrian?.SetDefeated(false);
        }
        health = maximumHealth;
        defeated = false;
        attackingUntil = 0f;
        hitStunUntil = 0f;
        pendingHitTime = -1f;
        pendingHit = false;
        nextAttackTime = Time.time + 0.4f;
    }

    private void OnGUI()
    {
        if (playerControlled)
        {
            using var hud = CampusHudLayout.Begin();
            DrawHealthBar(hud.HealthBar, health / maximumHealth, new Color(0.14f, 0.82f, 0.24f),
                $"PLAYER  {Mathf.CeilToInt(health)} / {Mathf.CeilToInt(maximumHealth)}");
            GUI.Label(hud.AttackHint,
                "Attack: Left Mouse / F    Player damage: 45");
            return;
        }

        if (pedestrian == null || !pedestrian.VisualIsVisible) return;
        if (healthBarCamera == null) healthBarCamera = Camera.main;
        if (healthBarCamera == null) return;
        Vector3 screen = healthBarCamera.WorldToScreenPoint(transform.position + Vector3.up * 2.05f);
        if (screen.z <= 0f || screen.x < -80f || screen.x > Screen.width + 80f
            || screen.y < -40f || screen.y > Screen.height + 40f) return;
        float distance = Vector3.Distance(healthBarCamera.transform.position, transform.position);
        if (distance > 70f) return;
        float width = Mathf.Lerp(72f, 48f, Mathf.InverseLerp(8f, 70f, distance));
        var npcRect = new Rect(screen.x - width * 0.5f, Screen.height - screen.y,
            width, 8f);
        DrawHealthBar(npcRect, health / maximumHealth,
            IsHostile ? new Color(0.95f, 0.12f, 0.08f) : new Color(0.25f, 0.82f, 0.28f),
            string.Empty);
    }

    private static void DrawHealthBar(Rect rect, float fraction, Color fill, string label)
    {
        Color old = GUI.color;
        GUI.color = new Color(0.04f, 0.04f, 0.04f, 0.92f);
        GUI.DrawTexture(new Rect(rect.x - 2f, rect.y - 2f, rect.width + 4f,
            rect.height + 4f), Texture2D.whiteTexture);
        GUI.color = new Color(0.22f, 0.03f, 0.03f, 0.95f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = fill;
        GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(fraction),
            rect.height), Texture2D.whiteTexture);
        GUI.color = Color.white;
        if (!string.IsNullOrEmpty(label)) GUI.Label(rect, label);
        GUI.color = old;
    }
}
