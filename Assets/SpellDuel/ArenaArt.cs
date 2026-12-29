using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SpellDuel
{
    // Visual stage only. All rendered decoration has no collision bodies.
    internal sealed partial class DuelPrototype
    {
        private readonly List<Mesh> artMeshes = new();
        private Mesh blockMesh;
        private readonly List<(Transform Root, Vector3 Position, float Phase)> floatingCandles = new();
        private readonly List<(Transform Flame,Transform Core,Material FlameMat,Material Smoke,Material Halo,int Side)> candleFlames=new();
        private readonly List<Light> candleLights = new();
        private Light arenaFillLight;
        private bool candleShadows;
        private Mesh BeveledBlock() => blockMesh ??= Keep(ChamferedBox(new float3(1)));
        private static readonly Color Stone = new(.49f, .43f, .34f);
        private static readonly Color Alloy = new(.53f, .34f, .16f);
        private static readonly Color DarkAlloy = new(.21f, .13f, .085f);
        private static readonly Color Oak = new(.45f, .25f, .13f);
        private static readonly Color Brass = new(.64f, .47f, .24f);

        private void BuildArenaArt()
        {
            Visual("Old flagstone floor", ArenaSimulation.LowerFloorCenter, ArenaSimulation.LowerFloorSize,
                new Color(.22f, .177f, .127f), shader: "OrderBackdrop");
            var deck = Visual("Heavy oak duelling table", ArenaSimulation.FloorCenter, ArenaSimulation.FloorSize, Oak);
            deck.GetComponent<MeshFilter>().sharedMesh = Keep(ChamferedPlatform());
            MaterialOf(deck).SetFloat("_Deck", 1);

            float tableLength = ArenaSimulation.FloorSize.x, halfLength = tableLength * .5f;
            Ornament("Carved table skirt", new float3(0, -.54f, .6f),
                new float3(tableLength - .27f, .18f, 5.76f), DarkAlloy, .05f);
            for (int face = -1; face <= 1; face += 2)
            {
                Ornament("Burnished long edge", new float3(0, -.22f, .6f + face * 3.005f),
                    new float3(tableLength - 1.2f, .056f, .028f), DarkAlloy, .06f);
                Ornament("Burnished end edge", new float3(face * (halfLength + .002f), -.22f, .6f),
                    new float3(.035f, .05f, 4.94f), DarkAlloy, .06f);
                for (int i = -3; i <= 3; i += 2)
                    Ornament("Hammered brass stud", new float3(i * (tableLength / 8f), -.22f, .6f + face * 3.025f),
                        new float3(.072f, .072f, .039f), Brass, .33f, shape: PrimitiveType.Sphere);
                for (int side = -1; side <= 1; side += 2)
                {
                    float top = -.53f, bottom = ArenaSimulation.GroundY;
                    float x = side * (halfLength - .85f), z = .6f + face * 2.34f;
                    Ornament("Squared oak leg", new float3(x, (top + bottom) * .5f, z),
                        new float3(.43f, top - bottom, .43f), Oak * .80f, .05f);
                    Ornament("Oak foot plinth", new float3(x, bottom + .07f, z),
                        new float3(.55f, .14f, .55f), DarkAlloy, .05f);
                }
            }

            // Shallow, dark-brass inlay is drawn onto the wood, not light emitted from it.
            var center = new float3(0, .009f, .15f);
            var inlay = new Color(.52f, .366f, .19f);
            Ring("Inlaid compass outer", center, .91f, .026f, inlay, 0, full: false);
            Ring("Inlaid compass inner", center, .71f, .017f, inlay, 0);
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                var point = center + new float3(Mathf.Sin(a) * .80f, .002f, Mathf.Cos(a) * .80f);
                Ornament("Compass notch", point, new float3(.028f, .012f, i % 2 == 0 ? .22f : .115f),
                    Brass, .26f).transform.rotation = Quaternion.Euler(0, i * 45, 0);
            }
            Ornament("Compass center", center + new float3(0, .002f, 0), new float3(.13f, .012f, .13f),
                inlay, .26f).transform.rotation = Quaternion.Euler(0, 45, 0);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 4f;
                Ring("Brass station inlay", new float3(x, .012f, 0), .69f, .023f, inlay, 0);
                Ring("Station ring of the owner", new float3(x, .013f, 0), .80f, .034f, Color.Lerp(side < 0 ? Blue : Gold, inlay, .25f), .16f);
                BuildManaStation(side, side < 0 ? Blue : Gold);
                BuildCandles(side);
            }
            BuildHall();
        }

        private void BuildCandles(int side)
        {
            // Decor only: these roots have no physics colliders and stay behind the spell lane.
            {
                const float h=.38f, waxHeight=.65f;
                var at=new float3(SpellModel.Vial(side).x,3.05f,SpellModel.Vial(side).z);
                var root = new GameObject("Floating candle");
                root.transform.SetParent(transform);
                root.transform.position = Point(at);
                var candle = Ornament("Beeswax candle", at + new float3(0, h-waxHeight*.5f, 0),
                    new float3(.058f, waxHeight, .058f), new Color(.91f, .68f, .35f), .02f,.12f,
                    shape: PrimitiveType.Cylinder);
                // A slender hand-dipped candle: slightly taper the top, unchanged light position.
                var cylinder=candle.GetComponent<MeshFilter>();
                var waxMesh=Keep(Instantiate(cylinder.sharedMesh));
                var waxVertices=waxMesh.vertices;
                float bottom=float.MaxValue,top=float.MinValue;
                foreach(var v in waxVertices){bottom=Mathf.Min(bottom,v.y);top=Mathf.Max(top,v.y);}
                for(int i=0;i<waxVertices.Length;i++)
                {
                    var v=waxVertices[i];float t=Mathf.InverseLerp(bottom,top,v.y);
                    v.x*=Mathf.Lerp(1,.66f,t);v.z*=Mathf.Lerp(1,.66f,t);waxVertices[i]=v;
                }
                waxMesh.vertices=waxVertices;waxMesh.RecalculateNormals();waxMesh.RecalculateBounds();cylinder.sharedMesh=waxMesh;
                var wick = Ornament("Charred wick", at + new float3(0, h + .006f, 0),
                    new float3(.009f, .036f, .009f), DarkAlloy, .01f, shape: PrimitiveType.Cylinder);
                var flame = Ornament("Candle flame", at + new float3(0, h + .076f, 0),
                    new float3(.078f, .168f, .078f), new Color(1f, .59f, .18f), 0, .95f,
                    PrimitiveType.Sphere);
                var core = Ornament("Flame core", at + new float3(0, h + .049f, 0),
                    new float3(.037f, .080f, .037f), new Color(1f, .95f, .69f), 0, 1f,
                    PrimitiveType.Sphere);
                // The opaque white-hot inner mesh must be visible through the
                // transparent colored outer flame. The original opaque sphere
                // hid it entirely, especially in the dark arena.
                var flameFilter=flame.GetComponent<MeshFilter>();
                var flameMesh=Keep(Instantiate(flameFilter.sharedMesh));var flameVertices=flameMesh.vertices;
                for(int i=0;i<flameVertices.Length;i++)
                {
                    var v=flameVertices[i];float taper=Mathf.Lerp(1,.28f,Mathf.SmoothStep(0,1,Mathf.Clamp01(v.y*2)));
                    v.x*=taper;v.z*=taper;flameVertices[i]=v;
                }
                flameMesh.vertices=flameVertices;flameMesh.RecalculateNormals();flameMesh.RecalculateBounds();flameFilter.sharedMesh=flameMesh;
                var outerShader=Resources.Load<Shader>("OrderCandleFlame");
                if(outerShader!=null)
                {
                    var mat=new Material(outerShader);mat.SetColor("_Tint",new Color(1f,.42f,.06f,.57f));materials.Add(mat);
                    flame.GetComponent<MeshRenderer>().sharedMaterial=mat;
                }
                foreach (var piece in new[] { candle, wick, flame, core }) piece.transform.SetParent(root.transform);
                {
                    var lightObject = new GameObject("Vial candle warm light");
                    lightObject.transform.SetParent(root.transform, false);
                    lightObject.transform.localPosition = new Vector3(0, h + .076f, 0);
                    var light = lightObject.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.color = new Color(1f, .70f, .40f);
                    light.intensity = 5.5f;
                    light.range = 6.5f;
                    light.shadows=LightShadows.None;
                    light.shadowStrength=.78f;light.shadowBias=.035f;light.shadowNormalBias=.2f;
                    light.shadowNearPlane=.08f;
                    var data=light.GetUniversalAdditionalLightData();
                    if(Application.isPlaying)data.additionalLightsShadowResolutionTier=UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;
#if UNITY_EDITOR
                    else
                    {
                        var serialized=new UnityEditor.SerializedObject(data);
                        serialized.FindProperty("m_AdditionalLightsShadowResolutionTier").intValue=UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                    }
#endif
                    candleLights.Add(light);
                }
                var smoke=BuildCandleSmoke(root.transform,new Vector3(0,h+.163f,0));
                var halo=BuildCandleHalo(root.transform,new Vector3(0,h+.075f,0));
                candleFlames.Add((flame.transform,core.transform,MaterialOf(flame),smoke,halo,side));
                floatingCandles.Add((root.transform, root.transform.position, 0f));
            }
        }

        private Material BuildCandleHalo(Transform root,Vector3 local)
        {
            var shader=Resources.Load<Shader>("OrderManaVapor");if(shader==null)return null;
            var obj=new GameObject("Soft flame halo");obj.transform.SetParent(root,false);obj.transform.localPosition=local;
            var mesh=Keep(new Mesh{name="Flame glow",vertices=new Vector3[4],
                uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one},uv2=new Vector2[4],triangles=new[]{0,2,1,1,2,3}});
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*.5f);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var mat=new Material(shader);materials.Add(mat);mat.SetFloat("_Halo",1);mat.SetColor("_Tint",new Color(1f,.56f,.14f,1));
            var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterial=mat;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
            return mat;
        }
        private Material BuildCandleSmoke(Transform root,Vector3 local)
        {
            var shader=Resources.Load<Shader>("OrderManaVapor");
            if(shader==null)return null;
            var obj=new GameObject("Fine candle smoke");obj.transform.SetParent(root,false);obj.transform.localPosition=local;
            var vertices=new Vector3[16];var uv=new Vector2[16];var seeds=new Vector2[16];var indices=new int[24];
            for(int i=0;i<4;i++)
            {
                for(int j=0;j<4;j++){int k=4*i+j;uv[k]=new Vector2((j&1)==0?0:1,j<2?0:1);seeds[k]=new Vector2(i*.25f,i*2.39996323f);}
                int t=6*i,v=4*i;indices[t]=v;indices[t+1]=v+2;indices[t+2]=v+1;indices[t+3]=v+1;indices[t+4]=v+2;indices[t+5]=v+3;
            }
            var mesh=Keep(new Mesh{name="Wispy wax smoke",vertices=vertices,uv=uv,uv2=seeds,triangles=indices});
            mesh.bounds=new Bounds(new Vector3(0,.15f,0),new Vector3(.5f,.6f,.5f));
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var mat=new Material(shader){name="Fine wax smoke"};materials.Add(mat);mat.SetFloat("_Smoke",1);mat.SetColor("_Tint",new Color(.79f,.74f,.65f,1));
            var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterial=mat;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
            return mat;
        }
        private void AnimateCandles(float time)
        {
            for(int i=0;i<candleFlames.Count;i++)
            {
                var f=candleFlames[i];
                float flicker=.5f+.5f*Mathf.Sin(time*13.7f+f.Side*.8f)*Mathf.Sin(time*7.1f+.7f);
                f.Flame.localScale=new Vector3(.070f+.014f*flicker,.152f+.028f*flicker,.072f);
                f.Core.localScale=new Vector3(.035f,.075f+.012f*flicker,.035f);
                f.Flame.localRotation=Quaternion.Euler(0,0,f.Side*4*Mathf.Sin(time*11));
                if(f.Smoke!=null)f.Smoke.SetFloat("_Age",time*.6f);
                float glow=.048f*Mathf.Sin(time*3.7f+f.Side)+.027f*Mathf.Sin(time*7.31f+.53f*f.Side)+.014f*Mathf.Sin(time*11.17f);
                f.FlameMat.SetFloat("_Glow",.95f+glow);
                if(f.Halo!=null)f.Halo.SetFloat("_Age",flicker);
                candleLights[i].intensity=5.5f*(1f+glow);
            }
            foreach (var candle in floatingCandles)
            {
                float phase = time * .83f + candle.Phase;
                candle.Root.position = candle.Position + Vector3.up * (.065f * Mathf.Sin(phase));
                candle.Root.rotation = Quaternion.Euler(1.6f * Mathf.Sin(phase * .73f + 1),
                    0, Mathf.Sign(candle.Position.x) * 1.3f * Mathf.Cos(phase * .68f));
            }
        }

        internal bool VerifyGroundSupports()
        {
            var floor = transform.Find("Old flagstone floor");
            if (floor == null || floor.localScale != Point(ArenaSimulation.LowerFloorSize) ||
                floor.position != Point(ArenaSimulation.LowerFloorCenter)) return false;
            int legs = 0;
            foreach (Transform child in transform)
                if (child.name == "Squared oak leg")
                {
                    if (Mathf.Abs(child.position.y - child.localScale.y * .5f - ArenaSimulation.GroundY) > .001f)
                        return false;
                    legs++;
                }
            return legs == 4;
        }

        // Used by the existing editor render check to verify visual-only hover.
        internal bool VerifyFloatingCandles()
        {
            if (floatingCandles.Count != 2 || candleLights.Count != 2) return false;
            AnimateCandles(.7f);
            bool valid = true, moved = false;
            foreach (var candle in floatingCandles)
            {
                valid &= candle.Root.position.y > 2f &&
                    candle.Root.GetComponentsInChildren<UnityEngine.Collider>().Length == 0;
                moved |= Vector3.Distance(candle.Root.position, candle.Position) > .015f;
            }
            AnimateCandles(0f);
            foreach (var light in candleLights)
            {
                var anchor = light.transform.parent.position;
                valid &= light.type == LightType.Point && light.shadows == LightShadows.None &&
                    Mathf.Abs(Mathf.Abs(anchor.x) - 4f) < .001f && Mathf.Abs(anchor.z) < .001f &&
                    anchor.y > 2.9f && light.range <= 7f;
            }
            return valid && moved;
        }

        internal void SetCandleLights(bool enabled)
        {
            candleLighting=enabled;
            foreach(var light in candleLights)light.enabled=enabled;
            Shader.SetGlobalFloat("_OrderAmbient",enabled?.22f:.31f);
            if(arenaFillLight!=null)arenaFillLight.intensity=enabled?.22f:.65f;
        }
        internal static bool CandleShadowsSupported=>
            GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset asset&&asset.supportsAdditionalLightShadows;
        internal void SetCandleShadows(bool enabled)
        {
            candleShadows=enabled&&CandleShadowsSupported;
            foreach(var light in candleLights)light.shadows=candleShadows?LightShadows.Hard:LightShadows.None;
        }
        internal bool VerifyCandleConfiguration(bool expectedShadows)=>
            floatingCandles.Count==2&&candleLights.Count==2&&arenaFillLight!=null&&arenaFillLight.shadows==LightShadows.None&&
            candleLights.TrueForAll(light=>light.shadows==(expectedShadows?LightShadows.Hard:LightShadows.None)&&
                light.GetUniversalAdditionalLightData().additionalLightsShadowResolutionTier==UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow);

        private static UnityEngine.Material MaterialOf(GameObject model) =>
            model.GetComponent<MeshRenderer>().sharedMaterial;

        private readonly List<GameObject>[] pedestalMeshes={new(),new()};
        internal bool VerifyPedestalGeometry()
        {
            for(int side=0;side<2;side++)
            {
                if(pedestalMeshes[side].Count!=PedestalGeometry.Parts.Length)return false;
                for(int i=0;i<PedestalGeometry.Parts.Length;i++)
                {
                    var part=PedestalGeometry.Parts[i];
                    var bounds=pedestalMeshes[side][i].GetComponent<MeshRenderer>().bounds;
                    if(Vector3.Distance(bounds.size,Point(part.Size))>.001f||
                        Vector3.Distance(bounds.center,Point(ArenaSimulation.Pedestal(side==0?-1:1)+part.Offset))>.001f)return false;
                }
            }
            return true;
        }

        private void BuildManaStation(int side, Color tint)
        {
            int index = side < 0 ? 0 : 1;
            var pedestal = ArenaSimulation.Pedestal(side);
            var pos = SpellModel.Vial(side);
            foreach(var part in PedestalGeometry.Parts)
            {
                var stone=Ornament(part.Name,pedestal+part.Offset,part.Size,Stone*part.Tint,.11f);
                MaterialOf(stone).SetFloat("_Stone",1);
                pedestalMeshes[index].Add(stone);
            }

            var vial = new GameObject(side < 0 ? "Glacial mana vial" : "Amber mana vial");
            vial.transform.SetParent(transform);
            vial.transform.position = Point(pos);
            vials[index] = vial;
            var shell = Visual("Shaped glass", pos, ArenaSimulation.VialSize,
                new Color(.83f, .74f, .59f, .17f), shader: "OrderGlass");
            shell.GetComponent<MeshFilter>().sharedMesh = Keep(VialShell());
            shell.transform.SetParent(vial.transform);
            var stopper = Ornament("Cork stopper", pos + new float3(0, .335f, 0), new float3(.216f, .105f, .216f),
                new Color(.47f, .289f, .14f), .06f, shape: PrimitiveType.Cylinder);
            stopper.transform.SetParent(vial.transform);
            var band = Ornament("Vial base ring", pos + new float3(0, -.299f, 0), new float3(.35f, .052f, .35f),
                Alloy, .82f, shape: PrimitiveType.Cylinder);
            band.transform.SetParent(vial.transform);
            var stopperLight = Ring("Brass cap trim", pos + new float3(0, .39f, 0), .102f, .012f, Brass, 0);
            stopperLight.transform.SetParent(vial.transform);
            var liquid = Visual("Mana volume", pos, new float3(1),
                new Color(tint.r, tint.g, tint.b, .91f), PrimitiveType.Cube, "OrderMana");
            liquid.transform.SetParent(vial.transform);
            manaVolumes[index] = new ManaVolumeVisual();
            liquid.GetComponent<MeshFilter>().sharedMesh = Keep(manaVolumes[index].Mesh);
            mana[index] = liquid.GetComponent<MeshRenderer>().sharedMaterial;
            // Prepared hidden shell pieces and cork share the exact intact geometry.
            for(int piece=0;piece<GlassShards.Count;piece++)
            {
                int id=GlassShards.Id(index,piece);
                glassModels[id]=BuildGlassShard(id);
            }
        }

        private GameObject BuildGlassShard(int id)
        {
            if(GlassShards.IsCork(id))
            {
                var cork=Ornament("Physical cork "+id,float3.zero,new float3(.216f,.105f,.216f),
                    new Color(.47f,.289f,.14f),.06f,shape:PrimitiveType.Cylinder);
                cork.SetActive(false);return cork;
            }
            var obj=Visual("Physical glass shard "+id,float3.zero,new float3(1),
                new Color(.83f,.74f,.59f,.17f),shader:"OrderGlass");
            var shape=GlassShards.Geometry(id);
            var vertices=new List<Vector3>(shape.Vertices.Length);
            foreach(var pt in shape.Vertices)vertices.Add(Point(pt));
            var indices=new List<int>(shape.Faces);
            obj.GetComponent<MeshFilter>().sharedMesh=Keep(MeshFrom("Thin lathed glass shell section",vertices,indices));
            obj.SetActive(false);
            return obj;
        }

        private GameObject Ornament(string label, float3 at, float3 bounds, Color color, float metal,
            float glow = 0, PrimitiveType shape = PrimitiveType.Cube)
        {
            var obj = Visual(label, at, bounds, color, shape);
            var material = obj.GetComponent<MeshRenderer>().sharedMaterial;
            material.SetFloat("_Metal", metal);
            material.SetFloat("_Glow", glow);
            return obj;
        }

        private GameObject Ring(string label, float3 at, float radius, float width, Color color, float glow, bool full = true)
        {
            var obj = Ornament(label, at, new float3(1), color, .4f, glow);
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            const int count = 72;
            for (int i = 0; i < count; i++)
            {
                if (!full && i % 18 is >= 13 and <= 16) continue;
                Vector3 a = new(Mathf.Cos(i * Mathf.PI * 2 / count), 0, Mathf.Sin(i * Mathf.PI * 2 / count));
                Vector3 b = new(Mathf.Cos((i + 1) * Mathf.PI * 2 / count), 0, Mathf.Sin((i + 1) * Mathf.PI * 2 / count));
                Face(vertices, indices, a * radius, a * (radius - width), b * (radius - width), b * radius, Vector3.up);
            }
            obj.GetComponent<MeshFilter>().sharedMesh = Keep(MeshFrom(label, vertices, indices));
            return obj;
        }

        private Mesh Keep(Mesh mesh) { artMeshes.Add(mesh); return mesh; }

        // A small bevel matching the physical BoxCollider envelope, not the
        // much wider stylized tabletop chamfer. Normalized geometry scales with
        // the actor; each pre-scale bevel is .025m along every physical axis.
        internal static Mesh ChamferedBox(float3 aspect)
        {
            var vertices=new List<Vector3>();var indices=new List<int>();
            float bevelMetres=math.min(.025f,math.cmin(aspect*ArenaSimulation.CubeSize)*.2f);
            var bevel=Point(new float3(bevelMetres)/(ArenaSimulation.CubeSize*aspect));
            Vector3 inner=Vector3.one*.5f-bevel;
            for(int axis=0;axis<3;axis++)
            for(int sign=-1;sign<=1;sign+=2)
            {
                int j=(axis+1)%3,k=(axis+2)%3;
                Vector3 a=Vector3.zero,b=Vector3.zero,c=Vector3.zero,d=Vector3.zero,n=Vector3.zero;
                a[axis]=b[axis]=c[axis]=d[axis]=sign*.5f;n[axis]=sign;
                a[j]=d[j]=-inner[j];b[j]=c[j]=inner[j];
                a[k]=b[k]=-inner[k];c[k]=d[k]=inner[k];
                Face(vertices,indices,a,b,c,d,n);
            }
            for(int i=0;i<3;i++)
            for(int j=i+1;j<3;j++)
            for(int si=-1;si<=1;si+=2)
            for(int sj=-1;sj<=1;sj+=2)
            {
                int k=3-i-j;
                Vector3 a=Vector3.zero,b=Vector3.zero,c=Vector3.zero,d=Vector3.zero,n=Vector3.zero;
                a[i]=d[i]=si*.5f;a[j]=d[j]=sj*inner[j];
                b[i]=c[i]=si*inner[i];b[j]=c[j]=sj*.5f;
                a[k]=b[k]=-inner[k];c[k]=d[k]=inner[k];
                n[i]=si;n[j]=sj;
                Face(vertices,indices,a,b,c,d,n);
            }
            for(int x=-1;x<=1;x+=2)
            for(int y=-1;y<=1;y+=2)
            for(int z=-1;z<=1;z+=2)
            {
                Vector3 n=new(x,y,z);
                Vector3 a=new(x*.5f,y*inner.y,z*inner.z);
                Vector3 b=new(x*inner.x,y*.5f,z*inner.z);
                Vector3 c=new(x*inner.x,y*inner.y,z*.5f);
                Face(vertices,indices,a,b,c,c,n);
            }
            return MeshFrom("Small beveled box",vertices,indices);
        }

        private static Mesh ChamferedPlatform()
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var heights = new[] { -.5f, -.34f, .31f, .5f };
            var edges = new[] { .465f, .5f, .5f, .482f };
            for (int i = 0; i < 8; i++)
            {
                int next = (i + 1) & 7;
                for (int h = 0; h < heights.Length - 1; h++)
                {
                    Vector3 a = Corner(i, heights[h], edges[h]), b = Corner(next, heights[h], edges[h]);
                    Vector3 c = Corner(next, heights[h + 1], edges[h + 1]), d = Corner(i, heights[h + 1], edges[h + 1]);
                    Face(vertices, indices, a, b, c, d, new Vector3(a.x + b.x, 0, a.z + b.z));
                }
                Vector3 e = Corner(i, .5f, .482f), f = Corner(next, .5f, .482f);
                Face(vertices, indices, e, f, new Vector3(0, .5f, 0), new Vector3(0, .5f, 0), Vector3.up);
                Vector3 g = Corner(i, -.5f, .465f), k = Corner(next, -.5f, .465f);
                Face(vertices, indices, g, k, new Vector3(0, -.5f, 0), new Vector3(0, -.5f, 0), Vector3.down);
            }
            return MeshFrom("Chamfered stone", vertices, indices);

            static Vector3 Corner(int i, float y, float extent)
            {
                float cut = extent * .844f;
                return i switch
                {
                    0 => new(-cut, y, -extent), 1 => new(cut, y, -extent),
                    2 => new(extent, y, -cut), 3 => new(extent, y, cut),
                    4 => new(cut, y, extent), 5 => new(-cut, y, extent),
                    6 => new(-extent, y, cut), _ => new(-extent, y, -cut)
                };
            }
        }

        private static Mesh VialShell()
        {
            const int sides = 40;
            var profile = RoundGeometry.VialProfile;
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            for (int ring = 0; ring < profile.Length; ring++)
            for (int i = 0; i < sides; i++)
            {
                float a = 2 * Mathf.PI * i / sides;
                vertices.Add(new Vector3(Mathf.Cos(a) * profile[ring].y, profile[ring].x, Mathf.Sin(a) * profile[ring].y));
            }
            for (int ring = 0; ring < profile.Length - 1; ring++)
            for (int i = 0; i < sides; i++)
            {
                int a = ring * sides + i, b = ring * sides + (i + 1) % sides;
                int c = a + sides, d = b + sides;
                indices.Add(a); indices.Add(c); indices.Add(d);
                indices.Add(a); indices.Add(d); indices.Add(b);
            }
            return MeshFrom("Lathed glass", vertices, indices);
        }

        private static void Face(List<Vector3> vertices, List<int> indices,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            bool forward = Vector3.Dot(Vector3.Cross(b - a, c - a), outward) >= 0;
            indices.Add(i); indices.Add(i + (forward ? 1 : 2)); indices.Add(i + (forward ? 2 : 1));
            if (c == d) return;
            indices.Add(i); indices.Add(i + (forward ? 2 : 3)); indices.Add(i + (forward ? 3 : 2));
        }

        private static Mesh MeshFrom(string name, List<Vector3> vertices, List<int> indices)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
