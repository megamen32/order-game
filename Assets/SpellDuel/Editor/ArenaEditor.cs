using System;
using System.Collections.Generic;
using System.Linq;
using math=Unity.Mathematics.math;
using float3=Unity.Mathematics.float3;
using quaternion=Unity.Mathematics.quaternion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SpellDuel
{
    internal static class ArenaEditor
    {
        private const string ScenePath = "Assets/SpellDuel/Arena.unity";

        [MenuItem("Spell Duel/Open Arena")]
        public static void OpenArena()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            else
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        // Unity -batchmode -nographics -projectPath ... -executeMethod SpellDuel.ArenaEditor.Smoke -quit
        [Serializable] private sealed class OnlineSmokeVersion
        {
            public int protocol=2;
            public string engineVersion=SandboxPresets.EngineVersion,physicsVersion=SandboxPresets.PhysicsVersion;
        }
        [Serializable] private sealed class OnlineSmokeJoin
        {
            public string token;
            public int side;
            public DuelPrototype.OnlineRoomState state;
        }
        [Serializable] private sealed class OnlineSmokeTurn
        {
            public int revision;
            public string scenario;
        }
        private static string OnlineSmokeHttp(string method,string url,string body=null,string token=null)
        {
            using var request=new UnityEngine.Networking.UnityWebRequest(url,method);
            request.downloadHandler=new UnityEngine.Networking.DownloadHandlerBuffer();
            request.timeout=6;
            if(body!=null)
            {
                request.uploadHandler=new UnityEngine.Networking.UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(body));
                request.SetRequestHeader("Content-Type","application/json");
            }
            if(token!=null)request.SetRequestHeader("Authorization","Bearer "+token);
            var pending=request.SendWebRequest();
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!pending.isDone&&watch.Elapsed.TotalSeconds<8)System.Threading.Thread.Sleep(10);
            Require(pending.isDone&&request.result==UnityEngine.Networking.UnityWebRequest.Result.Success,
                "Local test service HTTP request failed: "+request.responseCode);
            return request.downloadHandler.text;
        }
        public static void OnlineNetworkSmoke()
        {
            var baseUrl=Environment.GetEnvironmentVariable("ORDER_ONLINE_TEST_URL");
            Require(DuelPrototype.TryOnlineBase(baseUrl,out var server),"Only local editor or HTTPS endpoint.");
            string body=JsonUtility.ToJson(new OnlineSmokeVersion());
            var a=JsonUtility.FromJson<OnlineSmokeJoin>(OnlineSmokeHttp("POST",server+"/v1/rooms",body));
            Require(a!=null&&a.side==-1&&a.state.status=="waiting","Created room.");
            var path=server+"/v1/rooms/"+a.state.code;
            var b=JsonUtility.FromJson<OnlineSmokeJoin>(OnlineSmokeHttp("POST",path+"/join",body));
            Require(b!=null&&b.side==1&&b.state.activeSide==0&&DuelPrototype.CanPlanOnline(b.state,-1)&&DuelPrototype.CanPlanOnline(b.state,1),"Both seats plan immediately.");
            string Encode(int side,CardKind kind)=>SandboxPresets.Encode(new SandboxPresets.Scenario("Online",
                new[]{new Lane(side,0,new[]{new Card(kind),new Card(CardKind.Push)})},0));
            var turnA=JsonUtility.ToJson(new OnlineSmokeTurn{revision=b.state.revision,scenario=Encode(-1,CardKind.CreateCube)});
            var afterA=JsonUtility.FromJson<DuelPrototype.OnlineRoomState>(OnlineSmokeHttp("POST",path+"/turn",turnA,a.token));
            Require(afterA.activeSide==0&&afterA.blueReady&&!afterA.amberReady&&
                string.IsNullOrEmpty(afterA.blue)&&string.IsNullOrEmpty(afterA.amber)&&afterA.deadlineUnixMs==b.state.deadlineUnixMs&&
                !DuelPrototype.CanPlanOnline(afterA,-1)&&DuelPrototype.CanPlanOnline(afterA,1),"Commit stays hidden; second seat keeps the same deadline.");
            var turnB=JsonUtility.ToJson(new OnlineSmokeTurn{revision=b.state.revision,scenario=Encode(1,CardKind.CreateWater)});
            var afterB=JsonUtility.FromJson<DuelPrototype.OnlineRoomState>(OnlineSmokeHttp("POST",path+"/turn",turnB,b.token));
            var other=JsonUtility.FromJson<DuelPrototype.OnlineRoomState>(OnlineSmokeHttp("GET",path,null,a.token));
            Require(afterB.status=="finished"&&afterB.transcriptHash==other.transcriptHash&&
                DuelPrototype.TryOnlineSide(other.blue,-1,out _)&&DuelPrototype.TryOnlineSide(other.amber,1,out _),
                "Both Unity clients receive and decode the same finished transcript.");
            Debug.Log("ORDER_ONLINE_NETWORK_OK");
        }

        public static void OnlineCardRevealSmoke()
        {
            foreach(int side in new[]{-1,1})
            {
                var root=new GameObject("Online card reveal check");
                try{var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                    Require(arena.VerifyOnlineCardReveal(side),"Both full card rows visible after simultaneous first resolution; hidden until both confirm.");}
                finally{UnityEngine.Object.DestroyImmediate(root);}
            }
            Debug.Log("ORDER_ONLINE_CARD_REVEAL_OK");
        }

        public static void SimpleOpponentSmoke()
        {
            var attack=SimpleOpponent.Attack(-1);
            Require(attack.Whites.Any(c=>c.Kind==CardKind.Push&&c.Black==Modifier.AimAtVial),"AI uses normal aimed push.");
            var incoming=new BodyState(0,new float3(2.2f,1.3f,.2f),new float3(8,0,0),quaternion.identity);
            Require(SimpleOpponent.Incoming(new[]{incoming},30,1,out var threat),"Incoming opponent projectile detected.");
            Require(!SimpleOpponent.Incoming(new[]{incoming.With(velocity:new float3(-8,0,0))},30,1,out _),"Retreat is not a threat.");
            Require(!SimpleOpponent.Incoming(new[]{incoming.With(id:1)},30,1,out _),"Friendly projectile is not a threat.");
            var defend=SimpleOpponent.Plan(1,threat);
            Require(defend.Length==2&&defend[1].Whites.Any(c=>c.Kind==CardKind.Reflect)&&SpellFunctions.ValidLayout(defend),"Attack plus legal reflective shield.");
            var opening=ArenaSimulation.OpeningSnapshot();
            var baseline=ArenaSimulation.Evaluate(opening,new[]{attack});
            SimpleOpponent.Threat? live=null;
            for(int i=0;i<baseline.Frames.Count;i++)if(SimpleOpponent.Incoming(baseline.Frames[i],i,1,out var found)){live=found;break;}
            Require(live.HasValue,"Real aimed shot reaches defensive corridor.");
            var shield=SimpleOpponent.Shield(1,live.Value);
            var protectedTrace=ArenaSimulation.Evaluate(opening,new[]{attack,shield});
            Debug.Log($"ORDER_AI_PHYSICS baseline={baseline.BrokenVials} shield={protectedTrace.BrokenVials} tick={live.Value.Tick}");
            Require((baseline.BrokenVials&2)!=0&&(protectedTrace.BrokenVials&2)==0,"Real shield protects amber vial from representative aimed attack.");
            var combined=ArenaSimulation.Evaluate(opening,new[]{attack}.Concat(SimpleOpponent.Plan(1,live)).ToArray());
            Debug.Log($"ORDER_AI_COMBINED verd={combined.BrokenVials}");
            Require(SimpleOpponent.Protected(combined,1),"AI can attack and protect its vial in one composition.");
            Require(!SimpleOpponent.Protected(baseline,1),"Enemy-only losing trajectory cannot authorize AI handoff.");
            var draw=ArenaSimulation.Evaluate(opening,Array.Empty<Lane>());
            Require(SimpleOpponent.Protected(draw,1)&&!SimpleOpponent.Wins(draw,1),
                "Both vials intact requires offensive search, not early victory handoff.");
            using(var incomplete=ArenaSimulation.Begin(opening,new[]{attack,shield}))
                Require(!SimpleOpponent.Protected(incomplete.Trace,1),"An incomplete combined trace cannot authorize AI handoff.");
            var stock=new int[Enum.GetValues(typeof(CardKind)).Length];
            stock[(int)CardKind.CreateCube]=2;stock[(int)CardKind.Push]=1;
            var dealtPlan=SimpleOpponent.FitTemplateToStock(defend,stock);
            Require(SimpleOpponent.CandidateFitsStock(dealtPlan,stock)&&
                dealtPlan.SelectMany(l=>l.Whites).Count(c=>c.Kind==CardKind.CreateCube)==2&&
                !dealtPlan.SelectMany(l=>l.Whites).Any(c=>c.Kind==CardKind.Reflect),
                "Random-hand AI adapts tactics to owned cards before simulation.");
            var root=new GameObject("Built-in opponent check");
            try{var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                Require(arena.VerifyBuiltinAi(),"Built-in bot reevaluates changed boards and never claims a losing defense is safe.");
                Require(arena.VerifyBuiltinAiSearchesOnDraw(),"A completed safe draw with legal alternatives continues attacking.");}
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_SIMPLE_OPPONENT_OK");
        }

        public static void NewOpponentChecks()
        {
            OnlineCardRevealSmoke();
            SimpleOpponentSmoke();
        }

        public static void WebRuntimeUxSmoke()
        {
            const string preview="https://18780-server-100-oh2iwb2mqcm2.t.gptadmin.bezrabotnyi.com";
            Require(DuelPrototype.DefaultOnlineEndpoint(preview+"/","https://order.bezrabotnyi.com")==preview,"Preview defaults to its own public API even with a saved old address.");
            Require(DuelPrototype.DefaultOnlineEndpoint("https://spellduel.bezrabotnyi.com/","")=="https://order.bezrabotnyi.com","Permanent web origin keeps the canonical API.");
            Require(DuelPrototype.BrowserSafeGlyphText("□○→−↓↑↻")=="[]O->-v^R","All missing browser icons have visible ASCII fallbacks.");
            Require(DuelPrototype.PaletteCard(0)==CardKind.CreateCube&&DuelPrototype.PaletteCard(1)==CardKind.CreateSphere&&DuelPrototype.PaletteCard(2)==CardKind.CreateWater&&DuelPrototype.PaletteCard(3)==CardKind.CreateIce,"All four creators must appear on the main palette.");
            Debug.Log("ORDER_WEB_RUNTIME_UX_OK");
        }

        public static void OnlineDirectorySmoke()
        {
            var rows=DuelPrototype.ParseRoomDirectory("{\"rooms\":[{\"code\":\"ABC123DEF0\",\"name\":\"Дуэль\",\"players\":1,\"capacity\":2},{\"code\":\"BAD\",\"name\":\"Invalid\",\"players\":1,\"capacity\":2},{\"code\":\"ABC123DEF1\",\"name\":\"Full\",\"players\":2,\"capacity\":2}]}");
            Require(rows.Length==1&&rows[0].code=="ABC123DEF0"&&rows[0].name=="Дуэль","Only valid available room rows should be shown.");
            Require(DuelPrototype.ParseRoomDirectory("{\"rooms\":[]}").Length==0,"Empty directory should be usable.");
            Debug.Log("ORDER_ONLINE_DIRECTORY_OK");
        }

        public static void OnlineProtocolSmoke()
        {
            var blue=new Lane(-1,0,new[]{new Card(CardKind.CreateCube),new Card(CardKind.Push)});
            var amber=new Lane(1,0,new[]{new Card(CardKind.CreateWater),new Card(CardKind.Chill)});
            var a=SandboxPresets.Encode(new SandboxPresets.Scenario("Online",new[]{blue},0));
            var b=SandboxPresets.Encode(new SandboxPresets.Scenario("Online",new[]{amber},0));
            Require(DuelPrototype.OnlineCodeValid("ABC123DEF0")&&!DuelPrototype.OnlineCodeValid("ABCDEF"),"Room code format.");
            Require(DuelPrototype.TryOnlineSide(a,-1,out var left)&&left.Length==1,"Blue packet must decode.");
            Require(DuelPrototype.TryOnlineSide(b,1,out var right)&&right.Length==1,"Amber packet must decode.");
            Require(!DuelPrototype.TryOnlineSide(a,1,out _)&&!DuelPrototype.TryOnlineSide(b,-1,out _),"Opponent packet must be rejected.");
            Require(DuelPrototype.TryOnlineBase("https://order.bezrabotnyi.com",out _)&&!DuelPrototype.TryOnlineBase("https://user:secret@example.com",out _),"Only valid credential-free HTTPS endpoint.");
            var trace=ArenaSimulation.Evaluate(Array.Empty<BodyState>(),new[]{left[0],right[0]});
            var repeat=ArenaSimulation.Evaluate(Array.Empty<BodyState>(),new[]{left[0],right[0]});
            Require(trace.Frames.Count==repeat.Frames.Count&&trace.Frames.Zip(repeat.Frames,(x,y)=>x.SequenceEqual(y)).All(x=>x),"Decoded transcript repeats.");
            Debug.Log("ORDER_ONLINE_PROTOCOL_OK");
        }

        public static void OnlineLoopbackPreviewSmoke()
        {
            const string local="http://127.0.0.1:18180",other="http://127.0.0.1:18181",production="https://spellduel.bezrabotnyi.com/";
            Require(DuelPrototype.TryOnlineBaseForPage(local,local+"/index.html",false,true,out var accepted)&&accepted==local,"Exact browser loopback origin permitted for preview only.");
            Require(!DuelPrototype.TryOnlineBaseForPage(other,local,false,true,out _)&&!DuelPrototype.TryOnlineBaseForPage(local,production,false,true,out _)&&!DuelPrototype.TryOnlineBaseForPage("http://192.168.1.2:18180",local,false,true,out _),"Production, other ports and LAN HTTP remain denied.");
            Require(!DuelPrototype.TryOnlineBaseForPage(local+"/v1",local,false,true,out _)&&!DuelPrototype.TryOnlineBaseForPage(local+"?bad=1",local,false,true,out _),"Preview only accepts exact authority, no endpoint path or query.");
            Require(DuelPrototype.TryOnlineBaseForPage("https://order.bezrabotnyi.com",production,false,false,out _)&&DuelPrototype.DefaultOnlineEndpointForPage(local+"/index.html","https://order.bezrabotnyi.com",true)==local,"Local preview defaults itself without changing production HTTPS.");
            Require(!DuelPrototype.TryOnlineBaseForPage(local,local,false,false,out _)&&DuelPrototype.DefaultOnlineEndpointForPage(local,"https://order.bezrabotnyi.com",false)=="https://order.bezrabotnyi.com","Release compile path never allows loopback HTTP.");
            Debug.Log("ORDER_ONLINE_LOOPBACK_PREVIEW_OK");
        }

        public static void OnlineAiInviteSmoke()
        {
            var room="ABC123DEF0";var proof=new string('A',43);
            Require(OnlineAiGrantContract.CanInvite("waiting",-1,room)&&!OnlineAiGrantContract.CanInvite("waiting",1,room)&&!OnlineAiGrantContract.CanInvite("planning",-1,room),"Only waiting host may invite.");
            string current="";
            Require(OnlineAiGrantContract.TryApplyChallenge(proof,ref current)&&current==proof&&!OnlineAiGrantContract.TryApplyChallenge(null,ref current)&&current==proof,"Browser prompt accepts valid input and preserves on cancel.");
            Require(OnlineAiGrantContract.TryIssue(proof,out var request),"Valid challenge should issue explicit confirmation DTO.");
            var json=JsonUtility.ToJson(request);
            Require(json.Contains("\"confirm\":true")&&json.Contains("\"side\":1")&&json.Contains("\"sessionChallenge\"")&&!json.Contains("token"),"Grant request JSON contains explicit confirmation, not bearer.");
            var reply=JsonUtility.FromJson<OnlineAiGrantReply>("{\"roomCode\":\""+room+"\",\"grant\":\""+proof+"\",\"side\":1,\"serverTimeUnixMs\":10000,\"expiresUnixMs\":130000}");
            Require(OnlineAiGrantContract.TryShare(reply,room,out var share,out var seconds)&&seconds==120&&OnlineAiGrantContract.ShareValid(share),"Use server relative expiration and only typed share envelope.");
            Require(!OnlineAiGrantContract.TryShare(reply,"ABC123DEF1",out _,out _)&&!OnlineAiGrantContract.ShareValid(proof),"Never copy a raw bearer nor mismatched room response.");
            Require(JsonUtility.FromJson<OnlineAiGrantRevokeReply>("{\"revoked\":true}").revoked,"Revoke response acknowledged.");
            Debug.Log("ORDER_ONLINE_AI_INVITE_OK");
        }

        public static void MobileHudWidthSmoke()
        {
            // iPhone screenshot: 1536x710 landscape. Use the same logical
            // height as the live IMGUI scale, with conservative safe insets.
            float scale=710f/730f,width=1536f/scale,height=730f;
            float desktop=DuelPrototype.HudHorizontalMargin(width,false,0);
            float safe=56f/scale,mobile=DuelPrototype.HudHorizontalMargin(width,true,safe);
            Require(width-2*desktop==1150f,"Desktop retains its original width cap.");
            Require(mobile>=safe && (width-2*mobile)/width>.89f,"Wide iPhone uses its safe landscape width.");
            Require(DuelPrototype.HudHorizontalMargin(width,true,0)<mobile,"No-notch displays need only minimal margins.");
            var blue=DuelPrototype.FlatSidePanelForLayout(width,height,0,2,12,mobile,true);
            var amber=DuelPrototype.FlatSidePanelForLayout(width,height,1,2,12,mobile,true);
            Require(blue.xMin>=safe && amber.xMax<=width-safe && blue.xMax+100f<amber.xMin,
                "Both phone card panels remain inside safe area without overlapping.");
            Require(blue.width>468f,"A longer mobile chain uses newly available width.");
            var camera=DuelPrototype.CameraControlsRect(mobile,width-2*mobile);
            Require(camera.xMax<=width-safe && camera.xMin>=safe,"Camera buttons stay inside safe area.");
            Debug.Log("ORDER_MOBILE_HUD_WIDTH_OK");
        }

        public static void WaterIceSmoke()
        {
            int root=new SpellContext(-1,0).ObjectId;
            var make=new Lane(-1,0,new[]{new Card(CardKind.CreateWater,aimOffset:new float3(0,1.2f,0))});
            var water=SpellModel.Compose(Array.Empty<BodyState>(),new[]{make});
            Require(water.Length==WaterPhysics.InitialCount&&water.All(b=>b.Shape==BodyShape.WaterDroplet&&SpellModel.RootId(b.Id)==root),
                "One water card creates a bounded group of real physical droplets.");
            Require(math.abs(water.Sum(b=>b.Mass)-1f)<.0001f&&math.abs(water.Sum(b=>b.Scale*b.Scale*b.Scale)-1f)<.0001f,
                "Water creation preserves total mass and sphere volume.");
            var a=new float3(0,0,0);var b=new float3(.6f,0,0);
            var force=WaterPhysics.Cohesion(a,b,float3.zero,float3.zero,.2f,.2f,false,.15f,.15f);
            var reverse=WaterPhysics.Cohesion(b,a,float3.zero,float3.zero,.2f,.2f,false,.15f,.15f);
            Require(force.x>0&&math.length(force+reverse)<.0001f,"Fluid cohesion is symmetric and momentum-preserving.");
            Require(WaterPhysics.Cohesion(a,new float3(9,0,0),float3.zero,float3.zero,.2f,.2f,false,.15f,.15f).Equals(float3.zero),
                "Distant droplets are not pulled together from across the arena.");

            var cooling=new Lane(-1,0,new[]{new Card(CardKind.Chill,strength:4f,duration:1f)});
            var frozen=ArenaSimulation.Evaluate(water,new[]{cooling});
            Require(frozen.Frames.Any(frame=>frame.Any(x=>x.Shape==BodyShape.IceDroplet)),
                "Cooling must change the collider phase to ice in the recorded physics.");
            var ice=SpellModel.Compose(Array.Empty<BodyState>(),new[]{new Lane(-1,0,new[]{new Card(CardKind.CreateIce,aimOffset:new float3(0,1.2f,0))})});
            Require(ice.All(x=>x.Shape==BodyShape.IceDroplet),"Ice creation must start solid.");
            var fire=new Lane(-1,0,new[]{new Card(CardKind.Fire,strength:4f,duration:2f)});
            var thawed=ArenaSimulation.Evaluate(ice,new[]{fire});
            var repeated=ArenaSimulation.Evaluate(ice,new[]{fire});
            Require(thawed.Frames.Any(frame=>frame.Any(x=>x.Shape==BodyShape.WaterDroplet)),"Heating ice must melt it.");
            Require(thawed.Frames.Count==repeated.Frames.Count&&thawed.Frames.Zip(repeated.Frames,(l,r)=>l.SequenceEqual(r)).All(x=>x),
                "Phase transition and its collider rebuild must replay identically.");

            var mesh=new UnityEngine.Mesh();var secondMesh=new UnityEngine.Mesh();
            try
            {
                FluidSurface.Build(water,mesh);FluidSurface.Build(water,secondMesh);
                Require(mesh.vertexCount>0&&mesh.triangles.Length>0&&mesh.vertices.SequenceEqual(secondMesh.vertices),
                    "The visible metaball surface is a deterministic function of recorded droplets.");
            }
            finally{UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(secondMesh);}

            var center=water[0].Position;
            for(int i=0;i<water.Length;i++)
                water[i]=water[i].With(position:water[i].Position-center+new float3(-2,1.8f,0),
                    velocity:new float3(5,0,0));
            int obstacleId=new SpellContext(1,1).ObjectId;
            var obstacle=new BodyState(obstacleId,new float3(-.25f,1.8f,0),float3.zero,quaternion.identity,
                scale:.28f,mass:8f);
            var flow=ArenaSimulation.Evaluate(water.Concat(new[]{obstacle}).ToArray(),Array.Empty<Lane>(),captureContacts:true);
            Debug.Log($"ORDER_FLOW_DIAG frames={flow.Frames.Count} contacts={flow.Contacts.Count()} bounds={string.Join(";",flow.Frames.Where((_,i)=>i%20==0).Take(20).Select(frame=>{var drops=frame.Where(x=>WaterPhysics.IsLiquid(x.Shape)).ToArray();return drops.Length==0?"empty":$"{drops.Min(x=>x.Position.x):F2}/{drops.Max(x=>x.Position.x):F2}/{drops.Max(x=>x.Position.y):F2}";}))}");
            Require(flow.Frames.Any(frame=>frame.Any(x=>WaterPhysics.IsLiquid(x.Shape)&&x.Position.x>.2f)),
                "Water particles must move around a small obstacle, not stop as a single rigid sphere.");
            Require(flow.Contacts.Any(hit=>(SpellModel.RootId(hit.BodyA)==root&&hit.BodyB==obstacleId)||
                    (SpellModel.RootId(hit.BodyB)==root&&hit.BodyA==obstacleId)),
                "Flow must retain actual physical obstacle contacts.");
            Debug.Log("ORDER_WATER_ICE_SMOKE_OK");
        }

        public static void MaterialDamageSmoke()
        {
            var wood=MaterialCondition.Intact;
            Require(MaterialDamage.Impact(ArenaMaterial.Wood,1,1,1f)==0f,
                "Gentle impacts must not damage the material.");
            Require(MaterialDamage.Impact(ArenaMaterial.Wood,1,1,40f)>=1f,
                "A sufficiently strong normal impact breaks wood.");
            Require(MaterialDamage.Impact(ArenaMaterial.Stone,1,1,12f)<MaterialDamage.Impact(ArenaMaterial.Wood,1,1,12f),
                "Stone must resist the same impact better.");
            for(int i=0;i<120;i++)wood=MaterialDamage.Advance(ArenaMaterial.Wood,wood,2f,0f,0f,1f/120f);
            Require(MaterialDamage.Burning(ArenaMaterial.Wood,wood)&&wood.Integrity<1f,
                "Ignition and damage must use accumulated recorded heat.");
            for(int i=0;i<120;i++)wood=MaterialDamage.Advance(ArenaMaterial.Wood,wood,0f,4f,0f,1f/120f);
            Require(!MaterialDamage.Burning(ArenaMaterial.Wood,wood)&&wood.Heat<1f,
                "Cooling must extinguish wood without restoring lost integrity.");

            int idA=new SpellContext(-1,0).ObjectId,idB=new SpellContext(1,0).ObjectId;
            var a=new BodyState(idA,new float3(-2,.42f,0),float3.zero,quaternion.identity);
            var b=new BodyState(idB,new float3(-.8f,.42f,0),float3.zero,quaternion.identity,shape:BodyShape.Sphere);
            var lanes=new[]{new Lane(-1,0,new[]{new Card(CardKind.Fire,strength:3f,duration:1f)})};
            var first=ArenaSimulation.Evaluate(new[]{a,b},lanes);
            var second=ArenaSimulation.Evaluate(new[]{a,b},lanes);
            Require(first.Frames.Count==second.Frames.Count&&first.Frames.Zip(second.Frames,
                (left,right)=>left.SequenceEqual(right)).All(x=>x),"Thermal replay must reproduce every recorded value.");
            Require(first.Frames.Any(frame=>frame.Any(body=>body.Id==idB&&body.Condition.Heat>.01f)),
                "Fire must heat a nearby different material.");
            Require(first.Frames.Any(frame=>frame.Any(body=>body.Id==idA&&body.Condition.Integrity<1f)),
                "Burning must reduce integrity in the physical trace.");

            var left=new BodyState(idA,new float3(-1.3f,1.3f,0),new float3(35f,0,0),quaternion.identity);
            var right=new BodyState(idB,new float3(1.3f,1.3f,0),new float3(-35f,0,0),quaternion.identity);
            var strike=ArenaSimulation.Evaluate(new[]{left,right},Array.Empty<Lane>());
            Require(strike.Frames.Any(frame=>frame.Count<2),"High-energy impact must remove broken bodies from the actual physical world.");
            Debug.Log("ORDER_MATERIAL_DAMAGE_SMOKE_OK");
        }

        public static void Smoke()
        {
            VerifyGraphics();
            MaterialDamageSmoke();
            WaterIceSmoke();
            MobileHudWidthSmoke();
            ReplayKeysSmoke();
            ParameterInputSmoke();
            GizmoWoodNudgeSmoke();
            CameraPanSmoke();
            BodyLayoutSmoke();
            CompactHudSmoke();
            CardNamesSmoke();
            ScrollRowsSmoke();
            SandboxPresetsSmoke();
            MatchArchiveSmoke.Run();
            LiveGizmoPreviewSmoke();
            CardTimingSmoke();
            TrajectorySmoke();
            PauseMenuSmoke();
            LocalTurnSmoke();
            AiTurnSmoke();
            LazyReplaySmoke();
            DragRemovalSmoke();
            CreatorPlacementSmoke();
            TimedAppendSmoke();
            GroundSmoke();
            SpawnSpaceSmoke();
            DirectImpactSmoke();
            SplitMomentumSmoke();
            OwnHalfSmoke();
            ScenarioRunnerSmoke();
            float fullscreenScale = DuelPrototype.ArenaRenderScale(2992, 1876);
            Require(Mathf.Approximately(DuelPrototype.ArenaRenderScale(1440, 900), 1f) &&
                    Mathf.Approximately(DuelPrototype.ArenaRenderScale(1440, 900, true), .80f) &&
                    fullscreenScale > .47f && fullscreenScale < .50f,
                "Retina fullscreen must use a bounded world render resolution.");

            // Margins exactly cover regions outside the camera clear at both normal and Retina scale.
            foreach (var size in new[] { new Vector2(1120, 730), new Vector2(2400, 1500) })
            {
                var (upper, lower) = DuelPrototype.HudClearBands(size.x, size.y, new Rect(0, .20f, 1, .75f));
                Require(Mathf.Abs(upper.height - size.y * .05f) < .001f &&
                        Mathf.Abs(lower.y - size.y * .80f) < .001f &&
                        Mathf.Abs(lower.yMax - size.y) < .001f &&
                        upper.width == size.x && lower.width == size.x,
                    "HUD must erase only camera-excluded top and bottom margins.");
            }

            var opening = ArenaSimulation.OpeningSnapshot();
            using (var shape = ArenaSimulation.VialCollider())
            {
                var neckGap = new Unity.Physics.PointDistanceInput
                {
                    Position = new Unity.Mathematics.float3(.24f, .32f, 0), MaxDistance = .3f,
                    Filter = Unity.Physics.CollisionFilter.Default
                };
                var waist = new Unity.Physics.PointDistanceInput
                {
                    Position = new Unity.Mathematics.float3(.277f, 0, 0), MaxDistance = .1f,
                    Filter = Unity.Physics.CollisionFilter.Default
                };
                Require(shape.Value.CalculateDistance(neckGap, out var a) && a.Distance > .07f &&
                        shape.Value.CalculateDistance(waist, out var b) && b.Distance < .025f,
                    "The visible glass neck has real empty space, while the waist remains solid.");
            }
            var neckCube = new BodyState(1, SpellModel.Vial(1) + new Unity.Mathematics.float3(.65f, .68f, 0),
                Unity.Mathematics.float3.zero, Unity.Mathematics.quaternion.identity);
            using (var separated = ArenaSimulation.Begin(new[] { opening[1], neckCube }, Array.Empty<Lane>()))
            using (var alone = ArenaSimulation.Begin(new[] { opening[1] }, Array.Empty<Lane>()))
            {
                // A vial sways a little on its pedestal by itself, so compare with the same vial without a cube.
                separated.Advance(6); alone.Advance(6);
                for (int tick = 0; tick < separated.Trace.Frames.Count && tick < alone.Trace.Frames.Count; tick++)
                    Require(Unity.Mathematics.math.distance(separated.Trace.Frames[tick][0].Velocity, alone.Trace.Frames[tick][0].Velocity) < .01f,
                        "A cube beside the narrow neck must not strike an invisible box corner.");
            }
            var strikingCube = new BodyState(1, SpellModel.Vial(1) + new Unity.Mathematics.float3(.73f, .15f, 0),
                new Unity.Mathematics.float3(-6f, 0, 0), Unity.Mathematics.quaternion.identity);
            using (var striking = ArenaSimulation.Begin(new[] { opening[1], strikingCube }, Array.Empty<Lane>()))
            {
                striking.Advance(12);
                float lateral = 0;
                foreach (var frame in striking.Trace.Frames) lateral = Mathf.Max(lateral, Mathf.Abs(frame[0].Velocity.x));
                Require(lateral > .2f, "Actual belly contact must still move the glass.");
            }
            Debug.Log("ORDER_VIAL_CONTACT_OK");
            using var match = new DuelEcs(opening);
            var create = new Card(CardKind.CreateCube);
            var push = new Card(CardKind.Push);
            var aimed = new Card(CardKind.Push, Modifier.AimAtVial);
            SpellModelChecks.Run();
            Require(match.Evaluate(Array.Empty<Lane>()).BrokenVials == 0,
                "Without spells the vials must remain intact on their pedestals.");
            var attacking = new Lane(1, 0, new[] { create, aimed });
            var defending = new Lane(-1, 0, new[] { create });
            using var shieldFixture = new DuelEcs(new[]
            {
                opening[0], opening[1],
                new BodyState(0, new Unity.Mathematics.float3(-.2f, .84f, 0),
                    Unity.Mathematics.float3.zero, Unity.Mathematics.quaternion.identity, scale: 2f, mass: 8f)
            });
            var attack = match.Evaluate(new[] { attacking });
            Require(attack.BrokenVials == 1, "Right-side cube must break the exposed left vial.");
            VerifyManaResponse(attack);
            float terminal = DuelPrototype.RecordedReplayEnd(attack);
            Require(DuelPrototype.DisplayedReplayTime(terminal + 1f, attack).Equals(terminal) &&
                    DuelPrototype.DisplayedReplayTime(terminal * .5f, attack).Equals(terminal * .5f),
                "Timeline playhead stops at the final recorded marker, including the impact hold.");
            Debug.Log("ORDER_TERMINAL_MARKER_OK");
            int total = attack.Frames.Count;
            Require(DuelPrototype.ReplayStepIndex(0, -1, total) == 0 &&
                    DuelPrototype.ReplayStepIndex(0, 1, total) == 1 &&
                    DuelPrototype.ReplayStepIndex(terminal, 1, total) == total - 1 &&
                    DuelPrototype.ReplayStepIndex(terminal, -1, total) == total - 2 &&
                    DuelPrototype.ReplayStepIndex(0, 1, 1) == 0,
                "Exact stepping clamps to generated frames and uses the same recorded tick clock.");
            Debug.Log("ORDER_FRAME_STEP_OK");
            var stopped = DuelPrototype.AdvanceReplayClock(.8f, .4f, 1f, true, false);
            var reached = DuelPrototype.AdvanceReplayClock(.8f, .4f, 1f, true, true);
            var looped = DuelPrototype.AdvanceReplayClock(reached.Seconds, .1f, 1f, true, true);
            var pending = DuelPrototype.AdvanceReplayClock(.8f, .4f, 1f, false, true);
            Require(stopped.Seconds == 1f && !stopped.Playing && reached.Seconds == 1f && reached.Playing &&
                    looped.Seconds == 0f && looped.Playing && pending.Seconds == 1f && pending.Playing &&
                    DuelPrototype.SecondsAtTrack(new Rect(0, 0, 100, 10), 50, 2f) == 1f &&
                    DuelPrototype.SecondsAtTrack(new Rect(0, 0, 100, 10), 100, 2f) == 2f,
                "Auto-repeat uses only completed recorded frames, and timeline maps to actual duration.");
            Debug.Log("ORDER_DYNAMIC_REPLAY_OK");



            // The recording goes on after the break and ends with shards, so look at the last frame with the whole vial.
            var landing = attack.Frames.Take(attack.BreakTick(0) + 1).Last(frame => frame.Any(body => body.Id == SpellModel.VialId(-1)))
                .First(body => body.Id == SpellModel.VialId(-1)).Position;
            Require(Mathf.Abs(landing.x) < ArenaSimulation.FloorSize.x * .5f - .18f &&
                    Mathf.Abs(landing.z - ArenaSimulation.FloorCenter.z) < ArenaSimulation.FloorSize.z * .5f - .18f &&
                    landing.y > .05f, "The default attack breaks the vial at a point above the visible tabletop.");
            Debug.Log($"ORDER_VIAL_LANDING x={landing.x:F2} y={landing.y:F2} z={landing.z:F2}");
            var shielded = shieldFixture.Evaluate(new[] { defending, attacking });
            Require(shielded.BrokenVials == 0, "A heavy cube in the path must prevent the same break.");
            var reverse = match.Evaluate(new[] { new Lane(1, 0, new[] { push, create }) });
            Require(reverse.BrokenVials == 0 && reverse.Frames[0][2].Velocity.Equals(Unity.Mathematics.float3.zero),
                "A push before creation must not launch the cube.");
            // Per-card aiming and strength must survive ECS storage and not alter other cards.
            var offset = new Unity.Mathematics.float3(0, .75f, 1f);
            var customAim = aimed.WithAim(offset, 1.5f);
            var customStart = match.Evaluate(new[] { new Lane(1, 0, new[] { create, customAim }) }).Frames[0][2];
            var normalStart = attack.Frames[0][2];
            Require(customStart.Velocity.z > 0 && normalStart.Velocity.z == 0 &&
                    Mathf.Abs(customStart.Velocity.x) > Mathf.Abs(normalStart.Velocity.x),
                "A custom aim offsets its target and increases its own horizontal push strength.");
            var defaultAgain = match.Evaluate(new[] { new Lane(1, 0, new[] { create, aimed }) }).Frames[0][2];
            Require(defaultAgain.Velocity.Equals(normalStart.Velocity) && customAim.WithModifier(Modifier.None).Strength == 1.5f &&
                    customAim.WithModifier(Modifier.None).AimOffset.Equals(offset),
                "Aim settings are per-card, immutable and retained when toggling the modifier.");
            Debug.Log("ORDER_AIM_OK");
            var flank = match.Evaluate(new[] { new Lane(1, 1, new[] { create, push }) });
            Require(flank.BrokenVials == 0, "An unaimed flank shot must miss.");
            var aimedFlank = match.Evaluate(new[] { new Lane(1, 1, new[] { create, aimed }) });
            Require(aimedFlank.BrokenVials == 1, "The modifier must steer the flank shot into the other vial.");
            var repeated = shieldFixture.Evaluate(new[] { attacking, defending });
            Require(shielded.Frames.Count == repeated.Frames.Count && shielded.BrokenVials == repeated.BrokenVials,
                "Same complete input must replay the same result.");
            for (int i = 0; i < repeated.Frames.Count; i++)
            for (int j = 0; j < repeated.Frames[i].Count; j++)
            {
                var a = shielded.Frames[i][j];
                var b = repeated.Frames[i][j];
                Require(a.Id == b.Id && a.Position.Equals(b.Position) && a.Rotation.Equals(b.Rotation) &&
                    a.Velocity.Equals(b.Velocity) && a.AngularVelocity.Equals(b.AngularVelocity) && a.Scale.Equals(b.Scale),
                    "The replay diverged at frame " + i);
            }
            Require(match.Evaluate(Array.Empty<Lane>()).Frames[0].Count == 2,
                "A deleted lane must not leave the old spell in the ECS world.");
            var sphere = new Card(CardKind.CreateSphere);
            var split = new Card(CardKind.Split);
            var spinCard = new Card(CardKind.Spin);
            foreach (var shape in new[] { create, sphere })
            {
                var standing = match.Evaluate(new[] { new Lane(-1, 0, new[] { shape }) });
                var spinning = match.Evaluate(new[] { new Lane(-1, 0, new[] { shape, spinCard }) });
                float peakAngle = 0;
                for (int i = 1; i < spinning.Frames.Count; i++)
                    peakAngle = Mathf.Max(peakAngle, QuaternionAngle(spinning.Frames[i][2].Rotation));
                Debug.Log($"ORDER_SPIN_MEASURE {shape.Kind} still={QuaternionAngle(standing.Frames[24][2].Rotation):F2}" +
                    $" spin24={QuaternionAngle(spinning.Frames[24][2].Rotation):F2} peak={peakAngle:F2}");
                Require(peakAngle > 35 && QuaternionAngle(standing.Frames[24][2].Rotation) < 3,
                    "Spin must visibly change the pose of a body, while the control barely rotates.");
            }
            // The initially enlarged cube rests on the table, not inside it.
            var grown = match.Evaluate(new[] { new Lane(-1, 0, new[] { create, new Card(CardKind.Grow) }) });
            Require(Mathf.Abs(grown.Frames[0][2].Position.y - .63f) < .001f &&
                    Mathf.Abs(grown.Frames[0][2].Velocity.y) < .001f,
                "Growing a supported cube keeps its lower face on the table and injects no velocity.");
            for (int i = 1; i < Mathf.Min(120, grown.Frames.Count); i++)
                Require(grown.Frames[i][2].Position.y < .66f, "A larger resting cube must not fly up.");
            var pause = new Card(CardKind.Pause);
            int second = ArenaSimulation.TickRate;
            var delayed = match.Evaluate(new[]
            {
                new Lane(-1, 0, new[] { create, pause, push }),
                new Lane(1, 1, new[] { create, push })
            });
            Require(Mathf.Abs(delayed.Frames[second - 1][2].Velocity.x) < .03f &&
                    delayed.Frames[second][2].Velocity.x > 10f &&
                    delayed.Frames[1][3].Position.x < delayed.Frames[0][3].Position.x,
                "Pause delays only the next action in its lane by exactly one second of physics.");
            var delayedCreate = match.Evaluate(new[] { new Lane(1, 1, new[] { pause, pause, create }) });
            Require(delayedCreate.Frames[2 * second - 1].Count == 2 &&
                    delayedCreate.Frames[2 * second].Count == 3,
                "Two pauses accumulate and a delayed creation is absent until its scheduled tick.");
            var delayedGrowth = match.Evaluate(new[] { new Lane(-1, 0, new[] { create, pause, new Card(CardKind.Grow) }) });
            Require(delayedGrowth.Frames[second - 1][2].Scale == 1f &&
                    delayedGrowth.Frames[second][2].Scale == 1.5f &&
                    delayedGrowth.Frames[second + 10][2].Position.y < .66f,
                "Delayed resizing uses the recorded physical state without floor penetration.");
            Debug.Log("ORDER_PAUSE_GROW_OK");
            using (var variableDelay = ArenaSimulation.Begin(opening, new[] { new Lane(1, 1,
                new[] { new Card(CardKind.Pause, strength: .5f), create }) }))
            {
                variableDelay.Advance(second / 2 - 1);
                Require(variableDelay.Trace.Frames.Count == second / 2 &&
                        variableDelay.Trace.Frames[second / 2 - 1].Count == 2,
                    "Variable delay must not create an object a tick early.");
                variableDelay.Advance(1);
                Require(variableDelay.Trace.Frames[second / 2].Count == 3,
                    "Half-second pause creates at its exact recorded tick.");
            }
            Debug.Log("ORDER_CARD_PARAMETERS_OK");

            using (var building = ArenaSimulation.Begin(opening, new[] { new Lane(-1, 0, new[] { create, pause, push }) }))
            {
                Require(building.Trace.Frames.Count == 1 && !building.Trace.Complete,
                    "Preview publishes its first frame without waiting for calculation.");
                building.Advance(5);
                Require(building.Trace.Frames.Count == 6 && !building.Trace.Complete,
                    "Progressively calculating five ticks publishes precisely five more frames.");
                while (!building.Trace.Complete) building.Advance(30);
                var synchronous = match.Evaluate(new[] { new Lane(-1, 0, new[] { create, pause, push }) });
                Require(building.Trace.Frames.Count == synchronous.Frames.Count &&
                        building.Trace.BrokenVials == synchronous.BrokenVials,
                    "Progressive calculation preserves the completed replay outcome.");
                for (int i = 0; i < synchronous.Frames.Count; i++)
                    Require(building.Trace.Frames[i][2].Position.Equals(synchronous.Frames[i][2].Position),
                        "Progressive replay must preserve the exact positions of synchronous calculation.");
            }
            using (var cancelled = ArenaSimulation.Begin(opening, new[] { attacking }))
                cancelled.Advance(10);
            Debug.Log("ORDER_PROGRESSIVE_OK");
            DemoSmoke();
            var manyLanes = new Lane[9];
            for (int i = 0; i < manyLanes.Length; i++)
                manyLanes[i] = new Lane(-1, i, new[] { create });
            var fleet = match.Evaluate(manyLanes).Frames[0];
            var ids = new System.Collections.Generic.HashSet<int>();
            var positions = new System.Collections.Generic.HashSet<Unity.Mathematics.float3>();
            for (int i = 0; i < fleet.Count; i++)
                if (fleet[i].Id >= 0)
                {
                    ids.Add(fleet[i].Id);
                    positions.Add(fleet[i].Position);
                }
            Require(ids.Count == 9 && positions.Count == 9,
                "Nine spells from the same player must create nine distinct bodies, without colliding spawn IDs.");
            var geometry = match.Evaluate(new[]
            {
                new Lane(-1, 0, new[] { sphere, new Card(CardKind.Compress, Modifier.AxisZ), split }),
                new Lane(1, 0, new[] { sphere, new Card(CardKind.Compress, Modifier.AxisY) })
            });
            Require(geometry.Frames[0].Count == 5 && geometry.Frames[0][3].Shape == BodyShape.SphereSegment &&
                    geometry.Frames[geometry.Frames.Count - 1][3].Shape == BodyShape.SphereSegment,
                "Box, ellipsoid and hemisphere colliders must go through the same solver and preserve shape.");
            var quads = match.Evaluate(new[] { new Lane(-1, 0, new[] { create, split, new Card(CardKind.Split, Modifier.AxisY), push }) });
            Require(quads.Frames[0].Count == 6 && quads.Frames[5].Count == 6,
                "All four box parts and both vials must stay in the same simulation.");
            var roundPieces = match.Evaluate(new[]
            {
                new Lane(-1, 0, new[] { sphere, new Card(CardKind.Split, Modifier.AxisY),
                    new Card(CardKind.Split, Modifier.AxisZ), push })
            });
            Require(roundPieces.Frames[0].Count == 6 && roundPieces.Frames[4][2].CutAxes == 6,
                "Quarter-sphere shapes must be realized by the Unity solver and keep both cuts in the trace.");
            OpenArena();
            InterfaceChecks.Run();
            Debug.Log("SPELL_DUEL_SMOKE_OK");
        }

        public static void SplitMomentumSmoke()
        {
            var context=new SpellContext(1,0);
            var axisZ=new Card(CardKind.Split,Modifier.AxisZ);
            var axisX=new Card(CardKind.Split,Modifier.AxisX);
            foreach(var shape in new[]{BodyShape.Box,BodyShape.Sphere})
            foreach(var orientation in new[]{Unity.Mathematics.quaternion.identity,
                Unity.Mathematics.quaternion.EulerXYZ(.45f,1.1f,-.35f)})
            {
                var parent=new BodyState(1,new Unity.Mathematics.float3(2,4,1),
                    new Unity.Mathematics.float3(4,-.7f,-2),orientation,
                    angularVelocity:new Unity.Mathematics.float3(.9f,4f,-.6f),scale:1.12f,mass:2,
                    aspect:new Unity.Mathematics.float3(.8f,1,.65f),shape:shape);
                var omega=Unity.Mathematics.math.rotate(orientation,parent.AngularVelocity);
                var halves=SpellModel.Compile(new[]{axisZ})(context,new[]{parent});
                var quarters=SpellModel.Compile(new[]{axisZ,axisX})(context,new[]{parent});
                foreach(var children in new[]{halves,quarters})
                {
                    float mass=0;var momentum=Unity.Mathematics.float3.zero;
                    foreach(var child in children)
                    {
                        mass+=child.Mass;momentum+=child.Mass*child.Velocity;
                        Require(child.AngularVelocity.Equals(parent.AngularVelocity)&&child.Rotation.Equals(parent.Rotation),
                            "Splitting preserves local angular velocity and orientation.");
                    }
                    Require(Mathf.Abs(mass-parent.Mass)<.00001f&&
                        Unity.Mathematics.math.distance(momentum,parent.Mass*parent.Velocity)<.0001f,
                        "Splitting conserves total mass and world linear momentum.");
                    for(int i=0;i<children.Count;i++)
                    for(int j=i+1;j<children.Count;j++)
                    {
                        var separation=ArenaSimulation.WorldCenterOfMass(children[j])-ArenaSimulation.WorldCenterOfMass(children[i]);
                        var tangent=Unity.Mathematics.math.cross(omega,separation);
                        Require(Unity.Mathematics.math.distance(children[j].Velocity-children[i].Velocity,tangent)<.035f,
                            "One or two rotated cuts inherit the rigid-point COM velocity in world coordinates.");
                    }
                }
                var still=parent.With(angular:Unity.Mathematics.float3.zero);
                Require(SpellModel.Compile(new[]{axisZ,axisX})(context,new[]{still}).All(b=>b.Velocity.Equals(still.Velocity)),
                    "A non-rotating split introduces no extra translation or arbitrary blast.");
                if(shape==BodyShape.Sphere)
                {
                    using var preview=ArenaSimulation.Begin(new[]{parent},new[]{new Lane(1,0,new[]{axisZ,axisX})},captureContacts:true);
                    preview.Advance(20);
                    int siblings=preview.Trace.Contacts.Count(hit=>hit.BodyA>=0&&hit.BodyB>=0&&
                        SpellModel.RootId(hit.BodyA)==1&&SpellModel.RootId(hit.BodyB)==1);
                    Debug.Log($"ORDER_SPLIT_AIR_CONTACTS orientation={orientation.value} count={siblings}");
                    Require(siblings==0,"Rotating quarters in free flight should not immediately collide with siblings.");
                }
            }
            Debug.Log("ORDER_SPLIT_MOMENTUM_OK");
        }

        public static void SplitSnapshotSmoke()
        {
            string input=Environment.GetEnvironmentVariable("ORDER_SPLIT_REPRO");
            string output=Environment.GetEnvironmentVariable("ORDER_SPLIT_TRACE");
            if(string.IsNullOrEmpty(input)||string.IsNullOrEmpty(output))return;
            var trace=ScenarioRunner.Export(input,output);
            var sibling=trace.Contacts.Where(c=>c.BodyA>=0&&c.BodyB>=0&&
                SpellModel.RootId(c.BodyA)==SpellModel.RootId(c.BodyB)&&c.BodyA!=c.BodyB).ToArray();
            Debug.Log($"ORDER_SPLIT_SNAPSHOT frames={trace.Frames.Count} break={trace.BrokenVials} sibling_contacts={sibling.Length}");
        }

        public static void EffectPersistenceSmoke()
        {
            var cards=new[]{new Card(CardKind.CreateCube),
                new Card(CardKind.Attract,aimOffset:new Unity.Mathematics.float3(2,.8f,-1),strength:13,duration:1.75f),
                new Card(CardKind.Freeze,duration:.3f),new Card(CardKind.Link,duration:2.5f,strength:22,linkSlot:1),
                new Card(CardKind.RepulseArea,strength:7,radius:3.2f),new Card(CardKind.Anchor,duration:.4f),
                new Card(CardKind.Reflect,duration:4f)};
            var rows=new[]{new Lane(-1,0,cards),new Lane(-1,1,new[]{new Card(CardKind.CreateSphere)}),
                new Lane(1,0,Array.Empty<Card>())};
            string encoded=SandboxPresets.Encode(new SandboxPresets.Scenario("Effects",rows,0));
            Require(SandboxPresets.TryDecode(encoded,out var decoded)&&DuelPrototype.SameLanes(rows,decoded.Lanes),
                "All six effect cards and their added parameters roundtrip without altering original card format.");
            string old="{\"version\":1,\"title\":\"Legacy\",\"tick\":0,\"rows\":[{\"identity\":[-1,0],\"cards\":[{\"kind\":\"CreateCube\",\"modifier\":\"None\",\"parameters\":[0,0,0,1],\"pauseTicks\":0}]},{\"identity\":[1,0],\"cards\":[]}]}";
            Require(SandboxPresets.TryDecode(old,out var legacy)&&legacy.Lanes[0].Whites[0].Equals(new Card(CardKind.CreateCube)),
                "Old save without additional fields still loads exactly.");
            Require(SpellModel.ScheduledCardInterval(cards,1,120).End==210&&
                SpellModel.ScheduledCardInterval(cards,2,120).Start==0,
                "Effect duration does not delay the next card in the row.");
            Debug.Log("ORDER_EFFECTS_PERSISTENCE_OK");
        }

        public static void VectorPushSmoke()
        {
            var vector=new Unity.Mathematics.float3(2,-1,.5f);
            var prior=new Unity.Mathematics.float3(.3f,.6f,-.2f);
            var target=new Unity.Mathematics.float3(.2f,.4f,-.3f);
            foreach(int side in new[]{-1,1})
            {
                var ctx=new SpellContext(side,0);
                var b=new BodyState(ctx.ObjectId,new Unity.Mathematics.float3(side*2,1,0),prior,
                    Unity.Mathematics.quaternion.identity,mass:2);
                var old=new Card(CardKind.Push,aimOffset:target,strength:1.2f);
                BodyState Apply(Card card)=>SpellModel.Compose(new[]{b},new[]{new Lane(side,0,new[]{card})})[0];
                var custom=old.WithDirection(vector);
                var result=Apply(custom);
                Require(Unity.Mathematics.math.distance(result.Velocity,prior+Unity.Mathematics.math.normalize(vector)*(11f*1.2f/2))<.0001f&&
                    Mathf.Abs(Apply(old).Velocity.x-prior.x+side*11f*1.2f/2)<.0001f&&
                    Apply(custom.WithDirection(Unity.Mathematics.float3.zero)).Equals(b)&&
                    Apply(custom.WithAim(target,0)).Equals(b)&&
                    Apply(custom.WithModifier(Modifier.AimAtVial)).Equals(Apply(old.WithModifier(Modifier.AimAtVial))),
                    "Arbitrary world vectors normalized; defaults both sides, zero vector and zero strength no-op; aimed unchanged.");
            }
            var v=new Card(CardKind.Push,aimOffset:target,strength:.8f,direction:vector);
            var zero=v.WithDirection(Unity.Mathematics.float3.zero);
            var rows=new[]{new Lane(-1,0,new[]{new Card(CardKind.CreateCube),v,zero,new Card(CardKind.Push)}),
                new Lane(1,0,Array.Empty<Card>())};
            Require(SandboxPresets.TryDecode(SandboxPresets.Encode(new SandboxPresets.Scenario("Vector",rows,0)),out var decoded)&&
                DuelPrototype.SameLanes(rows,decoded.Lanes)&&decoded.Lanes[0].Whites[2].HasDirection&&
                !decoded.Lanes[0].Whites[3].HasDirection,"Save distinguishes explicit zero from legacy default and preserves aim.");
            var req=AiTurnExchange.MakeRequest("fixture",1,-1,60,"waiting",rows);
            Require(req.allowedCards.First(c=>c.kind=="Push").directionLimit==Card.DirectionLimit,"MCP advertises vector bounds.");
            var root=new GameObject("Vector input and arrow check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                var camera=arena.InitializeArena();
                Require(arena.VerifyVectorPushFields(camera),"Numeric fields, vector arrow endpoint and mode preservation agree.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            var trace=new RoundTrace();trace.Add(Array.Empty<BodyState>());
            Require(DuelPrototype.FinishMarkerTick(trace)==-1,"No fake finish during generation.");
            trace.Finish(0);
            Require(DuelPrototype.FinishMarkerTick(trace)==0,"Completed draw has end marker.");
            var outcome=new RoundTrace();outcome.Add(Array.Empty<BodyState>());outcome.Add(Array.Empty<BodyState>());
            outcome.LockDecision(1,2);outcome.Add(Array.Empty<BodyState>());outcome.Finish(2);
            Require(DuelPrototype.FinishMarkerTick(outcome)==1,"Red outcome marker stays at decisive break before postroll.");
            Debug.Log("ORDER_VECTOR_PUSH_OK");
        }

        public static void LowPushSmoke()
        {
            var pos=new Unity.Mathematics.float3(2f,1.3f,.6f);
            var prior=new Unity.Mathematics.float3(1f,2f,-1f);
            var body=new BodyState(1,pos,prior,Unity.Mathematics.quaternion.identity,mass:2);
            var target=new Unity.Mathematics.float3(.3f,.1f,.2f);
            var normal=new Card(CardKind.Push,Modifier.AimAtVial,aimOffset:target,strength:.25f);
            BodyState Apply(BodyState b,Card card)=>SpellModel.Compose(new[]{b},new[]{new Lane(1,0,new[]{card})})[0];
            var reference=Apply(body,normal).Velocity-prior;
            foreach(float strength in new[]{0f,.05f,.125f,.25f,1f,2f})
            {
                var aimed=Apply(body,normal.WithAim(target,strength));
                var straight=Apply(body,new Card(CardKind.Push,strength:strength));
                var actual=aimed.Velocity-prior;
                var delta=SpellModel.Vial(-1)+target-pos;
                float speed=11f*strength;
                var flat=new Unity.Mathematics.float3(delta.x,0,delta.z);
                float travel=Mathf.Max(.12f,Unity.Mathematics.math.length(flat)/Mathf.Max(speed,.1f));
                var old=Unity.Mathematics.math.normalizesafe(flat)*speed;
                old.y=delta.y/travel+4.905f*travel;
                var expected=strength<.25f?reference*(strength/.25f):old/body.Mass;
                Require(Unity.Mathematics.math.distance(actual,expected)<.0001f&&
                    Mathf.Abs(straight.Velocity.x-prior.x+speed/body.Mass)<.0001f&&
                    straight.Velocity.y==prior.y&&straight.Velocity.z==prior.z,
                    $"Push {strength} is continuous and matches historical formula from .25 upward.");
                if(strength==0)Require(aimed.Equals(body)&&straight.Equals(body),"Zero push leaves exact body state unchanged.");
            }
            var split=SpellModel.Compose(new[]{body},new[]{new Lane(1,0,new[]{new Card(CardKind.Split,Modifier.AxisX)})});
            BodyState[] PushSplit(float strength)=>SpellModel.Compose(split,new[]{new Lane(1,0,new[]{normal.WithAim(target,strength)})});
            var zero=PushSplit(0);var low=PushSplit(.05f);var quarter=PushSplit(.25f);
            for(int i=0;i<split.Length;i++)
                Require(zero[i].Equals(split[i])&&Unity.Mathematics.math.distance(low[i].Velocity-split[i].Velocity,
                    (quarter[i].Velocity-split[i].Velocity)*.2f)<.0001f,
                    "Zero and low aimed impulse remain finite and continuous on split parts.");
            var rows=new[]{new Lane(-1,0,Array.Empty<Card>()),new Lane(1,0,
                new[]{new Card(CardKind.CreateCube),normal.WithAim(target,0),normal.WithAim(target,.05f)})};
            Require(SandboxPresets.TryDecode(SandboxPresets.Encode(new SandboxPresets.Scenario("Low push",rows,0)),out var decoded)&&
                DuelPrototype.SameLanes(rows,decoded.Lanes),"Low strengths survive JSON exactly.");
            var request=AiTurnExchange.MakeRequest("fixture",2,1,60,"waiting",rows);
            Require(request.allowedCards.First(c=>c.kind=="Push").strengthMin==0,"MCP advertises zero strength.");
            Debug.Log("ORDER_LOW_PUSH_OK");
        }

        public static void EffectsSmoke()
        {
            var q=Unity.Mathematics.quaternion.identity;
            var pos=new Unity.Mathematics.float3(-2,3,0);
            var vel=new Unity.Mathematics.float3(2,0,0);
            BodyState Create(int id,Unity.Mathematics.float3 point,Unity.Mathematics.float3 speed=default)
                =>new BodyState(id,point,speed,q);
            RoundTrace Run(BodyState[] seed,params Lane[] rows)
            {
                using var calculation=ArenaSimulation.Begin(seed,rows,captureContacts:true);
                calculation.Advance(100);
                return calculation.Trace;
            }
            BodyState At(RoundTrace trace,int tick,int id)=>trace.Frames[tick].Single(b=>b.Id==id);
            var frozen=Run(new[]{Create(0,pos,vel),Create(1,new Unity.Mathematics.float3(2,3,0),vel)},
                new Lane(-1,0,new[]{new Card(CardKind.Freeze,duration:.5f)}));
            Require(Unity.Mathematics.math.distance(At(frozen,59,0).Position,pos)<.001f&&
                Unity.Mathematics.math.distance(At(frozen,60,0).Velocity,vel)<.001f&&
                At(frozen,61,0).Position.x>pos.x&&At(frozen,20,1).Position.x>2f,
                "Freeze holds one body for 60 ticks, restores velocity and leaves other bodies moving.");
            var anchored=Run(new[]{Create(0,pos,vel)},new Lane(-1,0,new[]{new Card(CardKind.Anchor,duration:.5f)}));
            Require(Unity.Mathematics.math.distance(At(anchored,59,0).Position,pos)<.001f&&
                Unity.Mathematics.math.length(At(anchored,60,0).Velocity)<.001f&&At(anchored,61,0).Position.y<pos.y,
                "Anchor releases without the old momentum.");
            var attract=Run(new[]{Create(0,pos)},new Lane(-1,0,new[]{new Card(CardKind.Attract,aimOffset:pos+new Unity.Mathematics.float3(4,0,0),strength:8,duration:.5f)}));
            Require(At(attract,30,0).Velocity.x>1f&&At(attract,60,0).Effects.AttractUntil==0,
                "Attraction applies force continuously until duration expires.");
            var link=Run(new[]{Create(0,pos,new Unity.Mathematics.float3(-2,0,0)),
                Create(2,pos+new Unity.Mathematics.float3(1.5f,0,0),new Unity.Mathematics.float3(2,0,0))},
                new Lane(-1,0,new[]{new Card(CardKind.Link,duration:.5f,strength:20,linkSlot:1)}));
            Require(At(link,30,0).Velocity.x>-1f&&At(link,30,2).Velocity.x<1f&&
                Mathf.Abs(At(link,30,0).Velocity.x+At(link,30,2).Velocity.x)<.01f,
                "Link applies equal/opposite forces between same-side root centres.");
            var wave=Run(new[]{Create(0,pos),Create(1,pos+new Unity.Mathematics.float3(1,0,0)),
                Create(3,pos+new Unity.Mathematics.float3(4,0,0))},
                new Lane(-1,0,new[]{new Card(CardKind.RepulseArea,strength:6,radius:2)}));
            Require(At(wave,0,1).Velocity.x>2.9f&&At(wave,0,3).Velocity.x==0&&At(wave,0,0).Velocity.x==0,
                "Radial wave affects only nearby other bodies, once.");
            var reflect=Run(new[]{Create(0,pos),Create(1,pos+new Unity.Mathematics.float3(1.2f,0,0),new Unity.Mathematics.float3(-5,0,0))},
                new Lane(-1,0,new[]{new Card(CardKind.Reflect,duration:1)}));
            int contact=reflect.Contacts.First(c=>c.BodyA==0&&c.BodyB==1||c.BodyA==1&&c.BodyB==0).Tick;
            Require(contact>0&&At(reflect,contact-1,0).Velocity.x==0&&At(reflect,contact,0).Effects.ReflectUntil==0&&
                At(reflect,contact,1).Velocity.x-At(reflect,contact,0).Velocity.x>4f,
                "Reflection changes motion only on an actual incoming dynamic contact and consumes itself once.");
            Debug.Log("ORDER_EFFECTS_PHYSICS_OK");
        }

        public static void EmptyWaveSmoke()
        {
            var q=Unity.Mathematics.quaternion.identity;
            var center=new Unity.Mathematics.float3(-2,1,0);
            var body=new BodyState(1,center+new Unity.Mathematics.float3(1,0,0),default,q);
            var wave=new Card(CardKind.RepulseArea,strength:6,radius:2,waveCenter:center);
            var row=new Lane(-1,0,new[]{wave});
            var results=ArenaEffects.ApplyBatch(new[]{body},new[]{row},0);
            Require(results.Length==1&&Mathf.Abs(results[0].Velocity.x-3/body.Mass)<.001f,
                "Empty Wave is a radial impulse, not a physical body.");
            var again=ArenaEffects.ApplyBatch(new[]{body},new[]{row},0);
            Require(results[0].Velocity.Equals(again[0].Velocity),"Empty Wave deterministic.");
            var own=new BodyState(0,center,default,q);
            var attached=ArenaEffects.ApplyBatch(new[]{own,body},new[]{row},0);
            var old=ArenaEffects.ApplyBatch(new[]{own,body},new[]{new Lane(-1,0,new[]{new Card(CardKind.RepulseArea,strength:6,radius:2)})},0);
            Require(attached[1].Velocity.Equals(old[1].Velocity)&&attached[0].Velocity.Equals(old[0].Velocity),"Attached wave unchanged.");
            var ordered=ArenaEffects.ApplyBatch(new[]{body},new[]{new Lane(-1,0,new[]{wave,new Card(CardKind.CreateCube)})},0);
            Require(ordered.Length==2&&ordered.Single(b=>b.Id==1).Velocity.Equals(results[0].Velocity),"Wave before creation uses emitter.");
            var scenario=new SandboxPresets.Scenario("Wave",new[]{row,new Lane(1,0,new Card[0])},0);
            Require(SandboxPresets.TryDecode(SandboxPresets.Encode(scenario),out var decoded)&&decoded.Lanes[0].Whites[0].Equals(wave),"Wave center round trip.");
            var invalid=new SandboxPresets.Scenario("Wave",new[]{new Lane(-1,0,new[]{wave.WithWaveCenter(new Unity.Mathematics.float3(2,1,0))}),new Lane(1,0,new Card[0])},0);
            Require(!SandboxPresets.TryDecode(SandboxPresets.Encode(invalid),out _),"Wave rejects opponent-half centers.");
            Debug.Log("ORDER_EMPTY_WAVE_OK");
        }

        public static void PostRollSmoke()
        {
            var vials=ArenaSimulation.OpeningSnapshot();
            var later=vials[0].With(position:new Unity.Mathematics.float3(-3,3,0),
                velocity:new Unity.Mathematics.float3(0,-2,0));
            var hit=new BodyState(1,SpellModel.Vial(1)+new Unity.Mathematics.float3(.73f,.15f,0),
                new Unity.Mathematics.float3(-6,0,0),Unity.Mathematics.quaternion.identity);
            var trace=ArenaSimulation.Evaluate(new[]{later,vials[1],hit},Array.Empty<Lane>(),captureContacts:true);
            int first=trace.DecisionTick;
            Require(first>0&&trace.BrokenVials==2&&trace.BreakTick(1)==first&&
                trace.Frames.Count-1-first==ArenaSimulation.PostRollTicks&&
                trace.VisualBrokenMaskAt(first-1)==0&&trace.VisualBrokenMaskAt(first)==2&&
                trace.BreakTick(0)>first&&trace.VisualBrokenMaskAt(trace.Frames.Count-1)==3&&
                RoundPlayback.Verdict(trace.BrokenVials)==RoundVerdict.LeftWins,
                "The first break decides; actual second break during 120 additional physics ticks is visual only.");
            Debug.Log($"ORDER_POSTROLL_OK first={first} second={trace.BreakTick(0)} last={trace.Frames.Count-1} result={trace.BrokenVials}");
        }

        public static void DirectImpactSmoke()
        {
            var vial=ArenaSimulation.OpeningSnapshot()[1];
            var impact=new BodyState(1,SpellModel.Vial(1)+new Unity.Mathematics.float3(.73f,.15f,0),
                new Unity.Mathematics.float3(-6,0,0),Unity.Mathematics.quaternion.identity);
            using(var hard=ArenaSimulation.Begin(new[]{vial,impact},Array.Empty<Lane>(),captureContacts:true))
            {
                hard.Advance(30);
                Require(hard.Trace.BrokenVials==2 && hard.Trace.DirectBreakMask==2 &&
                    hard.Trace.Contacts.Any(c=>c.BrokenMask==2 && c.BreakKind=="direct" &&
                        c.ClosingSpeed>=ArenaSimulation.DirectBreakSpeed) &&
                    hard.Trace.Frames[hard.Trace.DecisionTick].Any(b=>GlassShards.IsShard(b.Id)&&b.Position.y>1.3f),
                    "A hard normal collision breaks the vial immediately in the air.");
            }
            using(var slow=ArenaSimulation.Begin(new[]{vial,impact.With(velocity:new Unity.Mathematics.float3(-1.5f,0,0))},
                Array.Empty<Lane>(),captureContacts:true))
            {
                slow.Advance(35);
                Require(slow.Trace.DirectBreakMask==0 &&
                    slow.Trace.Contacts.Any(c=>c.BodyA>=0 && c.BodyB<0 || c.BodyB>=0 && c.BodyA<0),
                    "A slow collision pushes/topples glass without directly breaking it.");
            }
            var highGap=impact.With(position:SpellModel.Vial(1)+new Unity.Mathematics.float3(.65f,1.05f,0));
            using(var gap=ArenaSimulation.Begin(new[]{vial,highGap},Array.Empty<Lane>(),captureContacts:true))
            {
                gap.Advance(10);
                Require(gap.Trace.BrokenVials==0 && !gap.Trace.Contacts.Any(c=>c.BodyA==1 && c.BodyB==-1 || c.BodyA==-1 && c.BodyB==1),
                    "A projectile passing clear of the glass does not produce a phantom break.");
            }
            var normal=new Unity.Mathematics.float3(1,0,0);
            Require(ArenaSimulation.NormalClosingSpeed(new Unity.Mathematics.float3(0,0,100),Unity.Mathematics.float3.zero,normal)==0 &&
                ArenaSimulation.NormalClosingSpeed(new Unity.Mathematics.float3(6,0,0),Unity.Mathematics.float3.zero,normal)==0 &&
                ArenaSimulation.NormalClosingSpeed(new Unity.Mathematics.float3(-6,0,0),Unity.Mathematics.float3.zero,normal)==6,
                "Tangential and separating speeds cannot break glass.");
            Debug.Log("ORDER_DIRECT_IMPACT_OK");
        }

        public static void OwnHalfSmoke()
        {
            var left=new SpellContext(-1,0); var right=new SpellContext(1,0);
            var oldLeft=new Card(CardKind.CreateCube,aimOffset:new Unity.Mathematics.float3(10,2,2));
            var oldRight=new Card(CardKind.CreateSphere,aimOffset:new Unity.Mathematics.float3(-10,1,-2));
            var l=SpellModel.SpawnPoint(left,oldLeft.AimOffset);
            var r=SpellModel.SpawnPoint(right,oldRight.AimOffset);
            Require(l.x<-.42f && r.x>.42f && l.z==2 && r.z==-2 &&
                SpellModel.CreatorOffsetRange(left,0).Max<2 &&
                SpellModel.CreatorOffsetRange(right,0).Min>-2 &&
                SpellModel.CreatorOffsetRange(left,0).Min==-10 && SpellModel.CreatorOffsetRange(right,0).Max==10,
                "Both sides can create freely outward, but first object remains wholly on its own half.");
            var layout=new[]{new Lane(-1,0,new[]{oldLeft}),new Lane(1,0,new[]{oldRight})};
            var json=SandboxPresets.Encode(new SandboxPresets.Scenario("Legacy",layout,0));
            Require(SandboxPresets.TryDecode(json,out var imported) && DuelPrototype.SameLanes(layout,imported.Lanes),
                "Existing cross-half offset data still loads losslessly.");
            using var preview=ArenaSimulation.Begin(ArenaSimulation.OpeningSnapshot(),imported.Lanes);
            Require(preview.Trace.Frames[0][2].Position.Equals(l)&&preview.Trace.Frames[0][3].Position.Equals(r),
                "The pure execution boundary clamps imported data too.");
            Debug.Log("ORDER_OWN_HALF_OK");
        }

        public static void ScenarioRunnerSmoke()
        {
            string folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"order-trace-test-"+Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                var layout=new[]{new Lane(-1,0,Array.Empty<Card>()),new Lane(1,0,new[]{
                    new Card(CardKind.CreateCube),new Card(CardKind.Pause,strength:.125f),
                    new Card(CardKind.Push,Modifier.AimAtVial)})};
                string input=System.IO.Path.Combine(folder,"scenario.json"), output=System.IO.Path.Combine(folder,"trace.jsonl");
                SandboxPresets.Write(input,new SandboxPresets.Scenario("Trace check",layout,0),replace:false);
                string original=System.IO.File.ReadAllText(input);
                var captured=ScenarioRunner.Export(input,output);
                var ordinary=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),layout);
                var lines=System.IO.File.ReadAllLines(output);
                Require(lines.Length==captured.Frames.Count+2 && lines[0].Contains("\"record\":\"header\"") &&
                    lines[^1].Contains("\"record\":\"summary\"")&& captured.Contacts.Count>0 &&
                    captured.BrokenVials==ordinary.BrokenVials && captured.Frames.Count==ordinary.Frames.Count &&
                    System.IO.File.ReadAllText(input)==original,"Trace runner exports every frame without changing its input.");
                for(int t=0;t<ordinary.Frames.Count;t++)
                    Require(captured.Frames[t].SequenceEqual(ordinary.Frames[t]),"Capturing events does not alter physics.");
                bool reject=false;
                try { ScenarioRunner.Export(input,output); } catch(System.IO.IOException) { reject=true; }
                Require(reject,"Inspector refuses existing outputs.");
                string bad=System.IO.Path.Combine(folder,"bad.json"), badOutput=System.IO.Path.Combine(folder,"bad.jsonl");
                System.IO.File.WriteAllText(bad,"{}");reject=false;
                try { ScenarioRunner.Export(bad,badOutput); } catch(System.IO.InvalidDataException) { reject=true; }
                Require(reject&&!System.IO.File.Exists(badOutput),"Invalid input produces no output file.");
            }
            finally{System.IO.Directory.Delete(folder,true);}
            Debug.Log("ORDER_HEADLESS_SCENARIO_OK");
        }

        public static void SpawnSpaceSmoke()
        {
            var left = new SpellContext(-1, 0);
            var right = new SpellContext(1, 0);
            var offset = new Unity.Mathematics.float3(-9.25f, .4f, 5.25f);
            var outside = new Card(CardKind.CreateCube, aimOffset: offset);
            var opposite = new Card(CardKind.CreateSphere,
                aimOffset: new Unity.Mathematics.float3(9f, 0, -6f));
            var pos = SpellModel.SpawnPoint(left, outside.AimOffset);
            var other = SpellModel.SpawnPoint(right, opposite.AimOffset);
            Require(outside.AimOffset.Equals(offset) && pos.x < -ArenaSimulation.FloorSize.x*.5f &&
                pos.z > ArenaSimulation.FloorCenter.z + ArenaSimulation.FloorSize.z*.5f &&
                other.x > ArenaSimulation.FloorSize.x*.5f &&
                other.z < ArenaSimulation.FloorCenter.z - ArenaSimulation.FloorSize.z*.5f,
                "Creator offsets reach beyond all tabletop edges without clamping to the table.");
            Require(Card.OffsetRange(CardKind.CreateCube,0,true) == (-10f,10f) &&
                Card.OffsetRange(CardKind.CreateSphere,2,true) == (-10f,10f) &&
                Card.OffsetRange(CardKind.CreateCube,1,true) == (0f,3f) &&
                Card.OffsetRange(CardKind.Push,0,true) == (-3f,3f),
                "Only horizontal creator offsets expand; height and aimed push retain their original bounds.");
            var bounds = new Card(CardKind.CreateCube, aimOffset: new Unity.Mathematics.float3(100, 8, -99));
            Require(bounds.AimOffset.Equals(new Unity.Mathematics.float3(10,3,-10)) &&
                SpellModel.SpawnPoint(left, new Unity.Mathematics.float3(0,-3,0)).y >= .42f,
                "Out-of-range input and old negative heights remain bounded and do not enter the table.");
            var lanes = new[] { new Lane(-1,0,new[] { outside }), new Lane(1,0,new[] { opposite }) };
            var scenario = new SandboxPresets.Scenario("Outside", lanes, 0);
            Require(SandboxPresets.TryDecode(SandboxPresets.Encode(scenario),out var decoded) &&
                DuelPrototype.SameLanes(lanes,decoded.Lanes), "Expanded positions survive the version-one JSON roundtrip.");
            using var preview = ArenaSimulation.Begin(ArenaSimulation.OpeningSnapshot(), lanes);
            Require(preview.Trace.Frames[0][2].Position.Equals(pos) &&
                preview.Trace.Frames[0][2].Velocity.Equals(Unity.Mathematics.float3.zero),
                "A new off-table body begins at the explicit position with no artificial upward impulse.");
            preview.Advance(10);
            Require(!preview.Trace.Complete && preview.Trace.Frames[10][2].Position.y < pos.y &&
                preview.Trace.Frames[10][2].Velocity.y < 0,
                "An unsupported new object falls instead of settling early.");
            while (!preview.Trace.Complete) preview.Advance(120);
            var last = preview.Trace.Frames[preview.Trace.Frames.Count-1];
            float expectedY = ArenaSimulation.GroundY + ArenaSimulation.CubeSize*.5f;
            Require(preview.Trace.Frames.Count < ArenaSimulation.TickRate*5 &&
                Mathf.Abs(last[2].Position.y-expectedY) < .06f && Mathf.Abs(last[3].Position.y-expectedY) < .06f,
                "Both off-table bodies land on the room floor and settle naturally.");
            Debug.Log($"ORDER_SPAWN_SPACE_OK frames={preview.Trace.Frames.Count}, floor_y={last[2].Position.y:F3}");
        }

        public static void GroundSmoke()
        {
            var opening = ArenaSimulation.OpeningSnapshot();
            var settled = ArenaSimulation.Evaluate(opening, Array.Empty<Lane>());
            Debug.Log($"ORDER_GROUND_IDLE frames={settled.Frames.Count}");
            Require(settled.BrokenVials == 0 && settled.Frames.Count >= 60 &&
                    settled.Frames.Count < ArenaSimulation.TickRate * 5,
                "Supported idle bodies must stop after sustained rest, not run the entire horizon.");

            var cube = new BodyState(0, new Unity.Mathematics.float3(10, 1, 0), Unity.Mathematics.float3.zero,
                Unity.Mathematics.quaternion.identity);
            var fallen = ArenaSimulation.Evaluate(new[] { cube }, Array.Empty<Lane>());
            var last = fallen.Frames[fallen.Frames.Count - 1][0];
            float expectedY = ArenaSimulation.GroundY + ArenaSimulation.CubeSize * .5f;
            Debug.Log($"ORDER_GROUND_CUBE frames={fallen.Frames.Count}, y={last.Position.y:F3}, speed={Unity.Mathematics.math.length(last.Velocity):F3}");
            Require(fallen.Frames.Count > 120 && fallen.Frames.Count < ArenaSimulation.TickRate * 5 &&
                    Mathf.Abs(last.Position.y - expectedY) < .05f,
                "An off-table cube must fall onto the visible ground and stop only after settling.");

            var vial = opening[0].With(position: new Unity.Mathematics.float3(10, 1.7f, 0));
            var broken = ArenaSimulation.Evaluate(new[] { vial }, Array.Empty<Lane>());
            // The decisive frame contains glass shards, sorted by reserved IDs.
            // Their first element can be the cork or an upper shard, not the vial
            // centre. Verify the logged lower-ground contact itself.
            int lowerGroundId=ArenaSimulation.StaticBodyId(1);
            Require(broken.BrokenVials == 1 && broken.DecisionTick>=0 &&
                    broken.Contacts.Any(hit=>hit.Tick==broken.DecisionTick && hit.BrokenMask==1 &&
                        hit.BreakKind=="floor" && (hit.BodyA==lowerGroundId || hit.BodyB==lowerGroundId)),
                "A falling vial must break on the lower ground.");

            using (var unsupported = ArenaSimulation.Begin(new[] { cube.With(position: new Unity.Mathematics.float3(100, 1, 0)) }, Array.Empty<Lane>()))
            {
                unsupported.Advance(240);
                Require(!unsupported.Trace.Complete && unsupported.Trace.Frames.Count == 241,
                    "An unsupported falling body cannot be declared settled.");
            }

            var delayed = new Lane(1, 0, new[] { new Card(CardKind.CreateCube),
                new Card(CardKind.Pause, strength: 5f), new Card(CardKind.Push) });
            using (var waiting = ArenaSimulation.Begin(opening, new[] { delayed }))
            {
                waiting.Advance(599);
                Require(!waiting.Trace.Complete && waiting.Trace.Frames.Count == 600 &&
                    Mathf.Abs(waiting.Trace.Frames[599][2].Velocity.x) < .1f,
                    "A resting row must retain its future scheduled action.");
                waiting.Advance(1);
                Require(waiting.Trace.Frames[600][2].Velocity.x < -5f,
                    "The five-second delayed action still occurs at its exact tick.");
            }
            Debug.Log("ORDER_GROUND_REST_OK");
        }

        public static void TimedAppendSmoke()
        {
            int rate = ArenaSimulation.TickRate;
            var cube = new Card(CardKind.CreateCube);
            var push = new Card(CardKind.Push);
            var row = new[] { cube, new Card(CardKind.Pause, strength: .5f) };
            var waits = SpellModel.WaitUntil(row, 137, rate);
            var appended = new List<Card>(row);
            appended.AddRange(waits);
            appended.Add(push);
            var schedule = SpellModel.Schedule(new[] { new Lane(1, 0, appended) }, rate);
            Require(waits.Length == 1 && SpellModel.PauseTicks(waits[0], rate) == 77 &&
                    schedule.ContainsKey(137) && schedule[137][0].Whites[0].Kind == CardKind.Push &&
                    SpellModel.WaitUntil(row, 20, rate).Length == 0,
                "Timed append adds only the positive difference, with an exact scheduled tick.");
            var longWait = SpellModel.WaitUntil(Array.Empty<Card>(), 1381, rate);
            Require(longWait.Length == 3 && SpellModel.ScheduledEndTick(longWait, rate) == 1381 &&
                    SpellModel.PauseTicks(SpellModel.WaitUntil(Array.Empty<Card>(), 1, rate)[0], rate) == 1,
                "Long and single-tick waits remain exact, within each pause card's duration range.");
            Debug.Log("ORDER_TIMED_APPEND_OK");
        }

        public static void DemoSmoke()
        {
            var opening = ArenaSimulation.OpeningSnapshot();
            var layout = SpellModel.DemoLanes();
            Require(layout.Length == 4 && layout[0].Side == -1 && layout[1].Side == -1 &&
                    layout[2].Side == 1 && layout[3].Side == 1, "The default has two rows per side.");
            using var demo = ArenaSimulation.Begin(opening, layout);
            demo.Advance(89);
            Require(demo.Trace.Frames.Count == 90 && !demo.Trace.Complete,
                "The opening demo must reach the first staged attack.");
            var beforeLeft = demo.Trace.Frames[89];
            demo.Advance(1);
            var afterLeft = demo.Trace.Frames[90];
            int launchedLeft = CountLaunch(beforeLeft, afterLeft, true);
            demo.Advance(29);
            Require(demo.Trace.Frames.Count == 120 && !demo.Trace.Complete, "Both staged attacks must occur.");
            var beforeRight = demo.Trace.Frames[119];
            demo.Advance(1);
            var afterRight = demo.Trace.Frames[120];
            int launchedRight = CountLaunch(beforeRight, afterRight, false);
            Require(launchedLeft == 1 && launchedRight == 2, "Left sphere and right split pieces must each launch at their own delayed tick.");
            while (!demo.Trace.Complete) demo.Advance(240);
            float lateral = 0, defenders = 0, leftHeight = 0, rightHeight = 0;
            for (int tick = 91; tick < demo.Trace.Frames.Count; tick++)
            {
                var frame = demo.Trace.Frames[tick];
                lateral = Mathf.Max(lateral, Mathf.Abs(frame[0].Velocity.x), Mathf.Abs(frame[1].Velocity.x));
                foreach (var actor in frame)
                {
                    if (actor.Id == 0 || actor.Id == 1)
                        defenders = Mathf.Max(defenders, Mathf.Abs(actor.Velocity.x));
                    else if (actor.Id >= 0)
                    {
                        if (SpellModel.IsLeftObject(actor.Id)) leftHeight = Mathf.Max(leftHeight, actor.Position.y);
                        else if (tick >= 120) rightHeight = Mathf.Max(rightHeight, actor.Position.y);
                    }
                }
            }
            Debug.Log($"ORDER_DEMO_MEASURE left={launchedLeft}, right={launchedRight}, outcome={demo.Trace.BrokenVials}, vial-motion={lateral:F2}, defender-motion={defenders:F2}, heights={leftHeight:F2}/{rightHeight:F2}");
            Require(leftHeight > .7f && rightHeight > .7f &&
                    (lateral > .2f || demo.Trace.BrokenVials != 0 || defenders > .2f),
                "Both attacks must be arched and interact visibly at a mana vessel or defending body.");
            Debug.Log("ORDER_DEMO_OK");

            int CountLaunch(IReadOnlyList<BodyState> before, IReadOnlyList<BodyState> after, bool left)
            {
                int count = 0;
                for (int i = 0; i < after.Count; i++)
                    if (after[i].Id >= 0 && SpellModel.IsLeftObject(after[i].Id) == left &&
                        (after[i].Velocity.x - before[i].Velocity.x) * (left ? 1f : -1f) > 5f) count++;
                return count;
            }
        }

        public static void CreatorPlacementSmoke()
        {
            var cube = new Card(CardKind.CreateCube);
            var sphere = new Card(CardKind.CreateSphere);
            var split = new Card(CardKind.Split);
            var row = new[] { cube, split };
            Require(!SpellModel.CanInsert(row, cube) && !SpellModel.CanInsert(row, sphere) &&
                    SpellModel.CanInsert(row, split) && SpellModel.CanInsert(row, cube, 0) &&
                    SpellModel.CanInsert(Array.Empty<Card>(), sphere),
                "One creator per row: same-row reorder, splitting and creation in a fresh row remain legal.");
            bool invalidSchedule = false;
            try
            {
                SpellModel.Schedule(new[] { new Lane(1, 0, new[] { cube, new Card(CardKind.Pause), sphere }) }, 120);
            }
            catch (ArgumentException) { invalidSchedule = true; }
            Require(invalidSchedule, "The solver must reject multiple creation cards even across waits.");
            Debug.Log("ORDER_ONE_CREATOR_OK");
        }

        public static void DragRemovalSmoke()
        {
            Require(DuelPrototype.ResolvePlacedDrop(false, false, false) == DuelPrototype.PlacedDrop.Select &&
                    DuelPrototype.ResolvePlacedDrop(true, true, true) == DuelPrototype.PlacedDrop.NewRow &&
                    DuelPrototype.ResolvePlacedDrop(true, false, true) == DuelPrototype.PlacedDrop.Move &&
                    DuelPrototype.ResolvePlacedDrop(true, false, false) == DuelPrototype.PlacedDrop.Remove,
                "Off-field removal must never override clicks, valid row creation or valid slot insertion.");
            Debug.Log("ORDER_DRAG_REMOVE_POLICY_OK");
        }

        public static void LazyReplaySmoke()
        {
            var snapshot = ArenaSimulation.OpeningSnapshot();
            var row = new Lane(-1, 0, new[] { new Card(CardKind.CreateCube),
                new Card(CardKind.Pause, strength: 2), new Card(CardKind.Push, Modifier.AimAtVial) });
            using var preview = ArenaSimulation.Begin(snapshot, new[] { row });
            preview.AdvanceTo(31, 7);
            Require(preview.Trace.Frames.Count == 8, "Preview respects per-update tick budget.");
            while (preview.Trace.Frames.Count < 32) preview.AdvanceTo(31, 240);
            var held = preview.Trace.Frames[31];
            preview.AdvanceTo(31, 240);
            preview.AdvanceTo(0, 240);
            Require(preview.Trace.Frames.Count == 32 && !preview.Trace.Complete &&
                ReferenceEquals(preview.Trace.Frames[31], held),
                "Pausing at a target stops exactly there and backwards seeking consumes no solver steps.");
            preview.AdvanceTo(32, 240);
            Require(preview.Trace.Frames.Count == 33, "Forward frame requests compute one previously unavailable tick.");
            while (!preview.Trace.Complete) preview.Advance(240);
            var full = ArenaSimulation.Evaluate(snapshot, new[] { row });
            Require(preview.Trace.Frames.Count == full.Frames.Count &&
                preview.Trace.BrokenVials == full.BrokenVials, "Resuming uses the same deterministic trace.");
            for (int tick = 0; tick < full.Frames.Count; tick++)
                Require(preview.Trace.Frames[tick][2].Position.Equals(full.Frames[tick][2].Position),
                    "Lazy generation preserves exact physical frame positions.");
            Debug.Log("ORDER_LAZY_REPLAY_OK");
        }

        public static void AiTurnSmoke()
        {
            string folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"order-ai-test-"+Guid.NewGuid().ToString("N"));
            var root=new GameObject("AI turn exchange check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                Require(arena.VerifyAiTurnContract(folder),
                    "Exact turn token, rejection of opponent/cross-half edits, accepted own response once and sandbox restoration.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                if(System.IO.Directory.Exists(folder))System.IO.Directory.Delete(folder,true);
            }
            Debug.Log("ORDER_AI_TURN_OK");
        }

        public static void HandTeamColorsSmoke()
        {
            int blue=DuelPrototype.PaletteSide(true,0),amber=DuelPrototype.PaletteSide(true,1);
            int neutral=DuelPrototype.PaletteSide(false,1);
            var b=DuelPrototype.HandPanelColors(blue);var a=DuelPrototype.HandPanelColors(amber);
            Require(blue==0&&amber==1&&neutral==-1&&b.Fill.b>b.Fill.r&&a.Fill.r>a.Fill.b&&
                DuelPrototype.TeamPaper(blue).b>DuelPrototype.TeamPaper(blue).r&&
                DuelPrototype.TeamPaper(amber).r>DuelPrototype.TeamPaper(amber).b&&
                DuelPrototype.HandPanelColors(neutral).Fill.Equals(new Color(.12f,.087f,.063f)),
                "The local palette follows active side, while sandbox remains neutral.");
            Debug.Log("ORDER_HAND_TEAM_COLORS_OK");
        }

        public static void RandomHandSmoke()
        {
            var root=new GameObject("Random hand check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                arena.InitializeArena();
                Require(arena.VerifyRandomHands(),"Both players have bounded hands, moving/removing returns inventory, own turn replenishes once.");
                Require(arena.VerifyUnifiedCardModes(),"Random mode constrains the local AI and both authenticated online seats; all remains unrestricted.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_RANDOM_HAND_OK");
        }

        public static void LocalTurnSmoke()
        {
            Require(DuelPrototype.TurnBannerVisible(1f,2f)&&!DuelPrototype.TurnBannerVisible(2f,2f),
                "Turn handoff banner expires without blocking player actions.");

            var start=LocalTurn.Start;
            var halfway=start.Advance(30);
            var expired=halfway.Advance(30);
            var manual=expired.Next();
            Require(start.Side==0 && start.Remaining==60 && start.CanEdit(0) && !start.CanEdit(1) &&
                halfway.Side==0 && halfway.Remaining==30 && expired.Side==1 && expired.Number==2 &&
                expired.Remaining==60 && manual.Side==0 && manual.Number==3 &&
                expired.Advance(0).Number==expired.Number,
                "Sixty-second expiration and manual end use the same local ownership handoff.");
            var root=new GameObject("Local two player check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                arena.InitializeArena();
                Require(arena.VerifyHotseatOwnership(),
                    "Local game rejects opponent insert, move, remove, parameter edits and new rows; returns the untouched sandbox.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_LOCAL_TURN_OK");
        }

        public static void PauseMenuSmoke()
        {
            Require(DuelPrototype.EscapeMenuDestination(DuelPrototype.MenuPage.Closed)==DuelPrototype.MenuPage.Pause &&
                DuelPrototype.EscapeMenuDestination(DuelPrototype.MenuPage.Pause)==DuelPrototype.MenuPage.Closed &&
                DuelPrototype.EscapeMenuDestination(DuelPrototype.MenuPage.Settings)==DuelPrototype.MenuPage.Pause &&
                DuelPrototype.EscapeMenuDestination(DuelPrototype.MenuPage.ConfirmNew)==DuelPrototype.MenuPage.SingleSetup &&
                DuelPrototype.EscapeMenuDestination(DuelPrototype.MenuPage.SingleSetup)==DuelPrototype.MenuPage.Main &&
                DuelPrototype.EscapeMenuDestination(DuelPrototype.MenuPage.AiSetup)==DuelPrototype.MenuPage.SingleSetup &&
                DuelPrototype.EscapeMenuDestination(DuelPrototype.MenuPage.OnlineSetup)==DuelPrototype.MenuPage.OnlineCardSetup &&
                DuelPrototype.EscapeMenuDestination(DuelPrototype.MenuPage.OnlineCardSetup)==DuelPrototype.MenuPage.MultiplayerSetup &&
                DuelPrototype.SupportsResolution(new Vector2Int(1440,900),new Vector2Int(1920,1200)) &&
                !DuelPrototype.SupportsResolution(new Vector2Int(1920,1200),new Vector2Int(1440,900)),
                "Escape navigates back, explicit new-game confirmation stays separate, and resolution choices are bounded.");
            var rows = new[] {new Card(CardKind.CreateCube),new Card(CardKind.Pause,strength:.25f),
                new Card(CardKind.Pause,strength:.5f),new Card(CardKind.Push)};
            Require(SpellModel.ScheduledCardInterval(rows,1,120)==(0,30) &&
                SpellModel.ScheduledCardInterval(rows,2,120)==(30,90) &&
                SpellModel.ScheduledCardInterval(rows,3,120)==(90,90) &&
                DuelPrototype.TryMarkerFraction(90,1.5f,out float f) && Mathf.Abs(f-.5f)<.001f &&
                !DuelPrototype.TryMarkerFraction(90,.5f,out _) &&
                DuelPrototype.TryMarkerFraction(0,0,out float zero) && zero==0,
                "The selected marker is exact, stacked waits accumulate, and future times are not mapped onto recorded footage.");
            var root=new GameObject("Pause menu check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                arena.InitializeArena();
                Require(arena.VerifyPauseMenuState(),
                    "Opening, navigating, cancelling and resuming menu preserve layout, trace, replay state and candle light toggles.");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            Debug.Log("ORDER_PAUSE_MENU_OK");
        }

        public static void TrajectorySmoke()
        {
            var trace=new RoundTrace();
            var root=new BodyState(0,new Unity.Mathematics.float3(-2,1,0),Unity.Mathematics.float3.zero,
                Unity.Mathematics.quaternion.identity);
            for(int t=0;t<400;t++)
            {
                if(t<123)trace.Add(new[]{root.With(position:new Unity.Mathematics.float3(-2+t*.01f,1,t*.005f))});
                else trace.Add(new[]{root.With(id:0|(2<<22),position:new Unity.Mathematics.float3(-.77f,1,t*.005f)),
                    root.With(id:0|(3<<22),position:new Unity.Mathematics.float3(-.77f,1,-t*.005f))});
            }
            var row=new[]{new Card(CardKind.CreateCube),new Card(CardKind.Pause,strength:123f/120),
                new Card(CardKind.Split,Modifier.AxisZ),new Card(CardKind.Pause,strength:.5f),new Card(CardKind.Push)};
            var data=DuelPrototype.CollectTrajectory(trace,0,row,183);
            Require(data.Count==3 && data[0].Any(p=>p.Tick==122) &&
                data[2<<22].Any(p=>p.Tick==123)&&data[3<<22].Any(p=>p.Tick==183)&&
                data[2<<22][^1].Tick==399&&data.Values.Sum(v=>v.Count)<600,
                "Bounded trace sampling preserves split transitions, exact selected action and real end frame.");
            foreach(var branch in data)
            foreach(var point in branch.Value)
                Require(point.Tick<trace.Frames.Count&&trace.Frames[point.Tick].Any(b=>b.Id==branch.Key&&b.Position.Equals(point.Position)),
                    "Every trajectory point comes from a recorded physical frame.");
            var points=data[2<<22];
            var past=new Vector3[points.Count+1];var future=new Vector3[points.Count+1];
            int cursor=137;
            Vector3 at=new(-.77f,1,cursor*.005f);
            var split=DuelPrototype.PartitionPath(points,cursor,true,at,past,future);
            Require(split.Past>1&&split.Future>1&&past[split.Past-1]==at&&future[0]==at,
                "Exact actual current tick partitions past/future, even between sampled points.");
            var beforeSplit=DuelPrototype.PartitionPath(points,100,false,default,past,future);
            Require(beforeSplit.Past==0&&beforeSplit.Future==points.Count,"Unborn split branch entirely future.");
            var oldBranch=data[0];
            var afterSplit=DuelPrototype.PartitionPath(oldBranch,150,false,default,past,future);
            Require(afterSplit.Past==oldBranch.Count&&afterSplit.Future==0,"Ended root branch entirely past.");
            Require(DuelPrototype.NeedsReplayBuffer(false,0,.1f,true)&&
                !DuelPrototype.NeedsReplayBuffer(false,0,.25f,true)&&
                DuelPrototype.NeedsReplayBuffer(false,.2f,.21f,false)&&
                !DuelPrototype.NeedsReplayBuffer(true,0,0,true),
                "A small initial and refill buffer waits only for incomplete live traces.");
            var arenaRoot=new GameObject("Trajectory and world-card test");
            try
            {
                var arena=arenaRoot.AddComponent<DuelPrototype>();arena.InitializeArena();
                Require(arena.VerifyWorldCardsToggle(),
                    "Disabled world cards allocate nothing; enabled draws, disabled again hides existing cards.");
                Require(arena.VerifyTrajectoryRender(),"LineRenderer reads the recorded root path and disappears on deselection.");
            }
            finally{UnityEngine.Object.DestroyImmediate(arenaRoot);}
            Debug.Log("ORDER_TRAJECTORY_PERFORMANCE_OK");
        }

        public static void CardTimingSmoke()
        {
            int rate = ArenaSimulation.TickRate;
            var make = new Card(CardKind.CreateSphere);
            var wait = new Card(CardKind.Pause, strength: .5f);
            var longer = new Card(CardKind.Pause, strength: .75f);
            var push = new Card(CardKind.Push);
            var row = new[] { make, wait, longer, push };
            var other = new[] { new Card(CardKind.CreateCube), new Card(CardKind.Pause, strength: .25f), push };
            int middle = rate / 2, end = rate * 5 / 4;
            var schedule = SpellModel.Schedule(new[] { new Lane(0, 0, row), new Lane(1, 0, other) }, rate);
            Require(schedule.ContainsKey(0) && schedule.ContainsKey(end) && schedule.ContainsKey(rate / 4),
                "Independent lanes execute at their cumulative wait boundary.");
            Require(SpellModel.TimingAt(make, 0, 0, rate).Phase == SpellModel.CardPhase.Action &&
                SpellModel.TimingAt(make, 0, 1, rate).Phase == SpellModel.CardPhase.Executed &&
                SpellModel.TimingAt(make, 0, 1, rate, 6).Phase == SpellModel.CardPhase.Action &&
                SpellModel.TimingAt(wait, 0, middle / 2, rate).Progress == .5f &&
                SpellModel.TimingAt(wait, 0, middle, rate).Phase == SpellModel.CardPhase.Executed &&
                SpellModel.TimingAt(longer, middle, middle, rate).Phase == SpellModel.CardPhase.Waiting &&
                SpellModel.TimingAt(longer, middle, middle, rate).Progress == 0 &&
                SpellModel.TimingAt(push, end, end-1, rate).Phase == SpellModel.CardPhase.Future &&
                SpellModel.TimingAt(push, end, end, rate).Phase == SpellModel.CardPhase.Action &&
                SpellModel.TimingAt(push, rate/4, rate/4, rate).Phase == SpellModel.CardPhase.Action,
                "Adjacent waits, independent lanes, exact instantaneous action and optional flash match the replay tick.");
            var pauses = SpellModel.WaitUntil(row, end + 1, rate);
            Require(pauses.Length == 1 && SpellModel.PauseTicks(pauses[0], rate) == 1 &&
                SpellModel.TimingAt(pauses[0], end, end, rate).Phase == SpellModel.CardPhase.Waiting &&
                SpellModel.TimingAt(push, end+1, end+1, rate).Phase == SpellModel.CardPhase.Action,
                "Timed append highlights its exact inserted one-tick wait and subsequent action.");
            Debug.Log("ORDER_CARD_TIMING_OK");
        }

        public static void LiveGizmoPreviewSmoke()
        {
            var context = new SpellContext(1, 0);
            var creator = new Card(CardKind.CreateSphere, aimOffset: new Unity.Mathematics.float3(.2f, .3f, 0));
            var moved = DuelPrototype.SpawnDraftDelta(context, creator, new Unity.Mathematics.float3(.7f, .65f, -.25f));
            var target = DuelPrototype.SpawnDraftDelta(context, new Card(CardKind.Push, Modifier.AimAtVial),
                new Unity.Mathematics.float3(1, 2, 3));
            Require(Unity.Mathematics.math.distance(moved, new Unity.Mathematics.float3(.5f, .35f, -.25f)) < .001f &&
                    target.Equals(Unity.Mathematics.float3.zero) &&
                    creator.AimOffset.Equals(new Unity.Mathematics.float3(.2f, .3f, 0)),
                "Creator draft translates the rendered group only; targeted push draft and saved card are unchanged.");
            Debug.Log("ORDER_LIVE_GIZMO_PREVIEW_OK");
        }

        public static void SandboxPresetsSmoke()
        {
            var lanes = new[]
            {
                new Lane(-1, 1, new[] {
                    new Card(CardKind.CreateSphere, aimOffset: new Unity.Mathematics.float3(.1234567f,.36f,-.2f)),
                    new Card(CardKind.Grow, strength: 1.5f),
                    new Card(CardKind.Split, Modifier.AxisZ),
                    new Card(CardKind.Pause, strength: 1f/ArenaSimulation.TickRate),
                    new Card(CardKind.Compress, Modifier.AxisY, strength: .8f),
                    new Card(CardKind.Push, Modifier.AimAtVial,
                        aimOffset: new Unity.Mathematics.float3(-.25f,.2f,.3f), strength: 1.25f)
                }),
                new Lane(-1, 0, Array.Empty<Card>()),
                new Lane(1, 1, new[] {
                    new Card(CardKind.CreateCube), new Card(CardKind.Heavier, strength: 2.5f),
                    new Card(CardKind.Spin, strength: .75f), new Card(CardKind.Shrink, strength: .5f),
                    new Card(CardKind.Lighter, strength: .25f) }),
                new Lane(1, 0, Array.Empty<Card>())
            };
            var scenario = new SandboxPresets.Scenario("Тестовая дуэль", lanes, 1);
            string encoded = SandboxPresets.Encode(scenario);
            Require(SandboxPresets.TryDecode(encoded, out var decoded) &&
                decoded.Title == scenario.Title && decoded.Tick == scenario.Tick && DuelPrototype.SameLanes(decoded.Lanes, lanes),
                "All scenario fields, all 11 cards, empty lanes, stable slots and ordering round trip exactly.");
            Require(!SandboxPresets.TryDecode(encoded.Replace("\"version\": 1", "\"version\": 99"), out _) &&
                !SandboxPresets.TryDecode("{", out _) &&
                !SandboxPresets.TryDecode(SandboxPresets.Encode(new SandboxPresets.Scenario("bad",
                    new[] {new Lane(-1,0,new[] {new Card(CardKind.CreateCube), new Card(CardKind.CreateSphere)}),
                        new Lane(1,0,Array.Empty<Card>())},0)),out _),
                "Unsupported versions, malformed data and duplicate creators are rejected.");
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "order-preset-test-" + Guid.NewGuid().ToString("N"));
            var root = new GameObject("Order persistence check");
            try
            {
                var arena = root.AddComponent<DuelPrototype>();
                arena.InitializeArena();
                Require(arena.VerifyPresetApplication(folder, scenario),
                    "Startup restore, load, invalid-file no-op, atomic overwrite and corrupt backup preservation work.");
                string file = System.IO.Path.Combine(folder, "scenario-immutable.json");
                SandboxPresets.Write(file, scenario, replace: false);
                bool rejected = false;
                try { SandboxPresets.Write(file, scenario, replace: false); }
                catch (System.IO.IOException) { rejected = true; }
                Require(rejected && SandboxPresets.TryRead(file, out _),
                    "A named save cannot overwrite an existing scenario file.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, true);
            }
            Debug.Log("ORDER_SANDBOX_PRESETS_OK");
        }

        public static void ScrollRowsSmoke()
        {
            var row=new Rect(100,300,382,73);
            var shortRow=DuelPrototype.FlatMetrics(row,10);
            var longRow=DuelPrototype.FlatMetrics(row,23);
            Require(shortRow.MaxScroll==0&&longRow.MaxScroll>250&&
                DuelPrototype.FlatCardRect(row,23,0).width>=33.5f&&
                DuelPrototype.FlatCardRect(row,23,0).height>=41,
                "A 23-card row scrolls at a readable scale rather than compressing into dots.");
            var first=DuelPrototype.FlatCardRect(row,23,0,0);
            var last=DuelPrototype.FlatCardRect(row,23,22,longRow.MaxScroll);
            Require(first.xMin>=row.xMin&&last.xMax<=row.xMax&&
                Mathf.Abs(last.xMax-(row.xMax-4))<.01f&&
                DuelPrototype.FlatInsertionAt(row,23,row.xMin,0)==0&&
                DuelPrototype.FlatInsertionAt(row,23,row.xMax,longRow.MaxScroll)==23,
                "Scrolling aligns both endpoints and preserves absolute insertion indices.");
            float scroll=longRow.MaxScroll*.5f;
            var middle=DuelPrototype.FlatCardRect(row,23,11,scroll);
            Require(DuelPrototype.FlatInsertionAt(row,23,middle.center.x-.1f,scroll)==11&&
                DuelPrototype.FlatInsertionAt(row,23,middle.center.x+.1f,scroll)==12,
                "Dropping around a scrolled card uses its real index, not its clipped viewport index.");
            var aimed=new Card(CardKind.Push,Modifier.AimAtVial,
                new Unity.Mathematics.float3(.3f,.7f,-.5f),1.25f);
            var straight=DuelPrototype.PushModeCard(aimed,false);
            var again=DuelPrototype.PushModeCard(straight,true);
            Require(straight.Black==Modifier.None&&straight.AimOffset.Equals(aimed.AimOffset)&&
                straight.Strength==aimed.Strength&&again.Equals(aimed),
                "Inspector Push mode restores target coordinates and strength after straight/aimed toggles.");
            Debug.Log("ORDER_SCROLL_PUSH_OK");
        }

        public static void CardNamesSmoke()
        {
            // Use the ordinary runtime font with the same no-padding label geometry.
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            Require(font != null, "Runtime card font is present.");
            var style = new GUIStyle
            {
                font = font, fontStyle = FontStyle.Bold, padding = new RectOffset(0,0,0,0),
                margin = new RectOffset(0,0,0,0), wordWrap = false, clipping = TextClipping.Clip
            };
            Vector2 Measure(string text, int size) { style.fontSize = size; return style.CalcSize(new GUIContent(text)); }
            foreach (int count in new[]{8,9,10,23})
            foreach (float width in new[] {1120f, 1440f / (900f / 730f)})
            {
                var panel = DuelPrototype.FlatSidePanel(width, 730, 0, 2);
                var strip = new Rect(panel.x + 74, panel.y + 18, panel.width - 80, 73);
                var rect = DuelPrototype.FlatCardRect(strip, count, 0);
                var area = DuelPrototype.CardTitleArea(rect);
                foreach (CardKind kind in Enum.GetValues(typeof(CardKind)))
                {
                    var fit = DuelPrototype.FitCardTitle(rect, kind, Measure);
                    Require(fit.Size > 0 && (fit.First.TrimEnd('-') + fit.Last) == DuelPrototype.CardLabel(kind) &&
                        fit.LineHeight * (fit.Last.Length > 0 ? 2 : 1) <= area.height &&
                        Measure(fit.First, fit.Size).x <= area.width &&
                        (fit.Last.Length == 0 || Measure(fit.Last, fit.Size).x <= area.width),
                        $"Full {kind} name must fit without clipping in a {count}-card row, rect={rect}, fit={fit}");
                }
            }
            var compressed = new Card(CardKind.Compress, Modifier.AxisX, strength: .8f);
            var shifted = compressed.WithModifier(DuelPrototype.AxisModifier(2));
            Require(shifted.Kind == CardKind.Compress && shifted.Black == Modifier.AxisZ &&
                shifted.Strength == compressed.Strength && shifted.AimOffset.Equals(compressed.AimOffset) &&
                DuelPrototype.AxisModifier(1) == Modifier.AxisY,
                "Selecting a compression axis preserves all other immutable parameters.");
            var pause = DuelPrototype.CardAtlas(10);
            Require(Mathf.Abs(pause.x - 1f/7f) < .001f && Mathf.Abs(pause.z - 3f/7f) < .001f &&
                Mathf.Abs(pause.w-1f/3f)<.001f && pause != DuelPrototype.CardAtlas(5),
                "Pause has a distinct atlas region, not a recycled action.");
            Debug.Log("ORDER_CARD_NAMES_OK");
        }

        public static void CompactHudSmoke()
        {
            foreach (float width in new[] {1120f, 1440f, 2200f})
            {
                float wide = Mathf.Min(1150, width - 52);
                float left = (width - wide) * .5f;
                var strip = DuelPrototype.CameraControlsRect(left, wide);
                Require(strip.width <= 198 && strip.height == 32 && strip.y == 29 &&
                    Mathf.Abs(strip.xMax - (left + wide)) < .001f,
                    "Compact toolbar is a single aligned row, anchored on resize.");
                for (int i = 0; i < 5; i++)
                {
                    var r = DuelPrototype.CameraControlButton(left, wide, i);
                    Require(r.width >= 32 && r.height >= 32 && strip.Contains(r.center),
                        "Each compact control retains a usable hit target.");
                    if (i > 0) Require(r.xMin > DuelPrototype.CameraControlButton(left, wide, i-1).xMax,
                        "Toolbar controls do not overlap.");
                }
            }
            Debug.Log("ORDER_COMPACT_HUD_OK");
        }

        public static void BodyLayoutSmoke()
        {
            foreach (var size in new[] { new Vector2(1120, 730), new Vector2(1680, 900) })
            {
                var blue = DuelPrototype.FlatSidePanel(size.x, size.y, 0, 2);
                var amber = DuelPrototype.FlatSidePanel(size.x, size.y, 1, 2);
                var crowded = DuelPrototype.FlatSidePanel(size.x, size.y, 0, 6);
                Require(Mathf.Abs(blue.yMax - amber.yMax) < .001f && blue.yMax < size.y - 203 &&
                        blue.xMax + 100f < amber.xMin && blue.yMin > size.y * .35f &&
                        crowded.yMax.Equals(blue.yMax) && crowded.height < 270,
                    "Both overlays are lower-left/right above replay, preserving middle/top and shrinking crowded rows.");
            }
            var left = DuelPrototype.CreatorLaneKey(2 | (3 << 22));
            var right = DuelPrototype.CreatorLaneKey(3 | (2 << 22));
            Require(left.Side == 0 && left.Slot == 1 && right.Side == 1 && right.Slot == 1,
                "Split fragments retain the initial object's side/lane identity.");
            Debug.Log("ORDER_BODY_LAYOUT_OK");
        }

        public static void CameraPanSmoke()
        {
            var forward=DuelPrototype.GroundPanDelta(Vector2.up,0,4,.05f);
            var right=DuelPrototype.GroundPanDelta(Vector2.right,0,4,.05f);
            var diagonal=DuelPrototype.GroundPanDelta(Vector2.one,0,4,.05f);
            var touch=DuelPrototype.TouchGroundPanDelta(new Vector2(30,0),0,4,600);
            Require(touch.x>0&&touch.y==0&&Mathf.Abs(touch.z)<.001f&&DuelPrototype.TouchGroundPanDelta(Vector2.zero,45,4,600)==Vector3.zero,"Moving two fingers together translates the scene opposite the gesture; a stationary pinch does not pan.");
            Require(forward.z<0&&right.x<0&&forward.y==0&&right.y==0&&
                Mathf.Abs(diagonal.magnitude-forward.magnitude)<.001f,
                "WASD moves in the horizontal camera-relative plane, without faster diagonal motion.");
            var root=new GameObject("Camera pan check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                var camera=arena.InitializeArena();
                Require(arena.VerifyCameraPan(camera),
                    "Both projections translate pivot and camera together while preserving rotation, zoom and trace; reset restores center.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_CAMERA_PAN_OK");
        }

        public static void WorldCoordinatesSmoke()
        {
            var root=new GameObject("World coordinate editing check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                var camera=arena.InitializeArena();
                Require(arena.VerifyWorldCoordinateFields(camera),
                    "Numeric world positions and gizmo target match in two independent rows of each side; stored offsets remain different.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            foreach(int side in new[]{-1,1})
            {
                var ctx=new SpellContext(side,20);
                var world=new Unity.Mathematics.float3(side*.1f,.42f,0f);
                var offset=SpellModel.CreatorWorldOffset(ctx,world);
                var actual=SpellModel.SpawnPoint(ctx,offset);
                Require(Mathf.Abs(actual.x-side*.43f)<.001f&&Mathf.Abs(actual.y-.42f)<.001f,
                    "World input cannot create across the dividing plane or beneath table.");
            }
            Debug.Log("ORDER_WORLD_COORDINATES_OK");
        }

        public static void GizmoPriorityAndManaSmoke()
        {
            var root=new GameObject("Gizmo overlapping body check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                var camera=arena.InitializeArena();
                Require(arena.VerifyGizmoPriority(camera),
                    "A rendered handle over another pickable body captures pointer before the body, including release.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Require(DuelPrototype.ManaDanger(0) == 0 &&
                DuelPrototype.ManaDanger(.1f)<.03f &&
                Mathf.Abs(DuelPrototype.ManaDanger(2.25f)-.5f)<.001f &&
                DuelPrototype.ManaDanger(3.5f)>.75f &&
                DuelPrototype.ManaDanger(4.5f)==1 &&
                DuelPrototype.ManaDanger(8f)==1,
                "Continuous vial speed gradient has exact rest, yellow midpoint and red reference.");
            Debug.Log("ORDER_GIZMO_PRIORITY_MANA_OK");
        }

        public static void GizmoWoodNudgeSmoke()
        {
            var context=new SpellContext(-1,0);
            var card=new Card(CardKind.CreateCube,aimOffset:new Unity.Mathematics.float3(.2f,.3f,0));
            var moved=DuelPrototype.NudgedParameter(card,0,1,SpellModel.CreatorOffsetRange(context,0));
            var clamped=DuelPrototype.NudgedParameter(card.WithAim(new Unity.Mathematics.float3(10,0,0),1),0,1,SpellModel.CreatorOffsetRange(context,0));
            var compressed=new Card(CardKind.Compress,Modifier.AxisY,strength:.8f);
            var reduced=DuelPrototype.NudgedParameter(compressed,3,-1,(.25f,1f));
            var wait=new Card(CardKind.Pause,strength:.5f);
            var oneTick=DuelPrototype.NudgedParameter(wait,3,1,(1f/120f,5f));
            Require(Mathf.Abs(moved.AimOffset.x-.3f)<.0001f &&
                Mathf.Abs(clamped.AimOffset.x-SpellModel.CreatorOffsetRange(context,0).Max)<.0001f &&
                Mathf.Abs(reduced.Strength-.75f)<.0001f&&reduced.Black==compressed.Black&&
                SpellModel.PauseTicks(oneTick,120)==61&&SpellModel.PauseTicks(wait,120)==60,
                "Nudge moves by 0.1m or small bounded coefficient; a pause changes exactly one tick.");
            foreach(var aspect in new[]{new Unity.Mathematics.float3(1),new Unity.Mathematics.float3(.25f,.6f,1)})
            {
                var mesh=DuelPrototype.ChamferedBox(aspect);
                try
                {
                    var model=new BodyState(0,Unity.Mathematics.float3.zero,Unity.Mathematics.float3.zero,
                        Unity.Mathematics.quaternion.identity,scale:1.75f,aspect:aspect);
                    var physical=ArenaSimulation.DynamicBounds(model);
                    var extent=physical.Max-physical.Min;
                    var visual=new Unity.Mathematics.float3(mesh.bounds.size.x,mesh.bounds.size.y,mesh.bounds.size.z)*
                        ArenaSimulation.CubeSize*aspect*model.Scale;
                    Require(Unity.Mathematics.math.distance(extent,visual)<.001f&&mesh.vertexCount>60,
                        "Small beveled visual and actual compressed BoxCollider have identical outer dimensions.");
                }
                finally{UnityEngine.Object.DestroyImmediate(mesh);}
            }
            var shader=Resources.Load<Shader>("OrderGizmo");
            Require(shader!=null,"Dedicated depth-independent gizmo shader is present.");
            Debug.Log("ORDER_GIZMO_WOOD_NUDGE_OK");
        }

        public static void ParameterInputSmoke()
        {
            Require(DuelPrototype.TryParameterNumber("1,25", -3, 3, out var a) && a == 1.25f &&
                    DuelPrototype.TryParameterNumber("-0.375", -3, 3, out var b) && b == -.375f &&
                    !DuelPrototype.TryParameterNumber("1,2.3", -3, 3, out _) &&
                    !DuelPrototype.TryParameterNumber("NaN", -3, 3, out _) &&
                    !DuelPrototype.TryParameterNumber("Infinity", -3, 3, out _) &&
                    DuelPrototype.TryParameterNumber("4", -3, 3, out var high) && high==3 &&
                    DuelPrototype.TryParameterNumber("-90", -3, 3, out var low) && low==-3 &&
                    DuelPrototype.TryParameterNumber("90", .1f, 5f, out var duration) && duration==5 &&
                    !DuelPrototype.TryParameterNumber("", -3, 3, out _),
                "Numeric input accepts decimal comma/dot, clamps valid out-of-range numbers and rejects malformed/nonfinite input.");
            var blue = DuelPrototype.TeamPaper(0); var amber = DuelPrototype.TeamPaper(1);
            Require(blue.b > blue.r && amber.r > amber.b, "Both teams have visibly different card paper.");
            Debug.Log("ORDER_PARAMETER_INPUT_OK");
        }

        public static void ActiveSpringSmoke()
        {
            var root=new GameObject("Active spring replay visual check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                Require(arena.VerifyActiveSpringVisual(),"Unselected active Link uses interpolated recorded centres; expires or hides if target missing.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_ACTIVE_SPRING_OK");
        }

        public static void NamedFunctionSmoke()
        {
            var pause=new Card(CardKind.Pause,strength:.25f);
            var split=new Card(CardKind.Split,Modifier.AxisX);
            var inner=SpellFunctions.Make("Разрез",new[]{pause,split},2);
            var outer=SpellFunctions.Make("Повтор",new[]{inner,new Card(CardKind.Spin,strength:.5f)},2);
            var zero=SpellFunctions.Make("Тождество",new[]{new Card(CardKind.Grow)},0);
            var create=new Card(CardKind.CreateCube,aimOffset:new float3(0,1,0));
            var nested=new[]{create,outer,zero};
            var explicitCards=new[]{create,pause,split,pause,split,new Card(CardKind.Spin,strength:.5f),
                pause,split,pause,split,new Card(CardKind.Spin,strength:.5f)};
            Require(SpellFunctions.Expand(nested).SequenceEqual(explicitCards)&&
                SpellModel.ScheduledEndTick(nested,120)==120&&SpellModel.ScheduledCardInterval(nested,1,120).End==120,
                "Nested reusable repeat expands exactly, preserving independent pauses and repeat-zero identity.");
            var rows=new[]{new Lane(-1,0,nested),new Lane(1,0,Array.Empty<Card>())};
            var expanded=new[]{new Lane(-1,0,explicitCards),new Lane(1,0,Array.Empty<Card>())};
            var opening=ArenaSimulation.OpeningSnapshot();
            using(var a=ArenaSimulation.Begin(opening,rows,true))
            using(var b=ArenaSimulation.Begin(opening,expanded,true))
            {
                a.Advance(135);b.Advance(135);
                Require(a.Trace.Frames.Count==b.Trace.Frames.Count&&
                    a.Trace.Frames.Zip(b.Trace.Frames,(x,y)=>x.SequenceEqual(y)).All(x=>x)&&
                    a.Trace.Contacts.SequenceEqual(b.Trace.Contacts),"Actual physics of nested function is bitwise explicit composition.");
            }
            var json=SandboxPresets.Encode(new SandboxPresets.Scenario("Nested functions",rows,0));
            Require(SandboxPresets.TryDecode(json,out var saved)&&DuelPrototype.SameLanes(rows,saved.Lanes),
                "Nested definition, name, repeat, all parameters survive version-1 roundtrip.");
            var own=SandboxPresets.Encode(new SandboxPresets.Scenario("AI functions",new[]{rows[0]},0));
            var response=JsonUtility.ToJson(new AiTurnExchange.Response{version=1,side=-1,turnId="function-turn",ownScenarioJson=own});
            Require(AiTurnExchange.TryApply(response,"function-turn",-1,rows,out var merged,out _)&&
                DuelPrototype.SameLanes(rows,merged),"Game-side AI contract accepts bounded functions and preserves opponent rows.");
            var creator=SpellFunctions.Make("Создать",new[]{create},2);
            Require(!SpellModel.CanInsert(Array.Empty<Card>(),creator)&&!SpellModel.CanInsert(new[]{create},
                SpellFunctions.Make("Создать один",new[]{create})), "No extra creator can be hidden in repeated function.");
            Require(!SpellFunctions.TryMake("Too deep",new[]{SpellFunctions.Make("3",new[]{outer})},1,out _)&&
                !SpellFunctions.TryMake("Too many",Enumerable.Repeat(inner,17).ToArray(),8,out _)&&
                !SpellFunctions.TryMake("Unbounded",new[]{pause},9,out _),
                "Recursive nesting, expansion and repeat count are bounded.");
            var root=new GameObject("Function UI and random hand");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                Require(arena.VerifyFunctionEditor(),"Selected range becomes a named immutable function; repeat and unpack work, no second creator.");
                Require(arena.VerifyFunctionHand(),"Expanded cards consume the exact random-hand inventory; no hidden free cards or opponent edits.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log($"ORDER_NAMED_FUNCTION_OK actions={explicitCards.Length} wait={SpellModel.ScheduledEndTick(nested,120)}");
        }

        public static void PedestalGeometrySmoke()
        {
            using(var collider=ArenaSimulation.PedestalCollider())
            {
                var bounds=collider.Value.CalculateAabb(Unity.Mathematics.RigidTransform.identity,1);
                Require(math.all(math.abs((bounds.Max-bounds.Min)-PedestalGeometry.BoundsSize)<.001f),
                    "Compound total AABB exactly matches shared pedestal geometry.");
                foreach(var part in PedestalGeometry.Parts)
                {
                    var probe=new Unity.Physics.PointDistanceInput{
                        Position=part.Offset+new float3(part.Size.x*.5f+.012f,0,0),MaxDistance=.1f,
                        Filter=Unity.Physics.CollisionFilter.Default};
                    Require(collider.Value.CalculateDistance(probe,out var hit)&&Mathf.Abs(hit.Distance-.012f)<.003f,
                        "Every rendered box's side has the identical physical boundary.");
                }
            }
            var sphere=new BodyState(1,new float3(4+.325f+.21f+.05f,1.31f,0),new float3(-3,0,0),
                quaternion.identity,scale:.5f,shape:BodyShape.Sphere);
            using(var calc=ArenaSimulation.Begin(new[]{sphere},Array.Empty<Lane>(),true))
            {
                calc.Advance(12);
                var contact=calc.Trace.Contacts.FirstOrDefault(c=>c.ClosingSpeed>1&&(c.BodyA==-13||c.BodyB==-13));
                Require(contact.Tick>0&&contact.Tick<=6&&calc.Trace.Frames[contact.Tick][0].Position.x>4+.24f+.21f-.015f,
                    "Sphere collides with visible capital before entering old narrow core.");
            }
            var root=new GameObject("Pedestal AABB check");
            try{var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                Require(arena.VerifyPedestalGeometry(),"Every physical box has same world-space rendered center and dimensions.");}
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_PEDESTAL_GEOMETRY_OK");
        }

        public static void LathedGlassSmoke()
        {
            var pieces=new List<float3>();
            for(int part=0;part<GlassShards.GlassCount;part++)
            {
                var shape=GlassShards.Geometry(GlassShards.SampleId(part));
                for(int i=0;i<shape.OuterCount;i++)pieces.Add(shape.Vertices[i]+shape.Origin);
            }
            foreach(var ring in RoundGeometry.VialProfile)
                for(int i=0;i<40;i++)
                {
                    float angle=2*math.PI*i/40;
                    var point=new float3(math.cos(angle)*ring.y*ArenaSimulation.VialSize.x,
                        ring.x*ArenaSimulation.VialSize.y,math.sin(angle)*ring.y*ArenaSimulation.VialSize.x);
                    Require(pieces.Any(p=>math.distance(p,point)<1e-5f),"The eight glass sectors reproduce every vertex of the original bottle silhouette.");
                }
            var vial=ArenaSimulation.OpeningSnapshot()[1].With(velocity:new float3(1,2,3));
            var shards=GlassShards.ReplaceBroken(new[]{vial},2);
            Require(shards.Length==9&&shards.Count(b=>b.Shape==BodyShape.GlassShard)==8&&
                shards.Count(b=>b.Shape==BodyShape.CorkFragment)==1&&Mathf.Abs(shards.Sum(b=>b.Mass)-vial.Mass)<1e-5f,
                "Eight thin glass sectors plus separate physical cork, total mass conserved.");
            var momentum=float3.zero;
            foreach(var shard in shards)momentum+=shard.Velocity*shard.Mass;
            Require(math.distance(momentum,vial.Velocity*vial.Mass)<.0001f,"Fracture preserves total linear momentum.");
            var cork=shards.First(b=>b.Shape==BodyShape.CorkFragment);
            Require(math.distance(cork.Position,vial.Position+math.rotate(vial.Rotation,new float3(0,.335f,0)))<.0001f,
                "Cork starts at the original visible stopper pose.");
            Debug.Log("ORDER_LATHED_GLASS_OK regions=8 cork=1");
        }

        public static void PhysicalGlassSmoke()
        {
            var opening=ArenaSimulation.OpeningSnapshot();
            var idle=ArenaSimulation.Evaluate(opening,Array.Empty<Lane>(),true);
            Require(idle.BrokenVials==0&&idle.Frames.All(f=>f.Count==2)&&
                idle.Frames.Last().All(b=>b.Position.y>1.60f&&math.length(b.Velocity)<.08f),
                "Mirrored 2-degree opening vials settle safely without spells.");
            Require(opening[0].Rotation.value.z==-opening[1].Rotation.value.z&&
                math.abs(opening[0].Position.y-opening[1].Position.y)<1e-5f,
                "Initial tilt and exact support elevation are mirrored.");
            var projectile=new BodyState(1,SpellModel.Vial(1)+new float3(.73f,.15f,0),new float3(-6,0,0),quaternion.identity);
            var initial=new[]{opening[1],projectile};
            var trace=ArenaSimulation.Evaluate(initial,Array.Empty<Lane>(),true);
            var repeat=ArenaSimulation.Evaluate(initial,Array.Empty<Lane>(),true);
            int first=trace.DecisionTick;
            Require(first>0&&trace.BrokenVials==2&&trace.Frames.Count==first+121&&
                trace.Frames[first-1].All(b=>!GlassShards.IsShard(b.Id))&&
                trace.Frames[first].Count(b=>GlassShards.IsShard(b.Id))==GlassShards.Count&&trace.Frames[first].Count(b=>b.Shape==BodyShape.CorkFragment)==1&&
                trace.Frames[first].All(b=>b.Id!=SpellModel.VialId(1))&&
                trace.Contacts.Any(c=>GlassShards.IsShard(c.BodyA)||GlassShards.IsShard(c.BodyB))&&
                trace.Frames.Zip(repeat.Frames,(a,b)=>a.SequenceEqual(b)).All(x=>x)&&
                trace.Contacts.SequenceEqual(repeat.Contacts),
                "Physics shards replace glass once, collide, preserve result/postroll and replay determinism.");
            var shard=trace.Frames[first].First(b=>GlassShards.IsShard(b.Id));
            Require(trace.Frames.Last().Any(b=>b.Id==shard.Id&&math.distance(b.Position,shard.Position)>.10f),
                "Shards have actual integrated trajectories, not static decoration.");
            Debug.Log($"ORDER_PHYSICAL_GLASS_OK shards={GlassShards.Count} first={first} last={trace.Frames.Count-1} contacts={trace.Contacts.Count} idle={idle.Frames.Count}");
        }

        public static void AdaptiveSubstepsSmoke()
        {
            var seed=ArenaSimulation.OpeningSnapshot();
            var slow=ArenaSimulation.Evaluate(seed,Array.Empty<Lane>(),true,substepCap:1);
            var ordinary=ArenaSimulation.Evaluate(seed,Array.Empty<Lane>(),true,substepCap:8);
            Require(ordinary.MaxSubstepsUsed==1&&slow.Frames.Count==ordinary.Frames.Count&&
                slow.Frames.Zip(ordinary.Frames,(a,b)=>a.SequenceEqual(b)).All(x=>x)&&slow.Contacts.SequenceEqual(ordinary.Contacts),
                "Slow supported bodies keep exact original one-substep trace.");
            var q=Unity.Mathematics.quaternion.identity;
            var fast=new[]{
                new BodyState(0,new Unity.Mathematics.float3(-.432f,.84f,0),new Unity.Mathematics.float3(66f,15.5f,0),q,scale:2f,mass:2.5f),
                new BodyState(1,new Unity.Mathematics.float3(2.1f,.483f,0),new Unity.Mathematics.float3(-17.05f,6.81f,0),q,scale:1.15f)
            };
            var bound=ArenaSimulation.SubstepBound(fast,1f/120f);
            Require(bound.Required>8&&bound.Tolerance<=.050001f&&bound.RelativeSpeed>80,
                "Physical separation bound selects adaptively and exposes saturation instead of hiding it.");
            RoundTrace Run(int cap)
            {
                using var calculation=ArenaSimulation.Begin(fast,Array.Empty<Lane>(),true,substepCap:cap);
                calculation.Advance(4);return calculation.Trace;
            }
            var old=Run(1);var adaptive=Run(8);var repeat=Run(8);
            float ContactGap(RoundTrace trace)
            {
                var hit=trace.Contacts.First(c=>c.BodyA>=0&&c.BodyB>=0&&c.ClosingSpeed>1);
                var frame=trace.Frames[hit.Tick];
                var a=frame.First(b=>b.Id==hit.BodyA);var b=frame.First(b=>b.Id==hit.BodyB);
                float Support(BodyState body)
                {
                    var normal=Unity.Mathematics.math.rotate(Unity.Mathematics.math.inverse(body.Rotation),hit.Normal);
                    return Unity.Mathematics.math.dot(Unity.Mathematics.math.abs(normal),body.Aspect*(ArenaSimulation.CubeSize*body.Scale*.5f));
                }
                return Mathf.Abs(Unity.Mathematics.math.dot(a.Position-b.Position,hit.Normal))-Support(a)-Support(b);
            }
            float previousGap=ContactGap(old),newGap=ContactGap(adaptive);
            Require(previousGap>.15f&&newGap<.07f&&adaptive.MaxSubstepsUsed<=8&&adaptive.SaturatedTicks>0&&
                adaptive.Frames.Count==5&&adaptive.Frames.Zip(repeat.Frames,(a,b)=>a.SequenceEqual(b)).All(x=>x)&&
                adaptive.Contacts.SequenceEqual(repeat.Contacts),
                "Fast relative contact closes the visible gap, outer recording remains 120 Hz, capped and deterministic.");
            Debug.Log($"ORDER_ADAPTIVE_SUBSTEPS_OK old_gap={previousGap:F4} new_gap={newGap:F4} required={adaptive.MaxSubstepsRequired} used={adaptive.MaxSubstepsUsed}");
        }

        public static void UserTraceAndAsyncSmoke()
        {
            ScenarioRunner.Run();
            AsyncPhysicsSmoke();
        }

        public static void AsyncPhysicsSmoke()
        {
            var seed=ArenaSimulation.OpeningSnapshot();
            var rows=SpellModel.DemoLanes();
            var reference=ArenaSimulation.Evaluate(seed,rows,true);
            using(var calculation=ArenaSimulation.Begin(seed,rows,true,scheduledPhysics:true,asynchronous:true))
            {
                var timeout=System.Diagnostics.Stopwatch.StartNew();
                int waits=0;
                while(!calculation.Trace.Complete)
                {
                    calculation.Advance(16,6);
                    if(calculation.PendingJob&&!calculation.JobReady){waits++;System.Threading.Thread.Sleep(1);}
                    Require(timeout.Elapsed.TotalSeconds<40,"Asynchronous job progress completes within bounded test.");
                }
                var trace=calculation.Trace;
                Require(calculation.MainSteps==0&&calculation.WorkerJobs>0&&waits>0&&trace.Frames.Count==reference.Frames.Count&&trace.BrokenVials==reference.BrokenVials,
                    "Worker yields control before publishing and completes same trace.");
                for(int t=0;t<trace.Frames.Count;t++)
                    Require(trace.Frames[t].SequenceEqual(reference.Frames[t]),$"Async bitwise frame {t}");
                Require(trace.Contacts.SequenceEqual(reference.Contacts),"Async contacts exactly match immediate.");
                Debug.Log($"ORDER_ASYNC_PHYSICS_OK frames={trace.Frames.Count} waits={waits} elapsed_ms={timeout.Elapsed.TotalMilliseconds:F1}");
            }
            var cancelled=ArenaSimulation.Begin(seed,rows,true,scheduledPhysics:true,asynchronous:true);
            cancelled.Advance(1);
            int oldCount=cancelled.Trace.Frames.Count;
            var latest=ArenaSimulation.Begin(seed,new[]{new Lane(-1,0,new[]{new Card(CardKind.CreateCube)})},
                scheduledPhysics:true,asynchronous:true);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(!cancelled.TryRetire())
            {
                System.Threading.Thread.Sleep(1);
                Require(timer.Elapsed.TotalSeconds<5,"Pending worker is disposed when finished.");
            }
            Require(cancelled.Trace.Frames.Count==oldCount&&latest.Trace.Frames.Count==1&&
                !ReferenceEquals(cancelled.Trace,latest.Trace),"Retired generation never publishes late frames into new trace.");
            latest.AdvanceTo(3,3);
            while(latest.Trace.Frames.Count<4){latest.AdvanceTo(3,3);System.Threading.Thread.Sleep(1);}
            Require(latest.Trace.Frames.Count==4&&DuelPrototype.FrameCounterText(latest.Trace,3,-1)=="кадр 3 / 3+"&&
                DuelPrototype.FrameCounterText(latest.Trace,3,8)=="→8 / 3+","Lazy worker seeks exactly and frame counter identifies available/pending frame.");
            latest.Dispose();
            Debug.Log("ORDER_ASYNC_CANCEL_AND_LAZY_OK");
        }

        public static void SpawnTransformSmoke()
        {
            var seed=ArenaSimulation.OpeningSnapshot();
            var original=new Card(CardKind.CreateCube);
            var rotated=original.WithSpawnEuler(new float3(0,0,45));
            var rows=new[]{new Lane(-1,0,new[]{rotated}),new Lane(1,0,Array.Empty<Card>())};
            var context=new SpellContext(-1,0);
            var body=SpellModel.Compose(seed,rows).Single(b=>b.Id==context.ObjectId);
            Require(math.abs(body.Position.y-.42f*math.sqrt(2f))<.001f&&
                math.abs(math.dot(body.Rotation.value,SpellModel.CreatorRotation(rotated).value))>.99999f,
                "Rotated cube starts at valid support height with actual quaternion.");
            var near=rotated.WithAim(new float3(10,0,0),1);
            var point=SpellModel.CreatorPoint(context,near,near.AimOffset);
            Require(point.x<-.6f&&point.y>.59f,"Rotation respects the own-side half extent.");
            var sphere=new Card(CardKind.CreateSphere).WithSpawnEuler(new float3(50,10,80));
            Require(math.distance(SpellModel.CreatorPoint(context,sphere,sphere.AimOffset),SpellModel.SpawnPoint(context))<.001f,
                "Sphere orientation does not change support geometry.");
            Require(SandboxPresets.TryDecode(SandboxPresets.Encode(new SandboxPresets.Scenario("Rotation",rows,0)),out var roundtrip)&&
                DuelPrototype.SameLanes(rows,roundtrip.Lanes)&&!original.Equals(rotated)&&rotated.WithAim(default,1).SpawnEuler.Equals(rotated.SpawnEuler),
                "Immutable rotation roundtrips and survives position edits.");
            var old=SandboxPresets.Encode(new SandboxPresets.Scenario("Old",new[]{new Lane(-1,0,new[]{original}),rows[1]},0));
            Require(SandboxPresets.TryDecode(old,out var prior)&&prior.Lanes[0].Whites[0].SpawnEuler.Equals(float3.zero),
                "Old zero rotation remains identity.");
            var turned=DuelPrototype.ApplyWorldRotation(rotated,1,50);
            var expected=math.mul(quaternion.RotateY(math.radians(50)),SpellModel.CreatorRotation(rotated));
            Require(math.abs(math.dot(SpellModel.CreatorRotation(rotated.WithSpawnEuler(turned)).value,expected.value))>.9999f,
                "World-space ring rotation composes on the world axis.");
            var root=new GameObject("Transform gizmo check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();var camera=arena.InitializeArena();
                Require(arena.VerifyTransformGizmo(camera),"Translation handles and rotation rings coexist, hit testing and hiding work.");
                Require(arena.VerifyTimelineGhostHover(),"Timeline hover uses only available exact footage and reuses the ghost pool without seeking.");
                Debug.Log("ORDER_TIMELINE_GHOST_OK");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_SPAWN_TRANSFORM_OK");
        }

        public static void IncrementalPrefixSmoke()
        {
            var seed=ArenaSimulation.OpeningSnapshot();
            var creator=new Card(CardKind.CreateCube,aimOffset:new Unity.Mathematics.float3(0,.2f,0));
            var freeze=new Card(CardKind.Freeze,duration:2f);
            var wait=new Card(CardKind.Pause,strength:1f);
            var push=new Card(CardKind.Push,strength:.15f);
            Lane[] Layout(params Card[] tail)=>new[]{
                new Lane(-1,0,new[]{creator,freeze,wait,new Card(CardKind.Reflect,duration:2f),wait}.Concat(tail).ToArray()),
                new Lane(1,0,new[]{new Card(CardKind.CreateSphere)})};
            var oldRows=Layout(push,wait,new Card(CardKind.Grow));
            var old=ArenaSimulation.Evaluate(seed,oldRows,true);
            void Compare(Lane[] rows,int reused)
            {
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var full=ArenaSimulation.Evaluate(seed,rows,true);
                double fullMs=timer.Elapsed.TotalMilliseconds;timer.Restart();
                using var c=ArenaSimulation.Begin(seed,rows,true,previous:old);
                Require(c.Trace.ReusedTicks==reused,"Exact common segment boundary chosen.");
                while(!c.Trace.Complete)c.Advance(64);
                var t=c.Trace;
                Require(t.Frames.Count==full.Frames.Count&&t.BrokenVials==full.BrokenVials&&t.DecisionTick==full.DecisionTick&&
                    t.Frames.Zip(full.Frames,(a,b)=>a.SequenceEqual(b)).All(x=>x)&&t.Contacts.SequenceEqual(full.Contacts)&&
                    t.TimelineContacts.SequenceEqual(full.TimelineContacts)&&t.SubdividedTicks==full.SubdividedTicks&&
                    t.SaturatedTicks==full.SaturatedTicks&&t.PeakSpellBodies==full.PeakSpellBodies&&
                    t.MaxSubstepsUsed==full.MaxSubstepsUsed&&t.MaxSubstepsRequired==full.MaxSubstepsRequired&&
                    t.MaxPredictedRelativeStep==full.MaxPredictedRelativeStep,"Incremental frame/contact/metadata equality.");
                Debug.Log($"ORDER_INCREMENTAL_CASE reused={reused} frames={t.Frames.Count} full_ms={fullMs:F1} resume_ms={timer.Elapsed.TotalMilliseconds:F1}");
            }
            Compare(Layout(push.WithAim(default,.17f),wait,new Card(CardKind.Grow)),240);
            Compare(Layout(new Card(CardKind.Pause,strength:.5f),push,wait,new Card(CardKind.Grow)),120);
            Compare(Layout(),120);
            var changed=Layout(push);
            changed[0]=new Lane(-1,0,new[]{creator.WithAim(new Unity.Mathematics.float3(0,.3f,0),1),freeze,wait,push});
            Compare(changed,0);
            string fixture=Environment.GetEnvironmentVariable("ORDER_WORKER_FIXTURE");
            if(SandboxPresets.TryRead(fixture,out var scenario))
            {
                var original=ArenaSimulation.Evaluate(seed,scenario.Lanes,true);
                var changedRows=EditHistory.Copy(scenario.Lanes);
                int chosen=-1,index=-1,bestTick=0;
                for(int i=0;i<changedRows.Length;i++)
                    for(int j=0;j<changedRows[i].Whites.Count;j++)
                    {
                        var card=changedRows[i].Whites[j];
                        int tick=SpellModel.ScheduledCardInterval(changedRows[i].Whites,j,ArenaSimulation.TickRate).Start;
                        if(card.Kind==CardKind.Push&&tick>bestTick&&tick<original.Frames.Count&&original.Checkpoints.ContainsKey(tick))
                        {chosen=i;index=j;bestTick=tick;}
                    }
                if(chosen>=0)
                {
                    var row=changedRows[chosen];var c= row.Whites.ToArray();
                    var prior=c[index];c[index]=prior.WithAim(prior.AimOffset,prior.Strength>.1f?prior.Strength*.9f:prior.Strength+.1f);
                    changedRows[chosen]=new Lane(row.Side,row.Slot,c);
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    var full=ArenaSimulation.Evaluate(seed,changedRows,true);
                    double fullMs=timer.Elapsed.TotalMilliseconds;timer.Restart();
                    using var worker=ArenaSimulation.Begin(seed,changedRows,true,scheduledPhysics:true,asynchronous:true,previous:original);
                    Require(worker.Trace.ReusedTicks==bestTick,"Complex checkpoint available at edited card.");
                    while(!worker.Trace.Complete)
                    {
                       worker.Advance(24,2);
                       if(worker.PendingJob&&!worker.JobReady)System.Threading.Thread.Sleep(1);
                       Require(timer.Elapsed.TotalSeconds<120,"Resume worker bounded.");
                    }
                    var t=worker.Trace;
                    Require(worker.MainSteps==0&&t.Frames.Count==full.Frames.Count&&t.Frames.Zip(full.Frames,(a,b)=>a.SequenceEqual(b)).All(x=>x)&&
                        t.Contacts.SequenceEqual(full.Contacts)&&t.TimelineContacts.SequenceEqual(full.TimelineContacts)&&t.DecisionTick==full.DecisionTick,
                        "Complex resumed worker matches full trace.");
                    Debug.Log($"ORDER_INCREMENTAL_COMPLEX_OK reused={bestTick} frames={t.Frames.Count} full_immediate_ms={fullMs:F1} resume_worker_ms={timer.Elapsed.TotalMilliseconds:F1}");
                }
            }
            Debug.Log("ORDER_INCREMENTAL_PREFIX_OK");
        }

        public static void OldSaveCompatibilitySmoke()
        {
            string folder=Environment.GetEnvironmentVariable("ORDER_LEGACY_PRESET_FOLDER");
            Require(!string.IsNullOrEmpty(folder)&&System.IO.Directory.Exists(folder),"Legacy backup fixture folder required.");
            int count=0;
            foreach(string path in System.IO.Directory.GetFiles(folder,"*.json"))
            {
                Require(SandboxPresets.TryRead(path,out var scenario),"Legacy preset decode: "+System.IO.Path.GetFileName(path));
                Require(SandboxPresets.IsDifferentPhysics(scenario),"Legacy version notice.");
                var json=SandboxPresets.Encode(scenario);
                Require(SandboxPresets.TryDecode(json,out var roundtrip)&&!SandboxPresets.IsDifferentPhysics(roundtrip)&&
                    roundtrip.Lanes.Length==scenario.Lanes.Length&&roundtrip.Lanes.Zip(scenario.Lanes,(a,b)=>a.Side==b.Side&&a.Slot==b.Slot&&a.Whites.SequenceEqual(b.Whites)).All(x=>x),
                    "All legacy card values and lane identities preserved under new physics version metadata.");
                count++;
            }
            Require(count>=7&&SandboxPresets.PhysicsVersion=="7.0.0","Unity 7 version and legacy fixtures.");
            Debug.Log($"ORDER_ENGINE_METADATA_OK engine={SandboxPresets.EngineVersion} physics={SandboxPresets.PhysicsVersion} old_presets={count}");
            NamedFunctionSmoke();SandboxPresetsSmoke();AiTurnSmoke();
        }
        public static void ComplexWorkerSmoke()
        {
            string path=Environment.GetEnvironmentVariable("ORDER_WORKER_FIXTURE");
            Require(SandboxPresets.TryRead(path,out var scenario),"Explicit profile fixture must decode.");
            var seed=ArenaSimulation.OpeningSnapshot();var timer=System.Diagnostics.Stopwatch.StartNew();
            var reference=ArenaSimulation.Evaluate(seed,scenario.Lanes,captureContacts:true);
            double direct=timer.Elapsed.TotalMilliseconds;timer.Restart();
            using var worker=ArenaSimulation.Begin(seed,scenario.Lanes,captureContacts:true,scheduledPhysics:true,asynchronous:true);
            int waits=0;
            while(!worker.Trace.Complete)
            {
                worker.Advance(24,2);
                if(worker.PendingJob&&!worker.JobReady){waits++;System.Threading.Thread.Sleep(1);}
                Require(timer.Elapsed.TotalSeconds<120,"Complex async worker must eventually finish.");
            }
            Require(worker.MainSteps==0&&worker.WorkerJobs>0&&worker.Trace.Frames.Count==reference.Frames.Count&&
                worker.Trace.Frames.Zip(reference.Frames,(a,b)=>a.SequenceEqual(b)).All(x=>x)&&
                worker.Trace.Contacts.SequenceEqual(reference.Contacts),"Complex saved scenario is bitwise identical on the worker.");
            Debug.Log($"ORDER_COMPLEX_WORKER_OK frames={worker.Trace.Frames.Count} jobs={worker.WorkerJobs} batches={worker.WorkerBatches} waits={waits} main_ms={direct:F1} async_ms={timer.Elapsed.TotalMilliseconds:F1}");
        }

        public static void KeyboardTrajectorySmoke()
        {
            Require(Mathf.Abs(DuelPrototype.KeyboardYawDelta(1,.02f)-1.3f)<.001f&&
                Mathf.Abs(DuelPrototype.KeyboardYawDelta(-1,.02f)+1.3f)<.001f&&DuelPrototype.KeyboardYawDelta(0,1)==0,
                "Q/E yaw is continuous, opposite and clamped by frame time.");
            var sample=DuelPrototype.ProjectedSegment(new Vector2(50,4),Vector2.zero,new Vector2(100,0));
            Require(sample.Distance==4&&sample.Fraction==.5f,"Projected segment proximity is exact.");
            var root=new GameObject("Keyboard and trajectory interaction");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();var camera=arena.InitializeArena();
                Require(arena.VerifyReplayEndHotkeys(),"R/T use actual frames and incomplete T does not invent final time.");
                Require(arena.VerifyTrajectoryPointer(camera),"Trajectory selects a split branch's exact recorded frame; distant clicks do not seek.");
                Require(arena.VerifyTrajectoryGhosts(),"Recorded hover ghosts reuse meshes and pooled objects, skip unchanged bodies, and hide on clear.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_KEYBOARD_TRAJECTORY_OK");
        }

        public static void LinkRestLengthSmoke()
        {
            var seed=ArenaSimulation.OpeningSnapshot();
            float Run(float? rest)
            {
                var one=new Lane(-1,0,new[]{new Card(CardKind.CreateCube,aimOffset:new float3(0,2,-1)),
                    new Card(CardKind.Link,linkSlot:1,linkRestLength:rest)});
                var two=new Lane(-1,1,new[]{new Card(CardKind.CreateCube,aimOffset:new float3(0,2,1))});
                using var calc=ArenaSimulation.Begin(seed,new[]{one,two});
                calc.Advance(12);
                var frame=calc.Trace.Frames.Last();
                var a=frame.First(x=>x.Id==0);var b=frame.First(x=>x.Id==2);
                return math.dot(b.Velocity-a.Velocity,math.normalizesafe(b.Position-a.Position));
            }
            float automatic=Run(null),shorter=Run(0),longer=Run(8);
            Require(Mathf.Abs(automatic)<.05f&&shorter<-.2f&&longer>.2f,
                "Automatic rest length preserves initial spacing; shorter/manual-zero attracts, longer repels.");
            var manual=new Card(CardKind.Link,linkSlot:1,linkRestLength:0);
            Require(manual.WithAim(default,5).HasLinkRestLength&&manual.WithEffect(duration:.5f).HasLinkRestLength&&
                !manual.WithLinkRestLength(null).HasLinkRestLength,"Explicit zero length is not the old Auto sentinel.");
            var layout=new[]{new Lane(-1,0,new[]{manual}),new Lane(-1,1,Array.Empty<Card>()),new Lane(1,0,Array.Empty<Card>())};
            var json=SandboxPresets.Encode(new SandboxPresets.Scenario("Link length",layout,0));
            Require(SandboxPresets.TryDecode(json,out var saved)&&saved.Lanes[0].Whites[0].HasLinkRestLength&&
                saved.Lanes[0].Whites[0].LinkRestLength==0,"Manual zero persists exactly.");
            var oldJson=SandboxPresets.Encode(new SandboxPresets.Scenario("Auto",new[]{new Lane(-1,0,new[]{manual.WithLinkRestLength(null)}),
                new Lane(-1,1,Array.Empty<Card>()),new Lane(1,0,Array.Empty<Card>())},0));
            Require(SandboxPresets.TryDecode(oldJson,out var old)&&!old.Lanes[0].Whites[0].HasLinkRestLength,
                "Old/default Link remains Auto.");
            Require(AiTurnExchange.MakeRequest("local",1,-1,60,"waiting",layout).allowedCards.First(c=>c.kind=="Link").linkRestLengthMax==10,
                "MCP advertises manual length cap.");
            Debug.Log($"ORDER_LINK_LENGTH_OK auto={automatic:F3} short={shorter:F3} long={longer:F3}");
        }

        public static void LinkGuideSmoke()
        {
            var root=new GameObject("Link target and line check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();var camera=arena.InitializeArena();
                Require(arena.VerifyLinkGuide(camera),"Link target picker accepts a distinct own existing body, rejects other roots, retains selected card, and renders exact recorded endpoints.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_LINK_GUIDE_OK");
        }

        public static void SignedAttractSmoke()
        {
            var seed=ArenaSimulation.OpeningSnapshot();
            BodyState Run(CardKind kind,float force)
            {
                var chain=new[]{new Card(CardKind.CreateCube,aimOffset:new float3(0,1,0)),
                    new Card(kind,aimOffset:new float3(2,1.42f,0),strength:force,duration:1)};
                using var calc=ArenaSimulation.Begin(seed,new[]{new Lane(-1,0,chain)});
                calc.Advance(12);
                return calc.Trace.Frames.Last().First(b=>b.Id==0);
            }
            var repel=Run(CardKind.Repel,5);var neutral=Run(CardKind.Attract,0);var attract=Run(CardKind.Attract,8);
            Require(repel.Velocity.x<-.45f&&Mathf.Abs(neutral.Velocity.x)<1e-5f&&attract.Velocity.x>.7f&&
                new Card(CardKind.Attract).Strength==8&&new Card(CardKind.Repel).Strength==8&&Card.ParameterRange(CardKind.Attract)==(0f,30f,1f),
                "Separate point-force cards repel or attract with positive magnitude, zero neutral.");
            var layout=new[]{new Lane(-1,0,new[]{new Card(CardKind.Repel,strength:5)}),new Lane(1,0,Array.Empty<Card>())};
            var json=SandboxPresets.Encode(new SandboxPresets.Scenario("Repel",layout,0));
            Require(SandboxPresets.TryDecode(json,out var saved)&&saved.Lanes[0].Whites[0].Kind==CardKind.Repel&&saved.Lanes[0].Whites[0].Strength==5,
                "Repulsion survives old-compatible save schema.");
            var legacy=json.Replace("\"Repel\"","\"Attract\"").Replace("5.0","-5.0");
            Require(SandboxPresets.TryDecode(legacy,out var migrated)&&migrated.Lanes[0].Whites[0].Kind==CardKind.Repel&&migrated.Lanes[0].Whites[0].Strength==5,
                "Legacy signed force migrates in memory.");
            var request=AiTurnExchange.MakeRequest("local",1,-1,60,"waiting",layout);
            Require(request.allowedCards.First(c=>c.kind=="Attract").strengthMin==0&&
                request.allowedCards.First(c=>c.kind=="Repel").strengthMax==30,
                "MCP advertises separate point-force cards.");
            Require(Vector3.Dot(DuelPrototype.PointForceArrow(CardKind.Repel,Vector3.zero,Vector3.right),Vector3.right)<0&&
                Vector3.Dot(DuelPrototype.PointForceArrow(CardKind.Attract,Vector3.zero,Vector3.right),Vector3.right)>0,
                "The two visual arrows must communicate the actual opposite directions.");
            var root=new GameObject("Wave radius handle check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();var camera=arena.InitializeArena();
                Require(arena.VerifyWaveGuide(camera),"Actual wave radius handle projects, drags, captures only its own area and hides when deselected.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_WAVE_RADIUS_GIZMO_OK");
            Debug.Log($"ORDER_POINT_FORCE_OK repel={repel.Velocity.x:F3} neutral={neutral.Velocity.x:F3} attract={attract.Velocity.x:F3}");
        }

        public static void RecursiveCubeSplitSmoke()
        {
            Card cut(int axis)=>new(CardKind.Split,DuelPrototype.AxisModifier(axis));
            Card create=new(CardKind.CreateCube);
            Lane Row(int side,int slot,params Card[] chain)=>new(side,slot,chain);
            var initial=ArenaSimulation.OpeningSnapshot();
            var five=new[]{create,cut(0),cut(1),cut(2),cut(0),cut(1)};
            var bodies=SpellModel.Compose(initial,new[]{Row(-1,0,five)});
            var pieces=bodies.Where(b=>b.Id>=0).ToArray();
            Require(pieces.Length==32&&pieces.Select(b=>b.Id).Distinct().Count()==32&&
                Mathf.Abs(pieces.Sum(b=>b.Mass)-1)<1e-5f&&
                pieces.All(b=>math.all(b.Aspect*(ArenaSimulation.CubeSize*b.Scale)>=SpellModel.MinimumSplitDimension)),
                "Five legal perpendicular/repeated box splits create 32 unique pieces with conserved mass.");
            var repeat=new[]{create,cut(0),cut(0),cut(0),cut(0),cut(0),cut(0)};
            var thin=SpellModel.Compose(initial,new[]{Row(-1,0,repeat)}).Where(b=>b.Id>=0).ToArray();
            Require(thin.Length==16&&thin.All(b=>Mathf.Abs(b.Aspect.x*ArenaSimulation.CubeSize-.0525f)<.001f),
                "Repeated X cuts stop at 5 cm physical width, not three cuts.");
            var seven=new[]{create,cut(0),cut(1),cut(2),cut(0),cut(1),cut(2),cut(0),cut(1),cut(2)};
            var many=SpellModel.Compose(initial,new[]{Row(-1,0,seven)});
            Require(many.Count(b=>b.Id>=0)==SpellModel.MaxRootFragments&&many.Select(b=>b.Id).Distinct().Count()==many.Length,
                "Per-root budget bounds recursion without signed ID overflow.");
            var leftRows=Enumerable.Range(0,6).Select(slot=>Row(-1,slot,seven)).ToArray();
            var rightRows=Enumerable.Range(0,6).Select(slot=>Row(1,slot,seven)).ToArray();
            var global=SpellModel.Compose(initial,leftRows.Concat(rightRows).ToArray());
            var reversed=SpellModel.Compose(initial,rightRows.Concat(leftRows).ToArray());
            Require(global.Count(b=>b.Id>=0)==SpellModel.MaxSpellBodies&&
                global.Count(b=>b.Id>=0&&SpellModel.IsLeftObject(b.Id))==SpellModel.MaxSideBodies&&
                global.Count(b=>b.Id>=0&&!SpellModel.IsLeftObject(b.Id))==SpellModel.MaxSideBodies&&global.SequenceEqual(reversed),
                "Each side owns an equal, independent spell-body budget regardless of evaluation side order.");
            var traceA=ArenaSimulation.Begin(initial,new[]{Row(-1,0,five)},true);
            using(traceA)
            using(var traceB=ArenaSimulation.Begin(initial,new[]{Row(-1,0,five)},true))
            {
                traceA.Advance(5);traceB.Advance(5);
                Require(traceA.Trace.Frames.Count==6&&traceA.Trace.Frames.Zip(traceB.Trace.Frames,(a,b)=>a.SequenceEqual(b)).All(x=>x)&&
                    traceA.Trace.Contacts.SequenceEqual(traceB.Trace.Contacts)&&traceA.Trace.PeakRootFragments==32,
                    "Actual 32-piece collider simulation repeats identically.");
            }
            var sphere=SpellModel.Compose(initial,new[]{Row(-1,0,new Card(CardKind.CreateSphere),cut(0),cut(1),cut(2),cut(1))});
            Require(sphere.Count(b=>b.Id>=0)==8,"Sphere retains its distinct three-plane geometry.");
            Debug.Log($"ORDER_RECURSIVE_CUBE_OK pieces={pieces.Length} min={thin[0].Aspect.x*ArenaSimulation.CubeSize:F4} root={SpellModel.MaxRootFragments} global={SpellModel.MaxSpellBodies}");
        }

        public static void EffectiveAxisSmoke()
        {
            foreach(var kind in new[]{CardKind.Split,CardKind.Compress})
            {
                var none=new Card(kind);
                var x=none.WithModifier(Modifier.AxisX);
                var y=none.WithModifier(Modifier.AxisY);
                var z=none.WithModifier(Modifier.AxisZ);
                Require(DuelPrototype.DisplayModifierBadge(none)==1&&DuelPrototype.DisplayModifierBadge(x)==1&&
                    DuelPrototype.DisplayModifierBadge(y)==2&&DuelPrototype.DisplayModifierBadge(z)==3&&
                    DuelPrototype.ModifierLabel(none)=="X"&&DuelPrototype.ModifierLabel(y)=="Y"&&DuelPrototype.ModifierLabel(z)=="Z",
                    "Implicit X and explicit X/Y/Z have the same visible badge and tooltip contract.");
                Lane[] Rows(Card card)=>new[]{new Lane(-1,0,new[]{new Card(CardKind.CreateCube),card})};
                var opening=ArenaSimulation.OpeningSnapshot();
                Require(SpellModel.Compose(opening,Rows(none)).SequenceEqual(SpellModel.Compose(opening,Rows(x))),
                    "Display-only default axis must retain identical physical composition.");
                var json=SandboxPresets.Encode(new SandboxPresets.Scenario("Default axis",Rows(none),0));
                Require(SandboxPresets.TryDecode(json,out var save,requireBothSides:false)&&save.Lanes[0].Whites[1].Black==Modifier.None,
                    "Old presets preserve their original implicit axis without rewriting data.");
            }
            Require(DuelPrototype.DisplayModifierBadge(new Card(CardKind.Grow))==0&&
                DuelPrototype.DisplayModifierBadge(new Card(CardKind.Push,Modifier.AimAtVial))==4,
                "Non-axis cards retain existing modifier behavior.");
            Debug.Log("ORDER_EFFECTIVE_AXIS_OK");
        }

        public static void HybridPhysicsSmoke()
        {
            var seed=ArenaSimulation.OpeningSnapshot();
            var rows=SpellModel.DemoLanes();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var reference=ArenaSimulation.Evaluate(seed,rows,true);
            double mainMs=timer.Elapsed.TotalMilliseconds;
            using var hybrid=ArenaSimulation.Begin(seed,rows,true,scheduledPhysics:true,asynchronous:true);
            int waits=0;timer.Restart();
            while(!hybrid.Trace.Complete)
            {
                hybrid.SetWorker(hybrid.Trace.Frames.Count%20<5);
                hybrid.Advance(8,6);
                if(hybrid.PendingJob&&!hybrid.JobReady){waits++;System.Threading.Thread.Sleep(1);}
                Require(timer.Elapsed.TotalSeconds<45,"Hybrid calculation stays bounded.");
            }
            Require(hybrid.WorkerJobs>0&&waits>0&&hybrid.Trace.Frames.Count==reference.Frames.Count&&
                hybrid.Trace.Frames.Zip(reference.Frames,(a,b)=>a.SequenceEqual(b)).All(x=>x)&&
                hybrid.Trace.Contacts.SequenceEqual(reference.Contacts)&&hybrid.Trace.BrokenVials==reference.BrokenVials,
                "Hybrid worker/main switches preserve exact bitwise trace, including actual contacts and shards.");
            Debug.Log($"ORDER_HYBRID_PHYSICS_OK frames={reference.Frames.Count} jobs={hybrid.WorkerJobs} waits={waits} main_ms={mainMs:F1} hybrid_ms={timer.Elapsed.TotalMilliseconds:F1}");
        }

        public static void ScheduledPhysicsSmoke()
        {
            var pos=new Unity.Mathematics.float3(-2,2,0);
            var seed=ArenaSimulation.OpeningSnapshot();
            void Compare(Lane[] rows,string label)
            {
                var stopwatch=System.Diagnostics.Stopwatch.StartNew();
                var immediate=ArenaSimulation.Evaluate(seed,rows,captureContacts:true);
                double directMs=stopwatch.Elapsed.TotalMilliseconds;stopwatch.Restart();
                var scheduled=ArenaSimulation.Evaluate(seed,rows,captureContacts:true,scheduledPhysics:true);
                double jobMs=stopwatch.Elapsed.TotalMilliseconds;
                Require(immediate.Frames.Count==scheduled.Frames.Count&&immediate.BrokenVials==scheduled.BrokenVials,
                    $"{label}: exact trace duration and outcome.");
                for(int t=0;t<immediate.Frames.Count;t++)
                    Require(immediate.Frames[t].SequenceEqual(scheduled.Frames[t]),$"{label}: bitwise frames at tick {t}.");
                Require(immediate.Contacts.SequenceEqual(scheduled.Contacts),$"{label}: bitwise collision samples.");
                Debug.Log($"ORDER_SCHEDULED_PHYSICS_OK {label} frames={scheduled.Frames.Count} main_ms={directMs:F1} scheduled_ms={jobMs:F1}");
            }
            Compare(new[]{new Lane(1,0,new[]{new Card(CardKind.CreateCube),new Card(CardKind.Push,Modifier.AimAtVial)})},"simple");
            Compare(SpellModel.DemoLanes(),"split-demo");
            Compare(new[]{new Lane(-1,0,new[]{new Card(CardKind.CreateSphere,aimOffset:pos),
                new Card(CardKind.Attract,aimOffset:new Unity.Mathematics.float3(1,1,0),duration:.5f),
                new Card(CardKind.Pause,strength:.2f),new Card(CardKind.Split,Modifier.AxisX),
                new Card(CardKind.Freeze,duration:.3f)})},"effects");
        }

        public static void CardPanelLayoutSmoke()
        {
            foreach(var size in new[]{new Vector2(1120,730),new Vector2(1168,730),new Vector2(1800,900)})
            {
                for(int side=0;side<2;side++)
                {
                var tall=DuelPrototype.BaseCardPanelBounds(size.x,size.y,side,10,5);
                var expanded=DuelPrototype.CardPanelPlacement(size.x,size.y,6,new Vector2(-1,-1),side,10,5,100).Rect(tall);
                Require(expanded.width>size.x*.95f&&expanded.yMin>=63.99f&&expanded.yMin<65&&expanded.yMax<=size.y-206.99f,
                    "Many-row panels independently expand across near-full window and move to the top.");
                var compact=DuelPrototype.FlatSidePanel(size.x,size.y,side,6,5);
                var longRow=DuelPrototype.FlatSidePanel(size.x,size.y,side,6,23);
                Require(compact.width<longRow.width&&compact.width>90,"Panel width follows actual longest row, not empty half-screen.");
                var strip=new Rect(compact.x+4,compact.y+18,compact.width-8,32);
                Require(Mathf.Abs(DuelPrototype.FlatCardRect(strip,1,0).x-(strip.x+4))<.001f,"Short rows align with panel edge.");
                var original=DuelPrototype.BaseCardPanelBounds(size.x,size.y,side);
                var reset=DuelPrototype.CardPanelPlacement(size.x,size.y,1,Vector2.zero,side);
                Require(reset.Rect(original)==original,"Default reset keeps existing HUD layout.");
                var moved=DuelPrototype.CardPanelPlacement(size.x,size.y,.72f,new Vector2(.25f,-.4f),side);
                var bounds=moved.Rect(original);
                Require(moved.Scale<1&&bounds.xMin>=5.99f&&bounds.xMax<=size.x-5.99f&&
                    bounds.yMin>=63.99f&&bounds.yMax<=size.y-206.99f&&bounds!=original,
                    "Panel resizing/moving remains on screen and below toolbar.");
                }
            }
            var root=new GameObject("Transparent row body click test");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();
                var camera=arena.InitializeArena();
                Require(arena.VerifyTransparentRows(camera),
                    "A real cube remains selectable through a blank row, actual card intercepts, drops and resized coordinates still work.");
                Require(arena.VerifyRowsOnlyLayout(),"Moving/resizing collected rows leaves fixed hand and timeline location, scale and hit testing unchanged.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_CARD_PANEL_LAYOUT_OK");
        }

        public static void LoopRegionSmoke()
        {
            var a=DuelPrototype.SetLoopBoundary(-1,-1,24,120,true);
            var b=DuelPrototype.SetLoopBoundary(a.In,a.Out,60,120,false);
            Require(b==(24,60)&&DuelPrototype.SetLoopBoundary(b.In,b.Out,80,120,true)==(59,60)&&
                DuelPrototype.SetLoopBoundary(b.In,b.Out,4,120,false)==(24,25),"Set and clamp In/Out boundaries.");
            Require(DuelPrototype.SetLoopBoundary(0,-1,0,0,false)==(-1,0),"No zero-width range when only tick zero exists.");
            Require(DuelPrototype.ClampLoopRegion(24,100,50)==(24,50)&&DuelPrototype.ClampLoopRegion(90,100,50)==(49,50),
                "Previous loop persists until final duration, then clamps to valid range.");
            Require(DuelPrototype.AdvanceLoopClock(.5f,.1f,.2f,.5f,1)==.2f&&
                Mathf.Abs(DuelPrototype.AdvanceLoopClock(.4f,.2f,.2f,.5f,.25f)-.45f)<.0001f,
                "Inclusive end wraps to region start and speed remains independent.");
            var scenario=new SandboxPresets.Scenario("Loop",new[]{new Lane(-1,0,new Card[0]),new Lane(1,0,new Card[0])},30,loopInTick:24,loopOutTick:60);
            Require(SandboxPresets.TryDecode(SandboxPresets.Encode(scenario),out var decoded)&&decoded.LoopInTick==24&&decoded.LoopOutTick==60,
                "Loop metadata persists without changing cards.");
            Debug.Log("ORDER_LOOP_REGION_OK");
        }

        public static void GizmoDraftSmoke()
        {
            var original=new[]{new Lane(-1,0,new[]{new Card(CardKind.CreateCube)}),new Lane(1,0,new[]{new Card(CardKind.CreateSphere)})};
            var modified=original[0].Whites[0].WithAim(new float3(-1,0,0),1);
            var copy=DuelPrototype.DraftLanes(original,-1,0,0,modified);
            Require(original[0].Whites[0].AimOffset.Equals(float3.zero)&&copy[0].Whites[0].Equals(modified)&&
                copy[1].Whites[0].Equals(original[1].Whites[0]),"Draft snapshots replace only the selected immutable card.");
            Require(!DuelPrototype.DraftStartAllowed(1.1f,1.2f,1,false)&&
                DuelPrototype.DraftStartAllowed(1.22f,1.2f,1,false)&&!DuelPrototype.DraftStartAllowed(2,1.2f,1,true),
                "Coalesce by cadence and one in-flight generation, without waiting for pointer idle.");
            using var calc=ArenaSimulation.Begin(ArenaSimulation.OpeningSnapshot(),copy,scheduledPhysics:true,asynchronous:true);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(calc.Trace.Frames.Count<=12&&!calc.Trace.Complete)
            {calc.AdvanceTo(12,16,2);if(calc.PendingJob&&!calc.JobReady)System.Threading.Thread.Sleep(1);Require(timer.Elapsed.TotalSeconds<10,"Draft preview timeout.");}
            var reference=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),copy);
            Require(calc.Trace.Frames.Count==13&&calc.Trace.Frames[12].SequenceEqual(reference.Frames[12]),
                "Draft calculates only to requested exact tick; no stale or invented future.");
            Debug.Log("ORDER_GIZMO_DRAFT_OK");
        }
        public static void ManualInterpolationSmoke()
        {
            var trace=new RoundTrace();
            var body=new BodyState(0,new float3(-2,1,0),default,quaternion.identity);
            trace.Add(new[]{body});
            trace.Add(new[]{body.With(position:new float3(-1.98f,1,0))});
            trace.Add(new[]{body.With(position:new float3(-1.96f,1,0))});
            Require(DuelPrototype.CanSmoothManualSeek(trace,0,1)&&DuelPrototype.CanSmoothManualSeek(trace,1,0)&&
                !DuelPrototype.CanSmoothManualSeek(trace,0,2),"Only adjacent recorded ticks transition.");
            var forward=DuelPrototype.ManualSeekSample(0,1,DuelPrototype.ManualTransitionSeconds*.5f);
            var back=DuelPrototype.ManualSeekSample(1,0,DuelPrototype.ManualTransitionSeconds*.25f);
            Require(forward.Low==0&&Mathf.Abs(forward.Fraction-.5f)<.001f&&back.Low==0&&Mathf.Abs(back.Fraction-.75f)<.001f,
                "Forward and reverse use exact bounding frames.");
            var scrub=DuelPrototype.ScrubPoseSample(.25f/ArenaSimulation.TickRate,3);
            var future=DuelPrototype.ScrubPoseSample(99,3);
            Require(scrub.Frame==0&&Mathf.Abs(scrub.Fraction-.25f)<.001f&&future.Frame==2&&future.Fraction==0,
                "Held scrub preserves fractional tick and clamps pending future frames.");
            Require(DuelPrototype.TryInterpolatedPose(trace,0,body,forward.Fraction,out var midpoint,out _)&&
                Mathf.Abs(midpoint.x+1.99f)<.001f,"Visual midpoint follows actual recorded poses.");
            trace.RecordContact(new CollisionSample(1,0,-1,new float3(1,0,0),5,1,"direct"));
            Require(!DuelPrototype.CanSmoothManualSeek(trace,0,1),"Break is immediately exact.");
            Debug.Log("ORDER_MANUAL_INTERPOLATION_OK");
        }

        public static void TimelineEditingSmoke()
        {
            var trace=new RoundTrace();
            trace.RecordTimelineContact(1,0,-10,.1f);
            trace.RecordTimelineContact(2,0,1,2);
            trace.RecordTimelineContact(2,0|(2<<22),1,3);
            trace.RecordTimelineContact(3,0,2,4);
            trace.RecordTimelineContact(9,1,2,8);
            trace.RecordTimelineContact(10,0,1,2);
            trace.LockDecision(10,1);
            var marks=new System.Collections.Generic.List<TimelineContact>();
            DuelPrototype.CollectCollisionMarks(trace,0,marks);
            Require(trace.TimelineContacts.Count==4&&marks.Count==1&&marks[0].Tick==3&&marks[0].Closing==4,
                "Meaningful root contacts dedupe fragments and cluster adjacent ticks; no duplicate finish marker.");
            Require(DuelPrototype.PauseTicksFromDrag(120,100,1000,10)==240&&
                DuelPrototype.PauseTicksFromDrag(120,-500,1000,10)==1&&
                DuelPrototype.PauseTicksFromDrag(120,2000,1000,10)==600,
                "Duration handle converts drag to exact bounded replay ticks.");
            Debug.Log("ORDER_TIMELINE_EDITING_OK");
        }

        public static void FineScrubbingSmoke()
        {
            var track=new Rect(100,600,500,28);
            float a=DuelPrototype.FineScrubFactor(track,610),b=DuelPrototype.FineScrubFactor(track,300),
                c=DuelPrototype.FineScrubFactor(track,0);
            Require(a==1&&Mathf.Abs(b-Mathf.Sqrt(.05f))<.001f&&c==.05f,
                "Scrub decreases continuously upward and preserves ordinary track sensitivity.");
            foreach(float height in new[]{360f,600f,1000f})
                foreach(float fraction in new[]{.25f,.5f,.75f,1f})
                    Require(Mathf.Abs(DuelPrototype.FineScrubFactor(new Rect(100,height,500,28),height*(1-fraction))-Mathf.Pow(.05f,fraction))<.0001f,"Normalized scrub sensitivity.");
            float time=2.5f;
            Require(DuelPrototype.FineScrubTime(time,0,10,500,c)==time&&
                Mathf.Abs(DuelPrototype.FineScrubTime(time,50,10,500,a)-3.5f)<.001f&&
                Mathf.Abs(DuelPrototype.FineScrubTime(time,50,10,500,c)-2.55f)<.001f&&
                Mathf.Abs(DuelPrototype.FineScrubTime(time,-50,10,500,c)-2.45f)<.001f,
                "Changing pointer height never jumps; relative deltas are accumulated in both directions.");
            Require(DuelPrototype.FineScrubTime(9.9f,500,10,500,a)==10&&
                DuelPrototype.FineScrubTime(.001f,-500,10,500,c)==0&&
                DuelPrototype.SecondsAtTrack(track,350,10)==5,
                "Clamped edges and normal direct click remain exact.");
            StableReplayViewportSmoke();
            Debug.Log("ORDER_FINE_SCRUB_OK");
        }

        public static void StableReplayViewportSmoke()
        {
            Require(DuelPrototype.ReplayExtent(5,1,false,false)==5&&
                DuelPrototype.ReplayExtent(5,6,false,false)==6&&
                DuelPrototype.ReplayExtent(5,1,true,true)==5&&
                DuelPrototype.ReplayExtent(5,1,true,false)==1,
                "Unfinished trace keeps known extent, grows if necessary, shrinks only on completion outside scrub.");
            var root=new GameObject("Stable timeline viewport check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                Require(arena.VerifyStableReplayViewport(),"Paused edit, pending cursor, generated prefix, scrub request, finish and scale retention.");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            Debug.Log("ORDER_STABLE_TIMELINE_OK");
        }

        public static void ReplayInterpolationSmoke()
        {
            var a=new BodyState(0,Unity.Mathematics.float3.zero,new Unity.Mathematics.float3(12,0,0),
                Unity.Mathematics.quaternion.identity);
            var b=a.With(position:new Unity.Mathematics.float3(.1f,0,0),
                rotation:Unity.Mathematics.quaternion.AxisAngle(new Unity.Mathematics.float3(0,1,0),Mathf.PI/2));
            RoundTrace Trace(BodyState next,int broken=0)=>new(new[]{new[]{a},new[]{next}},broken);
            var trace=Trace(b);
            var sample=DuelPrototype.ReplayPoseSample(.5f/120f,2,true,.01f,60);
            Require(sample.Frame==0&&Mathf.Abs(sample.Fraction-.5f)<.001f&&
                DuelPrototype.TryInterpolatedPose(trace,0,a,sample.Fraction,out var pos,out var rot)&&
                Mathf.Abs(pos.x-.05f)<.0001f&&Mathf.Abs(Quaternion.Angle(Quaternion.identity,rot)-45)<.01f,
                "Slow playback lerps recorded positions and slerps rotations at exact midpoint.");
            Require(!DuelPrototype.TryInterpolatedPose(Trace(b.With(id:2<<22)),0,a,.5f,out _,out _)&&
                !DuelPrototype.TryInterpolatedPose(Trace(b.With(scale:2)),0,a,.5f,out _,out _)&&
                !DuelPrototype.TryInterpolatedPose(Trace(b.With(position:new Unity.Mathematics.float3(10,0,0))),0,a,.5f,out _,out _)&&
                !DuelPrototype.TryInterpolatedPose(Trace(b,1),0,a,.5f,out _,out _)&&
                !DuelPrototype.TryInterpolatedPose(trace,1,b,.5f,out _,out _),
                "No interpolation through split, resize, teleport, break or beyond recorded end.");
            trace.MarkActionBoundary(1,new[]{new Lane(-1,0,new[]{new Card(CardKind.Push)})});
            Require(!DuelPrototype.TryInterpolatedPose(trace,0,a,.5f,out _,out _)&&
                DuelPrototype.ReplayPoseSample(.8f/120f,2,false)==(1,0f)&&
                DuelPrototype.ReplayStepIndex(0,1,2)==1&&trace.Frames[0][0].Equals(a)&&trace.Frames[1][0].Equals(b),
                "Card discontinuity remains discrete; pause and arrows exact and original frames unchanged.");
            foreach(float width in new[]{1120f,1440f/(900f/730f),2200f})
            {
                float wide=Mathf.Min(1150,width-52),left=(width-wide)*.5f;
                var panel=DuelPrototype.ReplaySpeedPanelRect(left,wide,730f);
                var camera=DuelPrototype.CameraControlsRect(left,wide);
                var popup=DuelPrototype.ReplaySpeedPopup(panel);
                Require(panel.xMax==left+wide&&panel.yMax<730f-203f&&popup.yMax<panel.yMin&&
                    panel.yMin>camera.yMax&&panel.xMin>width*.5f+112,
                    "Speed panel is right aligned immediately above the timeline; popup opens upwards.");
                Require(DuelPrototype.PauseMenuButtonRect(left).width>=30,"Menu pause is a separate touch target.");
            }
            Require(DuelPrototype.ShouldInterpolateReplay(.49f,60)&&
                !DuelPrototype.ShouldInterpolateReplay(.5f,60)&&
                !DuelPrototype.ShouldInterpolateReplay(1,60)&&
                DuelPrototype.ShouldInterpolateReplay(.01f,20)&&
                !DuelPrototype.ShouldInterpolateReplay(.25f,20)&&
                DuelPrototype.ShouldInterpolateReplay(.25f,-1)&&
                DuelPrototype.ShouldInterpolateReplay(.75f,120)&&
                DuelPrototype.ReplayPoseSample(.5f/120f,2,true,.5f,60)==(0,0f),
                "Interpolation only when recorded tick cadence is below the render cap, including background and fallback.");
            var mana=DuelPrototype.BlendMana(new Vector2(.2f,-.4f),new Vector2(.6f,.2f),.1f,.7f,.5f);
            Require(Vector2.Distance(mana.Tilt,new Vector2(.4f,-.1f))<.0001f&&Mathf.Abs(mana.Danger-.4f)<.0001f&&
                !DuelPrototype.TryInterpolatedPose(Trace(b,1),0,a,.5f,out _,out _),
                "Mana surface tilt and speed color blend at the same alpha; break remains discrete.");
            Debug.Log("ORDER_MANA_INTERPOLATION_OK");
            Debug.Log("ORDER_REPLAY_INTERPOLATION_GATE_OK");
            Debug.Log("ORDER_REPLAY_INTERPOLATION_OK");
        }

        public static void PedestalFallSpeedSmoke()
        {
            var vial=ArenaSimulation.OpeningSnapshot()[0].With(position:new Unity.Mathematics.float3(-3f,
                SpellModel.PedestalHeight+.34f,0));
            var trace=ArenaSimulation.Evaluate(new[]{vial},Array.Empty<Lane>(),captureContacts:true);
            var hit=trace.Contacts.First(c=>c.BreakKind=="floor"&&c.BrokenMask==1);
            Require(hit.ClosingSpeed>4.8f&&hit.ClosingSpeed<5.4f,"Free fall from pedestal height breaks at expected speed.");
            Debug.Log($"ORDER_PEDESTAL_FALL_OK tick={hit.Tick} seconds={hit.Tick/120f:F3} impact={hit.ClosingSpeed:F3}m/s");
        }

        public static void ReplaySpeedSmoke()
        {
            var trace=new RoundTrace();
            for(int tick=0;tick<=120;tick++)
                trace.Add(new[]{new BodyState(0,new Unity.Mathematics.float3(tick,0,0),
                    Unity.Mathematics.float3.zero,Unity.Mathematics.quaternion.identity)});
            trace.Finish(0);
            foreach(float speed in new[]{.25f,.5f,1f,2f})
            {
                var result=DuelPrototype.AdvanceReplayClock(0,.25f,DuelPrototype.RecordedReplayEnd(trace),true,false,speed);
                int tick=DuelPrototype.ReplayStepIndex(result.Seconds,0,trace.Frames.Count);
                Require(Mathf.Abs(result.Seconds-.25f*speed)<.0001f&&
                    trace.Frames[tick][0].Position.x==tick&&
                    DuelPrototype.ReplayStepIndex(result.Seconds,1,trace.Frames.Count)==tick+1&&trace.Frames.Count==121,
                    "Playback speed changes only displayed time, next arrow remains precisely one recorded physics tick.");
            }
            Require(DuelPrototype.AdvanceReplayClock(1,.1f,1,true,true,2).Seconds==0&&
                DuelPrototype.ReplaySpeedStep(.01f,-1)==.01f&&DuelPrototype.ReplaySpeedStep(4,1)==4,
                "Looping works at variable playback speed; controls stay in accepted bounds.");
            Debug.Log("ORDER_REPLAY_SPEED_OK");
        }

        public static void ReplayKeysSmoke()
        {
            var press = DuelPrototype.ReplayKeyRepeat(0, 0f, -1, .01f);
            var held = DuelPrototype.ReplayKeyRepeat(press.Direction, press.Countdown, -1, .20f);
            var repeat = DuelPrototype.ReplayKeyRepeat(held.Direction, held.Countdown, -1, .06f);
            var release = DuelPrototype.ReplayKeyRepeat(repeat.Direction, repeat.Countdown, 0, .03f);
            var tap = DuelPrototype.ReplayKeyRepeat(release.Direction, release.Countdown, 1, .01f);
            var stall = DuelPrototype.ReplayKeyRepeat(tap.Direction, tap.Countdown, 1, 1f);
            Require(press.Delta == -1 && held.Delta == 0 && repeat.Delta == -1 &&
                    release.Delta == 0 && release.Direction == 0 && tap.Delta == 1 &&
                    stall.Delta == 6 && stall.Countdown > 0f &&
                    DuelPrototype.ReplayStepIndex(0, repeat.Delta, 2) == 0,
                "Held replay arrows repeat only after a short delay, stop on release and bound catch-up.");
            Debug.Log("ORDER_HELD_ARROW_OK");
        }

        private static void VerifyManaResponse(RoundTrace attack)
        {
            // Trace bodies are sorted by ID. Test the exposed left vial in the existing fixture.
            int vial = attack.Frames[0][0].Id == SpellModel.VialId(-1) ? 0 : 1;
            int hit = 0;
            var impulse = Vector2.zero;
            for (int i = 1; i < attack.Frames.Count; i++)
            {
                var d = attack.Frames[i][vial].Velocity - attack.Frames[i - 1][vial].Velocity;
                var lateral = new Vector2(d.x, d.z);
                if (lateral.sqrMagnitude > impulse.sqrMagnitude)
                {
                    impulse = lateral;
                    hit = i;
                }
            }
            var tilt = DuelPrototype.ManaTilt(attack, hit, vial, Quaternion.identity);
            Require(hit > 0 && tilt.magnitude > .16f && Vector2.Dot(tilt, impulse) < 0,
                "The visual mana surface must tilt visibly against a lateral impact.");
            Require(DuelPrototype.ManaDanger(0) == 0 && DuelPrototype.ManaDanger(2.25f) == .5f &&
                    DuelPrototype.ManaDanger(4.5f) == 1, "The mana speed tint must increase continuously.");
            Debug.Log($"ORDER_MANA_IMPACT_OK tick={hit}, tilt={tilt.magnitude:F2}");
        }

        private static float QuaternionAngle(Unity.Mathematics.quaternion q)
        {
            var v = q.value;
            return Quaternion.Angle(Quaternion.identity, new Quaternion(v.x, v.y, v.z, v.w));
        }

        private static void VerifyGraphics()
        {
            Require(UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline is
                UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset,
                "The default render pipeline must be URP.");
            foreach (string name in new[] { "OrderArena", "OrderGlass", "OrderMana", "OrderBackdrop", "OrderTableCard" })
                Require(Resources.Load<Shader>(name) != null, "Missing URP shader: " + name);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
