using System;
using System.Collections.Generic;
using UnityEngine;

public static class CampusCombatAnimationLibrary
{
    private const string Resource = "Animations/QuaterniusUAL1";
    private static readonly Dictionary<string, AnimationClip> Cache =
        new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);

    public static AnimationClip Get(string shortName)
    {
        if (Cache.TryGetValue(shortName, out AnimationClip cached)) return cached;
        AnimationClip[] clips = Resources.LoadAll<AnimationClip>(Resource);
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i];
            if (clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)) continue;
            if (!clip.isHumanMotion) continue;
            if (!clip.name.EndsWith("|" + shortName, StringComparison.OrdinalIgnoreCase)
                && !clip.name.Equals(shortName, StringComparison.OrdinalIgnoreCase)) continue;
            Cache[shortName] = clip;
            return clip;
        }
        Debug.LogError("Missing Humanoid combat animation: " + shortName);
        Cache[shortName] = null;
        return null;
    }
}
