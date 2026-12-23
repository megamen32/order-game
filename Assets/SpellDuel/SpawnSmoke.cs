using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        internal const float SpawnSmokeSeconds=.60f;
        private const int MaxSpawnClouds=32;
        internal readonly struct SpawnVisual
        {
            public readonly int Tick,Root,Side;
            public readonly bool Split,CreatesAtTick;
            public SpawnVisual(int tick,int root,int side,bool split=false,bool creates=false){Tick=tick;Root=root;Side=side;Split=split;CreatesAtTick=creates;}
        }
        internal static void CollectSpawnVisuals(RoundTrace trace,List<SpawnVisual> result)
        {
            result.Clear();
            if(trace?.Schedule==null)return;
            foreach(var batch in trace.Schedule)
                foreach(var row in batch.Value)
                {
                    bool create=false,split=false;
                    foreach(var card in row.Whites){create|=Card.IsCreation(card.Kind);split|=card.Kind==CardKind.Split;}
                    int root=new SpellContext(row.Side,row.Slot).ObjectId;
                    if(create)result.Add(new SpawnVisual(batch.Key,root,row.Side));
                    if(split)result.Add(new SpawnVisual(batch.Key,root,row.Side,true,create));
                }
        }
        internal static bool TrySpawnSmoke(RoundTrace trace,SpawnVisual visual,int frame,float fraction,out float age,out float3 center)
        {
            age=(frame+fraction-visual.Tick)/ArenaSimulation.TickRate;center=default;
            if(trace==null||age<0||age>=(visual.Split?.25f:SpawnSmokeSeconds)||visual.Tick>=trace.Frames.Count||
                (trace.DecisionTick>=0&&visual.Tick>=trace.DecisionTick))return false;
            // Check actual presence at the create boundary, including children
            // after a simultaneous split. A split itself never creates a cloud.
            if(!ArenaEffects.Group(trace.Frames[visual.Tick],visual.Root,out center,out _,out _))return false;
            if(!visual.Split)return true;
            int before=visual.CreatesAtTick?1:0,after=0;
            // Existing pre-action checkpoints are exact. A tick-zero split
            // following the creator uses the one-body initial state.
            if(trace.Checkpoints.TryGetValue(visual.Tick,out var checkpoint))
                foreach(var body in checkpoint.Bodies)if(body.Id>=0&&SpellModel.RootId(body.Id)==visual.Root)before++;
            foreach(var body in trace.Frames[visual.Tick])if(body.Id>=0&&SpellModel.RootId(body.Id)==visual.Root)after++;
            return before>0&&after>before;
        }
        private readonly List<SpawnVisual> spawnVisuals=new();
        private readonly List<MeshRenderer> spawnClouds=new();
        private Material spawnCloudMaterial;
        private Mesh spawnCloudMesh;
        private MaterialPropertyBlock spawnCloudProperties;
        private RoundTrace spawnVisualTrace;
        private int spawnVisualFrame=-1;
        private float spawnVisualFraction=-1;
        private void RenderSpawnSmoke(RoundTrace trace,int frame,float fraction)
        {
            if(ReferenceEquals(spawnVisualTrace,trace)&&spawnVisualFrame==frame&&spawnVisualFraction==fraction)return;
            if(!ReferenceEquals(spawnVisualTrace,trace))CollectSpawnVisuals(trace,spawnVisuals);
            spawnVisualTrace=trace;spawnVisualFrame=frame;spawnVisualFraction=fraction;
            int count=0;
            foreach(var visual in spawnVisuals)
            {
                if(visual.Tick>frame||count>=MaxSpawnClouds)break;
                if(!TrySpawnSmoke(trace,visual,frame,fraction,out float age,out var center))continue;
                var cloud=SpawnCloud(count);if(cloud==null)break;count++;
                cloud.transform.position=Point(center);
                var tint=visual.Side<0?new Color(.59f,.78f,.88f):new Color(.91f,.75f,.53f);
                spawnCloudProperties.SetColor("_Tint",tint);
                spawnCloudProperties.SetFloat("_Age",age/(visual.Split?.25f:SpawnSmokeSeconds));
                spawnCloudProperties.SetFloat("_Split",visual.Split?1:0);
                spawnCloudProperties.SetFloat("_Seed",visual.Root*.6180339f);
                cloud.SetPropertyBlock(spawnCloudProperties);
                if(!cloud.gameObject.activeSelf)cloud.gameObject.SetActive(true);
            }
            for(int i=count;i<spawnClouds.Count;i++)if(spawnClouds[i].gameObject.activeSelf)spawnClouds[i].gameObject.SetActive(false);
        }
        private MeshRenderer SpawnCloud(int index)
        {
            if(spawnCloudMaterial==null)
            {
                var shader=Resources.Load<Shader>("OrderSpawnSmoke");if(shader==null)return null;
                spawnCloudMaterial=new Material(shader);materials.Add(spawnCloudMaterial);
                spawnCloudProperties=new MaterialPropertyBlock();
                const int motes=10;
                var vertices=new Vector3[motes*4];var uv=new Vector2[motes*4];var seeds=new Vector2[motes*4];var tris=new int[motes*6];
                for(int i=0;i<motes;i++)
                {
                    float theta=i*2.399963f;
                    var pos=new Vector3(Mathf.Cos(theta)*.19f,-.24f+.045f*i,Mathf.Sin(theta)*.19f);
                    for(int j=0;j<4;j++)
                    {int v=i*4+j;vertices[v]=pos;uv[v]=new Vector2(j%2,j/2);seeds[v]=new Vector2(i/(float)motes,theta);}
                    int k=i*6,o=i*4;tris[k]=o;tris[k+1]=o+2;tris[k+2]=o+1;tris[k+3]=o+1;tris[k+4]=o+2;tris[k+5]=o+3;
                }
                spawnCloudMesh=Keep(new Mesh{name="Shared spawn magic cloud",vertices=vertices,uv=uv,uv2=seeds,triangles=tris});
                spawnCloudMesh.bounds=new Bounds(Vector3.up*.2f,new Vector3(3,3,3));
            }
            while(spawnClouds.Count<=index)
            {
                var obj=new GameObject("Recorded creation smoke");obj.transform.SetParent(transform,false);
                obj.AddComponent<MeshFilter>().sharedMesh=spawnCloudMesh;
                var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterial=spawnCloudMaterial;
                renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;obj.SetActive(false);
                spawnClouds.Add(renderer);
            }
            return spawnClouds[index];
        }
        internal bool VerifySpawnSmoke()
        {
            var rows=new[]{new Lane(-1,0,new[]{new Card(CardKind.Pause,strength:.1f),new Card(CardKind.CreateCube),new Card(CardKind.Split,Modifier.AxisX)})};
            var trace=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),rows);
            var list=new List<SpawnVisual>();CollectSpawnVisuals(trace,list);
            if(list.Count!=2||!list[1].Split||!TrySpawnSmoke(trace,list[1],12,0,out _,out _)||TrySpawnSmoke(trace,list[1],42,0,out _,out _)||list[0].Tick!=12||TrySpawnSmoke(trace,list[0],11,.9f,out _,out _)||
                !TrySpawnSmoke(trace,list[0],12,0,out float age,out var center)||age!=0||!math.all(math.isfinite(center)))return false;
            RenderSpawnSmoke(trace,12,0);
            if(spawnClouds.Count!=2||!spawnClouds[1].gameObject.activeSelf||!spawnClouds[0].gameObject.activeSelf||spawnClouds[0].GetComponent<Collider>()!=null)return false;
            var model=spawnClouds[0];RenderSpawnSmoke(trace,84,0);
            if(model.gameObject.activeSelf)return false;
            RenderSpawnSmoke(trace,12,0);
            if(!model.gameObject.activeSelf||spawnClouds.Count!=2||spawnClouds[0]!=model)return false;
            RenderSpawnSmoke(trace,11,0);
            var noOp=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),new[]{new Lane(-1,0,new[]{new Card(CardKind.Split)})});
            CollectSpawnVisuals(noOp,list);
            return !model.gameObject.activeSelf&&!spawnClouds[1].gameObject.activeSelf&&list.Count==1&&!TrySpawnSmoke(noOp,list[0],0,0,out _,out _);
        }
    }
}
