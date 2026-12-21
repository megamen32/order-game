using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SpellDuel
{
    internal static class ArenaRenderCheck
    {
        // With graphics enabled: Unity -batchmode -executeMethod SpellDuel.ArenaRenderCheck.Run -quit
        public static void Run()
        {
            if (GraphicsSettings.defaultRenderPipeline is not UniversalRenderPipelineAsset)
                throw new InvalidOperationException("The default render pipeline is not URP.");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("The render check requires a graphics device; omit -nographics.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            using var image = new RenderImage();
            var root = new GameObject("Order render check");
            try
            {
                var camera = root.AddComponent<DuelPrototype>().InitializeArena();
                var request = new RenderPipeline.StandardRequest { destination = image.Target };
                RenderPipeline.SubmitRenderRequest(camera, request);
                foreach (string name in new[] { "OrderArena", "OrderGlass", "OrderMana", "OrderBackdrop" })
                {
                    var shader = Resources.Load<Shader>(name);
                    if (shader == null || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                        throw new InvalidOperationException("Invalid URP shader: " + name);
                }
                (int blue, int gold) = image.Read();
                if (blue < 40 || gold < 40) throw new InvalidOperationException(
                    $"Arena did not render both teams: blue={blue}, gold={gold}.");
                string file = Environment.GetEnvironmentVariable("ORDER_CAPTURE_PATH");
                if (!string.IsNullOrEmpty(file)) File.WriteAllBytes(file, image.Pixels.EncodeToPNG());
                Debug.Log($"ORDER_URP_RENDER_OK: {SystemInfo.graphicsDeviceType}; blue={blue}, gold={gold}");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private sealed class RenderImage : IDisposable
        {
            public readonly RenderTexture Target = new RenderTexture(1600, 1000, 24, RenderTextureFormat.ARGB32);
            public readonly Texture2D Pixels = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
            public (int, int) Read()
            {
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = Target;
                    Pixels.ReadPixels(new Rect(0, 0, Target.width, Target.height), 0, 0);
                    Pixels.Apply();
                    int blue = 0, gold = 0;
                    foreach (var color in Pixels.GetPixels32())
                    {
                        if (color.g > 112 && color.b > 150 && color.b > color.r * 1.5) blue++;
                        if (color.r > 150 && color.r > color.b * 1.5 && color.g > 72) gold++;
                    }
                    return (blue, gold);
                }
                finally { RenderTexture.active = previous; }
            }
            public void Dispose()
            {
                Target.Release();
                UnityEngine.Object.DestroyImmediate(Target);
                UnityEngine.Object.DestroyImmediate(Pixels);
            }
        }
    }
}
