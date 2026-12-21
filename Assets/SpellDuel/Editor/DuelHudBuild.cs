using System;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace SpellDuel
{
    internal static class DuelHudBuild
    {
        public static void BuildMacPreview()
        {
            var output = Environment.GetEnvironmentVariable("ORDER_HUD_BUILD");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set ORDER_HUD_BUILD to a path for the macOS .app.");
            ArenaEditor.OpenArena();
            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/SpellDuel/Arena.unity" },
                target = BuildTarget.StandaloneOSX,
                locationPathName = output,
                options = BuildOptions.None
            });
            if (result.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("HUD preview build failed: " + result.summary.result);
            UnityEngine.Debug.Log("ORDER_HUD_BUILD_OK");
        }
    }
}
