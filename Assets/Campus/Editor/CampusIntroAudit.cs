using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
[InitializeOnLoad]
internal static class CampusIntroAudit
{
    static CampusIntroAudit()
    {
        EditorApplication.playModeStateChanged += state => {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("CheckIntro",false))
                EditorApplication.update += Check;
        };
    }
    public static void Run()
    {
        SessionState.SetBool("CheckIntro",true);
        EditorSceneManager.OpenScene("Assets/Scenes/FullCampus.unity");
        EditorApplication.EnterPlaymode();
    }
    static double start = -1;
    static void Check()
    {
        if(Time.frameCount < 12) return;
        if(start<0)
        {
            var intro=Object.FindFirstObjectByType<CampusIntro>();
            if(!intro || !CampusIntro.Active || Time.timeScale!=0 || !AudioListener.pause) { Finish(false); return; }
            intro.Begin();
            start=Time.unscaledTimeAsDouble;
            return;
        }
        double duration=Time.unscaledTimeAsDouble-start;
        if(CampusIntro.Active && duration<3) return;
        Debug.Log("Intro duration "+duration);
        Finish(duration>=2.5 && duration<2.8 && Time.timeScale==1 && !AudioListener.pause && !CampusIntro.Active);
    }
    static void Finish(bool ok)
    {
        EditorApplication.update -= Check;
        SessionState.EraseBool("CheckIntro");
        Debug.Log("Intro audit "+(ok?"PASS":"FAIL"));
        EditorApplication.ExitPlaymode();
        EditorApplication.delayCall += ()=>EditorApplication.Exit(ok?0:2);
    }
}
