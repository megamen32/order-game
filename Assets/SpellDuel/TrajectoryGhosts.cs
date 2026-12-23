using UnityEngine;
using UnityEngine.Rendering;
using Unity.Mathematics;
using System.Collections.Generic;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private sealed class Ghost
        {
            public readonly GameObject Model;
            public readonly MeshFilter Filter;
            public readonly MeshRenderer Renderer;
            public Ghost(Transform parent)
            {
                Model=new GameObject("Recorded time ghost");
                Model.transform.SetParent(parent,false);
                Filter=Model.AddComponent<MeshFilter>();Renderer=Model.AddComponent<MeshRenderer>();
                Renderer.shadowCastingMode=ShadowCastingMode.Off;
                Renderer.receiveShadows=false;
                Model.SetActive(false);
            }
        }
        private readonly List<Ghost> trajectoryGhosts=new();
        private readonly Dictionary<int,BodyState> currentGhostReference=new();
        private Material[] ghostMaterials;
        private RoundTrace ghostTrace;
        private int ghostTick=-1,ghostVisible,ghostReferenceFrame=-1;
        private float ghostReferenceFraction=-1;
        private const int GhostLimit=SpellModel.MaxSpellBodies+2*GlassShards.Count+2;

        private void HideTrajectoryGhosts()
        {
            if(ghostVisible>0)
                for(int i=0;i<ghostVisible;i++)if(trajectoryGhosts[i].Model.activeSelf)trajectoryGhosts[i].Model.SetActive(false);
            ghostVisible=0;ghostTick=-1;
        }
        private bool PrepareGhostMaterials()
        {
            if(ghostMaterials!=null)return true;
            var shader=Resources.Load<Shader>("OrderTimeGhost");
            if(shader==null)return false;
            ghostMaterials=new Material[2];
            for(int side=0;side<2;side++)
            {
                var mat=new Material(shader){name="Recorded time ghost "+side};
                mat.SetColor("_Tint",side==0?new Color(.45f,.83f,1f,.23f):new Color(1f,.70f,.36f,.23f));
                ghostMaterials[side]=mat;materials.Add(mat);
            }
            return true;
        }
        private void RenderTrajectoryGhosts(RoundTrace trace,int tick)
        {
            if(trace==null||tick<0||tick>=trace.Frames.Count||!PrepareGhostMaterials())
            {HideTrajectoryGhosts();return;}
            int current=Mathf.Clamp(renderedFrame,0,trace.Frames.Count-1);
            float fraction=ReferenceEquals(renderedTrace,trace)?renderedFraction:0;
            if(ReferenceEquals(ghostTrace,trace)&&ghostTick==tick&&ghostReferenceFrame==current&&ghostReferenceFraction==fraction)return;
            if(!ReferenceEquals(ghostTrace,trace)||ghostReferenceFrame!=current)
            {
                currentGhostReference.Clear();
                var reference=trace.Frames[current];
                for(int i=0;i<reference.Count;i++){var b=reference[i];currentGhostReference[b.Id]=b;}
            }
            ghostTrace=trace;ghostTick=tick;ghostReferenceFrame=current;ghostReferenceFraction=fraction;
            int count=0;
            var sample=trace.Frames[tick];
            for(int i=0;i<sample.Count;i++)
            {
                var body=sample[i];
                if(count>=GhostLimit)break;
                Vector3 position=Point(body.Position);Quaternion rotation=QuaternionOf(body.Rotation);
                if(currentGhostReference.TryGetValue(body.Id,out var other)&&body.Shape==other.Shape&&
                    body.CutAxes==other.CutAxes&&body.PositiveCuts==other.PositiveCuts&&
                    body.Scale==other.Scale&&body.Aspect.Equals(other.Aspect))
                {
                    TryInterpolatedPose(trace,current,other,fraction,out var p,out var q);
                    if((p-position).sqrMagnitude<.000025f&&Quaternion.Angle(q,rotation)<.5f)continue;
                }
                Mesh mesh;Vector3 size;int side;
                if(ArenaSimulation.IsVial(body.Id))
                {
                    side=body.Id==SpellModel.VialId(-1)?0:1;
                    mesh=vials[side].transform.Find("Shaped glass").GetComponent<MeshFilter>().sharedMesh;
                    size=Point(ArenaSimulation.VialSize);
                }
                else if(GlassShards.IsShard(body.Id))
                {
                    side=GlassShards.Vial(body.Id);
                    if(!glassModels.TryGetValue(body.Id,out var shard))continue;
                    mesh=shard.GetComponent<MeshFilter>().sharedMesh;
                    size=shard.transform.localScale;
                }
                else
                {
                    if(body.Id<0)continue;
                    side=SpellModel.IsLeftObject(body.Id)?0:1;
                    // A bevel is merely decoration; preserve exact physical dimensions
                    // with the shared same-topology mesh rather than re-generating on hover.
                    mesh=body.Shape==BodyShape.Box?BeveledBlock():
                        SectionMesh(body.Shape==BodyShape.Sphere?0:body.CutAxes,body.Shape==BodyShape.Sphere?0:body.PositiveCuts);
                    size=Point(body.Aspect*(ArenaSimulation.CubeSize*body.Scale));
                }
                if(mesh==null)continue;
                if(trajectoryGhosts.Count<=count)trajectoryGhosts.Add(new Ghost(transform));
                var ghost=trajectoryGhosts[count++];
                if(ghost.Filter.sharedMesh!=mesh)ghost.Filter.sharedMesh=mesh;
                if(ghost.Renderer.sharedMaterial!=ghostMaterials[side])ghost.Renderer.sharedMaterial=ghostMaterials[side];
                ghost.Model.transform.SetPositionAndRotation(position,rotation);ghost.Model.transform.localScale=size;
                if(!ghost.Model.activeSelf)ghost.Model.SetActive(true);
            }
            for(int i=count;i<ghostVisible;i++)trajectoryGhosts[i].Model.SetActive(false);
            ghostVisible=count;
        }
        internal bool VerifyTrajectoryGhosts()
        {
            var trace=new RoundTrace();
            var still=new BodyState(2,new float3(-2,2,1),default,quaternion.identity);
            var move=new BodyState(0,new float3(-3,2,0),default,quaternion.identity);
            var second=new BodyState(1,new float3(2,2,0),default,quaternion.identity,shape:BodyShape.Sphere);
            trace.Add(new[]{move,second,still});
            trace.Add(new[]{move.With(position:new float3(-2,2,0)),second.With(position:new float3(1,2,0)),still});
            trace.Finish(0);
            renderedFrame=0;
            RenderTrajectoryGhosts(trace,1);
            bool valid=ghostVisible==2&&trajectoryGhosts.Count==2&&
                trajectoryGhosts[0].Model.transform.position==new Vector3(-2,2,0)&&
                trajectoryGhosts[1].Model.transform.position==new Vector3(1,2,0);
            foreach(var g in trajectoryGhosts)
                valid&=g.Model.GetComponent<Collider>()==null&&g.Renderer.shadowCastingMode==ShadowCastingMode.Off;
            var first=trajectoryGhosts[0].Model;
            HideTrajectoryGhosts();valid&=!first.activeSelf&&ghostVisible==0;
            RenderTrajectoryGhosts(trace,1);valid&=trajectoryGhosts.Count==2&&trajectoryGhosts[0].Model==first;
            RenderTrajectoryGhosts(trace,0);valid&=ghostVisible==0;
            HideTrajectoryGhosts();
            return valid;
        }
    }
}
