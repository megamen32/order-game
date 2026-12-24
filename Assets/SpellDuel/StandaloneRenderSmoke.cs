using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace SpellDuel
{
    // Opt-in packaged-player render smoke. Normal launches are unaffected.
    internal sealed class StandaloneRenderSmoke : MonoBehaviour
    {
#if UNITY_STANDALONE
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartIfRequested()
        {
            var args = Environment.GetCommandLineArgs();
            var flag = Array.IndexOf(args, "--order-render-smoke");
            if(flag < 0 || flag + 1 >= args.Length) return;
            var host = new GameObject("Order render smoke");
            DontDestroyOnLoad(host);
            host.AddComponent<StandaloneRenderSmoke>().StartCoroutine(Capture(args[flag + 1]));
        }
        private static IEnumerator Capture(string output)
        {
            // Several real-frame updates let the same runtime UI/URP initialize.
            yield return new WaitForSecondsRealtime(2f);
            yield return new WaitForEndOfFrame();
            var image = ScreenCapture.CaptureScreenshotAsTexture();
            var pixels = image.GetPixels32();
            int magenta = 0;
            foreach(var p in pixels)
                if(p.r > 240 && p.g < 15 && p.b > 240) magenta++;
            File.WriteAllBytes(output, image.EncodeToPNG());
            Destroy(image);
            Debug.Log($"ORDER_STANDALONE_RENDER_SMOKE pixels={pixels.Length} magenta={magenta} output={output}");
            Application.Quit(magenta > 64 ? 1 : 0);
        }
#endif
    }
}
