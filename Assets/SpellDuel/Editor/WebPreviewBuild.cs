using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
namespace SpellDuel
{
    internal static class WebPreviewBuild
    {
        public static void Build()
        {
            var output = Environment.GetEnvironmentVariable("ORDER_WEB_BUILD");
            if(string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("ORDER_WEB_BUILD is required");
            var font = UnityEngine.Resources.Load<UnityEngine.Font>("Fonts/OrderUIFont");
            if (font == null || !font.HasCharacter('П') || !font.HasCharacter('ё'))
                throw new InvalidOperationException("Bundled Cyrillic font not loaded");
            ArenaEditor.WebRuntimeUxSmoke();
            ArenaEditor.OnlineDirectorySmoke();
            ArenaEditor.OnlineProtocolSmoke();
            ArenaEditor.OnlineCardRevealSmoke();
            ArenaEditor.SimpleOpponentSmoke();
            if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ORDER_ONLINE_TEST_URL")))
                ArenaEditor.OnlineNetworkSmoke();
            OrderBranding.Apply();
            ArenaEditor.CameraPanSmoke();
            ArenaEditor.ReplayInterpolationSmoke();
            ArenaEditor.OpenArena();
            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] {"Assets/SpellDuel/Arena.unity"},
                target = BuildTarget.WebGL,
                locationPathName = output,
                options = BuildOptions.None
            });
            if(result.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("WebGL build failed: " + result.summary.result);
            UnityEngine.Debug.Log("ORDER_WEB_BUILD_OK");
        }
    }
}
