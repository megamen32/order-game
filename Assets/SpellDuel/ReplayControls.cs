using UnityEngine;
using Unity.Mathematics;
using System.Collections.Generic;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private float replaySeconds,replayScrubExtent,replayKnownExtent,replayScrubTime,replayScrubLastX,replayScrubFactor=1f;
        private int replayScrubControl;
        private float replaySpeed=1f;
        private string replaySpeedText="1";
        private bool replaySpeedTextFocused,replaySpeedMenuOpen;
        private GUIStyle replaySpeedStyle;
        internal const float MinReplaySpeed=.01f, MaxReplaySpeed=4f;
        private const string ReplaySpeedField="OrderReplaySpeed";
        internal static float ReplaySpeedStep(float speed,int direction)=>
            Mathf.Clamp(speed+direction*(speed<=.25f?.05f:.1f),MinReplaySpeed,MaxReplaySpeed);
        private void SetReplaySpeed(float speed)
        {
            replaySpeed=Mathf.Clamp(speed,MinReplaySpeed,MaxReplaySpeed);
            replaySpeedText=ParameterFormat(replaySpeed);
            replaySpeedTextFocused=false;
        }
        private void FinishReplaySpeedText(bool cancel=false)
        {
            if(!cancel&&TryParameterNumber(replaySpeedText,MinReplaySpeed,MaxReplaySpeed,out float value))
                SetReplaySpeed(value);
            else SetReplaySpeed(replaySpeed);
        }
        private bool replayPlaying, replayScrubbing, replayLoop;
        private bool lazyPreview, resumeAfterPendingSeek, replayBuffering,seekToFinish;
        private AdaptiveReplayClock.State adaptiveReplayState;
        private RoundTrace adaptiveReplayTrace;
        private float adaptiveReplayLastSeconds,effectiveReplaySpeed=1f;
        private bool adaptiveReplayLoop;
        private int adaptiveReplayIn,adaptiveReplayOut;
        private int replayKeyDirection, pendingPreviewTick = -1;
        private float replayKeyCountdown;
        private RoundTrace CurrentReplay => cast ?? (gizmoDragging?gizmoDraftVisible:null) ?? shadow;

        // A replay contains only recorded physical frames, with no synthetic end hold.
        internal static float RecordedReplayEnd(RoundTrace trace) =>
            (trace.Frames.Count - 1) / (float)ArenaSimulation.TickRate;

        internal static float DisplayedReplayTime(float seconds, RoundTrace trace) =>
            Mathf.Clamp(seconds, 0, RecordedReplayEnd(trace));

        internal static float ReplayExtent(float previous,float available,bool complete,bool scrubbing)=>
            complete&&!scrubbing?available:Mathf.Max(previous,available);
        private float ViewportExtent(RoundTrace trace)=>
            ReplayExtent(replayKnownExtent,RecordedReplayEnd(trace),trace.Complete,replayScrubbing||gizmoDragging||loopDragBound!=0);
        private float CursorTime(RoundTrace trace)=>pendingPreviewTick>=0?
            pendingPreviewTick/(float)ArenaSimulation.TickRate:DisplayedReplayTime(replaySeconds,trace);

        private void StartReplay(float knownExtent=0)
        {
            ResetAdaptiveReplay();
            CancelManualTransition();
            replayKnownExtent=knownExtent;
            seekToFinish=false;
            pendingPreviewTick = -1;
            lazyPreview = resumeAfterPendingSeek = false;
            replaySeconds = 0;
            replayPlaying = true;
            replayBuffering = true;
            CancelReplayScrub();
        }

        internal static (float Seconds, bool Playing) AdvanceReplayClock(float seconds, float dt,
            float end, bool complete, bool loop, float speed=1f)
        {
            if (complete && loop && end > 0f && seconds >= end) return (0f, true);
            float next = Mathf.Min(seconds + dt*Mathf.Clamp(speed,MinReplaySpeed,MaxReplaySpeed), end);
            return (next, !complete || next < end || (loop && end > 0f));
        }

        private void ResetAdaptiveReplay()
        {
            adaptiveReplayState=default;adaptiveReplayTrace=null;effectiveReplaySpeed=replaySpeed;
        }

        private void BindAdaptiveReplay(RoundTrace trace)
        {
            // A new trace, manual cursor change or changed loop is a fresh
            // display clock. Never carry buffer/speed state across a seek.
            if(!ReferenceEquals(trace,adaptiveReplayTrace)||adaptiveReplayLoop!=replayLoop||
                adaptiveReplayIn!=loopInTick||adaptiveReplayOut!=loopOutTick||
                Mathf.Abs(replaySeconds-adaptiveReplayLastSeconds)>.00001f)adaptiveReplayState=default;
            adaptiveReplayTrace=trace;adaptiveReplayLoop=replayLoop;
            adaptiveReplayIn=loopInTick;adaptiveReplayOut=loopOutTick;
        }

        private AdaptiveReplayClock.Sample SampleAdaptiveReplay(float dt,float pace,float end,bool complete)
        {
            var sample=AdaptiveReplayClock.Step(adaptiveReplayState,dt,replaySpeed,
                end-replaySeconds,complete,smoothPlaybackRecovery,pace);
            adaptiveReplayState=sample.State;replayBuffering=sample.Buffering;
            // Interpolate actual display motion, not the requested multiplier.
            // ReplayPoseSample still consumes only two already-recorded frames.
            effectiveReplaySpeed=dt>0?sample.Advance/dt:replaySpeed*pace*sample.State.Rate;
            return sample;
        }

        private double ReplayGenerationBudget()
        {
            var trace=CurrentReplay;
            if(trace==null||!replayPlaying||trace.Complete)return 6;
            // Small bounded boost only while the live frontier is close. Already
            // recorded playback and paused lazy seeks never need extra budget.
            return replayBuffering||RecordedReplayEnd(trace)-replaySeconds<.28f?10:6;
        }

        private void AdvanceReplay(float dt,float pace)
        {
            var trace = CurrentReplay;
            if (trace == null || trace.Frames.Count==0) { ResetAdaptiveReplay(); return; }
            NormalizeLoopRegion(trace);
            if(!replayPlaying)
            {
                ResetAdaptiveReplay();UpdateReplayFrame();return;
            }
            BindAdaptiveReplay(trace);
            if (replayLoop&&HasLoopRegion)
            {
                float start=loopInTick/(float)ArenaSimulation.TickRate,end=loopOutTick/(float)ArenaSimulation.TickRate;
                float available=RecordedReplayEnd(trace);
                if(replaySeconds<start||replaySeconds>end)
                {
                    ResetAdaptiveReplay();
                    if(!EnsureLoopPlaybackStart(trace)){UpdateReplayFrame();return;}
                    BindAdaptiveReplay(trace);
                }
                bool ready=available>=end||trace.Complete;
                float availableEnd=Mathf.Min(end,available);
                var sample=SampleAdaptiveReplay(dt,pace,availableEnd,ready);
                if(ready)replaySeconds=AdvanceLoopClock(replaySeconds,sample.Advance,start,availableEnd,1f);
                else replaySeconds=Mathf.Min(availableEnd,replaySeconds+sample.Advance);
            }
            else
            {
                float available=RecordedReplayEnd(trace);
                var sample=SampleAdaptiveReplay(dt,pace,available,trace.Complete);
                (replaySeconds,replayPlaying)=AdvanceReplayClock(replaySeconds,sample.Advance,available,trace.Complete,replayLoop,1f);
            }
            adaptiveReplayLastSeconds=replaySeconds;
            UpdateReplayFrame();
        }

        private void SeekReplay(float seconds,bool smoothAdjacent=false)
        {
            ResetAdaptiveReplay();
            var trace=CurrentReplay;
            int from=trace==null?0:ReplayStepIndex(DisplayedReplayTime(replaySeconds,trace),0,trace.Frames.Count);
            int target=trace==null?0:ReplayStepIndex(seconds,0,trace.Frames.Count);
            if(!smoothAdjacent||from!=target)BeginManualTransition(trace,from,target,smoothAdjacent);
            DelayBackgroundPreview();
            seekToFinish=false;
            pendingPreviewTick = -1;
            resumeAfterPendingSeek = false;
            replaySeconds = CurrentReplay == null ? 0f :
                ReplayStepIndex(DisplayedReplayTime(seconds,CurrentReplay),0,CurrentReplay.Frames.Count)/(float)ArenaSimulation.TickRate;
            replayPlaying = false;
            replayBuffering = false;
            UpdateReplayFrame();
        }

        private void SeekReplayEnd()
        {
            ResetAdaptiveReplay();
            CancelManualTransition();
            var trace=CurrentReplay;
            if(trace==null)return;
            if(trace.Complete){SeekReplay(RecordedReplayEnd(trace));return;}
            DelayBackgroundPreview();
            seekToFinish=true;pendingPreviewTick=-1;resumeAfterPendingSeek=false;lazyPreview=true;
            replayPlaying=false;replayBuffering=false;replaySeconds=RecordedReplayEnd(trace);
            UpdateReplayFrame();
        }

        private void RequestReplayTime(float seconds)
        {
            var trace=CurrentReplay;
            if(trace==null)return;
            int target=Mathf.Clamp(Mathf.RoundToInt(seconds*ArenaSimulation.TickRate),0,ArenaSimulation.MaxRecordedTick);
            if(!trace.Complete&&target>=trace.Frames.Count)PreservePreviewTick(target);
            else SeekReplay(target/(float)ArenaSimulation.TickRate,smoothAdjacent:!replayScrubbing);
        }

        private void PreservePreviewTick(int tick, bool resume = false)
        {
            ResetAdaptiveReplay();
            CancelManualTransition();
            DelayBackgroundPreview();
            seekToFinish=false;
            pendingPreviewTick = Mathf.Clamp(tick, 0, ArenaSimulation.MaxRecordedTick);
            replayKnownExtent=Mathf.Max(replayKnownExtent,pendingPreviewTick/(float)ArenaSimulation.TickRate);
            lazyPreview = true;
            resumeAfterPendingSeek = resume;
            replayPlaying = false;
            ApplyPendingPreviewSeek();
        }

        private void ApplyPendingPreviewSeek()
        {
            var trace = CurrentReplay;
            if(seekToFinish&&trace!=null)
            {
                replaySeconds=RecordedReplayEnd(trace);replayPlaying=false;replayBuffering=false;
                if(trace.Complete)seekToFinish=false;
                return;
            }
            if (pendingPreviewTick < 0 || trace == null) return;
            int available = Mathf.Min(pendingPreviewTick, trace.Frames.Count - 1);
            replaySeconds = available / (float)ArenaSimulation.TickRate;
            replayPlaying = false;
            if (available == pendingPreviewTick || trace.Complete)
            {
                pendingPreviewTick = -1;
                replayPlaying = resumeAfterPendingSeek;
                replayBuffering = replayPlaying;
                resumeAfterPendingSeek = false;
            }
        }

        internal static int ReplayStepIndex(float seconds, int delta, int frameCount) =>
            Mathf.Clamp(Mathf.RoundToInt(seconds * ArenaSimulation.TickRate) + delta, 0, Mathf.Max(0, frameCount - 1));

        // Pure key-repeat scheduling, using the same single recorded tick as a tap.
        internal static (int Direction, float Countdown, int Delta) ReplayKeyRepeat(
            int previous, float countdown, int desired, float dt)
        {
            const float delay = .25f, interval = 1f / 30f;
            if (desired == 0) return (0, 0f, 0);
            if (desired != previous) return (desired, delay, desired);
            countdown -= Mathf.Max(0, dt);
            if (countdown > 0) return (desired, countdown, 0);
            int steps = Mathf.Clamp(1 + Mathf.FloorToInt(-countdown / interval), 1, 6);
            countdown += steps * interval;
            if (countdown <= 0) countdown = interval; // discard an oversized stall, never flood the UI.
            return (desired, countdown, desired * steps);
        }

        private void UpdateReplayKeys(float dt)
        {
            bool blocked = loopDragBound!=0 || pauseTimelineDragging || functionTextFocused || DraggingCard || gizmoDragging || replayScrubbing || linkPickMode || (cardLayoutGesture!=0||inspectorDragging) || gizmoPointerOwned || parameterTextFocused || presetTextFocused || replaySpeedTextFocused || scalarDragging ||
                !Application.isFocused || !string.IsNullOrEmpty(Input.compositionString);
            if (!blocked && Input.GetKeyDown(KeyCode.Space)) ToggleReplay();
            if(!blocked&&Input.GetKeyDown(KeyCode.R))SeekReplay(0);
            if(!blocked&&Input.GetKeyDown(KeyCode.T))SeekReplayEnd();
            if(!blocked&&(Input.GetKeyDown(KeyCode.I)||Input.GetKeyDown(KeyCode.O)))
            {
                if(Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift))ClearLoopRegion();
                else MarkLoopBoundary(Input.GetKeyDown(KeyCode.I));
            }
            if(!blocked)
            {
                if(Input.GetKeyDown(KeyCode.Minus)||Input.GetKeyDown(KeyCode.KeypadMinus))
                    SetReplaySpeed(ReplaySpeedStep(replaySpeed,-1));
                if(Input.GetKeyDown(KeyCode.Equals)||Input.GetKeyDown(KeyCode.Plus)||Input.GetKeyDown(KeyCode.KeypadPlus))
                    SetReplaySpeed(ReplaySpeedStep(replaySpeed,1));
            }
            int desired = blocked ? 0 :
                Input.GetKey(KeyCode.LeftArrow) ? -1 : Input.GetKey(KeyCode.RightArrow) ? 1 : 0;
            var repeat = ReplayKeyRepeat(replayKeyDirection, replayKeyCountdown, desired, dt);
            replayKeyDirection = repeat.Direction;
            replayKeyCountdown = repeat.Countdown;
            if (repeat.Delta != 0) StepReplay(repeat.Delta);
        }

        private void StepReplay(int delta)
        {
            var trace = CurrentReplay;
            if (trace == null) return;
            // After a lazy edit the right arrow can produce exactly the next requested
            // tick, even when it isn't in the recorded prefix yet.
            if (lazyPreview && cast == null && !trace.Complete)
            {
                int current = pendingPreviewTick >= 0 ? pendingPreviewTick :
                    ReplayStepIndex(DisplayedReplayTime(replaySeconds, trace), 0, trace.Frames.Count);
                int target = Mathf.Clamp(current + delta, 0, ArenaSimulation.MaxRecordedTick);
                if (target >= trace.Frames.Count) PreservePreviewTick(target);
                else SeekReplay(target / (float)ArenaSimulation.TickRate,smoothAdjacent:true);
                return;
            }
            int index = ReplayStepIndex(DisplayedReplayTime(replaySeconds, trace), delta, trace.Frames.Count);
            SeekReplay(index / (float)ArenaSimulation.TickRate,smoothAdjacent:true);
        }

        private void ToggleReplay()
        {
            ResetAdaptiveReplay();
            CancelManualTransition();
            if (CurrentReplay == null) return;
            seekToFinish=false;
            if (pendingPreviewTick >= 0 && resumeAfterPendingSeek)
            {
                resumeAfterPendingSeek = false;
                return;
            }
            pendingPreviewTick = -1;
            resumeAfterPendingSeek = false;
            if (!replayPlaying && CurrentReplay.Complete && replaySeconds >= RecordedReplayEnd(CurrentReplay))
                replaySeconds = 0;
            replayPlaying = !replayPlaying;
            replayBuffering = replayPlaying && !CurrentReplay.Complete;
            if(!replayPlaying){DelayBackgroundPreview();SnapReplayPose();}
            else{EnsureLoopPlaybackStart(CurrentReplay);UpdateReplayFrame();}
        }

        private void SnapReplayPose()
        {
            var trace=CurrentReplay;
            if(trace==null)return;
            replaySeconds=ReplayStepIndex(DisplayedReplayTime(replaySeconds,trace),0,trace.Frames.Count)/(float)ArenaSimulation.TickRate;
            UpdateReplayFrame();
        }

        internal static (int Frame,float Fraction) ScrubPoseSample(float seconds,int frameCount)
        {
            if(frameCount<=1)return (0,0);
            float exact=Mathf.Clamp(seconds*ArenaSimulation.TickRate,0,frameCount-1);
            int frame=Mathf.FloorToInt(exact);
            return (frame,exact-frame);
        }
        internal static bool ShouldInterpolateReplay(float speed,int targetFps) =>
            ArenaSimulation.TickRate*speed<(targetFps>0?targetFps:60);

        internal static (int Frame,float Fraction) ReplayPoseSample(float seconds,int frameCount,bool playing,
            float speed=1f,int targetFps=60)
        {
            if(frameCount<=1)return (0,0);
            float exact=Mathf.Clamp(seconds*ArenaSimulation.TickRate,0,frameCount-1);
            if(!playing)return (Mathf.RoundToInt(exact),0);
            int frame=Mathf.Min(Mathf.FloorToInt(exact+.00001f),frameCount-1);
            return (frame,frame==frameCount-1||!ShouldInterpolateReplay(speed,targetFps)?0f:Mathf.Clamp01(exact-frame));
        }

        internal static bool FindRecordedBody(IReadOnlyList<BodyState> frame,int id,out BodyState body)
        {
            // Trace bodies are sorted by ID at each action boundary.
            int lo=0,hi=frame.Count-1;
            while(lo<=hi)
            {
                int mid=(lo+hi)/2;var b=frame[mid];
                if(b.Id==id){body=b;return true;}
                if(b.Id<id)lo=mid+1;else hi=mid-1;
            }
            body=default;return false;
        }

        internal static bool TryInterpolatedPose(RoundTrace trace,int frame,BodyState a,float fraction,
            out Vector3 position,out Quaternion rotation)
        {
            position=Point(a.Position);rotation=QuaternionOf(a.Rotation);
            if(fraction<=0||frame<0||frame+1>=trace.Frames.Count||
                trace.HasPoseBoundary(frame+1,a.Id)||
                !FindRecordedBody(trace.Frames[frame+1],a.Id,out var b)||
                a.Shape!=b.Shape||a.Scale!=b.Scale||!a.Aspect.Equals(b.Aspect)||
                a.CutAxes!=b.CutAxes||a.PositiveCuts!=b.PositiveCuts)return false;
            // Do not smooth teleport/discontinuous corrections. Fast but physical
            // motion is allowed using the actual recorded endpoint velocities.
            float bound=math.max(math.length(a.Velocity),math.length(b.Velocity))/ArenaSimulation.TickRate+.12f;
            if(math.distance(a.Position,b.Position)>bound)return false;
            position=Vector3.Lerp(position,Point(b.Position),fraction);
            rotation=Quaternion.Slerp(rotation,QuaternionOf(b.Rotation),fraction);
            return true;
        }

        private RoundTrace manaInterpTrace;
        private int manaInterpFrame=-1;
        private readonly Vector2[] manaTiltFrom=new Vector2[2],manaTiltTo=new Vector2[2];
        private readonly float[] manaDangerFrom=new float[2],manaDangerTo=new float[2];
        private readonly bool[] manaInterpValid=new bool[2];

        internal static (Vector2 Tilt,float Danger) BlendMana(Vector2 from,Vector2 to,float dangerFrom,float dangerTo,float fraction)=>
            (Vector2.Lerp(from,to,fraction),Mathf.Lerp(dangerFrom,dangerTo,fraction));

        private void CacheManaInterpolation(RoundTrace trace,int frame)
        {
            if(ReferenceEquals(trace,manaInterpTrace)&&frame==manaInterpFrame)return;
            manaInterpTrace=trace;manaInterpFrame=frame;
            for(int vial=0;vial<2;vial++)
            {
                manaInterpValid[vial]=false;
                if(frame+1>=trace.Frames.Count)return;
                int id=SpellModel.VialId(vial==0?-1:1);
                var first=trace.Frames[frame];var next=trace.Frames[frame+1];
                int a=-1,b=-1;
                for(int i=0;i<first.Count;i++)if(first[i].Id==id){a=i;break;}
                for(int i=0;i<next.Count;i++)if(next[i].Id==id){b=i;break;}
                if(a<0||b<0||!TryInterpolatedPose(trace,frame,first[a],.5f,out _,out _))continue;
                manaTiltFrom[vial]=ManaTilt(trace,frame,a,QuaternionOf(first[a].Rotation));
                manaTiltTo[vial]=ManaTilt(trace,frame+1,b,QuaternionOf(next[b].Rotation));
                manaDangerFrom[vial]=ManaDanger(math.length(first[a].Velocity));
                manaDangerTo[vial]=ManaDanger(math.length(next[b].Velocity));
                manaInterpValid[vial]=true;
            }
        }

        private void RenderInterpolatedPoses(RoundTrace trace,int frame,float fraction)
        {
            CacheManaInterpolation(trace,frame);
            foreach(var actor in trace.Frames[frame])
            {
                if(!TryInterpolatedPose(trace,frame,actor,fraction,out var position,out var rotation))continue;
                if(GlassShards.IsShard(actor.Id))
                {
                    if(glassModels.TryGetValue(actor.Id,out var glass)&&glass.activeSelf)glass.transform.SetPositionAndRotation(position,rotation);
                }
                else if(ArenaSimulation.IsVial(actor.Id))
                {
                    int vial=actor.Id==SpellModel.VialId(-1)?0:1;
                    if(vials[vial].activeSelf)
                    {
                        vials[vial].transform.SetPositionAndRotation(position,rotation);
                        if(manaInterpValid[vial])
                        {
                            var blended=BlendMana(manaTiltFrom[vial],manaTiltTo[vial],manaDangerFrom[vial],manaDangerTo[vial],fraction);
                            SetManaVisual(vial,blended.Tilt,blended.Danger);
                        }
                    }
                }
                else if(cubes.TryGetValue(actor.Id,out var model)&&model.activeSelf)
                {
                    model.transform.SetPositionAndRotation(position,rotation);
                    model.transform.localScale=Point(ShownSize(trace,frame,actor,fraction)*ArenaSimulation.CubeSize);
                }
            }
            RenderLiquid(trace,frame,fraction);
        }

        private void UpdateReplayFrame()
        {
            var trace = CurrentReplay;
            if (trace == null) return;
            replayKnownExtent=ViewportExtent(trace);
            var (frame,fraction)=replayScrubbing?ScrubPoseSample(replayScrubTime,trace.Frames.Count):
                ReplayPoseSample(replaySeconds,trace.Frames.Count,replayPlaying,effectiveReplaySpeed,Application.targetFrameRate);
            if (cast != null && !reveal && ((trace.DecisionTick>=0&&frame>=trace.DecisionTick) ||
                (trace.Complete&&frame==trace.Frames.Count-1)))
            {
                reveal = true;
                verdict = RoundPlayback.Verdict(trace.BrokenVials);
                CaptureMatchArchiveFinished();
            }
            bool newFrame=renderAgain||frame!=renderedFrame||!ReferenceEquals(trace,renderedTrace);
            if(newFrame||fraction==0&&renderedFraction!=0)
                RenderFrame(trace,frame,trace.VisualBrokenMaskAt(frame));
            if(fraction>0&&(newFrame||fraction!=renderedFraction))
            {RenderInterpolatedPoses(trace,frame,fraction);RenderManaVapor(trace,frame,fraction);}
            RenderSpawnSmoke(trace,frame,fraction);
            RenderCombat(trace,frame,fraction);
            renderedTrace=trace;renderedFrame=frame;renderedFraction=fraction;renderAgain=false;
            ApplyManualTransition(trace,frame);
        }

        private Rect ReplayBarRect(float left,float wide,float height) =>
            new Rect(left,height-203,wide,50);

        private static Rect ReplayPlayRect(float left,float wide,float height)=>new(left+7,height-195,102,34);
        private void DrawReplayBar(float left, float wide, float height)
        {
            var trace = CurrentReplay;
            if (trace == null) return;
            var baseBar=ReplayBarRect(left,wide,height);
            var bar=baseBar;
            var track=ReplayTrackRect(left,wide,height);
            var ink = new Color(.13f,.094f,.063f,.93f);
            var accent = new Color(.84f,.65f,.38f);
            Panel(bar, Glass, Dim(Bronze, .7f));
            bool free = !DraggingCard;
            if (advancedHud)
            {
                if (IconButton(new Rect(baseBar.x+7,baseBar.y+10,39,30), replayPlaying ? Icon.Pause : Icon.Play, "Воспроизвести или остановить · пробел", free, replayPlaying)) ToggleReplay();
                if (IconButton(new Rect(baseBar.x+51,baseBar.y+10,37,30), Icon.StepBack, "На кадр назад", free)) StepReplay(-1);
                if (IconButton(new Rect(baseBar.x+93,baseBar.y+10,37,30), Icon.StepForward, "На кадр вперёд", free)) StepReplay(1);
                if (IconButton(new Rect(baseBar.x+135,baseBar.y+10,39,30), Icon.Loop, "Петля · I начало, O конец, Shift+I/O очистить", free, replayLoop))
                {
                    replayLoop = !replayLoop;
                    if(replayLoop&&replayPlaying)EnsureLoopPlaybackStart(trace);
                }
                if (IconButton(new Rect(baseBar.xMax-48,baseBar.y+10,41,30), Icon.ToStart, "К началу", free)) SeekReplay(0);
            }
            else
            {
                if (Button(ReplayPlayRect(left,wide,height), replayPlaying ? Icon.Pause : Icon.Play, replayPlaying ? "Стоп" : "Смотреть", replayPlaying ? Lively : Tile, Letter, free, 12)) ToggleReplay();
                if (IconButton(new Rect(baseBar.x+113,baseBar.y+8,34,34), Icon.ToStart, "К началу", free)) SeekReplay(0);
                var pace = new Rect(baseBar.xMax-55,baseBar.y+8,48,34);
                RequestHudTooltip(pace,"Скорость показа");
                if (Button(pace, replaySpeed==1f?"1×":$"{replaySpeed:0.##}×", replaySpeed==1f?Tile:Lively, replaySpeed==1f?Parchment:Letter, free))
                    SetReplaySpeed(replaySpeed>.75f?.5f:replaySpeed>.35f?.25f:1f);
            }

            var e = Event.current;
            HandleLoopRegion(trace,track,ViewportExtent(trace));
            if(loopDragBound==0)HandlePauseTimeline(trace,track,BarExtent(trace));
            int scrubControl=GUIUtility.GetControlID(FocusType.Passive,track);
            if (!DraggingCard && loopDragBound==0 && !pauseTimelineDragging && !replayScrubbing && e.type == EventType.MouseDown &&
                e.button == 0 && track.Contains(e.mousePosition))
            {
                CancelManualTransition();
                replayScrubbing = true;
                replayScrubControl=scrubControl;
                GUIUtility.hotControl=scrubControl;
                replayScrubExtent = BarExtent(trace);
                replayScrubLastX=e.mousePosition.x;
                replayScrubFactor=1f;
                float cursorPixel=track.x+track.width*Mathf.Clamp01(CursorTime(trace)/Mathf.Max(1f/ArenaSimulation.TickRate,replayScrubExtent));
                replayScrubTime=Mathf.Abs(e.mousePosition.x-cursorPixel)<=6f?CursorTime(trace):
                    SecondsAtTrack(track,e.mousePosition.x,replayScrubExtent);
                RequestReplayTime(replayScrubTime);
                e.Use();
            }
            if(replayScrubbing&&GUIUtility.hotControl==replayScrubControl&&
                (e.type==EventType.MouseDrag||e.rawType==EventType.MouseUp&&e.button==0))
            {
                replayScrubFactor=FineScrubFactor(track,e.mousePosition.y);
                replayScrubTime=FineScrubTime(replayScrubTime,e.mousePosition.x-replayScrubLastX,replayScrubExtent,track.width,replayScrubFactor);
                replayScrubLastX=e.mousePosition.x;
                RequestReplayTime(replayScrubTime);
                if(e.rawType==EventType.MouseUp)
                {CancelReplayScrub();if(pendingPreviewTick<0)SnapReplayPose();}
                e.Use();
            }
            float actualEnd = RecordedReplayEnd(trace);
            replayKnownExtent=ViewportExtent(trace);
            float extent=replayScrubbing?replayScrubExtent:BarExtent(trace);
            float visibleTime=DisplayedReplayTime(replaySeconds,trace);
            float cursorTime=CursorTime(trace);
            if (!advancedHud)
            {
                DrawSimpleTimeline(trace, baseBar, track, extent, cursorTime, actualEnd);
                if (IsSelectedPause) DrawSelectedReplayMarker(trace, track, extent);
                return;
            }
            float denominator = Mathf.Max(1f / ArenaSimulation.TickRate, extent);
            float endX = track.x + track.width * Mathf.Clamp01(actualEnd / denominator);
            float cursor = track.x + track.width * Mathf.Clamp01(cursorTime / denominator);
            Rounded(new Rect(track.x,track.center.y-3,track.width,6),new Color(.02f,.014f,.012f,.75f),3f);
            if (endX > track.x + 1f) Rounded(new Rect(track.x, track.center.y - 3, endX - track.x, 6), new Color(.42f,.31f,.18f), 3f);
            if (cursor > track.x + 1f) Rounded(new Rect(track.x, track.center.y - 3, Mathf.Min(cursor,endX) - track.x, 6), accent, 3f);
            for (int i = 0; i <= 4; i++)
            {
                float fraction = i / 4f, x = Mathf.Lerp(track.x, track.xMax, fraction);
                Fill(new Rect(x, track.center.y + 4, 1, 4), new Color(.51f,.40f,.27f));
                if (extent > 0f)
                    Label(new Rect(x - 23, track.center.y + 7, 46, 11),
                        $"{extent * fraction:0.#}", 9, Muted, TextAnchor.MiddleCenter);
            }
            if (!trace.Complete)
                Label(new Rect(track.x, track.y - 5, track.width, 16),
                    seekToFinish ? "РАСЧЁТ ДО ФИНАЛА" : lazyPreview && !replayPlaying && cast == null
                        ? pendingPreviewTick >= 0
                            ? $"РАСЧЁТ ДО {pendingPreviewTick / (float)ArenaSimulation.TickRate:0.##} с"
                            : BackgroundPreviewRunning?$"ФОН · {actualEnd:0.##} с":$"ПАУЗА РАСЧЁТА · {actualEnd:0.##} с"
                        : replayBuffering ? $"БУФЕР {actualEnd:0.0} с" : $"РАСЧЁТ {actualEnd:0.0} с",
                    10, Parchment, TextAnchor.MiddleRight);
            if(replayScrubbing&&replayScrubFactor<.99f)
                Label(new Rect(track.x,track.y-17,track.width,14),$"Точная перемотка ×{replayScrubFactor:0.00}",10,Parchment,TextAnchor.MiddleCenter);
            DrawSelectedReplayMarker(trace, track, extent);
            DrawSelectedCollisionMarkers(trace,track,extent);
            DrawLoopRegion(trace,track,extent);
            int finishTick=FinishMarkerTick(trace);
            if(TryMarkerFraction(finishTick,extent,out float decision))
            {
                float markX=track.x+track.width*decision;
                Color red=new(.96f,.20f,.17f);
                Fill(new Rect(markX-1,track.center.y-10,2,20),red);
                Fill(new Rect(markX,track.center.y-10,8,6),red);
                RequestHudTooltip(new Rect(markX-4,track.center.y-11,14,21),
                    (trace.DecisionTick>=0?"Разбитие · результат":"Конец записи")+" · "+$"{finishTick/(float)ArenaSimulation.TickRate:0.###} с");
            }
            bool pending=pendingPreviewTick>=0&&cursorTime>actualEnd;
            if(pending)
            {
                Fill(new Rect(cursor-3,track.center.y-8,6,16),new Color(.56f,.59f,.62f));
                Fill(new Rect(cursor-1,track.center.y-5,2,10),new Color(.20f,.20f,.20f));
                RequestHudTooltip(new Rect(cursor-6,track.center.y-9,12,18),"Запрошенный кадр · ещё рассчитывается");
            }
            else
            {
                DrawBead(new Vector2(cursor,track.center.y),18f,true);
            }
            Label(new Rect(baseBar.xMax-129,baseBar.y+7,78,17),
                $"{cursorTime:0.0} / {extent:0.0} с",10,Parchment,TextAnchor.MiddleCenter);
            Label(new Rect(baseBar.xMax-129,baseBar.y+24,78,16),
                seekToFinish?"→ финал":FrameCounterText(trace,replayScrubbing?ReplayStepIndex(replaySeconds,0,trace.Frames.Count):renderedFrame,pendingPreviewTick),9,pending?Muted:Parchment,TextAnchor.MiddleCenter);
        }

        internal static Rect ReplaySpeedPanelRect(float left,float wide,float height) => new(left+wide-198,height-243f,198,34);
        internal static Rect ReplaySpeedPopup(Rect rect) => new(rect.x,rect.yMin-36,rect.width,32);
        private bool OverReplaySpeed(Vector2 pointer,float left,float wide,float height)
        {
            if(!advancedHud)return false;
            var r=ReplaySpeedPanelRect(left,wide,height);
            return r.Contains(pointer)||replaySpeedMenuOpen&&ReplaySpeedPopup(r).Contains(pointer);
        }

        private void DrawReplaySpeed(float left,float wide,float height)
        {
            var rect=ReplaySpeedPanelRect(left,wide,height);
            var popup=ReplaySpeedPopup(rect);
            var e=Event.current;
            Color ink=new(.12f,.085f,.06f,.94f),accent=new(.84f,.65f,.38f);
            if(replaySpeedTextFocused&&e.type==EventType.KeyDown&&
                (e.keyCode==KeyCode.Return||e.keyCode==KeyCode.KeypadEnter||e.keyCode==KeyCode.Escape))
            {
                FinishReplaySpeedText(e.keyCode==KeyCode.Escape);
                GUI.FocusControl("");e.Use();
            }
            if(e.type==EventType.MouseDown&&!rect.Contains(e.mousePosition)&&
                (!replaySpeedMenuOpen||!popup.Contains(e.mousePosition)))
            {
                if(replaySpeedTextFocused){FinishReplaySpeedText();GUI.FocusControl("");}
                replaySpeedMenuOpen=false;
            }
            void Choose(float speed)
            {
                SetReplaySpeed(speed);GUI.FocusControl("");
            }
            Panel(rect,ink,new Color(.41f,.29f,.16f));
            Label(new Rect(rect.x+5,rect.y,53,rect.height),"Темп",12,Parchment,TextAnchor.MiddleCenter);
            float x=rect.x+59,y=rect.y+4,h=rect.height-8;
            if(Button(new Rect(x,y,24,h),"−",ink,Parchment,!DraggingCard))
            {
                if(replaySpeedTextFocused)FinishReplaySpeedText();
                Choose(ReplaySpeedStep(replaySpeed,-1));
            }
            var field=new Rect(x+27,y+1,49,h-2);
            replaySpeedStyle??=new GUIStyle(GUI.skin.textField){fontSize=12,alignment=TextAnchor.MiddleCenter};
            GUI.SetNextControlName(ReplaySpeedField);
            replaySpeedText=GUI.TextField(field,replaySpeedText,replaySpeedStyle);
            Label(new Rect(x+76,y,13,h),"×",12,Parchment,TextAnchor.MiddleCenter);
            RequestHudTooltip(field,"Скорость воспроизведения × (0,01–4). Физические кадры не меняются.");
            if(Button(new Rect(x+89,y,24,h),"+",ink,Parchment,!DraggingCard))
            {
                if(replaySpeedTextFocused)FinishReplaySpeedText();
                Choose(ReplaySpeedStep(replaySpeed,1));
            }
            var drop=new Rect(rect.xMax-24,y,20,h);
            RequestHudTooltip(drop,"Быстрый выбор скорости");
            if(Button(drop,replaySpeedMenuOpen?"▾":"▴",ink,Parchment,!DraggingCard))
            {
                if(replaySpeedTextFocused)FinishReplaySpeedText();
                GUI.FocusControl("");replaySpeedMenuOpen=!replaySpeedMenuOpen;
            }
            if(replaySpeedMenuOpen)
            {
                Panel(popup,ink,new Color(.41f,.29f,.16f));
                float buttonWidth=(popup.width-12)/3;
                for(int i=0;i<ReplaySpeedPresets.Length;i++)
                {
                    float speed=ReplaySpeedPresets[i];
                    var button=new Rect(popup.x+4+i*(buttonWidth+2),popup.y+4,buttonWidth,popup.height-8);
                    bool active=Mathf.Abs(replaySpeed-speed)<.0001f;
                    if(Button(button,speed==.25f?"0,25×":speed==.5f?"0,5×":"1×",
                        active?new Color(.42f,.29f,.12f):ink,active?accent:Muted,!DraggingCard))
                    {Choose(speed);replaySpeedMenuOpen=false;}
                }
            }
            bool focused=GUI.GetNameOfFocusedControl()==ReplaySpeedField;
            if(replaySpeedTextFocused&&!focused)FinishReplaySpeedText();
            replaySpeedTextFocused=focused;
        }
        private static readonly float[] ReplaySpeedPresets={.25f,.5f,1f};

        internal static string FrameCounterText(RoundTrace trace,int displayed,int pending) =>
            pending>=0&&!trace.Complete?$"→{pending} / {trace.Frames.Count-1}+":
            $"кадр {Mathf.Max(0,displayed)} / {trace.Frames.Count-1}"+(trace.Complete?"":"+");

        internal static int FinishMarkerTick(RoundTrace trace)=>
            trace.DecisionTick>=0?trace.DecisionTick:trace.Complete?trace.Frames.Count-1:-1;

        internal static bool TryMarkerFraction(int tick, float recordedExtent, out float fraction)
        {
            float seconds = tick / (float)ArenaSimulation.TickRate;
            fraction = 0f;
            if (tick < 0 || seconds > recordedExtent + .00001f) return false;
            fraction = recordedExtent <= 0f ? 0f : Mathf.Clamp01(seconds / recordedExtent);
            return true;
        }

        private void DrawSelectedReplayMarker(RoundTrace trace, Rect track, float extent)
        {
            if (selected < 0 || selected >= cards[lane].Count) return;
            var selectedCard = cards[lane][selected];
            var (start,end) = SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate);
            if (start < 0) return;
            Color tint = laneSides[lane] == 0 ? new Color(.42f,.83f,.96f) : new Color(1f,.68f,.27f);
            float startTime = start / (float)ArenaSimulation.TickRate;
            float endTime = end / (float)ArenaSimulation.TickRate;
            float marker = 0f;
            bool available = (trace.DecisionTick<0||start<trace.DecisionTick) &&
                TryMarkerFraction(start,RecordedReplayEnd(trace),out _) && TryMarkerFraction(start,extent,out marker);
            float width = Mathf.Min(track.width*.52f,300f);
            string label = $"{(selectedCard.Kind==CardKind.Function?selectedCard.Function.Name:CardLabel(selectedCard.Kind))} · " +
                (end > start ? $"{startTime:0.###}–{endTime:0.###} с" : $"{startTime:0.###} с");
            if (!available) label += trace.Complete ? " · не достигнуто" : " · ожидает расчёта";
            var nameRect = new Rect(track.x, track.y-5, width, 15);
            Label(nameRect,label,10,available ? tint : Muted,TextAnchor.MiddleLeft,true);
            RequestHudTooltip(nameRect,$"Кадр {start}" + (end>start ? $"–{end}" : "") + $" · {label}");
            if(selectedCard.Kind==CardKind.Pause){DrawPauseInterval(trace,track,extent,start,end,tint);return;}
            if (!available) return; // never place scheduled future actions on unrecorded time
            float x=track.x+track.width*marker;
            var mark=new Rect(x-1,track.center.y-7,2,11);
            Fill(mark,tint);
            if (end>start)
            {
                float stop = Mathf.Min(endTime,Mathf.Min(extent,RecordedReplayEnd(trace)));
                float endX=track.x+track.width*Mathf.Clamp01(stop/Mathf.Max(1f/ArenaSimulation.TickRate,extent));
                Fill(new Rect(x,track.center.y-7,Mathf.Max(1,endX-x),2),tint);
                if (TryMarkerFraction(end,RecordedReplayEnd(trace),out _) && TryMarkerFraction(end,extent,out _))
                    Fill(new Rect(endX-1,track.center.y-7,2,9),tint);
            }
            RequestHudTooltip(new Rect(x-5,mark.y,10,mark.height),$"{CardLabel(selectedCard.Kind)}: кадр {start}");
        }

        internal static float FineScrubFactor(Rect track,float pointerY)
        {
            float heightFraction=Mathf.Clamp01((track.y-pointerY)/Mathf.Max(1f,track.y));
            return Mathf.Pow(.05f,heightFraction);
        }
        internal static float FineScrubTime(float seconds,float deltaX,float extent,float trackWidth,float factor)=>
            Mathf.Clamp(seconds+deltaX*extent/Mathf.Max(1,trackWidth)*factor,0,Mathf.Max(0,extent));
        private void CancelReplayScrub()
        {
            if(replayScrubControl!=0&&GUIUtility.hotControl==replayScrubControl)GUIUtility.hotControl=0;
            replayScrubbing=false;replayScrubControl=0;
        }

        internal static float SecondsAtTrack(Rect track, float x, float extent) =>
            Mathf.Clamp01((x - track.x) / track.width) * Mathf.Max(0f, extent);

        internal bool VerifyReplayEndHotkeys()
        {
            var original=shadow;
            var trace=new RoundTrace();trace.Add(ArenaSimulation.OpeningSnapshot());
            shadow=trace;cast=null;StartReplay(4);
            SeekReplayEnd();
            bool valid=seekToFinish&&!replayPlaying&&pendingPreviewTick<0&&ViewportExtent(trace)==4&&replaySeconds==0;
            for(int i=0;i<60;i++)trace.Add(ArenaSimulation.OpeningSnapshot());
            ApplyPendingPreviewSeek();
            valid &= seekToFinish&&replaySeconds==.5f&&ViewportExtent(trace)==4;
            trace.Finish(0);ApplyPendingPreviewSeek();
            valid &= !seekToFinish&&!replayPlaying&&replaySeconds==.5f&&ViewportExtent(trace)==.5f;
            SeekReplay(0);valid &= !replayPlaying&&replaySeconds==0&&renderedFrame==0;
            shadow=original;StartReplay();return valid;
        }

        internal bool VerifyStableReplayViewport()
        {
            var original=shadow;
            var trace=new RoundTrace();
            trace.Add(ArenaSimulation.OpeningSnapshot());shadow=trace;cast=null;
            StartReplay(5);
            PreservePreviewTick(120);
            bool valid=ViewportExtent(trace)==5&&CursorTime(trace)==1&&pendingPreviewTick==120&&replaySeconds==0;
            for(int i=1;i<=120;i++)trace.Add(ArenaSimulation.OpeningSnapshot());
            ApplyPendingPreviewSeek();
            valid &= pendingPreviewTick<0&&replaySeconds==1&&ViewportExtent(trace)==5;
            replayScrubbing=true;replayScrubExtent=ViewportExtent(trace);
            RequestReplayTime(3);
            valid &= pendingPreviewTick==360&&CursorTime(trace)==3&&replaySeconds==1&&ViewportExtent(trace)==5;
            for(int i=121;i<=180;i++)trace.Add(ArenaSimulation.OpeningSnapshot());
            trace.LockDecision(180,2);
            trace.Finish(2);
            ApplyPendingPreviewSeek();
            valid &= pendingPreviewTick<0&&replaySeconds==1.5f&&ViewportExtent(trace)==5&&FinishMarkerTick(trace)==180;
            replayScrubbing=false;
            valid &= ViewportExtent(trace)==1.5f;
            shadow=original;StartReplay();
            return valid;
        }

        private bool VerifyReplaySeek()
        {
            RoundTrace existing = shadow;
            SeekReplay(17.5f);
            int expected = Mathf.Min(17 * ArenaSimulation.TickRate + ArenaSimulation.TickRate / 2,
                shadow.Frames.Count - 1);
            bool seeking = !replayPlaying && renderedFrame == expected && ReferenceEquals(renderedTrace, existing);
            SeekReplay(0);
            bool reset = renderedFrame == 0;
            bool duration = SecondsAtTrack(new Rect(0,0,100,10), 50, 30f) == 15 &&
                SecondsAtTrack(new Rect(0,0,100,10), 160, 30f) == 30;
            Cast();
            bool committed = ReferenceEquals(cast, existing) && ReferenceEquals(shadow, existing);
            cast = null;
            reveal = false;
            verdict = RoundVerdict.Pending;
            StartReplay();
            return seeking && reset && duration && committed;
        }
    }
}
