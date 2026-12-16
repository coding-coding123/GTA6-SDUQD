using UnityEngine;

// Runs after player input so the start click cannot also trigger an attack.
[DefaultExecutionOrder(500)]
public sealed class CampusIntro : MonoBehaviour
{
    public static bool Active { get; private set; }
    private const float HoldSeconds = 2f;
    private const float FadeSeconds = .5f;
    private Texture2D dusk, play, title;
    private float previousSpeed;
    private bool previousPause;
    private double started = -1;

    private void Awake()
    {
        dusk = Resources.Load<Texture2D>("Intro/CampusDusk");
        play = Resources.Load<Texture2D>("Intro/Play");
        title = Resources.Load<Texture2D>("Intro/Title");
        if (!dusk || !play || !title) { Destroy(this); return; }
        previousSpeed = Time.timeScale;
        previousPause = AudioListener.pause;
        Time.timeScale = 0f;
        AudioListener.pause = true;
        Active = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public void Begin()
    {
        if (started >= 0) return;
        started = Time.unscaledTimeAsDouble;
        Cursor.visible = false;
    }

    private void LateUpdate()
    {
        if (started < 0)
        {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Begin();
            return;
        }
        if (Time.unscaledTimeAsDouble - started < HoldSeconds + FadeSeconds) return;
        enabled = false;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        Destroy(this);
    }

    private void OnDisable()
    {
        if (!Active) return;
        Active = false;
        Time.timeScale = previousSpeed;
        AudioListener.pause = previousPause;
        Cursor.visible = true;
    }

    private static Rect Center(float width, float height, float y) =>
        new Rect((Screen.width - width) / 2, Screen.height * y - height / 2, width, height);

    private void OnGUI()
    {
        if (!Active) return;
        GUI.depth = -1000;
        var original = GUI.color;
        float scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
        float t = started < 0 ? 0 : (float)(Time.unscaledTimeAsDouble - started);
        float fade = 1f - Mathf.SmoothStep(0, 1, (t - HoldSeconds) / FadeSeconds);
        GUI.color = new Color(1, 1, 1, fade);
        GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), dusk, ScaleMode.ScaleAndCrop);
        GUI.DrawTexture(Center(1496 * scale, 323 * scale, .41f), title);
        if (started < 0)
        {
            var button = Center(372 * scale, 88 * scale, .66f);
            bool hover = button.Contains(Event.current.mousePosition);
            if (hover) button = Center(391 * scale, 92 * scale, .66f);
            GUI.DrawTexture(button, play);
            if (GUI.Button(button, GUIContent.none, GUIStyle.none)) Begin();
        }
        GUI.color = original;
    }
}
