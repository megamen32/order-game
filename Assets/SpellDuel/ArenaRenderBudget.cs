using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private const float WorldPixelBudget = 1440f * 900f;
        private int lastBudgetWidth, lastBudgetHeight;
        private bool lastBudgetFullscreen;

        internal static float ArenaRenderScale(int width, int height, bool fullscreen = false) =>
            Mathf.Clamp(Mathf.Sqrt(WorldPixelBudget / Mathf.Max(1f, (float)width * height)), .25f,
                fullscreen ? .80f : 1f);

        private void UpdateRenderBudget()
        {
            // Do not change project assets when running inside the editor.
            bool fullscreen = Screen.fullScreen;
            if (Application.isEditor || (Screen.width == lastBudgetWidth && Screen.height == lastBudgetHeight &&
                fullscreen == lastBudgetFullscreen) ||
                GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
                return;
            lastBudgetWidth = Screen.width;
            lastBudgetHeight = Screen.height;
            lastBudgetFullscreen = fullscreen;
            float scale = ArenaRenderScale(lastBudgetWidth, lastBudgetHeight, fullscreen);
            if (!Mathf.Approximately(pipeline.renderScale, scale)) pipeline.renderScale = scale;
            Debug.Log($"ORDER_RENDER_BUDGET {lastBudgetWidth}x{lastBudgetHeight} fullscreen={fullscreen} scene-scale={scale:F3} target-fps={Application.targetFrameRate}");
        }
    }
}
