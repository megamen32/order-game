using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace SpellDuel
{
    // Eight deterministic convex shell pieces per virtual bottle. Indexed IDs
    // occupy a reserved negative range, never editable or eligible for spell rows.
    internal static class GlassShards
    {
        internal const int GlassCount=8,Count=9;
        private const int First=-100;
        internal static bool IsShard(int id)=>id<=First&&id>First-2*Count;
        internal static int Index(int id)=>(First-id)%Count;
        internal static int Vial(int id)=>(First-id)/Count;
        internal static bool IsCork(int id)=>IsShard(id)&&Index(id)==GlassCount;
        internal static int Id(int vial,int part)=>First-vial*Count-part;
        // Exactly partition the visible 40-sided lathe into four angular
        // sectors and two profile bands. Both share the original surface.
        // Close only the thin glass edges, never render a solid central wedge.
        private static readonly (float3[] Vertices,int[] Faces,float3 Origin,int OuterCount)[] shapes=
            new (float3[],int[],float3,int)[GlassCount];
        internal static (float3[] Vertices,int[] Faces,float3 Origin,int OuterCount) Geometry(int id)
        {
            int part=Index(id);
            if(shapes[part].Vertices!=null)return shapes[part];
            int sector=part%4,layer=part/4;
            const int angles=10, columns=angles+1;
            var profile=RoundGeometry.VialProfile;
            int first=layer==0?0:4,last=layer==0?4:profile.Length-1;
            int rings=last-first+1,outer=rings*columns;
            var vertices=new float3[outer*2];
            for(int r=0;r<rings;r++)
                for(int col=0;col<columns;col++)
                {
                    int i=r*columns+col;
                    float angle=math.PI*2*(sector*angles+col)/40;
                    float radius=profile[first+r].y*ArenaSimulation.VialSize.x;
                    float y=profile[first+r].x*ArenaSimulation.VialSize.y;
                    float inside=math.max(0,radius-.007f);
                    vertices[i]=new float3(math.cos(angle)*radius,y,math.sin(angle)*radius);
                    vertices[i+outer]=new float3(math.cos(angle)*inside,y,math.sin(angle)*inside);
                }
            float3 origin=float3.zero;
            foreach(var pt in vertices)origin+=pt/vertices.Length;
            for(int i=0;i<vertices.Length;i++)vertices[i]-=origin;
            var faces=new List<int>();
            void Quad(int a,int b,int c,int d){faces.Add(a);faces.Add(b);faces.Add(c);faces.Add(a);faces.Add(c);faces.Add(d);}
            for(int r=0;r<rings-1;r++)
                for(int col=0;col<angles;col++)
                {
                    int a=r*columns+col,b=a+1,c=a+columns,d=c+1;
                    Quad(a,c,d,b);Quad(a+outer,b+outer,d+outer,c+outer);
                }
            // Boundary strips: bottom, top, and the two angular fracture edges.
            for(int col=0;col<angles;col++)
            {
                int a=col,b=col+1;Quad(a,b,b+outer,a+outer);
                a=(rings-1)*columns+col;b=a+1;Quad(a,a+outer,b+outer,b);
            }
            for(int r=0;r<rings-1;r++)
            {
                int a=r*columns,b=a+columns;Quad(a,a+outer,b+outer,b);
                a=r*columns+angles;b=a+columns;Quad(a,b,b+outer,a+outer);
            }
            return shapes[part]=(vertices,faces.ToArray(),origin,outer);
        }
        internal static int SampleId(int part)=>Id(0,part);

        private static readonly float3[] dimensions=new float3[Count];
        internal static float3 Dimensions(int id)
        {
            int part=Index(id);
            if(IsCork(id))return new float3(.216f,.105f,.216f);
            if(math.all(dimensions[part]>0))return dimensions[part];
            var pts=Geometry(id).Vertices;float3 lo=pts[0],hi=pts[0];
            foreach(var pt in pts){lo=math.min(lo,pt);hi=math.max(hi,pt);}
            return dimensions[part]=hi-lo;
        }
        internal static BlobAssetReference<Unity.Physics.Collider> Collider(int id)
        {
            if(IsCork(id))
            {
                var cork=Unity.Physics.Material.Default;cork.Friction=.45f;cork.Restitution=.03f;
                cork.CollisionResponse=CollisionResponsePolicy.CollideRaiseCollisionEvents;
                return CylinderCollider.Create(new CylinderGeometry{Center=float3.zero,Orientation=quaternion.RotateX(math.PI*.5f),
                    Height=.105f,Radius=.108f,BevelRadius=.002f,SideCount=16},CollisionFilter.Default,cork);
            }
            var shape=Geometry(id);
            using var points=new NativeArray<float3>(shape.Vertices,Allocator.Temp);
            var parameters=ConvexHullGenerationParameters.Default;
            parameters.BevelRadius=.001f;parameters.SimplificationTolerance=.001f;
            var material=Unity.Physics.Material.Default;
            material.Friction=.35f;material.Restitution=.12f;
            material.CollisionResponse=CollisionResponsePolicy.CollideRaiseCollisionEvents;
            return ConvexCollider.Create(points,parameters,CollisionFilter.Default,material);
        }
        private static readonly float3[] centers=new float3[Count];
        private static readonly bool[] known=new bool[Count];
        internal static float3 CenterOfMass(int id)
        {
            if(IsCork(id))return float3.zero;
            int index=Index(id);
            if(!known[index])
            {
                using var collider=Collider(id);
                centers[index]=collider.Value.MassProperties.MassDistribution.Transform.pos;
                known[index]=true;
            }
            return centers[index];
        }
        internal static BodyState[] ReplaceBroken(IReadOnlyList<BodyState> frame,int mask)
        {
            var result=new List<BodyState>(frame.Count+2*Count);
            foreach(var original in frame)
            {
                int vial=original.Id==SpellModel.VialId(-1)?0:original.Id==SpellModel.VialId(1)?1:-1;
                if(vial<0||(mask&(1<<vial))==0){result.Add(original);continue;}
                var omega=math.rotate(original.Rotation,original.AngularVelocity);
                int start=result.Count;
                float3 average=float3.zero;
                for(int i=0;i<Count;i++)
                {
                    int id=Id(vial,i);
                    bool cork=IsCork(id);
                    var origin=cork?new float3(0,.335f,0):Geometry(id).Origin;
                    var offset=math.rotate(original.Rotation,origin);
                    var worldCOM=math.rotate(original.Rotation,origin+CenterOfMass(id));
                    // Exact inherited rigid-point velocity, no arbitrary
                    // fracture displacement or explosion impulse.
                    var velocity=original.Velocity+math.cross(omega,worldCOM);
                    float partMass=original.Mass*(cork?.085f:.915f/GlassCount);
                    average+=velocity*(partMass/original.Mass);
                    result.Add(new BodyState(id,original.Position+offset,velocity,original.Rotation,
                        original.AngularVelocity,mass:partMass,shape:cork?BodyShape.CorkFragment:BodyShape.GlassShard));
                }
                // Preserve the bottle's total linear momentum at the fracture.
                for(int i=start;i<result.Count;i++)result[i]=result[i].With(velocity:result[i].Velocity+original.Velocity-average);
            }
            result.Sort((a,b)=>a.Id.CompareTo(b.Id));
            return result.ToArray();
        }
    }
}
