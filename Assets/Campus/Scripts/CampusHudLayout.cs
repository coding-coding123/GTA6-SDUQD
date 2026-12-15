using UnityEngine;

internal readonly struct CampusHudLayout : System.IDisposable
{
    private const float Margin = 12f;
    private const float Gap = 6f;
    private const float ControlsWidth = 560f;
    private const float PlayerWidth = 310f;
    private const float MinimumWidth = Margin * 2f + ControlsWidth + Gap + PlayerWidth;
    private const float MinimumHeight = 240f;

    private readonly Matrix4x4 previousMatrix;
    private readonly float width;
    private readonly float height;

    public static CampusHudLayout Begin() => new CampusHudLayout(Screen.width, Screen.height);

    private CampusHudLayout(float screenWidth, float screenHeight)
    {
        screenWidth = Mathf.Max(1f, screenWidth);
        screenHeight = Mathf.Max(1f, screenHeight);
        float scale = Mathf.Min(1f, Mathf.Min(screenWidth / MinimumWidth, screenHeight / MinimumHeight));
        width = screenWidth / scale;
        height = screenHeight / scale;
        previousMatrix = GUI.matrix;
        if (scale < 1f)
            GUI.matrix = previousMatrix * Matrix4x4.Scale(new Vector3(scale, scale, 1f));
    }

    public Rect Controls => new Rect(Margin, Margin, ControlsWidth, 54f);
    public Rect VehiclePanel => new Rect(width - Margin - 420f, height - Margin - 90f, 420f, 90f);
    public Rect Player => new Rect(width - PlayerWidth - Margin, Margin, PlayerWidth, Controls.height);
    public Rect Weather => new Rect(Margin, Controls.yMax + Gap, 420f, 42f);
    public Rect HealthBar => new Rect(Margin + 2f, height - 62f, 330f, 24f);
    public Rect AttackHint => new Rect(HealthBar.x + 2f, HealthBar.yMax + 2f, 310f, 22f);

    public Rect VehiclePrompt(float promptWidth, float promptHeight)
    {
        float left = Mathf.Max(HealthBar.xMax + Margin, (width - promptWidth) * 0.5f);
        return new Rect(left, height - promptHeight - Margin, promptWidth, promptHeight);
    }

    public void Dispose() => GUI.matrix = previousMatrix;
}
