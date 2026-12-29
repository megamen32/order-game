using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype : MonoBehaviour
    {
        private readonly List<List<Card>> cards = new() { new(), new() };
        private readonly List<int>[] sideLanes = { new() { 0 }, new() { 1 } };
        private readonly List<int> laneSides = new() { 0, 1 };
        private readonly List<int> laneSlots = new() { 0, 0 };
        private readonly Dictionary<int, GameObject> cubes = new();
        private readonly Dictionary<int, (BodyShape Shape, int Axes, int Signs)> drawnShapes = new();
        private readonly Dictionary<(int Axes, int Signs), Mesh> sections = new();
        private readonly Dictionary<int,(float3 Aspect,Mesh Mesh)> compressedBoxMeshes=new();

        private readonly List<UnityEngine.Material> materials = new();
        private readonly GameObject[] vials = new GameObject[2];
        private readonly Dictionary<int,GameObject> glassModels=new();
        private readonly HashSet<int> visibleBodies = new();
        private RoundTrace renderedTrace;
        private int renderedFrame = -1;
        // The picture has to be drawn again although the frame is the same; the interface keeps reading the frame it shows.
        private bool renderAgain;
        private float renderedFraction;
        private readonly UnityEngine.Material[] mana = new UnityEngine.Material[2];
        private readonly ManaVolumeVisual[] manaVolumes = new ManaVolumeVisual[2];
        private static BodyState[] StartSnapshot() => ArenaSimulation.OpeningSnapshot();
        private static readonly Color Blue = new(.23f, .8f, .95f);
        private static readonly Color Gold = new(1f, .63f, .24f);
        private RoundTrace shadow, cast;
        private RoundCalculation calculation;
        private readonly List<RoundCalculation> retiredCalculations=new();
        private bool backgroundPreview=true;
        private float backgroundPreviewAfter,nextBackgroundTick;
        private int lateGenerated,lastWorkerJobs,lastMainSteps,lastWorkerBatches;
        private int preferredWorkerBatch=2;
        private float workerRecoveryUntil,workerFrameMs=16.7f;
        private double latePhysicsMs;
        private bool BackgroundPreviewRunning=>backgroundPreview&&!replayPlaying&&!seekToFinish&&pendingPreviewTick<0&&
            calculation!=null&&Time.unscaledTime>=backgroundPreviewAfter;
        private void DelayBackgroundPreview()
        {
            backgroundPreviewAfter=Time.unscaledTime+.9f;
            nextBackgroundTick=backgroundPreviewAfter;
        }

        private void RetireCalculation()
        {
            if(calculation!=null&&!calculation.TryRetire())retiredCalculations.Add(calculation);
            calculation=null;
        }
        private void DrainRetiredCalculations()
        {
            for(int i=retiredCalculations.Count-1;i>=0;i--)
                if(retiredCalculations[i].TryRetire())retiredCalculations.RemoveAt(i);
        }

        private void UpdateWorkerBatchPreference()
        {
            float ms=Time.unscaledDeltaTime*1000;
            workerFrameMs=Mathf.Lerp(workerFrameMs,ms,.16f);
            if(ms>26||workerFrameMs>24)
            {preferredWorkerBatch=1;workerRecoveryUntil=Time.unscaledTime+.28f;}
            else if(Time.unscaledTime>=workerRecoveryUntil)
                preferredWorkerBatch=workerFrameMs<18&&replayBuffering?3:2;
        }
        private int PumpCalculation(bool urgentOnly=false)
        {
            if(calculation==null||retiredCalculations.Count>0)return 0;
            bool urgent=replayPlaying||cast!=null||pendingPreviewTick>=0||seekToFinish;
            if(urgentOnly&&!urgent)return 0;
            // Every live solver step runs in a scheduled job, including active playback,
            // explicit seeks and paused prefetch. The main thread only manages the world,
            // polls a completed job, and publishes immutable outer frames.
            calculation.SetWorker(true);
            calculation.SetMaxBatch(preferredWorkerBatch);
            int prior=calculation.Trace.Frames.Count;
            if(pendingPreviewTick>=0&&!replayPlaying&&cast==null)
                calculation.AdvanceTo(pendingPreviewTick,24,2);
            else if(urgent&&replayPlaying&&replayLoop&&HasLoopRegion&&cast==null&&!seekToFinish)calculation.AdvanceTo(loopOutTick,24,2);
            else if(urgent)calculation.Advance(24,2);
            else if(!replayPlaying&&!DraggingCard&&!gizmoDragging&&!scalarDragging&&!parameterTextFocused&&
                SelectedFutureCreationGoal(calculation.Trace,CaptureParameterTick()) is int future&&future>=0)
                calculation.AdvanceTo(future,24,2);
            else
            {
                if(DraggingCard||gizmoDragging||scalarDragging||(cardLayoutGesture!=0||inspectorDragging)||parameterTextFocused||Input.GetMouseButton(0))
                    DelayBackgroundPreview();
                // A job already dispatched may publish its one ready tick. New
                // idle work is limited to a single tick at most every 80ms.
                if(calculation.PendingJob)
                    calculation.Advance(1,1);
                else if(backgroundPreview&&Time.unscaledTime>=backgroundPreviewAfter&&Time.unscaledTime>=nextBackgroundTick)
                {
                    calculation.Advance(1,1);
                    nextBackgroundTick=Time.unscaledTime+.08f;
                }
            }
            int generated=Mathf.Max(0,calculation.Trace.Frames.Count-prior);
            if(calculation.Trace.Complete)
            {
                lastWorkerJobs=calculation.WorkerJobs;lastMainSteps=calculation.MainSteps;lastWorkerBatches=calculation.WorkerBatches;
                calculation.Dispose();calculation=null;renderAgain=true;
            }
            return generated;
        }
        private DuelEcs match;
        private int lane, selected = -1;

        private bool reveal;
        private RoundVerdict verdict;


        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartArena()
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Arena")
                new GameObject("Spell Duel").AddComponent<DuelPrototype>();
        }

        private bool workerProfileMode;
        private void Awake()
        {
            workerProfileMode=System.Environment.GetEnvironmentVariable("ORDER_WORKER_PROFILE")=="1"||System.Environment.GetEnvironmentVariable("ORDER_WORKER_ACTIVE_PROFILE")=="1";
            InitializeArena();
            ShowStartupMainMenu();
            if(workerProfileMode)StartCoroutine(ProfileWorkerFrames());
        }

        private System.Collections.IEnumerator ProfileWorkerFrames()
        {
            Application.runInBackground=true;
            Application.targetFrameRate=60;
            if(System.Environment.GetEnvironmentVariable("ORDER_WORKER_ACTIVE_PROFILE")=="1")
            {
                string path=System.Environment.GetEnvironmentVariable("ORDER_WORKER_FIXTURE");
                if(!SandboxPresets.TryRead(path,out var scenario))
                {Debug.LogError("Invalid explicit worker profile fixture.");Application.Quit(1);yield break;}
                loadingPreset=true;ApplySavedRows(scenario.Lanes);Refresh();loadingPreset=false;
                backgroundPreview=false;SeekReplay(0);
                for(int i=0;i<30;i++)yield return null;
                int before=shadow.Frames.Count;
                var samples=new float[180];
                int paintsBefore=workerProfileRepaints;
                int jobBefore=calculation?.WorkerJobs??0;
                ToggleReplay();
                for(int i=0;i<samples.Length;i++){yield return null;samples[i]=Time.unscaledDeltaTime*1000f;}
                float elapsed=0;foreach(float sample in samples)elapsed+=sample;System.Array.Sort(samples);
                int jobs=(calculation?.WorkerJobs??lastWorkerJobs)-jobBefore;
                int immediate=calculation?.MainSteps??lastMainSteps;
                int batches=calculation?.WorkerBatches??lastWorkerBatches;
                Debug.Log($"ORDER_ACTIVE_WORKER_RUNTIME device={SystemInfo.graphicsDeviceType} fps={samples.Length*1000f/elapsed:F1} p95_ms={samples[170]:F2} max_ms={samples[179]:F2} generated={shadow.Frames.Count-before} jobs={jobs} batches={batches} main_steps={immediate} ui_repaints={workerProfileRepaints-paintsBefore} playhead={replaySeconds:F4} elapsed_ms={elapsed:F1}");
                bool success=jobs>0&&immediate==0&&shadow.Frames.Count>before;
                SeekReplay(0);
                Debug.Log(success?"ORDER_ACTIVE_WORKER_RUNTIME_OK":"ORDER_ACTIVE_WORKER_RUNTIME_FAILED");
                Application.Quit(success?0:1);yield break;
            }
            backgroundPreview=false;
            SeekReplay(0);
            for(int i=0;i<30;i++)yield return null;
            for(int pass=0;pass<2;pass++)
            {
                backgroundPreview=pass==1;
                backgroundPreviewAfter=Time.unscaledTime;
                nextBackgroundTick=Time.unscaledTime;
                var samples=new float[120];
                int frameBefore=shadow.Frames.Count,jobBefore=calculation?.WorkerJobs??0;
                int paintsBefore=workerProfileRepaints;
                for(int i=0;i<samples.Length;i++)
                {
                    yield return null;
                    samples[i]=Time.unscaledDeltaTime*1000f;
                }
                float sum=0;foreach(float sample in samples)sum+=sample;
                System.Array.Sort(samples);
                int generated=shadow.Frames.Count-frameBefore,jobs=(calculation?.WorkerJobs??0)-jobBefore;
                Debug.Log($"ORDER_WORKER_RUNTIME pass={(pass==0?"baseline":"background")} device={SystemInfo.graphicsDeviceType} fps={samples.Length*1000f/sum:F1} p95_ms={samples[113]:F2} max_ms={samples[119]:F2} generated={generated} jobs={jobs} ui_repaints={workerProfileRepaints-paintsBefore} playhead={replaySeconds:F4}");
                if(pass==1&&(generated<=0||jobs<=0||replaySeconds!=0))
                {Application.Quit(1);yield break;}
            }
            Debug.Log("ORDER_WORKER_RUNTIME_OK");
            Application.Quit(0);
        }

        internal Camera InitializeArena()
        {
            if (match != null) return GetComponentInChildren<Camera>();
            match = new DuelEcs(StartSnapshot());
            var cam = new GameObject("Arena Camera").AddComponent<Camera>();
            cam.transform.SetParent(transform);
            cam.transform.position = new Vector3(3.3f, 8.1f, -11.3f);
            cam.transform.LookAt(new Vector3(0, .45f, .48f));
            cam.orthographic = true;
            cam.orthographicSize = 4.75f;
            cam.backgroundColor = new Color(.012f, .008f, .006f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            var sun = new GameObject("Dim fallback light").AddComponent<Light>();
            arenaFillLight=sun;
            sun.transform.SetParent(transform);
            sun.type = LightType.Directional;
            sun.intensity = .22f;
            sun.shadows=LightShadows.None;
            sun.color = new Color(1f, .88f, .72f);
            sun.transform.rotation = Quaternion.Euler(49, -28, 0);

            BuildArenaArt();
            SetCandleLights(true);SetCandleShadows(false);
            if (Application.isPlaying)
            {
                QualitySettings.vSyncCount = 0;
                SetDisplayRate(Application.isFocused);
                PrepareHud(cam);
            }

            bool restored = false;
            int restoredTick = 0;
            if (Application.isPlaying && !workerProfileMode && string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("ORDER_HUD_CAPTURE")))
            {
                InitializeDisplayPreferences();
                restored = RestoreLastSession(out restoredTick);
                if (!restored)
                {
                    foreach (var demo in SpellModel.DemoLanes())
                    {
                        int side = demo.Side < 0 ? 0 : 1;
                        int target = demo.Slot == 0 ? sideLanes[side][0] : AddLane(side);
                        cards[target].AddRange(demo.Whites);
                    }
                    SelectLane(sideLanes[1][1]);
                }
            }
            else
            {
                // Keep editor and pointer-check fixtures independent of user saves.
                cards[1].Add(new Card(CardKind.CreateCube));
                cards[1].Add(new Card(CardKind.Push, Modifier.AimAtVial));
            }
            Refresh();
            if (restored) PreservePreviewTick(restoredTick);
            UpdateReplayFrame();
            return cam;
        }

        private Lane[] Lanes()
        {
            var output = new Lane[cards.Count];
            int i = 0;
            for (int side = 0; side < sideLanes.Length; side++)
                for (int slot = 0; slot < sideLanes[side].Count; slot++)
                    {
                    int laneId = sideLanes[side][slot];
                    output[i++] = new Lane(side == 0 ? -1 : 1, laneSlots[laneId], cards[laneId]);
                }
            return output;
        }

        private int AddLane(int side, bool before = false)
        {
            if (!CanEditSide(side)) return -1;
            int index = cards.Count;
            cards.Add(new List<Card>());
            laneSides.Add(side);
            // Presentation order is independent of the stable physical spawn slot.
            laneSlots.Add(sideLanes[side].Count);
            sideLanes[side].Insert(before ? 0 : sideLanes[side].Count, index);
            SelectLane(index);
            return index;
        }

        private void SelectLane(int index)
        {
            lane = index;
            selected = -1;
            selectedFromFragment = false;
        }

        private void Refresh()
        {
            DirtyPushPlanning();
            RecordEditHistory();
            bool editing = cast == null && shadow != null;
            int previousTick = editing ? CaptureParameterTick() : 0;
            float previousExtent=editing?ViewportExtent(CurrentReplay):0f;
            bool resume = editing && replayPlaying;
            cast = null;
            reveal = false;
            verdict = RoundVerdict.Pending;
            RetireCalculation();
            DelayBackgroundPreview();
            if (Application.isPlaying)
            {
                calculation = ArenaSimulation.Begin(StartSnapshot(),Lanes(),scheduledPhysics:true,asynchronous:true,previous:editing&&!loadingPreset?shadow:null);
                shadow = calculation.Trace;
            }
            else shadow = match.Evaluate(Lanes());
            BindPushPlanningTrace();
            StartReplay(previousExtent);
            if (editing) PreservePreviewTick(previousTick, resume);
            UpdateReplayFrame();
            if (editing && !loadingPreset && !restoringHistory) SaveLastSession(committedEdit: true);
        }

        private void Cast()
        {
            if (hotseatMode || cast != null || shadow == null || !PushManualSubmissionAllowed) return;
            ReleasePushPlanningForSubmission();
            cast = shadow;
            StartReplay();
        }

        private static void SetDisplayRate(bool focused) => Application.targetFrameRate = focused ? 60 : 20;

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) { TryCloseCameraMenu(); cameraMenuDismissPointer=false; CancelLoopDrag(true);linkPickMode=false; CancelPauseTimeline(); CancelReplayScrub(); CancelCardDrag(); CancelFlatScroll(); CancelCardLayout(true); CancelInspectorGesture(true); CancelParameterDrag(); ResetParameterEditor(); FinishReplaySpeedText(cancel:true); bodyClickPending = false; }
            if (Application.isPlaying) SetDisplayRate(focused);
        }

        private void Update()
        {
            UpdateRenderBudget();
            UpdateWorkerBatchPreference();
            DrainRetiredCalculations();
            TickOnline();
            PollMatchArchiveImport();
            if(!CameraMenuCapturesInput&&Input.GetKeyDown(KeyCode.F3)&&!DraggingCard&&!gizmoDragging&&!parameterTextFocused&&!presetTextFocused)
                ToggleDiagnostics();
            if (HandlePauseMenuInput() || MenuIsOpen)
            {
                AnimateCandles(Time.unscaledTime);
                return;
            }
            if (CardViewerOpen)
            {
                // The table waits while a card is being read.
                AnimateCandles(Time.unscaledTime);
                return;
            }
            TickLocalTurn(Time.unscaledDeltaTime);
            if (!CameraMenuCapturesInput)
            {
                UpdateHistoryKeys();
                UpdateParameterGizmo();
                UpdateTrajectoryPointer();
                UpdateBodySelection();
                if (!gizmoDragging&&!replayScrubbing&&!pauseTimelineDragging&&loopDragBound==0) UpdateArenaCamera();
            }
            DrawParameterGizmo();
            AnimateCandles(Time.unscaledTime);
            bool profile=FrameProfilingEnabled;
            long physicsStart=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;
            int generated=lateGenerated+(gizmoDragging?PumpGizmoDraft():PumpCalculation());
            lateGenerated=0;
            UpdateLockedPush();
            double physicsMs=profile?ElapsedMilliseconds(physicsStart)+latePhysicsMs:0;
            latePhysicsMs=0;
            long replayStart=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;
            ApplyPendingPreviewSeek();
            if (!CameraMenuCapturesInput) UpdateReplayKeys(Time.unscaledDeltaTime);
            else { replayKeyDirection = 0; replayKeyCountdown = 0f; }
            AdvanceReplay(Time.unscaledDeltaTime * RoundPace());
            ShakeCamera();
            if(TryManualTransitionVisual(renderedTrace,renderedFrame,out int visualFrame,out float visualFraction))
                RenderActiveSprings(renderedTrace,visualFrame,visualFraction);
            else RenderActiveSprings(renderedTrace,renderedFrame,renderedFraction);
            ApplyGizmoBodyPreview();
            DrawSelectedTrajectory();
            if(profile)RecordFrameMetric(physicsMs,ElapsedMilliseconds(replayStart),generated);
        }

        private void LateUpdate()
        {
            // A second nonblocking poll lets a fast step finish while Update/HUD
            // runs. Never spin, block or dispatch extra idle work in LateUpdate.
            if(gizmoDragging)
            {
                if(gizmoDraftCalculation!=null&&gizmoDraftCalculation.PendingJob&&gizmoDraftCalculation.JobReady)
                    lateGenerated+=PumpGizmoDraft();
                return;
            }
            if(MenuIsOpen||CardViewerOpen||calculation==null||!calculation.PendingJob||!calculation.JobReady)return;
            if(!replayPlaying&&cast==null&&pendingPreviewTick<0&&!seekToFinish)return;
            bool profile=FrameProfilingEnabled;
            long start=profile?System.Diagnostics.Stopwatch.GetTimestamp():0;
            lateGenerated+=PumpCalculation(urgentOnly:true);
            if(profile)latePhysicsMs+=ElapsedMilliseconds(start);
        }

        private MaterialPropertyBlock materialConditionProperties;
        private void RenderMaterialCondition(MeshRenderer surface, BodyState body)
        {
            materialConditionProperties ??= new MaterialPropertyBlock();
            surface.GetPropertyBlock(materialConditionProperties);
            float hot=Mathf.Clamp01(body.Condition.Heat/2f);
            float cold=Mathf.Clamp01(-body.Condition.Heat);
            Color baseColor=surface.sharedMaterial.GetColor("_BaseColor");
            Color tint=Color.Lerp(baseColor,new Color(1f,.26f,.035f),hot*.30f);
            tint=Color.Lerp(tint,new Color(.36f,.72f,.98f),cold*.65f);
            materialConditionProperties.SetColor("_BaseColor",tint);
            materialConditionProperties.SetFloat("_Glow",hot*.68f);
            surface.SetPropertyBlock(materialConditionProperties);
        }

        private void RenderFrame(RoundTrace trace, int frame, int broken)
        {
            visibleBodies.Clear();
            var bodies = trace.Frames[frame];
            foreach(var pair in glassModels)
                if(pair.Value.activeSelf&&!FindRecordedBody(bodies,pair.Key,out _))pair.Value.SetActive(false);
            for(int vial=0;vial<2;vial++)if(vials[vial].activeSelf==((broken&(1<<vial))!=0))vials[vial].SetActive((broken&(1<<vial))==0);
            for (int i = 0; i < bodies.Count; i++)
            {
                var body = bodies[i];
                var rotation = QuaternionOf(body.Rotation);
                if(GlassShards.IsShard(body.Id))
                {
                    if(!glassModels.TryGetValue(body.Id,out var glass))
                    {
                        glass=BuildGlassShard(body.Id);
                        glassModels[body.Id]=glass;
                    }
                    if(!glass.activeSelf)glass.SetActive(true);
                    glass.transform.SetPositionAndRotation(Point(body.Position),rotation);
                    continue;
                }
                if (ArenaSimulation.IsVial(body.Id))
                {
                    int vial = body.Id == SpellModel.VialId(-1) ? 0 : 1;
                    vials[vial].transform.SetPositionAndRotation(Point(body.Position), rotation);
                    var tilt = ManaTilt(trace, frame, i, rotation);
                    SetManaVisual(vial, tilt, ManaDanger(math.length(body.Velocity)));
                    continue;
                }
                var renderedShape = (body.Shape, body.CutAxes, body.PositiveCuts);
                if (!cubes.TryGetValue(body.Id, out var model) || drawnShapes[body.Id] != renderedShape)
                {
                    if (model != null) Release(model);
                    var kind = body.Shape == BodyShape.Box ? PrimitiveType.Cube : PrimitiveType.Sphere;
                    var color = SpellModel.IsLeftObject(body.Id) ? Blue : Gold;
                    bool wooden = body.Shape == BodyShape.Box;
                    Color finish = wooden
                        ? Color.Lerp(new Color(.65f, .43f, .25f), color, .17f)
                        : Color.Lerp(new Color(.68f, .66f, .60f), color, .19f);
                    model = Visual("Body " + body.Id, body.Position, new float3(ArenaSimulation.CubeSize),
                        finish, kind);
                    var surface = model.GetComponent<MeshRenderer>();
                    surface.sharedMaterial.SetFloat("_Metal", wooden ? .09f : .045f);
                    surface.sharedMaterial.SetFloat("_Glow", 0f);
                    surface.sharedMaterial.renderQueue = BodyQueue;   // after the glow and shadows that lie under it
                    surface.sharedMaterial.SetFloat("_Marble", wooden ? 0f : 1f);
                    surface.sharedMaterial.SetColor("_TeamInk", color);
                    if (wooden)
                    {
                        model.GetComponent<MeshFilter>().sharedMesh = BodyBoxMesh(body.Id,body.Aspect);
                        surface.sharedMaterial.SetFloat("_WoodBlock", 1f);
                        surface.sharedMaterial.SetFloat("_WoodSeed",(SpellModel.RootId(body.Id)*.6180339f)%1f*6.283185f);
                    }
                    if (body.Shape == BodyShape.SphereSegment)
                        model.GetComponent<MeshFilter>().sharedMesh = SectionMesh(body.CutAxes, body.PositiveCuts);
                    if (body.Shape == BodyShape.IceDroplet) DressAsIce(model, body.Id, color);
                    cubes[body.Id] = model;
                    drawnShapes[body.Id] = renderedShape;
                }
                visibleBodies.Add(body.Id);
                if (!model.activeSelf) model.SetActive(true);
                Vector3 size=Point(ShownSize(trace,frame,body) * ArenaSimulation.CubeSize);
                if(body.Shape==BodyShape.Box)
                {
                    var mesh=BodyBoxMesh(body.Id,body.Aspect);
                    var filter=model.GetComponent<MeshFilter>();
                    if(filter.sharedMesh!=mesh)filter.sharedMesh=mesh;
                    if(model.transform.localScale!=size)
                        model.GetComponent<MeshRenderer>().sharedMaterial.SetVector("_WoodDimensions",new Vector4(size.x,size.y,size.z,0));
                }
                model.transform.localScale = size;
                model.transform.SetPositionAndRotation(Point(body.Position), rotation);
                var bodySurface=model.GetComponent<MeshRenderer>();
                bodySurface.enabled=!WaterPhysics.IsLiquid(body.Shape);
                RenderMaterialCondition(bodySurface,body);
            }
            RenderLiquid(trace,frame,0);
            foreach (var pair in cubes)
                if (pair.Value.activeSelf && !visibleBodies.Contains(pair.Key)) pair.Value.SetActive(false);
            RenderManaVapor(trace,frame,0);
        }

        private Mesh BodyBoxMesh(int id,float3 aspect)
        {
            if(compressedBoxMeshes.TryGetValue(id,out var prior))
            {
                if(prior.Aspect.Equals(aspect))return prior.Mesh;
                pickingMeshes.Remove(prior.Mesh);
                Release(prior.Mesh);
                compressedBoxMeshes.Remove(id);
            }
            if(aspect.Equals(new float3(1)))return BeveledBlock();
            var mesh=ChamferedBox(aspect);
            compressedBoxMeshes[id]=(aspect,mesh);
            return mesh;
        }

        internal bool VerifyMarbledSphere()
        {
            var bodies = new[]
            {
                new BodyState(0, new float3(-1.65f, .42f, 0), float3.zero, quaternion.identity, shape: BodyShape.Sphere),
                new BodyState(1, new float3(1.65f, .42f, 0), float3.zero, quaternion.identity, shape: BodyShape.Sphere)
            };
            RenderFrame(new RoundTrace(new[] { bodies }, 0), 0, 0);
            foreach (var body in bodies)
            {
                var material = cubes[body.Id].GetComponent<MeshRenderer>().sharedMaterial;
                if (material.GetFloat("_Marble") != 1f || material.GetFloat("_Glow") != 0f ||
                    material.GetFloat("_Metal") > .1f || material.GetFloat("_WoodBlock") != 0f)
                    return false;
            }
            return true;
        }

        private Mesh SectionMesh(int axes, int signs)
        {
            if (sections.TryGetValue((axes, signs), out var mesh)) return mesh;
            var (points, faces) = RoundGeometry.SphereSection(axes, signs);
            var vertices = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++) vertices[i] = Point(points[i]);
            mesh = new Mesh { name = "Cut sphere segment", vertices = vertices, triangles = faces };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            sections.Add((axes, signs), mesh);
            return mesh;
        }

        private void SetManaVisual(int vial, Vector2 tilt, float danger)
        {
            manaVolumes[vial].SetTilt(tilt);
            mana[vial].SetVector("_Tilt", new Vector4(tilt.x, tilt.y, danger, 0));
        }

        internal bool VerifyManaVolumes(bool tiltedRed = false)
        {
            bool valid = true;
            foreach (var volume in manaVolumes)
            {
                valid &= volume != null && volume.VerifyTilt(Vector2.zero) &&
                    volume.VerifyTilt(new Vector2(.86f, 0)) &&
                    volume.VerifyTilt(new Vector2(-.61f, .60f));
            }
            SetManaVisual(0, Vector2.zero, 0f);
            SetManaVisual(1, tiltedRed ? new Vector2(.72f, .45f) : Vector2.zero, tiltedRed ? 1f : 0f);
            return valid;
        }

        // Speed display, not a predictor of glass breakage. The yellow midpoint
        // is near the downward floor threshold; full red uses the direct-impact
        // threshold as a visual reference. Actual breakage remains contact-based.
        internal static float ManaDanger(float speed) =>
            Mathf.Clamp01(speed / ArenaSimulation.DirectBreakSpeed);

        private static readonly float[] ManaResponses=BuildManaResponses();
        private static float[] BuildManaResponses()
        {
            var responses=new float[72];
            for(int lag=0;lag<responses.Length;lag++)
            {
                float seconds=lag/(float)ArenaSimulation.TickRate;
                responses[lag]=Mathf.Cos(seconds*19f)*Mathf.Exp(-seconds*8f)*
                    (1f-.35f*Mathf.Exp(-seconds*75f));
            }
            return responses;
        }

        // A visual-only response to the same recorded motion used by the replay.
        internal static Vector2 ManaTilt(RoundTrace trace, int frame, int body, Quaternion rotation)
        {
            var surge = Vector3.zero;
            int id=trace.Frames[frame][body].Id;
            for (int lag = 0; lag < Mathf.Min(frame, 72); lag++)
            {
                if(!FindRecordedBody(trace.Frames[frame-lag],id,out var current)||!FindRecordedBody(trace.Frames[frame-lag-1],id,out var prior))break;
                var delta = Point(current.Velocity - prior.Velocity);
                delta.y = 0; // Gravity alone does not send the surface sideways.
                surge -= delta * ManaResponses[lag];
            }
            var inverse = Quaternion.Inverse(rotation);
            var tilt = inverse * surge * .28f;
            var up = inverse * Vector3.up;
            return Vector2.ClampMagnitude(new Vector2(tilt.x - up.x * .58f, tilt.z - up.z * .58f), .86f);
        }

        private static Quaternion QuaternionOf(quaternion q) =>
            new Quaternion(q.value.x, q.value.y, q.value.z, q.value.w);

        private GameObject Visual(string label, float3 xyz, float3 dimension, Color color,
            PrimitiveType shape = PrimitiveType.Cube, string shader = "OrderArena")
        {
            var model = GameObject.CreatePrimitive(shape);
            model.name = label;
            model.transform.SetParent(transform);
            model.transform.position = Point(xyz);
            var collider = model.GetComponent<UnityEngine.Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                Release(collider);
            }
            var scale = Point(dimension);
            if (shape == PrimitiveType.Cylinder) scale.y *= .5f;
            model.transform.localScale = scale;
            var material = new UnityEngine.Material(Resources.Load<Shader>(shader));
            material.SetColor("_BaseColor", color);
            model.GetComponent<MeshRenderer>().sharedMaterial = material;
            materials.Add(material);
            return model;
        }

        private static Vector3 Point(float3 p) => new Vector3(p.x, p.y, p.z);
        private void OnDestroy()
        {
            ResetBuiltinAi();
            gizmoDraftCalculation?.Dispose();
            calculation?.Dispose();
            foreach(var retired in retiredCalculations)retired.Dispose();
            retiredCalculations.Clear();
            match?.Dispose();
            if(fluidMesh!=null)Release(fluidMesh);
            foreach (var m in materials) Release(m);
            foreach (var mesh in sections.Values) Release(mesh);
            foreach (var mesh in compressedBoxMeshes.Values) Release(mesh.Mesh);
            foreach (var mesh in artMeshes) Release(mesh);
            ReleaseCardStage();
            ReleasePlates();
        }

        private static void Release(UnityEngine.Object value)
        {
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }

        internal static string CardLabel(CardKind kind) => kind switch
        {
            CardKind.CreateCube => "Куб",
            CardKind.CreateSphere => "Шар",
            CardKind.Push => "Толкнуть",
            CardKind.Split => "Разделить",
            CardKind.Shrink => "Уменьшить",
            CardKind.Grow => "Увеличить",
            CardKind.Compress => "Сжать",
            CardKind.Heavier => "Утяжелить",
            CardKind.Lighter => "Облегчить",
            CardKind.Spin => "Закрутить",
            CardKind.Pause => "Пауза",
            CardKind.Attract => "Притянуть",
            CardKind.Repel => "Оттолкнуть",
            CardKind.Function => "Функция",
            CardKind.Freeze => "Заморозить",
            CardKind.Link => "Связать",
            CardKind.RepulseArea => "Волна",
            CardKind.Anchor => "Якорь",
            CardKind.Reflect => "Отражение",
            CardKind.Fire => "Огонь",
            CardKind.Chill => "Охладить",
            CardKind.CreateWater => "Вода",
            CardKind.CreateIce => "Лёд",
            _ => "?"
        };

        private bool InsertAt(int targetLane, int index, Card card)
        {
            if (cast != null || !CanEditLane(targetLane) || index < 0 || index > cards[targetLane].Count) return false;
            if (!CanSpendCard(laneSides[targetLane],card)) { RejectHandDrop(); return false; }
            if (!SpellModel.CanInsert(cards[targetLane], card))
            {
                RejectCreatorDrop();
                return false;
            }
            var proposed=new List<Card>(cards[targetLane]);proposed.Insert(index,card);
            if(!ValidateProposedRows(targetLane,proposed))return false;
            lane = targetLane;
            cards[lane].Insert(index, card);
            if (selected >= index) selected++;
            Refresh();
            return true;
        }
    }
}
