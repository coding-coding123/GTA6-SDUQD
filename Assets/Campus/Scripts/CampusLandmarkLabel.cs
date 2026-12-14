using UnityEngine;
using UnityEngine.Rendering;

[ExecuteAlways]
public sealed class CampusLandmarkLabel : MonoBehaviour
{
    public string text = "图书馆";
    public Vector3 localPosition = new Vector3(0f, 0.71f, 0f);
    public Vector3 localEuler = new Vector3(0f, 74f, 90f);
    public Color color = new Color(0.34f, 0.075f, 0.045f, 1f);
    [Min(0.01f)] public float characterSize = 0.19f;
    [Min(8)] public int fontSize = 96;

    private const string GeneratedName = "__Generated Landmark Label";

    private void OnEnable() => Rebuild();

    public void Rebuild()
    {
        RemoveGenerated();
        if (string.IsNullOrEmpty(text)) return;

        string fontName = PickChineseFont();
        var font = Font.CreateDynamicFontFromOSFont(fontName, fontSize);
        if (font == null) return;
        font.RequestCharactersInTexture(text, fontSize, FontStyle.Normal);

        var child = new GameObject(GeneratedName);
        child.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
        child.transform.SetParent(transform, false);
        child.transform.localPosition = localPosition;
        child.transform.localRotation = Quaternion.Euler(localEuler);
        var mesh = child.AddComponent<TextMesh>();
        mesh.text = text;
        mesh.font = font;
        mesh.fontSize = fontSize;
        mesh.characterSize = characterSize;
        mesh.anchor = TextAnchor.MiddleCenter;
        mesh.alignment = TextAlignment.Center;
        mesh.color = color;
        var renderer = child.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = font.material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    private void OnDisable() => RemoveGenerated();

    private void RemoveGenerated()
    {
        var child = transform.Find(GeneratedName);
        if (child == null) return;
        if (Application.isPlaying) Destroy(child.gameObject);
        else DestroyImmediate(child.gameObject);
    }

    private static string PickChineseFont()
    {
        string[] preferred = { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "SimSun" };
        string[] installed = Font.GetOSInstalledFontNames();
        foreach (string wanted in preferred)
            foreach (string available in installed)
                if (string.Equals(wanted, available, System.StringComparison.OrdinalIgnoreCase))
                    return available;
        return "Arial";
    }
}
