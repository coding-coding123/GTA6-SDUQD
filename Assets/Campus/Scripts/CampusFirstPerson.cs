using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[RequireComponent(typeof(CharacterController))]
public class CampusFirstPerson : MonoBehaviour
{
    public Camera viewCamera;
    public float walkSpeed = 1.85f;
    public float runSpeed = 5.2f;
    public float mouseSensitivity = 2f;
    public float gravity = -20f;
    public float jumpHeight = 0.65f;

    [Header("GTA-style camera")]
    public bool allowThirdPerson = true;
    public bool startInThirdPerson = true;
    [Min(1.5f)] public float thirdPersonDistance = 4.6f;
    [Min(0.5f)] public float thirdPersonPivotHeight = 1.55f;
    [Min(0.05f)] public float cameraCollisionRadius = 0.22f;

    [Header("Fall recovery")]
    public Vector2 campusBoundsX = new Vector2(-850f, 850f);
    public Vector2 campusBoundsZ = new Vector2(-2050f, 1400f);
    public float fallRecoveryHeight = -15f;

    protected CharacterController body;
    private Vector3 spawn;
    private Quaternion spawnRotation;
    private Vector3 lastSafePosition;
    private Quaternion lastSafeRotation;
    private Vector3 firstPersonCameraPosition;
    private Quaternion firstPersonCameraRotation;
    private float pitch;
    private float cameraYaw;
    private float verticalSpeed;
    private float ungroundedTime;
    private float lastSafeSample;
    private bool thirdPerson;
    private CampusPlayerAvatar playerAvatar;
    private CampusPlayableArea playableArea;
    private CampusCombatant combatant;
    private Vector3 externalVelocity;
    private bool vehicleMode;

    public bool IsThirdPerson => thirdPerson;
    public float PlanarSpeed { get; private set; }
    public Vector3 RespawnPosition => spawn;
    public Quaternion RespawnRotation => spawnRotation;
    public bool IsInVehicle => vehicleMode;
    internal CampusAudio Sounds { get; private set; }

    protected virtual void Awake()
    {
        body = GetComponent<CharacterController>();
        if (viewCamera == null) viewCamera = GetComponentInChildren<Camera>();
        if (viewCamera == null)
        {
            Debug.LogError("Campus player requires a child camera.", this);
            enabled = false;
            return;
        }
        spawn = transform.position;
        spawnRotation = transform.rotation;
        lastSafePosition = spawn;
        lastSafeRotation = spawnRotation;
        cameraYaw = transform.eulerAngles.y;
        firstPersonCameraPosition = viewCamera.transform.localPosition;
        firstPersonCameraRotation = viewCamera.transform.localRotation;
        playerAvatar = GetComponent<CampusPlayerAvatar>();
        combatant = GetComponent<CampusCombatant>();
        Sounds = GetComponent<CampusAudio>();
        if (Sounds == null) Sounds = gameObject.AddComponent<CampusAudio>();
        playableArea = FindAnyObjectByType<CampusPlayableArea>();
        SetThirdPerson(allowThirdPerson && startInThirdPerson, true);
    }

    protected void Start() => LockMouse(!CampusIntro.Active);

