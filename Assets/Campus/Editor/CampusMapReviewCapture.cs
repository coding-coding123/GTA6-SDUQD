#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class CampusMapReviewCapture
{
    private const string ScenePath = "Assets/Scenes/FullCampus.unity";
    private const string Marker = "Library/CaptureCampusReview.once";
    private const string SessionKey = "CampusMapReviewCapture.Launched";
    private static double enteredAt;

    private readonly struct View
    {
        public readonly string name;
        public readonly Vector3 eye;
        public readonly Vector3 target;
        public readonly float fov;
        public View(string name, Vector3 eye, Vector3 target, float fov)
        {
            this.name = name; this.eye = eye; this.target = target; this.fov = fov;
        }
    }

    static CampusMapReviewCapture()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        if (!EditorApplication.isPlayingOrWillChangePlaymode && !File.Exists(Marker))
            SessionState.EraseBool(SessionKey);
    }

    [MenuItem("Campus/Map/Capture Reference Views")]
    public static void CapturePlayModeReview()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool(SessionKey, false))
            return;
        SessionState.SetBool(SessionKey, true);
        File.WriteAllText(Marker, "capture");
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !File.Exists(Marker)) return;
        enteredAt = EditorApplication.timeSinceStartup;
        EditorApplication.update -= WaitThenCapture;
        EditorApplication.update += WaitThenCapture;
    }

    private static void WaitThenCapture()
    {
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup - enteredAt < 3.0) return;
        EditorApplication.update -= WaitThenCapture;
        try
        {
            Capture();
            File.Delete(Marker);
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
        }
        finally
        {
            SessionState.EraseBool(SessionKey);
            EditorApplication.ExitPlaymode();
            // Command-line review captures are launched without -quit so that
            // Unity has time to enter Play Mode and render every reference
            // view. Close the editor only after the captures are safely on
            // disk; interactive menu captures keep the editor open.
            if (Application.isBatchMode)
                EditorApplication.delayCall += () => EditorApplication.Exit(0);
        }
    }

    private static void Capture()
    {
        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/CampusReview"));
        Directory.CreateDirectory(output);
        var camera = Camera.main;
        if (camera == null) throw new System.InvalidOperationException("Main camera is missing.");
        var walker = Object.FindFirstObjectByType<FullCampusWalk>();
        if (walker != null) walker.enabled = false;
        camera.transform.SetParent(null, true);

        var weather = Object.FindFirstObjectByType<FullCampusWeather>();
        if (weather != null)
        {
            weather.automaticCycle = false;
            weather.transitionSeconds = 0.01f;
            weather.realSecondsPerDay = 1000000f;
            weather.timeOfDay = 10.5f;
            weather.weather = FullCampusWeather.Weather.Sunny;
            weather.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
        }

        var campus = GameObject.Find("FullCampus");
        if (campus != null)
        {
            foreach (var renderer in campus.GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;
        }

        // Source locations are X-east/Z-south. The FBX conversion mirrors X.
        View[] views =
        {
            new View("01-WestGate", new Vector3(272.2094f, 9.0453f, -72.4672f), new Vector3(183.9094f, 5.8453f, -67.4672f), 43f),
            new View("02-LibraryAxis", new Vector3(8f, 38f, -41f), new Vector3(-169f, 26f, -65f), 45f),
            new View("03-Ganchang", new Vector3(-334f, 50f, 230f), new Vector3(-280f, 11f, 153f), 48f),
            new View("04-YinghaiLake", new Vector3(-88f, 37.9992f, -1230f), new Vector3(31f, -4.0008f, -1154f), 47f),
            new View("05-Waterfront", new Vector3(-693f, 43.08f, -1635f), new Vector3(-590f, -3.92f, -1733f), 49f),
            new View("06-WestGateTraffic", new Vector3(228f, 3.2f, -67.47f), new Vector3(181f, 1.5f, -67.47f), 52f),
            new View("07-WestGateInscription", new Vector3(218f, 5.2f, -103f), new Vector3(190f, 8.4f, -101f), 42f),
            new View("08-YuxianGroundAxis", new Vector3(145f, 5f, -67.47f), new Vector3(0f, 0f, -67.47f), 47f),
            new View("09-YuxianAerial", new Vector3(70f, 75f, -10f), new Vector3(40f, -2f, -67.47f), 50f),
            new View("10-LibraryEntrance", new Vector3(-20f, 8f, -67.47f), new Vector3(-62f, 10f, -67.47f), 48f),
            new View("11-LibraryRoof", new Vector3(-75f, 90f, -5f), new Vector3(-137f, 48f, -67.47f), 48f),
            new View("12-LibraryTablet", new Vector3(-29f, 2.1f, -67.47f), new Vector3(-39f, -0.2f, -67.47f), 42f),
            new View("13-LibraryStairs", new Vector3(-35f, 2.2f, -67.47f), new Vector3(-59f, 2.2f, -67.47f), 48f)
            ,new View("15-WestGateSpawnLane", new Vector3(224f, 1.55f, -53f), new Vector3(184f, 2.2f, -53f), 54f)
            ,new View("16-WestGateAerial", new Vector3(246f, 68f, -67.47f), new Vector3(190f, -1.2f, -67.47f), 48f)
            // Raised above the retained real-site tree canopy: the old low
            // camera rendered only leaves and could not audit the north booth.
            ,new View("17-WestGateNorthFacilities", new Vector3(210f, 10.5f, -114f), new Vector3(185f, 0.1f, -101f), 46f)
            ,new View("18-WestGateSouthFacilities", new Vector3(212f, 3.4f, -39f), new Vector3(185f, 0.2f, -43f), 48f)
        };

        var target = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGBHalf)
        { antiAliasing = 1 };
        var texture = new Texture2D(1600, 900, TextureFormat.RGB24, false, false);
        camera.targetTexture = target;
        foreach (var view in views)
        {
            camera.transform.position = view.eye;
            camera.transform.rotation = Quaternion.LookRotation(view.target - view.eye, Vector3.up);
            camera.fieldOfView = view.fov;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            texture.Apply(false, false);
            File.WriteAllBytes(Path.Combine(output, view.name + ".png"), texture.EncodeToPNG());
        }

        // Diagnostic comparison: render the original FBX entrance once with
        // the evidence-based detail layer hidden. This prevents a procedural
        // stair or door from masking the source facade while proportions are
        // being checked against the supplied photographs.
        var detailRoot = GameObject.Find("Map Detail · West Gate–Yuxian–Library");
        if (detailRoot != null)
        {
            bool wasActive = detailRoot.activeSelf;
            detailRoot.SetActive(false);
            var sourceView = new View("14-LibrarySourceOnly", new Vector3(-20f, 8f, -67.47f),
                new Vector3(-62f, 10f, -67.47f), 48f);
            camera.transform.position = sourceView.eye;
            camera.transform.rotation = Quaternion.LookRotation(sourceView.target - sourceView.eye,
                Vector3.up);
            camera.fieldOfView = sourceView.fov;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            texture.Apply(false, false);
            File.WriteAllBytes(Path.Combine(output, sourceView.name + ".png"), texture.EncodeToPNG());
            detailRoot.SetActive(wasActive);
        }
        camera.targetTexture = null;
        RenderTexture.active = null;
        Object.DestroyImmediate(texture);
        Object.DestroyImmediate(target);
        Debug.Log("Campus reference views captured to " + output);
    }
}
#endif
