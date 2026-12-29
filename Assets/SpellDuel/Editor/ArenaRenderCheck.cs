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
        public static void SpawnVfx()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            using var image=new RenderImage(960,640);
            var root=new GameObject("Creation VFX visual");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();var camera=arena.InitializeArena();
                var angle=new Unity.Mathematics.float3(0,25,0);
                var rows=new[]{new Lane(-1,0,new[]{new Card(CardKind.CreateCube,spawnEuler:angle),new Card(CardKind.Pause,strength:.1f),new Card(CardKind.Split,Modifier.AxisZ)})};
                var trace=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),rows);
                var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                var render=typeof(DuelPrototype).GetMethod("RenderFrame",flags);
                var smoke=typeof(DuelPrototype).GetMethod("RenderSpawnSmoke",flags);
                var output=Environment.GetEnvironmentVariable("ORDER_CAPTURE_PATH")??"/tmp/order-spawn-vfx";
                var request=new RenderPipeline.StandardRequest{destination=image.Target};
                camera.transform.position=new Vector3(-3.4f,2.8f,-3.8f);camera.transform.LookAt(new Vector3(-1.65f,.55f,0));
                camera.orthographic=true;camera.orthographicSize=1.8f;
                void Capture(string name)
                {RenderPipeline.SubmitRenderRequest(camera,request);image.Read();File.WriteAllBytes(output+"-"+name+".png",image.Pixels.EncodeToPNG());}
                render.Invoke(arena,new object[]{trace,0,0});
                smoke.Invoke(arena,new object[]{trace,0,0f});Capture("spawn");
                render.Invoke(arena,new object[]{trace,12,0});
                smoke.Invoke(arena,new object[]{trace,12,0f});Capture("split");var on=image.Pixels.GetPixels32();
                smoke.Invoke(arena,new object[]{trace,90,0f});Capture("off");var off=image.Pixels.GetPixels32();
                int changed=0;for(int i=0;i<on.Length;i++)if(Math.Abs(on[i].r-off[i].r)+Math.Abs(on[i].g-off[i].g)+Math.Abs(on[i].b-off[i].b)>8)changed++;
                if(changed<200||ShaderUtil.ShaderHasError(Resources.Load<Shader>("OrderSpawnSmoke")))throw new InvalidOperationException("Spawn visual shader missing or invisible.");
                Debug.Log($"ORDER_SPAWN_VFX_METAL_OK changed_pixels={changed} device={SystemInfo.graphicsDeviceType}");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }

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
                var arena = root.AddComponent<DuelPrototype>();
                var camera = arena.InitializeArena();
                if (!arena.VerifyGroundSupports()) throw new InvalidOperationException("Ground/support rendering mismatch.");
                if (!arena.VerifyFloatingCandles()) throw new InvalidOperationException("Floating candle validation failed.");
                if (!arena.VerifyMarbledSphere()) throw new InvalidOperationException("Sphere material validation failed.");
                if (!arena.VerifyManaVolumes()) throw new InvalidOperationException("Mana volume geometry validation failed.");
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
                if (!arena.VerifyManaVolumes(tiltedRed: true))
                    throw new InvalidOperationException("Tilted mana volume became invalid.");
                RenderPipeline.SubmitRenderRequest(camera, request);
                image.Read();
                if (!string.IsNullOrEmpty(file))
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "-tilted.png"),
                        image.Pixels.EncodeToPNG());
                if (!arena.VerifyCameraMenu(camera))
                    throw new InvalidOperationException("Camera dropdown did not preserve projection, orbit or input ownership.");
                if (!arena.VerifyProjectionSwitch(camera, leavePerspective: true))
                    throw new InvalidOperationException("Projection switch did not preserve pivot/scale/rays.");
                if (!arena.VerifyManaVolumes()) throw new InvalidOperationException("Mana volume geometry validation failed.");
                RenderPipeline.SubmitRenderRequest(camera, request);
                (int perspectiveBlue, int perspectiveGold) = image.Read();
                if (perspectiveBlue < 40 || perspectiveGold < 40)
                    throw new InvalidOperationException("Perspective failed to render both teams.");
                if (!string.IsNullOrEmpty(file))
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "-perspective.png"),
                        image.Pixels.EncodeToPNG());
                if (!arena.VerifyGizmoProjection(camera) || !arena.VerifyTeamCardsForRender() || !arena.VerifyBodyPicking(camera))
                    throw new InvalidOperationException("Gizmo axis projection or team card material validation failed.");
                var cardShader = Resources.Load<Shader>("OrderTableCard");
                if (cardShader == null || !cardShader.isSupported || ShaderUtil.ShaderHasError(cardShader))
                    throw new InvalidOperationException("Invalid tinted tabletop card shader.");
                RenderPipeline.SubmitRenderRequest(camera, request);
                image.Read();
                if (!string.IsNullOrEmpty(file))
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "-gizmo-cards.png"),
                        image.Pixels.EncodeToPNG());
                arena.SetCandleLights(false);
                RenderPipeline.SubmitRenderRequest(camera, request);
                image.Read();
                var unlit = image.Pixels.GetPixels32();
                arena.SetCandleLights(true);
                RenderPipeline.SubmitRenderRequest(camera, request);
                image.Read();
                var lit = image.Pixels.GetPixels32();
                int lightChanges = 0;
                for (int i = 0; i < lit.Length; i++)
                    if (Mathf.Abs(lit[i].r - unlit[i].r) + Mathf.Abs(lit[i].g - unlit[i].g) +
                        Mathf.Abs(lit[i].b - unlit[i].b) > 5) lightChanges++;
                if (lightChanges < 500)
                    throw new InvalidOperationException($"Point lights did not visibly illuminate the actual scene: {lightChanges} pixels.");
                if (!string.IsNullOrEmpty(file))
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "-candle-lit.png"),
                        image.Pixels.EncodeToPNG());
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ORDER_CARD_DEMO_RENDER")))
                {
                    arena.PrepareDemoCardRender();
                    using var demo = new RenderImage(1440, 900);
                    RenderPipeline.SubmitRenderRequest(camera,
                        new RenderPipeline.StandardRequest { destination = demo.Target });
                    demo.Read();
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "-demo.png"),
                        demo.Pixels.EncodeToPNG());
                    Debug.Log("ORDER_CARD_DEMO_RENDER_OK");
                }
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ORDER_GIZMO_INSIDE_RENDER")))
                {
                    if(!arena.VerifyGizmoInsideBox(camera))throw new InvalidOperationException("Gizmo overlay fixture failed.");
                    var overlay=Resources.Load<Shader>("OrderGizmo");
                    if(overlay==null||!overlay.isSupported||ShaderUtil.ShaderHasError(overlay))
                        throw new InvalidOperationException("Gizmo overlay shader invalid.");
                    RenderPipeline.SubmitRenderRequest(camera,request);image.Read();
                    File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file),Path.GetFileNameWithoutExtension(file)+"-inside.png"),
                        image.Pixels.EncodeToPNG());
                    Debug.Log("ORDER_GIZMO_INSIDE_RENDER_OK");
                }
                Debug.Log($"ORDER_CANDLE_LIGHTS_OK changed={lightChanges}");
                Debug.Log("ORDER_GIZMO_CARD_RENDER_OK");
                Debug.Log("ORDER_BODY_PICK_OK");
                Debug.Log("ORDER_PROJECTION_RENDER_OK");
                Debug.Log("ORDER_MANA_VOLUME_RENDER_OK");
                Debug.Log("ORDER_GROUND_RENDER_OK");
                Debug.Log("ORDER_FLOATING_CANDLES_MARBLE_OK");
                Debug.Log($"ORDER_URP_RENDER_OK: {SystemInfo.graphicsDeviceType}; blue={blue}, gold={gold}");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        public static void CandleLighting()
        {
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)
                throw new InvalidOperationException("Metal device required.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            using var image=new RenderImage(1440,900);
            var root=new GameObject("Candle lighting check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                var camera=arena.InitializeArena();
                if(!arena.VerifyFloatingCandles()||!arena.VerifyCandleConfiguration(false))
                    throw new InvalidOperationException("Two real, symmetrical unshadowed candles required.");
                var initial=ArenaSimulation.OpeningSnapshot();
                var frames=new[]{initial[0],initial[1],
                    new BodyState(0,new Unity.Mathematics.float3(-3.8f,.84f,-1.0f),Unity.Mathematics.float3.zero,Unity.Mathematics.quaternion.identity,scale:2f),
                    new BodyState(1,new Unity.Mathematics.float3(0,.42f,0),Unity.Mathematics.float3.zero,Unity.Mathematics.quaternion.identity),
                    new BodyState(2,new Unity.Mathematics.float3(3,.42f,1.2f),Unity.Mathematics.float3.zero,Unity.Mathematics.quaternion.identity,shape:BodyShape.Sphere)};
                var trace=new RoundTrace(new[]{frames},0);
                typeof(DuelPrototype).GetMethod("RenderFrame",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)
                    .Invoke(arena,new object[]{trace,0,0});
                var request=new RenderPipeline.StandardRequest{destination=image.Target};
                string file=Environment.GetEnvironmentVariable("ORDER_CAPTURE_PATH");
                Color32[] Render(string name)
                {
                    RenderPipeline.SubmitRenderRequest(camera,request);image.Read();
                    if(!string.IsNullOrEmpty(file))File.WriteAllBytes(file+"-"+name+".png",image.Pixels.EncodeToPNG());
                    return image.Pixels.GetPixels32();
                }
                double MedianRender()
                {
                    var times=new double[7];RenderPipeline.SubmitRenderRequest(camera,request);image.Read();
                    for(int i=0;i<times.Length;i++)
                    {
                        var t=System.Diagnostics.Stopwatch.StartNew();
                        FrameTimingManager.CaptureFrameTimings();
                        RenderPipeline.SubmitRenderRequest(camera,request);image.Read();
                        times[i]=t.Elapsed.TotalMilliseconds;
                    }
                    Array.Sort(times);return times[times.Length/2];
                }
                arena.SetCandleLights(true);arena.SetCandleShadows(false);
                double noShadows=MedianRender();var lit=Render("two-candles");
                var copies=new System.Collections.Generic.List<GameObject>();
                var original=UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
                foreach(var light in original)
                    if(light.type==LightType.Point)
                    {
                        int side=light.transform.position.x<0?-1:1;
                        foreach(var pos in new[]{new Vector3(side*2.8f,2.45f,-1.6f),new Vector3(side*6.1f,2.65f,2.3f)})
                        {
                            var copy=UnityEngine.Object.Instantiate(light.transform.parent.gameObject,root.transform);
                            copy.transform.position=pos;
                            foreach(var l in copy.GetComponentsInChildren<Light>())l.enabled=false;
                            copies.Add(copy);
                        }
                    }
                double sixDecor=MedianRender();
                foreach(var copy in copies)UnityEngine.Object.DestroyImmediate(copy);
                arena.SetCandleShadows(true);
                if(!arena.VerifyCandleConfiguration(true))
                    throw new InvalidOperationException("Low-resolution candle shadows not supported in this renderer.");
                double shadowCost=MedianRender();var shadows=Render("shadows");
                int changed=0,shadowDark=0;
                for(int i=0;i<lit.Length;i++)
                {
                    int delta=(int)lit[i].r+lit[i].g+lit[i].b-shadows[i].r-shadows[i].g-shadows[i].b;
                    if(Mathf.Abs(delta)>8)changed++;
                    if(delta>8)shadowDark++;
                }
                if(shadowDark<200)throw new InvalidOperationException($"Point light shadows not visibly present: {shadowDark} pixels.");
                arena.SetCandleShadows(false);arena.SetCandleLights(false);
                MedianRender();var fallback=Render("fallback");
                int readable=0;
                foreach(var pixel in fallback)if(pixel.r+pixel.g+pixel.b>75)readable++;
                if(readable<10000)throw new InvalidOperationException("Fallback arena lighting too dark.");
                var timing=new FrameTiming[1];
                uint n=FrameTimingManager.GetLatestTimings(1,timing);
                string gpu=n>0&&timing[0].gpuFrameTime>0?$"{timing[0].gpuFrameTime:F2}":"unavailable";
                Debug.Log($"ORDER_CANDLE_LIGHTING_OK device={SystemInfo.graphicsDeviceType} visible=2 point=2 changed={changed} dark={shadowDark} fallback_pixels={readable} median_submit_read_ms_two={noShadows:F2} six_decor={sixDecor:F2} shadows={shadowCost:F2} direct_gpu_ms={gpu}");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }

        public static void GhostFlameWood()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            using var image=new RenderImage(1440,900);
            var root=new GameObject("Ghost, flame and wood check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();var camera=arena.InitializeArena();
                var q=Unity.Mathematics.quaternion.identity;var opening=ArenaSimulation.OpeningSnapshot();
                var box=new BodyState(0,new Unity.Mathematics.float3(-1.5f,.57f,0),default,q,scale:1.4f);
                var sphere=new BodyState(1,new Unity.Mathematics.float3(1,.55f,0),default,q,shape:BodyShape.Sphere);
                var flat=new BodyState(2,new Unity.Mathematics.float3(-.15f,.25f,1),default,q,aspect:new Unity.Mathematics.float3(1.35f,.55f,.8f));
                var trace=new RoundTrace();
                trace.Add(new[]{opening[0],opening[1],box,sphere,flat});
                trace.Add(new[]{opening[0],opening[1],box.With(position:box.Position+new Unity.Mathematics.float3(1,1,0)),sphere.With(position:sphere.Position+new Unity.Mathematics.float3(.8f,.8f,0)),flat});
                trace.Finish(0);
                var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                typeof(DuelPrototype).GetMethod("RenderFrame",flags).Invoke(arena,new object[]{trace,0,0});
                typeof(DuelPrototype).GetField("renderedFrame",flags).SetValue(arena,0);
                var show=typeof(DuelPrototype).GetMethod("RenderTrajectoryGhosts",flags);
                var hide=typeof(DuelPrototype).GetMethod("HideTrajectoryGhosts",flags);
                var request=new RenderPipeline.StandardRequest{destination=image.Target};
                string basepath=Environment.GetEnvironmentVariable("ORDER_CAPTURE_PATH");
                void Capture(string suffix)
                {
                    for(int i=0;i<3;i++){RenderPipeline.SubmitRenderRequest(camera,request);image.Read();}
                    if(!string.IsNullOrEmpty(basepath))File.WriteAllBytes(basepath+"-"+suffix+".png",image.Pixels.EncodeToPNG());
                }
                show.Invoke(arena,new object[]{trace,1});Capture("ghost");
                var on=image.Pixels.GetPixels32();
                hide.Invoke(arena,null);Capture("normal");var off=image.Pixels.GetPixels32();
                int changed=0;for(int i=0;i<on.Length;i++)if(Mathf.Abs(on[i].r-off[i].r)+Mathf.Abs(on[i].g-off[i].g)+Mathf.Abs(on[i].b-off[i].b)>8)changed++;
                if(changed<100)throw new InvalidOperationException("Ghost not visible.");
                if(!arena.VerifyTrajectoryGhosts())throw new InvalidOperationException("Ghost reuse test failed.");
                camera.orthographic=false;camera.fieldOfView=38;
                camera.transform.position=new Vector3(-4.5f,3.5f,-1.3f);camera.transform.LookAt(new Vector3(-4,3.18f,0));
                Capture("candle-close");
                camera.transform.position=new Vector3(-3.1f,2.3f,-3.1f);camera.transform.LookAt(new Vector3(-.85f,.55f,0));Capture("wood-three-faces");
                camera.transform.position=new Vector3(-4.0f,1.0f,.1f);camera.transform.LookAt(new Vector3(-1.5f,.55f,0));Capture("wood-x");
                camera.transform.position=new Vector3(-1.5f,1.0f,-2.6f);camera.transform.LookAt(new Vector3(-1.5f,.55f,0));Capture("wood-z");
                Debug.Log($"ORDER_GHOST_FLAME_WOOD_METAL_OK pixels={changed}");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }
        public static void WoodMaterial()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            using var image=new RenderImage(1440,900);
            var root=new GameObject("Close wood render");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();var camera=arena.InitializeArena();
                var q=Unity.Mathematics.quaternion.identity;
                var scene=ArenaSimulation.OpeningSnapshot();
                var boxes=new[]{scene[0],scene[1],new BodyState(0,new Unity.Mathematics.float3(-1.5f,.57f,0),default,q,scale:1.4f),
                    new BodyState(2,new Unity.Mathematics.float3(-.15f,.25f,0),default,q,scale:1f,aspect:new Unity.Mathematics.float3(1.35f,.55f,.8f))};
                var trace=new RoundTrace(new[]{boxes},0);
                typeof(DuelPrototype).GetMethod("RenderFrame",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(arena,new object[]{trace,0,0});
                camera.orthographic=false;camera.fieldOfView=40;
                camera.transform.position=new Vector3(-3.1f,2.3f,-3.1f);
                camera.transform.LookAt(new Vector3(-.85f,.55f,0));
                var request=new RenderPipeline.StandardRequest{destination=image.Target};
                for(int i=0;i<3;i++){RenderPipeline.SubmitRenderRequest(camera,request);image.Read();}
                string path=Environment.GetEnvironmentVariable("ORDER_CAPTURE_PATH");
                if(!string.IsNullOrEmpty(path))File.WriteAllBytes(path,image.Pixels.EncodeToPNG());
                var shader=Resources.Load<Shader>("OrderArena");
                if(shader==null||!shader.isSupported||ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("Wood shader invalid.");
                Debug.Log("ORDER_WOOD_CLOSE_METAL_OK");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }

        public static void PhysicalGlass()
        {
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)
                throw new InvalidOperationException("Metal render device required.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            using var image=new RenderImage();
            var root=new GameObject("Physical Glass render check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                var camera=arena.InitializeArena();
                var initial=ArenaSimulation.OpeningSnapshot();
                var projectile=new BodyState(1,SpellModel.Vial(1)+new Unity.Mathematics.float3(.73f,.15f,0),
                    new Unity.Mathematics.float3(-6,0,0),Unity.Mathematics.quaternion.identity);
                var trace=ArenaSimulation.Evaluate(new[]{initial[0],initial[1],projectile},Array.Empty<Lane>());
                var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                var render=typeof(DuelPrototype).GetMethod("RenderFrame",flags);
                var glass=(System.Collections.Generic.Dictionary<int,GameObject>)typeof(DuelPrototype).GetField("glassModels",flags).GetValue(arena);
                var vials=(GameObject[])typeof(DuelPrototype).GetField("vials",flags).GetValue(arena);
                var vapor=(GameObject[])typeof(DuelPrototype).GetField("vaporModels",flags).GetValue(arena);
                var request=new RenderPipeline.StandardRequest{destination=image.Target};
                string path=Environment.GetEnvironmentVariable("ORDER_CAPTURE_PATH");
                void Capture(int frame,string suffix)
                {
                    render.Invoke(arena,new object[]{trace,frame,trace.VisualBrokenMaskAt(frame)});
                    RenderPipeline.SubmitRenderRequest(camera,request);image.Read();
                    if(!string.IsNullOrEmpty(path))File.WriteAllBytes(path+"-"+suffix+".png",image.Pixels.EncodeToPNG());
                }
                Capture(trace.DecisionTick-1,"before");
                if(!vials[0].activeSelf||!vials[1].activeSelf)throw new InvalidOperationException("Initial vials not visible.");
                Capture(trace.DecisionTick,"after");
                if(vapor[1]==null||!vapor[1].activeSelf)throw new InvalidOperationException("Released mana vapor missing.");
                var source=System.Linq.Enumerable.First(trace.Frames[trace.DecisionTick-1],b=>b.Id==SpellModel.VialId(1));
                var expected=DuelPrototype.ManaColor(1,Unity.Mathematics.math.length(source.Velocity));
                if(vapor[1].GetComponent<MeshRenderer>().sharedMaterial.GetColor("_Tint")!=expected||
                    DuelPrototype.ManaColor(0,ArenaSimulation.DirectBreakSpeed)!=new Color(.88f,.085f,.035f)||
                    DuelPrototype.ManaColor(0,0).b<.9f||DuelPrototype.ManaColor(1,0).r<.99f)
                    throw new InvalidOperationException("Vapor palette continuity failed.");
                if(vials[1].activeSelf||System.Linq.Enumerable.Count(glass.Values,o=>o.activeSelf)!=GlassShards.Count)throw new InvalidOperationException("Physical fragments not rendered.");
                foreach(var body in trace.Frames[trace.DecisionTick])
                    if(GlassShards.IsShard(body.Id))
                    {
                        var model=glass[body.Id];
                        if(!model.activeSelf||Vector3.Distance(model.transform.position,
                            new Vector3(body.Position.x,body.Position.y,body.Position.z))>.001f)
                            throw new InvalidOperationException("Shard visual must match the recorded transform.");
                    }
                Capture(trace.DecisionTick+20,"motion");
                var vaporOn=image.Pixels.GetPixels32();
                vapor[1].SetActive(false);RenderPipeline.SubmitRenderRequest(camera,request);image.Read();
                var vaporOff=image.Pixels.GetPixels32();
                int vaporPixels=0;
                for(int i=0;i<vaporOn.Length;i++)if(Mathf.Abs(vaporOn[i].r-vaporOff[i].r)+Mathf.Abs(vaporOn[i].g-vaporOff[i].g)+Mathf.Abs(vaporOn[i].b-vaporOff[i].b)>8)vaporPixels++;
                if(vaporPixels<100)throw new InvalidOperationException("Vapor not visibly rendered.");
                Debug.Log($"ORDER_MANA_VAPOR_RENDER_OK pixels={vaporPixels}");
                Capture(trace.DecisionTick+90,"settle");
                Capture(trace.DecisionTick+110,"dispersed");
                if(vapor[1].activeSelf)throw new InvalidOperationException("Vapor did not disperse.");
                Capture(0,"rewind");
                if(vapor[1].activeSelf)throw new InvalidOperationException("Vapor visible before break.");
                foreach(var pair in glass)if(pair.Value.activeSelf)throw new InvalidOperationException("Shard remains before break.");
                if(!vials[1].activeSelf)throw new InvalidOperationException("Rewind did not restore intact vial.");
                Debug.Log($"ORDER_PHYSICAL_GLASS_RENDER_OK: {SystemInfo.graphicsDeviceType} prepared={glass.Count} perVial={GlassShards.Count} rewind=true");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
        }

        private sealed class RenderImage : IDisposable
        {
            public readonly RenderTexture Target;
            public readonly Texture2D Pixels;
            public RenderImage(int width = 1600, int height = 1000)
            {
                Target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                Pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            }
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