    protected void Update()
    {
        if (CampusIntro.Active) return;
        if (vehicleMode)
        {
            PlanarSpeed = 0f;
            verticalSpeed = 0f;
            externalVelocity = Vector3.zero;
            if (playerAvatar != null) playerAvatar.SetMotion(0f, true, 0f);
            return;
        }

        ReadInput(out var movement, out var mouse, out var running, out var jumping,
            out var reset, out var switchView, out var escape, out var click, out var attack);
        if (escape) LockMouse(false);
        // R is a voluntary return-to-spawn shortcut while alive.  A defeated
        // character must finish the visible fall/ground pose before the combat
        // system performs the real respawn; otherwise R could make the body
        // disappear in the middle of the death animation.
        if (reset && (combatant == null || !combatant.IsDefeated)) Respawn();
        if (switchView && allowThirdPerson) SetThirdPerson(!thirdPerson, false);
        if (Cursor.lockState == CursorLockMode.Locked)
        {
            cameraYaw += mouse.x * mouseSensitivity;
            pitch = Mathf.Clamp(pitch - mouse.y * mouseSensitivity, -85f, 85f);
            if (!thirdPerson)
                transform.rotation = Quaternion.Euler(0f, cameraYaw, 0f);
        }
        else
        {
            movement = Vector2.zero;
            jumping = false;
            attack = false;
            if (click) LockMouse(true);
        }

        if (attack)
        {
            if (combatant == null) combatant = GetComponent<CampusCombatant>();
            if (thirdPerson) transform.rotation = Quaternion.Euler(0f, cameraYaw, 0f);
            combatant?.RequestAttack();
        }

        Move(movement, running, jumping, Time.deltaTime);
        UpdateSafePosition();
        ungroundedTime = body != null && body.isGrounded ? 0f : ungroundedTime + Time.deltaTime;
        bool fellThroughSurface = ungroundedTime > 1.15f
            && transform.position.y < lastSafePosition.y - 2.4f && verticalSpeed < -3f;
        if (transform.position.y < fallRecoveryHeight || !InsideCampusBounds(transform.position)
            || fellThroughSurface)
            RecoverToSafePosition();
    }

