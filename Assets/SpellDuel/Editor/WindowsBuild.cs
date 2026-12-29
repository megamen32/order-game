using System;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace SpellDuel
{
    /// <summary>Windows x64 player: Unity.exe -batchmode -quit -projectPath . -executeMethod SpellDuel.WindowsBuild.Build</summary>
    internal static class WindowsBuild
    {
        [MenuItem("Spell Duel/Build Windows x64")]
        public static void Build()
        {
            var output = Environment.GetEnvironmentVariable("ORDER_WINDOWS_BUILD");
            if (string.IsNullOrWhiteSpace(output)) output = "Builds/Windows/Order.exe";
            var font = UnityEngine.Resources.Load<UnityEngine.Font>("Fonts/OrderUIFont");
            if (font == null || !font.HasCharacter('П') || !font.HasCharacter('ё'))
                throw new InvalidOperationException("Bundled Cyrillic font not loaded");
            OrderBranding.Apply();
            ArenaEditor.OpenArena();
            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/SpellDuel/Arena.unity" },
                target = BuildTarget.StandaloneWindows64,
                locationPathName = output,
                options = BuildOptions.None
            });
            if (result.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Windows build failed: " + result.summary.result);
            UnityEngine.Debug.Log("ORDER_WINDOWS_BUILD_OK");
        }
    }
}
