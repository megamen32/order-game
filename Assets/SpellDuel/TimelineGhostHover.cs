using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        internal static int TimelineGhostTick(Rect track,Vector2 point,float extent,int frames)
        {
            if(!track.Contains(point)||frames<=0||extent<=0||track.width<=0)return -1;
            float seconds=extent*Mathf.Clamp01((point.x-track.x)/track.width);
            // Raw (not rounded) position must be within generated footage.
            if(seconds>(frames-1)/(float)ArenaSimulation.TickRate+.000001f)return -1;
            return Mathf.Clamp(Mathf.RoundToInt(seconds*ArenaSimulation.TickRate),0,frames-1);
        }
        private bool TryTimelineGhostHover()
        {
            var trace=CurrentReplay;
            if(!Application.isFocused||trace==null||MenuIsOpen||DraggingCard||gizmoDragging||gizmoPointerOwned||
                replayScrubbing||pauseTimelineDragging||loopDragBound!=0||mouseOrbit||cardLayoutGesture!=0||inspectorDragging||
                scalarDragging||parameterTextFocused||Input.GetMouseButton(0)||HudScale<=0)return false;
            float width=Screen.width/HudScale,height=Screen.height/HudScale;
            float wide=Mathf.Min(1150,width-52),left=(width-wide)*.5f;
            Vector2 pointer=Input.mousePosition;
            Vector2 gui=new(pointer.x/HudScale,(Screen.height-pointer.y)/HudScale);
            Rect track=new(left+185,height-197,wide-320,28);
            float extent=ViewportExtent(trace);
            if(OverLoopFlags(gui,left,wide,height)||
                IsSelectedPause&&PauseEndHandle(track,extent,SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate).End).Contains(gui))return false;
            int tick=TimelineGhostTick(track,gui,extent,trace.Frames.Count);
            if(tick<0)return false;
            hoveredTimelineTick=tick;HidePathHoverRing();
            RenderTrajectoryGhosts(trace,tick);
            return true;
        }
        internal bool VerifyTimelineGhostHover()
        {
            var rect=new Rect(100,100,240,24);
            if(TimelineGhostTick(rect,new Vector2(160,110),2,121)!=60||
                TimelineGhostTick(rect,new Vector2(280,110),2,121)!=-1||
                TimelineGhostTick(rect,new Vector2(100,80),2,121)!=-1)return false;
            // Render through the same pool, keep the replay time unchanged.
            float prior=replaySeconds;
            bool pool=VerifyTrajectoryGhosts();
            return pool&&prior==replaySeconds;
        }
    }
}