    protected virtual void LateUpdate()
    {
        if (viewCamera == null || vehicleMode) return;
        if (!thirdPerson)
        {
            viewCamera.transform.localPosition = firstPersonCameraPosition;
            viewCamera.transform.localRotation = firstPersonCameraRotation * Quaternion.Euler(pitch, 0f, 0f);
            return;
        }

        var pivot = transform.position + Vector3.up * thirdPersonPivotHeight;
        var orbit = Quaternion.Euler(pitch, cameraYaw, 0f);
        var desired = pivot - orbit * Vector3.forward * thirdPersonDistance;
        var ray = desired - pivot;
        float distance = ray.magnitude;
        if (distance > 0.01f && Physics.SphereCast(pivot, cameraCollisionRadius, ray / distance,
            out var hit, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            desired = pivot + ray.normalized * Mathf.Max(0.25f, hit.distance - cameraCollisionRadius);
        viewCamera.transform.SetPositionAndRotation(desired, orbit);
    }

    // CharacterController.Move does not apply gravity itself.
    public void Move(Vector2 input, bool running, bool jump, float deltaTime)
    {
        if (body == null) body = GetComponent<CharacterController>();
        if (combatant == null) combatant = GetComponent<CampusCombatant>();
        float movementScale = combatant != null ? combatant.MovementScale : 1f;
        jump &= combatant == null || combatant.CanJump;
        bool wasGrounded = body.isGrounded;
        bool launchedThisFrame = wasGrounded && jump;
        if (body.isGrounded && verticalSpeed < 0f) verticalSpeed = -2f;
        if (launchedThisFrame) verticalSpeed = Mathf.Sqrt(-2f * gravity * jumpHeight);
        verticalSpeed += gravity * deltaTime;
        input = Vector2.ClampMagnitude(input, 1f);
        Vector3 horizontal;
        if (thirdPerson)
        {
            var cameraForward = Quaternion.Euler(0f, cameraYaw, 0f) * Vector3.forward;
            var cameraRight = Quaternion.Euler(0f, cameraYaw, 0f) * Vector3.right;
            horizontal = cameraRight * input.x + cameraForward * input.y;
            if (horizontal.sqrMagnitude > 0.001f)
            {
                var desiredRotation = Quaternion.LookRotation(horizontal.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation,
                    1f - Mathf.Exp(-12f * deltaTime));
            }
        }
        else horizontal = transform.right * input.x + transform.forward * input.y;

        float targetSpeed = (running ? runSpeed : walkSpeed) * movementScale;
        PlanarSpeed = horizontal.magnitude * targetSpeed;
        Vector3 motion = horizontal * targetSpeed + Vector3.up * verticalSpeed + externalVelocity;
        Vector3 previousPosition = transform.position;
        CollisionFlags flags = body.Move(motion * deltaTime);
        bool hitGround = (flags & CollisionFlags.Below) != 0;
        if (!launchedThisFrame && wasGrounded && !hitGround && verticalSpeed <= 0f)
        {
            // Follow shallow lawn/kerb height changes without a visible hover
            // frame. CharacterController.Move still rejects walls and steep
            // drops, so this cannot glue the player to a cliff.
            flags |= body.Move(Vector3.down * 0.10f);
            hitGround = (flags & CollisionFlags.Below) != 0;
        }
        // CharacterController.isGrounded may remain true for the launch frame;
        // use upward velocity as the authoritative airborne signal immediately.
        bool animationGrounded = hitGround && !launchedThisFrame && verticalSpeed <= 0f;
        Sounds?.Move(transform.position - previousPosition, PlanarSpeed, animationGrounded,
            verticalSpeed, deltaTime);
        if (hitGround && verticalSpeed < 0f) verticalSpeed = -2f;
        externalVelocity = Vector3.MoveTowards(externalVelocity, Vector3.zero,
            7.5f * deltaTime);
        if (playerAvatar != null) playerAvatar.SetMotion(PlanarSpeed, animationGrounded, verticalSpeed);
    }

    public void Respawn()
    {
        Sounds?.ResetStride();
        if (body == null) body = GetComponent<CharacterController>();
        vehicleMode = false;
        body.enabled = false;
        transform.SetPositionAndRotation(spawn, spawnRotation);
        body.enabled = true;
        lastSafePosition = spawn;
        lastSafeRotation = spawnRotation;
        cameraYaw = spawnRotation.eulerAngles.y;
        pitch = 0f;
        verticalSpeed = 0f;
        ungroundedTime = 0f;
        PlanarSpeed = 0f;
        externalVelocity = Vector3.zero;
        if (playerAvatar == null) playerAvatar = GetComponent<CampusPlayerAvatar>();
        playerAvatar?.SetThirdPersonVisible(thirdPerson);
        playerAvatar?.SetMotion(0f, true, 0f);
        Physics.SyncTransforms();
    }

    // Vehicle mode deliberately keeps this component enabled so the shared
    // interaction component can continue reading E.  Only the pedestrian
    // controller, avatar and walking camera are suspended.
    public void BeginVehicleMode()
    {
        if (vehicleMode) return;
        Sounds?.ResetStride();
        if (body == null) body = GetComponent<CharacterController>();
        vehicleMode = true;
        PlanarSpeed = 0f;
        verticalSpeed = 0f;
        externalVelocity = Vector3.zero;
        ungroundedTime = 0f;
        if (body != null) body.enabled = false;
        if (playerAvatar == null) playerAvatar = GetComponent<CampusPlayerAvatar>();
        playerAvatar?.SetMotion(0f, true, 0f);
        playerAvatar?.SetThirdPersonVisible(false);
        LockMouse(true);
    }

    public void EndVehicleMode(Vector3 exitPosition, Quaternion exitRotation)
    {
        if (body == null) body = GetComponent<CharacterController>();
        if (body != null) body.enabled = false;
        transform.SetPositionAndRotation(exitPosition, exitRotation);
        cameraYaw = exitRotation.eulerAngles.y;
        pitch = 0f;
        PlanarSpeed = 0f;
        verticalSpeed = -2f;
        externalVelocity = Vector3.zero;
        ungroundedTime = 0f;
        lastSafePosition = exitPosition;
        lastSafeRotation = exitRotation;
        Physics.SyncTransforms();
        if (body != null) body.enabled = true;
        vehicleMode = false;
        if (playerAvatar == null) playerAvatar = GetComponent<CampusPlayerAvatar>();
        playerAvatar?.SetThirdPersonVisible(thirdPerson);
        playerAvatar?.SetMotion(0f, true, 0f);
        LockMouse(true);
    }

    public void ApplyImpulse(Vector3 velocity)
    {
        externalVelocity += Vector3.ProjectOnPlane(velocity, Vector3.up);
    }

    private void RecoverToSafePosition()
    {
        Sounds?.ResetStride();
        body.enabled = false;
        transform.SetPositionAndRotation(lastSafePosition + Vector3.up * 0.08f, lastSafeRotation);
        body.enabled = true;
        cameraYaw = transform.eulerAngles.y;
        verticalSpeed = 0f;
        ungroundedTime = 0f;
        Physics.SyncTransforms();
    }

    private void UpdateSafePosition()
    {
        if (body == null || !body.isGrounded || Time.time < lastSafeSample + 0.25f) return;
        lastSafeSample = Time.time;
        if (!InsideCampusBounds(transform.position)) return;
        if (!CampusWalkableSurface.TryFindGround(transform.position, 0.8f, 1.2f,
            0.85f, out var hit)) return;
        if (hit.normal.y < 0.55f) return;
        lastSafePosition = transform.position;
        lastSafeRotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
    }

    private bool InsideCampusBounds(Vector3 point)
    {
        if (playableArea != null) return CampusPlayableArea.IsAllowed(point, 0.5f);
        return point.x >= campusBoundsX.x && point.x <= campusBoundsX.y
            && point.z >= campusBoundsZ.x && point.z <= campusBoundsZ.y;
    }

    private void SetThirdPerson(bool value, bool immediate)
    {
        thirdPerson = allowThirdPerson && value;
        if (playerAvatar == null) playerAvatar = GetComponent<CampusPlayerAvatar>();
        if (playerAvatar != null) playerAvatar.SetThirdPersonVisible(thirdPerson);
        if (!thirdPerson)
        {
            cameraYaw = transform.eulerAngles.y;
            viewCamera.transform.localPosition = firstPersonCameraPosition;
            viewCamera.transform.localRotation = firstPersonCameraRotation * Quaternion.Euler(pitch, 0f, 0f);
        }
        else if (immediate) LateUpdate();
    }

    private static void LockMouse(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    protected void OnDisable() => LockMouse(false);
    protected void OnApplicationFocus(bool focused) { if (!focused) LockMouse(false); }

    protected void OnGUI()
    {
        using var hud = CampusHudLayout.Begin();
        GUI.Box(hud.Controls,
            "WASD / Arrows: Walk    Mouse: Look    Shift: Run    Space: Jump    V: View    R: Return\n" +
            "Left Mouse / F: Attack    E: Enter/Exit Vehicle    1-4 or C: Character    Esc: Mouse");
    }

    private static void ReadInput(out Vector2 movement, out Vector2 mouse, out bool running,
        out bool jumping, out bool reset, out bool switchView, out bool escape, out bool click,
        out bool attack)
    {
        movement = mouse = Vector2.zero;
        running = jumping = reset = switchView = escape = click = attack = false;
#if ENABLE_LEGACY_INPUT_MANAGER
        movement = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        mouse = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
        running = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        jumping = Input.GetKeyDown(KeyCode.Space);
        reset = Input.GetKeyDown(KeyCode.R);
        switchView = Input.GetKeyDown(KeyCode.V);
        escape = Input.GetKeyDown(KeyCode.Escape);
        click = Input.GetMouseButtonDown(0);
        attack = click || Input.GetKeyDown(KeyCode.F);
#elif ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard != null)
        {
            movement.x = ((keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) ? 1 : 0)
                - ((keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) ? 1 : 0);
            movement.y = ((keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) ? 1 : 0)
                - ((keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) ? 1 : 0);
            running = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            jumping = keyboard.spaceKey.wasPressedThisFrame;
            reset = keyboard.rKey.wasPressedThisFrame;
            switchView = keyboard.vKey.wasPressedThisFrame;
            escape = keyboard.escapeKey.wasPressedThisFrame;
            attack = keyboard.fKey.wasPressedThisFrame;
        }
        if (Mouse.current != null)
        {
            mouse = Mouse.current.delta.ReadValue() * 0.05f;
            click = Mouse.current.leftButton.wasPressedThisFrame;
            attack |= click;
        }
#endif
    }
}
