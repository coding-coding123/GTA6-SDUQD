using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[RequireComponent(typeof(CharacterController))]
public class CampusFirstPerson : MonoBehaviour
{
    public Camera viewCamera;
    public float walkSpeed = 4f;
    public float runSpeed = 7f;
    public float mouseSensitivity = 2f;
    public float gravity = -20f;
    public float jumpHeight = 0.6f;

    private CharacterController body;
    private Vector3 spawn;
    private Quaternion spawnRotation;
    private float pitch;
    private float verticalSpeed;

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
    }

    protected void Start() => LockMouse(true);

    protected void Update()
    {
        ReadInput(out var movement, out var mouse, out var running, out var jumping,
            out var reset, out var escape, out var click);
        if (escape) LockMouse(false);
        if (reset) Respawn();
        if (Cursor.lockState == CursorLockMode.Locked)
        {
            transform.Rotate(0f, mouse.x * mouseSensitivity, 0f, Space.Self);
            pitch = Mathf.Clamp(pitch - mouse.y * mouseSensitivity, -85f, 85f);
            viewCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }
        else
        {
            movement = Vector2.zero;
            jumping = false;
            if (click) LockMouse(true);
        }

        Move(movement, running, jumping, Time.deltaTime);
        if (transform.position.y < spawn.y - 50f) Respawn();
    }

    // CharacterController.Move does not apply gravity itself.
    public void Move(Vector2 input, bool running, bool jump, float deltaTime)
    {
        if (body == null) body = GetComponent<CharacterController>();
        if (body.isGrounded && verticalSpeed < 0f) verticalSpeed = -2f;
        if (body.isGrounded && jump) verticalSpeed = Mathf.Sqrt(-2f * gravity * jumpHeight);
        verticalSpeed += gravity * deltaTime;
        input = Vector2.ClampMagnitude(input, 1f);
        var horizontal = transform.right * input.x + transform.forward * input.y;
        body.Move((horizontal * (running ? runSpeed : walkSpeed) + Vector3.up * verticalSpeed) * deltaTime);
    }

    public void Respawn()
    {
        body.enabled = false;
        transform.SetPositionAndRotation(spawn, spawnRotation);
        body.enabled = true;
        pitch = 0f;
        verticalSpeed = 0f;
        viewCamera.transform.localRotation = Quaternion.identity;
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
        GUI.Box(new Rect(12, 12, 560, 54),
            "WASD / Arrows: Walk    Mouse: Look    Shift: Run    Space: Jump\n" +
            "Esc: Release mouse    Click: Resume    R: Return to spawn");
    }

    private static void ReadInput(out Vector2 movement, out Vector2 mouse, out bool running,
        out bool jumping, out bool reset, out bool escape, out bool click)
    {
        movement = mouse = Vector2.zero;
        running = jumping = reset = escape = click = false;
#if ENABLE_LEGACY_INPUT_MANAGER
        movement = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        mouse = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
        running = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        jumping = Input.GetKeyDown(KeyCode.Space);
        reset = Input.GetKeyDown(KeyCode.R);
        escape = Input.GetKeyDown(KeyCode.Escape);
        click = Input.GetMouseButtonDown(0);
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
            escape = keyboard.escapeKey.wasPressedThisFrame;
        }
        if (Mouse.current != null)
        {
            mouse = Mouse.current.delta.ReadValue() * 0.05f;
            click = Mouse.current.leftButton.wasPressedThisFrame;
        }
#endif
    }
}
