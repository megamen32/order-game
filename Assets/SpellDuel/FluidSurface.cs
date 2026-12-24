using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    // Bounded marching-tetrahedra extraction of a summed inverse-distance
    // field. All geometry is derived from the exact recorded particle centres.
    internal static class FluidSurface
    {
        private readonly struct Drop
        {
            internal readonly Vector3 Center;
            internal readonly float Radius;
            internal Drop(BodyState b)
            {Center=new Vector3(b.Position.x,b.Position.y,b.Position.z);Radius=WaterPhysics.Radius(b)*1.12f;}
        }
        private static readonly int[,] Tets={
            {0,5,1,6},{0,1,2,6},{0,2,3,6},{0,3,7,6},{0,7,4,6},{0,4,5,6}};
        private static readonly int[,] Corners={
            {0,0,0},{1,0,0},{1,1,0},{0,1,0},{0,0,1},{1,0,1},{1,1,1},{0,1,1}};

        private static float Field(Vector3 point,List<Drop> drops)
        {
            float field=-1f;
            foreach(var d in drops)
            {
                float rr=d.Radius*d.Radius;
                float squared=SafeDenominator((point-d.Center).sqrMagnitude,rr*.001f);
                float q=rr/squared;
                field+=q*q;
            }
            return field;
        }
        private static float SafeDenominator(float a,float b)=>Mathf.Max(a,b);
        private static Vector3 Outward(Vector3 point,List<Drop> drops)
        {
            Vector3 result=Vector3.zero;
            foreach(var d in drops)
            {
                var delta=point-d.Center;
                float rr=d.Radius*d.Radius, ss=SafeDenominator(delta.sqrMagnitude,rr*.001f);
                result+=delta*(rr*rr/(ss*ss*ss));
            }
            return result.sqrMagnitude>1e-12f?result.normalized:Vector3.up;
        }

        internal static void Build(IReadOnlyList<BodyState> frame,Mesh mesh)
        {
            var groups=new SortedDictionary<int,List<Drop>>();
            foreach(var body in frame)
            {
                if(!WaterPhysics.IsLiquid(body.Shape))continue;
                int id=SpellModel.RootId(body.Id);
                if(!groups.TryGetValue(id,out var list))groups[id]=list=new List<Drop>();
                list.Add(new Drop(body));
            }
            var vertices=new List<Vector3>();var normals=new List<Vector3>();var triangles=new List<int>();
            foreach(var group in groups.Values)
            {
                // Outlying particles form their own compact extraction regions;
                // do not stretch a grid across the whole arena.
                var used=new bool[group.Count];
                for(int seed=0;seed<group.Count;seed++)
                {
                    if(used[seed])continue;
                    var component=new List<Drop>();var todo=new Queue<int>();
                    used[seed]=true;todo.Enqueue(seed);
                    while(todo.Count>0)
                    {
                        int i=todo.Dequeue();component.Add(group[i]);
                        for(int j=0;j<group.Count;j++)
                        {
                            if(used[j])continue;
                            float threshold=(group[i].Radius+group[j].Radius)*1.6f;
                            if((group[i].Center-group[j].Center).sqrMagnitude>threshold*threshold)continue;
                            used[j]=true;todo.Enqueue(j);
                        }
                    }
                    Append(component,vertices,normals,triangles);
                }
            }
            mesh.Clear();
            mesh.indexFormat=vertices.Count>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();
        }

        private static void Append(List<Drop> drops,List<Vector3> vertices,List<Vector3> normals,List<int> triangles)
        {
            var lo=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            var hi=-lo;float radius=0f;
            foreach(var d in drops)
            {
                float padding=d.Radius*1.65f;
                lo=Vector3.Min(lo,d.Center-Vector3.one*padding);
                hi=Vector3.Max(hi,d.Center+Vector3.one*padding);
                radius=Mathf.Max(radius,d.Radius);
            }
            Vector3 size=hi-lo;
            int nx=Mathf.Clamp(Mathf.CeilToInt(size.x/(radius*.35f)),7,22);
            int ny=Mathf.Clamp(Mathf.CeilToInt(size.y/(radius*.35f)),7,22);
            int nz=Mathf.Clamp(Mathf.CeilToInt(size.z/(radius*.35f)),7,22);
            Vector3 step=new Vector3(size.x/nx,size.y/ny,size.z/nz);
            int Index(int x,int y,int z)=>(z*(ny+1)+y)*(nx+1)+x;
            Vector3 Pos(int x,int y,int z)=>lo+Vector3.Scale(step,new Vector3(x,y,z));
            var values=new float[(nx+1)*(ny+1)*(nz+1)];
            for(int z=0;z<=nz;z++)for(int y=0;y<=ny;y++)for(int x=0;x<=nx;x++)
                values[Index(x,y,z)]=Field(Pos(x,y,z),drops);
            var points=new Vector3[8];var f=new float[8];var inside=new int[4];var outside=new int[4];
            Vector3 Edge(int a,int b)=>Vector3.Lerp(points[a],points[b],f[a]/(f[a]-f[b]));
            void Tri(Vector3 a,Vector3 b,Vector3 c)
            {
                var na=Outward(a,drops);var nb=Outward(b,drops);var nc=Outward(c,drops);
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),na+nb+nc)<0f)
                {var p=b;b=c;c=p;var n=nb;nb=nc;nc=n;}
                int i=vertices.Count;
                vertices.Add(a);vertices.Add(b);vertices.Add(c);
                normals.Add(na);normals.Add(nb);normals.Add(nc);
                triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);
            }
            for(int z=0;z<nz;z++)for(int y=0;y<ny;y++)for(int x=0;x<nx;x++)
            {
                int positive=0;
                for(int q=0;q<8;q++)
                {
                    int xx=x+Corners[q,0],yy=y+Corners[q,1],zz=z+Corners[q,2];
                    points[q]=Pos(xx,yy,zz);f[q]=values[Index(xx,yy,zz)];
                    if(f[q]>=0f)positive++;
                }
                if(positive==0||positive==8)continue;
                for(int t=0;t<6;t++)
                {
                    int ni=0,no=0;
                    for(int j=0;j<4;j++){int q=Tets[t,j];if(f[q]>=0f)inside[ni++]=q;else outside[no++]=q;}
                    if(ni==1)Tri(Edge(inside[0],outside[0]),Edge(inside[0],outside[1]),Edge(inside[0],outside[2]));
                    else if(ni==3)Tri(Edge(outside[0],inside[0]),Edge(outside[0],inside[1]),Edge(outside[0],inside[2]));
                    else if(ni==2)
                    {
                        var a=Edge(inside[0],outside[0]);var b=Edge(inside[0],outside[1]);
                        var c=Edge(inside[1],outside[0]);var d=Edge(inside[1],outside[1]);
                        Tri(a,b,c);Tri(b,d,c);
                    }
                }
            }
        }
    }

    internal sealed partial class DuelPrototype
    {
        private Mesh fluidMesh;
        private GameObject fluidModel;
        private IReadOnlyList<BodyState> fluidFrame;
        private void RenderFluid(IReadOnlyList<BodyState> frame)
        {
            if(ReferenceEquals(fluidFrame,frame))return;
            fluidFrame=frame;
            bool exists=false;
            foreach(var body in frame)exists|=WaterPhysics.IsLiquid(body.Shape);
            if(!exists){if(fluidModel!=null)fluidModel.SetActive(false);return;}
            if(fluidModel==null)
            {
                fluidModel=new GameObject("Recorded water metaballs");
                fluidModel.transform.SetParent(transform,true);
                fluidModel.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
                fluidMesh=new Mesh{name="Order water surface"};
                fluidMesh.MarkDynamic();
                fluidModel.AddComponent<MeshFilter>().sharedMesh=fluidMesh;
                var surface=new Material(Resources.Load<Shader>("OrderFluidSurface"));
                surface.SetColor("_BaseColor",new Color(.14f,.58f,.78f,.90f));
                materials.Add(surface);
                fluidModel.AddComponent<MeshRenderer>().sharedMaterial=surface;
            }
            FluidSurface.Build(frame,fluidMesh);
            fluidModel.SetActive(fluidMesh.vertexCount>0);
        }
    }
}
