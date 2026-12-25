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
            bool acceptance=Environment.GetEnvironmentVariable("ORDER_LOCAL_WEB_ACCEPTANCE")=="1";
            if(acceptance)
            {
                var full=System.IO.Path.GetFullPath(output);
                var temporary=System.IO.Path.GetTempPath();
                // Private QA only; normal release invocation cannot compile the
                // loopback exception. Never accept a non-temporary output path.
                if(!full.StartsWith(temporary,StringComparison.Ordinal)&&!full.StartsWith("/tmp/",StringComparison.Ordinal)&&!full.StartsWith("/private/tmp/",StringComparison.Ordinal))
                    throw new InvalidOperationException("Local acceptance builds require temporary output");
                UnityEngine.Debug.Log("ORDER_LOCAL_WEB_ACCEPTANCE_BUILD_ONLY");
            }
            var font = UnityEngine.Resources.Load<UnityEngine.Font>("Fonts/OrderUIFont");
            if (font == null || !font.HasCharacter('П') || !font.HasCharacter('ё'))
                throw new InvalidOperationException("Bundled Cyrillic font not loaded");
            ArenaEditor.WebRuntimeUxSmoke();
            ArenaEditor.OnlineDirectorySmoke();
            ArenaEditor.OnlineProtocolSmoke();
            ArenaEditor.OnlineAiInviteSmoke();
            ArenaEditor.OnlineLoopbackPreviewSmoke();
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
                options = BuildOptions.None,
                extraScriptingDefines = acceptance?new[]{"ORDER_LOCAL_WEB_ACCEPTANCE"}:Array.Empty<string>()
            });
            if(result.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("WebGL build failed: " + result.summary.result);
            if(acceptance)System.IO.File.WriteAllText(System.IO.Path.Combine(output,"LOCAL_ACCEPTANCE_ONLY.txt"),"Private test build: never publish.\n");
            UnityEngine.Debug.Log("ORDER_WEB_BUILD_OK");
        }
    }
}
