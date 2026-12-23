using UnityEngine;
using Unity.Mathematics;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private readonly GameObject[] vaporModels=new GameObject[2];
        private readonly Material[] vaporMaterials=new Material[2];
        private RoundTrace vaporTrace;
        private readonly Color[] vaporTints=new Color[2];
        private readonly Vector3[] vaporCenters=new Vector3[2];
        private readonly int[] vaporBreakTicks={-2,-2};
        private Mesh vaporMesh;
        internal const float VaporSeconds=.90f;

        internal static bool TryVaporAge(RoundTrace trace,int vial,int frame,float fraction,out float age)
        {
            int tick=trace?.BreakTick(vial)??-1;
            age=(frame+fraction-tick)/ArenaSimulation.TickRate;
            return tick>=0&&frame>=tick&&age<VaporSeconds;
        }
        internal static Color ManaColor(int vial,float speed)
        {
            float d=ManaDanger(speed);
            Color tint=vial==0?Blue:Gold;
            Color first=Color.Lerp(tint,new Color(1,.82f,.08f),Mathf.SmoothStep(0,1,Mathf.Clamp01(d*2)));
            return Color.Lerp(first,new Color(.88f,.085f,.035f),Mathf.SmoothStep(0,1,Mathf.Clamp01(d*2-1)));
        }
        private void RenderManaVapor(RoundTrace trace,int frame,float fraction)
        {
            if(!ReferenceEquals(trace,vaporTrace))
            {vaporTrace=trace;vaporBreakTicks[0]=vaporBreakTicks[1]=-2;}
            for(int vial=0;vial<2;vial++)
            {
                if(!TryVaporAge(trace,vial,frame,fraction,out float age))
                {if(vaporModels[vial]!=null&&vaporModels[vial].activeSelf)vaporModels[vial].SetActive(false);continue;}
                int tick=trace.BreakTick(vial);
                if(vaporBreakTicks[vial]!=tick)
                {
                    int id=GlassShards.Id(vial,0);
                    if(!FindRecordedBody(trace.Frames[tick],id,out var shard))continue;
                    var origin=GlassShards.Geometry(id).Origin;
                    vaporCenters[vial]=Point(shard.Position+math.rotate(shard.Rotation,new float3(0,ManaVolumeVisual.FillY-.09f,0)-origin));
                    float speed=0;
                    if(tick>0&&FindRecordedBody(trace.Frames[tick-1],SpellModel.VialId(vial==0?-1:1),out var intact))
                        speed=math.length(intact.Velocity);
                    vaporTints[vial]=ManaColor(vial,speed);
                    vaporBreakTicks[vial]=tick;
                }
                if(vaporModels[vial]==null)BuildVapor(vial);
                if(vaporModels[vial]==null)continue;
                var model=vaporModels[vial];
                if(!model.activeSelf)model.SetActive(true);
                model.transform.position=vaporCenters[vial];
                vaporMaterials[vial].SetFloat("_Age",age/VaporSeconds);
                vaporMaterials[vial].SetColor("_Tint",vaporTints[vial]);
            }
        }
        private void BuildVapor(int vial)
        {
            var shader=Resources.Load<Shader>("OrderManaVapor");
            if(shader==null)return;
            if(vaporMesh==null)
            {
                const int motes=12;
                var verts=new Vector3[motes*4];var uv=new Vector2[motes*4];var uv2=new Vector2[motes*4];var triangles=new int[motes*6];
                for(int i=0;i<motes;i++)
                {
                    float theta=i*2.39996323f;
                    float radius=.15f*Mathf.Sqrt((i+.5f)/motes);
                    var start=new Vector3(Mathf.Cos(theta)*radius,-.10f+.018f*i,Mathf.Sin(theta)*radius);
                    for(int j=0;j<4;j++){int idx=i*4+j;verts[idx]=start;uv[idx]=new Vector2((j&1)==0?0:1,j<2?0:1);uv2[idx]=new Vector2(i/(float)motes,theta);}
                    int k=i*6,v=i*4;
                    triangles[k]=v;triangles[k+1]=v+2;triangles[k+2]=v+1;
                    triangles[k+3]=v+1;triangles[k+4]=v+2;triangles[k+5]=v+3;
                }
                vaporMesh=Keep(new Mesh{name="Mana vapor cloud",vertices=verts,uv=uv,uv2=uv2,triangles=triangles});
                vaporMesh.bounds=new Bounds(new Vector3(0,.3f,0),new Vector3(2,2,2));
            }
            var obj=new GameObject("Released mana vapor "+vial);
            obj.transform.SetParent(transform,false);
            obj.AddComponent<MeshFilter>().sharedMesh=vaporMesh;
            var mat=new Material(shader){name="Mana vapor "+vial};
            mat.SetColor("_Tint",ManaColor(vial,0));
            materials.Add(mat);
            var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterial=mat;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
            vaporModels[vial]=obj;vaporMaterials[vial]=mat;
        }
    }
}
