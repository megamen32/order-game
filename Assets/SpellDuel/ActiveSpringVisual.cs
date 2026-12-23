using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private const int MaxVisibleLinks=64;
        private static readonly Color LinkMagic=new(.84f,.58f,1f);
        private readonly List<LineRenderer> activeSpringLines=new();
        private readonly Dictionary<int,(Vector3 Sum,float Mass)> springGroups=new();
        private readonly Dictionary<int,BodyEffects> activeSprings=new();
        private RoundTrace lastSpringTrace;
        private int lastSpringFrame=-1;
        private float lastSpringFraction=-1;

        private void RenderActiveSprings(RoundTrace trace,int frame,float fraction)
        {
            if(trace==null||frame<0||frame>=trace.Frames.Count)
            {
                HideActiveSprings();return;
            }
            if(ReferenceEquals(lastSpringTrace,trace)&&lastSpringFrame==frame&&lastSpringFraction==fraction)return;
            lastSpringTrace=trace;lastSpringFrame=frame;lastSpringFraction=fraction;
            springGroups.Clear();activeSprings.Clear();
            var bodies=trace.Frames[frame];
            foreach(var actor in bodies)
                if(actor.Id>=0&&actor.Effects.LinkUntil>frame+fraction)
                {
                    int root=SpellModel.RootId(actor.Id);
                    if(!activeSprings.ContainsKey(root))activeSprings.Add(root,actor.Effects);
                }
            if(activeSprings.Count==0){HideActiveSprings();return;}
            // A single pass builds mass-weighted displayed centres, including
            // real split fragments and the exact same playback interpolation.
            foreach(var actor in bodies)
            {
                if(actor.Id<0)continue;
                int root=SpellModel.RootId(actor.Id);
                TryInterpolatedPose(trace,frame,actor,fraction,out var pos,out var rotation);
                Vector3 center=pos+rotation*Point(ArenaSimulation.LocalCenterOfMass(actor));
                springGroups.TryGetValue(root,out var group);
                springGroups[root]=(group.Sum+center*actor.Mass,group.Mass+actor.Mass);
            }
            int shown=0;
            // Stable lane IDs; no repeated draw for every individual fragment.
            for(int source=0;source<128&&shown<MaxVisibleLinks;source++)
            {
                if(!activeSprings.TryGetValue(source,out var effect)||
                    !springGroups.TryGetValue(source,out var a)||!springGroups.TryGetValue(effect.LinkRoot,out var b)||
                    a.Mass<=0||b.Mass<=0)continue;
                Vector3 start=a.Sum/a.Mass,end=b.Sum/b.Mass;
                float distance=Vector3.Distance(start,end);
                if(distance<.001f)continue;
                float rest=effect.LinkDistance>=0?effect.LinkDistance:distance;
                float tension=Mathf.Clamp01(Mathf.Abs(distance-rest)/Mathf.Max(.2f,rest));
                Color tint=LinkMagic;
                tint.a=.28f+.5f*tension;
                var line=TrajectoryLine(activeSpringLines,shown++,"Active magic spring",.027f);
                if(line==null)break;
                line.loop=false;line.positionCount=2;
                line.startColor=line.endColor=tint;
                line.widthMultiplier=.022f+.018f*tension;
                line.SetPosition(0,start);line.SetPosition(1,end);
                line.gameObject.SetActive(true);
            }
            for(int i=shown;i<activeSpringLines.Count;i++)
                if(activeSpringLines[i].gameObject.activeSelf)activeSpringLines[i].gameObject.SetActive(false);
        }

        private void HideActiveSprings()
        {
            foreach(var line in activeSpringLines)if(line.gameObject.activeSelf)line.gameObject.SetActive(false);
        }

        internal bool VerifyActiveSpringVisual()
        {
            int id=new SpellContext(-1,0).ObjectId,target=new SpellContext(-1,1).ObjectId;
            var effect=new BodyEffects{LinkUntil=2,LinkRoot=target,LinkDistance=1};
            var actor=new BodyState(id,new float3(-3,2,0),float3.zero,quaternion.identity,effects:effect);
            var other=new BodyState(target,new float3(-1,2,0),float3.zero,quaternion.identity);
            var trace=new RoundTrace(new[]{
                new[]{actor,other},
                new[]{actor.With(position:new float3(-2.9f,2,0)),other.With(position:new float3(-1.1f,2,0))},
                new[]{actor.With(effects:default(BodyEffects)),other}},0);
            selected=-1;
            RenderActiveSprings(trace,0,.5f);
            bool valid=activeSpringLines.Count==1&&activeSpringLines[0].gameObject.activeSelf&&
                Vector3.Distance(activeSpringLines[0].GetPosition(0),new Vector3(-2.95f,2,0))<.001f&&
                Vector3.Distance(activeSpringLines[0].GetPosition(1),new Vector3(-1.05f,2,0))<.001f;
            RenderActiveSprings(trace,2,0);
            valid &= !activeSpringLines[0].gameObject.activeSelf;
            var missing=new RoundTrace(new[]{new[]{actor}},0);
            RenderActiveSprings(missing,0,0);
            return valid&&!activeSpringLines[0].gameObject.activeSelf;
        }
    }
}
