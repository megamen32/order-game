using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private int loopInTick=-1,loopOutTick=-1,loopDragBound,loopDragControl;
        private int loopDragOriginalIn,loopDragOriginalOut,loopDragOriginalTick;
        private float loopDragStartX,loopDragExtent;
        private bool loopDragResume;
        private bool HasLoopRegion=>loopInTick>=0&&loopOutTick>loopInTick;

        internal static (int In,int Out) SetLoopBoundary(int currentIn,int currentOut,int tick,int last,bool setIn)
        {
            last=Mathf.Max(0,last);tick=Mathf.Clamp(tick,0,last);
            if(last==0)return setIn?(0,-1):(-1,0);
            if(setIn)
            {
                if(currentOut>=0&&last>0)
                {currentOut=Mathf.Clamp(currentOut,1,last);tick=Mathf.Min(tick,currentOut-1);}
                return (tick,currentOut);
            }
            if(currentIn>=0&&last>0)
            {currentIn=Mathf.Clamp(currentIn,0,last-1);tick=Mathf.Max(tick,currentIn+1);}
            return (currentIn,tick);
        }
        internal static (int In,int Out) ClampLoopRegion(int first,int last,int recordedLast)
        {
            if(recordedLast<=0)return (-1,-1);
            if(first<0)return (-1,last<0?-1:Mathf.Clamp(last,0,recordedLast));
            if(last<0)return (Mathf.Clamp(first,0,recordedLast),-1);
            first=Mathf.Clamp(first,0,recordedLast-1);
            return (first,Mathf.Clamp(last,first+1,recordedLast));
        }
        internal static float AdvanceLoopClock(float seconds,float dt,float start,float end,float speed)
        {
            if(seconds<start||seconds>=end)return start;
            return Mathf.Min(end,seconds+dt*Mathf.Clamp(speed,MinReplaySpeed,MaxReplaySpeed));
        }
        private void NormalizeLoopRegion(RoundTrace trace)
        {
            if(trace?.Complete==true&&!gizmoDragging)(loopInTick,loopOutTick)=ClampLoopRegion(loopInTick,loopOutTick,trace.Frames.Count-1);
        }
        private void ClearLoopRegion(bool save=true)
        {
            CancelLoopDrag(true);loopInTick=loopOutTick=-1;
            if(save)SaveLastSession(committedEdit:true);
        }
        private void MarkLoopBoundary(bool first)
        {
            var trace=CurrentReplay;if(trace==null||trace.Frames.Count<=0)return;
            int tick=ReplayStepIndex(DisplayedReplayTime(replaySeconds,trace),0,trace.Frames.Count);
            (loopInTick,loopOutTick)=SetLoopBoundary(loopInTick,loopOutTick,tick,
                trace.Complete?trace.Frames.Count-1:Mathf.Max(trace.Frames.Count-1,Mathf.Max(loopInTick,loopOutTick)),first);
            SaveLastSession(committedEdit:true);
        }
        // Called only when Play is enabled. Explicit paused inspection still
        // works anywhere in the recording, including R/T and pending seeks.
        private bool EnsureLoopPlaybackStart(RoundTrace trace)
        {
            if(!replayLoop||!HasLoopRegion)return true;
            float start=loopInTick/(float)ArenaSimulation.TickRate,end=loopOutTick/(float)ArenaSimulation.TickRate;
            if(replaySeconds>=start&&replaySeconds<end)return true;
            if(loopInTick>=trace.Frames.Count&&!trace.Complete)
            {PreservePreviewTick(loopInTick,true);return false;}
            replaySeconds=DisplayedReplayTime(start,trace);CancelManualTransition();return true;
        }
        private static Rect LoopFlagRect(Rect track,float extent,int tick)
        {
            float x=track.x+track.width*Mathf.Clamp01(tick/(float)ArenaSimulation.TickRate/Mathf.Max(1f/ArenaSimulation.TickRate,extent));
            return new Rect(x-6,track.y-10,12,12);
        }
        private bool OverLoopFlags(Vector2 point,float left,float wide,float height)
        {
            var trace=CurrentReplay;if(trace==null)return false;
            var track=new Rect(left+185,height-197,wide-320,28);float extent=ViewportExtent(trace);
            return loopInTick>=0&&LoopFlagRect(track,extent,loopInTick).Contains(point)||
                loopOutTick>=0&&LoopFlagRect(track,extent,loopOutTick).Contains(point);
        }
        private void CancelLoopDrag(bool restore)
        {
            if(loopDragBound==0)return;
            if(restore){loopInTick=loopDragOriginalIn;loopOutTick=loopDragOriginalOut;}
            if(loopDragControl!=0&&GUIUtility.hotControl==loopDragControl)GUIUtility.hotControl=0;
            loopDragBound=loopDragControl=0;
            if(loopDragResume){replayPlaying=true;replayBuffering=true;}
            loopDragResume=false;
        }
        private void HandleLoopRegion(RoundTrace trace,Rect track,float extent)
        {
            NormalizeLoopRegion(trace);var e=Event.current;
            int control=GUIUtility.GetControlID(FocusType.Passive,track);
            if(loopDragBound==0)
            {
                if(DraggingCard||gizmoDragging||pauseTimelineDragging||replayScrubbing||e.type!=EventType.MouseDown||e.button!=0)return;
                bool first=loopInTick>=0&&LoopFlagRect(track,extent,loopInTick).Contains(e.mousePosition);
                bool last=loopOutTick>=0&&LoopFlagRect(track,extent,loopOutTick).Contains(e.mousePosition);
                if(!first&&!last)return;
                loopDragBound=first?1:2;loopDragOriginalIn=loopInTick;loopDragOriginalOut=loopOutTick;
                loopDragOriginalTick=first?loopInTick:loopOutTick;
                loopDragStartX=e.mousePosition.x;loopDragExtent=extent;loopDragControl=control;
                loopDragResume=replayPlaying;replayPlaying=false;replayBuffering=false;CancelManualTransition();
                GUIUtility.hotControl=control;bodyClickPending=false;mouseOrbit=false;e.Use();return;
            }
            if(e.type==EventType.KeyDown&&e.keyCode==KeyCode.Escape){CancelLoopDrag(true);e.Use();return;}
            if(GUIUtility.hotControl!=loopDragControl)return;
            if(e.type==EventType.MouseDrag||e.rawType==EventType.MouseUp&&e.button==0)
            {
                int delta=Mathf.RoundToInt((e.mousePosition.x-loopDragStartX)/Mathf.Max(1,track.width)*
                    Mathf.Max(1f/ArenaSimulation.TickRate,loopDragExtent)*ArenaSimulation.TickRate);
                int last=trace.Complete?trace.Frames.Count-1:
                    Mathf.Max(trace.Frames.Count-1,Mathf.Max(loopDragOriginalIn,loopDragOriginalOut));
                (loopInTick,loopOutTick)=SetLoopBoundary(loopDragOriginalIn,loopDragOriginalOut,loopDragOriginalTick+delta,last,loopDragBound==1);
                if(e.rawType==EventType.MouseUp){CancelLoopDrag(false);SaveLastSession(committedEdit:true);}
                e.Use();
            }
        }
        private void DrawLoopRegion(RoundTrace trace,Rect track,float extent)
        {
            if(loopInTick<0&&loopOutTick<0)return;
            if(loopDragBound!=0)extent=loopDragExtent;
            Color marker=new(.32f,.92f,.69f);
            if(HasLoopRegion)
            {
                float a=LoopFlagRect(track,extent,loopInTick).center.x,b=LoopFlagRect(track,extent,loopOutTick).center.x;
                Fill(new Rect(a,track.center.y-4,Mathf.Max(1,b-a),8),new Color(.21f,.65f,.48f,replayLoop?.48f:.20f));
            }
            void Flag(int tick,string name)
            {
                if(tick<0)return;
                var h=LoopFlagRect(track,extent,tick);bool recorded=tick<trace.Frames.Count;
                Color color=recorded?marker:Muted;
                Panel(h,new Color(.1f,.19f,.13f,.98f),color);
                Label(h,name,8,color,TextAnchor.MiddleCenter,true);
                RequestHudTooltip(new Rect(h.x-3,h.y-2,h.width+6,h.height+4),
                    $"{(name=="I"?"Начало":"Конец")} цикла · {tick/(float)ArenaSimulation.TickRate:0.###} с · кадр {tick} · Shift+I/O очистить");
            }
            Flag(loopInTick,"I");Flag(loopOutTick,"O");
        }
    }
}
