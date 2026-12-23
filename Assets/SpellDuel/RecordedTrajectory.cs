using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        internal readonly struct PathPoint
        {
            public readonly int Tick;
            public readonly float3 Position;
            public PathPoint(int tick,float3 position){Tick=tick;Position=position;}
        }

        // Read-only samples of the exact available trace. No interpolated or future
        // samples, no solver invocation, and independent paths for split descendants.
        internal static Dictionary<int,List<PathPoint>> CollectTrajectory(RoundTrace trace,int root,
            IReadOnlyList<Card> row,int selectedTick=-1)
        {
            var output=new Dictionary<int,List<PathPoint>>();
            if(trace==null||trace.Frames.Count==0)return output;
            int last=trace.Frames.Count-1;
            var ticks=new SortedSet<int>();
            int stride=math.max(1,(last+255)/256);
            for(int t=0;t<=last;t+=stride)ticks.Add(t);
            ticks.Add(last);
            void Include(int t)
            {
                if(t<0||t>last)return;
                ticks.Add(t);
                if(t>0)ticks.Add(t-1);
                if(t<last)ticks.Add(t+1);
            }
            int time=0, events=0;
            foreach(var card in row)
            {
                // In extraordinarily long rows cap extra event samples; the regular
                // sampling still covers the full recorded trace, and selection always wins.
                if(events++<192)Include(time);
                time+=SpellModel.PauseTicks(card,ArenaSimulation.TickRate);
                if(time>last)break;
            }
            Include(selectedTick);
            foreach(var hit in trace.Contacts)
                if(hit.BrokenMask!=0&&(SpellModel.RootId(hit.BodyA)==root||SpellModel.RootId(hit.BodyB)==root))Include(hit.Tick);
            foreach(int t in ticks)
            foreach(var body in trace.Frames[t])
            {
                if(body.Id<0||SpellModel.RootId(body.Id)!=root)continue;
                if(!output.TryGetValue(body.Id,out var segment))output[body.Id]=segment=new List<PathPoint>();
                segment.Add(new PathPoint(t,body.Position));
            }
            return output;
        }

        private sealed class PathBranch
        {
            public readonly int Id;
            public readonly List<PathPoint> Points;
            public readonly Vector3[] Past,Future,Screen;
            public PathBranch(int id,List<PathPoint> points)
            {Id=id;Points=points;Past=new Vector3[points.Count+1];Future=new Vector3[points.Count+1];Screen=new Vector3[points.Count];}
        }
        private readonly List<LineRenderer> trajectoryLines=new(), trajectoryPastLines=new(), boundaryMarkers=new(),launchMarkers=new();
        private readonly List<PathBranch> pathBranches=new();
        private UnityEngine.Material trajectoryMaterial,boundaryMaterial;
        private LineRenderer trajectoryHoverRing;
        private int hoveredPathTick=-1,hoveredPathBody=-1,hoveredTimelineTick=-1;
        private Vector3 hoveredPathPosition;
        private bool projectionDirty=true;
        private Matrix4x4 projectedWorld,projectedLens;
        private Rect projectedViewport;
        private float pathRenderedTick=-1;
        private bool pathIntermediate;
        private Color pathTint;
        private RoundTrace pathTrace;
        private int pathLane=-1,pathSelection=-1,pathFrameCount=-1;
        private float pathNextRefresh;

        private void HideTrajectory()
        {
            foreach(var line in trajectoryLines)if(line.gameObject.activeSelf)line.gameObject.SetActive(false);
            foreach(var line in launchMarkers)if(line.gameObject.activeSelf)line.gameObject.SetActive(false);
            foreach(var line in trajectoryPastLines)if(line.gameObject.activeSelf)line.gameObject.SetActive(false);
            foreach(var line in boundaryMarkers)if(line.gameObject.activeSelf)line.gameObject.SetActive(false);
            if(hoveredTimelineTick<0)ClearTrajectoryHover();
            else HidePathHoverRing();
            pathBranches.Clear();
            pathTrace=null;pathLane=pathSelection=pathFrameCount=-1;pathRenderedTick=-1;
        }

        private LineRenderer TrajectoryLine(List<LineRenderer> pool,int index,string name,float width)
        {
            if(trajectoryMaterial==null)
            {
                var shader=Resources.Load<Shader>("OrderTrajectory");
                if(shader==null)return null;
                trajectoryMaterial=new UnityEngine.Material(shader);
                materials.Add(trajectoryMaterial);
            }
            while(pool.Count<=index)
            {
                var obj=new GameObject(name);
                obj.transform.SetParent(transform);
                var line=obj.AddComponent<LineRenderer>();
                line.sharedMaterial=trajectoryMaterial;
                line.useWorldSpace=true;
                line.widthMultiplier=width;
                line.numCornerVertices=2;
                line.numCapVertices=2;
                line.shadowCastingMode=ShadowCastingMode.Off;
                line.receiveShadows=false;
                pool.Add(line);
            }
            return pool[index];
        }

        // Returns the two recorded paths, inserting the actual displayed body pose
        // at the boundary when the regular path sampling skips that tick.
        internal static (int Past,int Future) PartitionPath(IReadOnlyList<PathPoint> points,float tick,
            bool bodyExists,Vector3 position,Vector3[] past,Vector3[] future)
        {
            int p=0,f=0;
            if(points.Count==0)return (0,0);
            for(int i=0;i<points.Count;i++)
            {
                var point=points[i];
                if(point.Tick<tick)past[p++]=Point(point.Position);
                else if(point.Tick==tick)
                {
                    if(!bodyExists)past[p++]=Point(point.Position);
                }
                else future[f++]=Point(point.Position);
            }
            if(bodyExists)
            {
                past[p++]=position;
                for(int i=f;i>0;i--)future[i]=future[i-1];
                future[0]=position;f++;
            }
            return (p,f);
        }

        private void UpdateTrajectoryBoundary(RoundTrace trace,int frame)
        {
            frame=Mathf.Clamp(frame,0,trace.Frames.Count-1);
            float fraction=ReferenceEquals(renderedTrace,trace)?renderedFraction:0f;
            float tick=frame+fraction;
            bool intermediate=DraftIsIntermediate;
            if(tick==pathRenderedTick&&pathIntermediate==intermediate)return;
            pathRenderedTick=tick;pathIntermediate=intermediate;
            var bodies=trace.Frames[frame];
            Color pastTint=new(pathTint.r*.58f,pathTint.g*.58f,pathTint.b*.58f,.39f);
            Color futureTint=new(pathTint.r,pathTint.g,pathTint.b,intermediate?.38f:.92f);
            int i=0,markers=0;
            foreach(var branch in pathBranches)
            {
                bool exists=false;Vector3 at=default;
                foreach(var b in bodies)
                    if(b.Id==branch.Id)
                    {
                        exists=true;
                        TryInterpolatedPose(trace,frame,b,fraction,out at,out _);
                        break;
                    }
                var counts=PartitionPath(branch.Points,tick,exists,at,branch.Past,branch.Future);
                var past=TrajectoryLine(trajectoryPastLines,i,"Recorded past trajectory",.025f);
                var future=TrajectoryLine(trajectoryLines,i,"Recorded future trajectory",.044f);
                if(past==null||future==null)break;
                SetPathLine(past,branch.Past,counts.Past,pastTint);
                SetPathLine(future,branch.Future,counts.Future,futureTint);
                i++;
                if(!exists)continue;
                var marker=TrajectoryLine(boundaryMarkers,markers++,"Current trajectory position",.035f);
                if(marker==null)continue;
                if(boundaryMaterial==null)
                {
                    boundaryMaterial=new UnityEngine.Material(trajectoryMaterial);
                    boundaryMaterial.SetFloat("_ZTest",8f);
                    boundaryMaterial.renderQueue=3999;
                    materials.Add(boundaryMaterial);
                }
                marker.sharedMaterial=boundaryMaterial;
                Vector3 right=orbitCamera!=null?orbitCamera.transform.right:Vector3.right;
                Vector3 up=orbitCamera!=null?orbitCamera.transform.up:Vector3.up;
                marker.loop=true;marker.positionCount=20;
                for(int k=0;k<20;k++)
                {
                    float angle=k*Mathf.PI*2/20;
                    marker.SetPosition(k,at+(right*Mathf.Cos(angle)+up*Mathf.Sin(angle))*.12f);
                }
                marker.startColor=marker.endColor=Color.Lerp(futureTint,Color.white,.58f);
                marker.gameObject.SetActive(true);
            }
            for(int j=i;j<trajectoryLines.Count;j++)trajectoryLines[j].gameObject.SetActive(false);
            for(int j=i;j<trajectoryPastLines.Count;j++)trajectoryPastLines[j].gameObject.SetActive(false);
            for(int j=markers;j<boundaryMarkers.Count;j++)boundaryMarkers[j].gameObject.SetActive(false);
        }

        private static void SetPathLine(LineRenderer line,Vector3[] buffer,int count,Color color)
        {
            bool visible=count>=2;
            if(line.gameObject.activeSelf!=visible)line.gameObject.SetActive(visible);
            if(!visible)return;
            line.startColor=line.endColor=color;
            line.positionCount=count;
            line.SetPositions(buffer); // Unity ignores entries beyond positionCount.
        }

        internal bool VerifyTrajectoryRender()
        {
            var before=shadow;
            if(cards[0].Count==0)cards[0].Add(new Card(CardKind.CreateCube));
            SelectLane(0);selected=0;
            var layout=new[]{new Lane(-1,0,new[]{new Card(CardKind.CreateSphere),
                new Card(CardKind.Push,Modifier.AimAtVial)})};
            shadow=ArenaSimulation.Evaluate(ArenaSimulation.OpeningSnapshot(),layout);
            int previousFrame=renderedFrame;
            renderedFrame=shadow.Frames.Count/2;
            DrawSelectedTrajectory();
            bool valid=trajectoryMaterial!=null&&trajectoryMaterial.shader.isSupported&&trajectoryLines.Count>0&&
                trajectoryLines[0].positionCount>2&&trajectoryLines[0].gameObject.activeSelf&&
                trajectoryPastLines[0].gameObject.activeSelf&&boundaryMarkers[0].gameObject.activeSelf&&
                trajectoryPastLines[0].endColor.a<trajectoryLines[0].startColor.a&&
                Vector3.Distance(trajectoryPastLines[0].GetPosition(trajectoryPastLines[0].positionCount-1),
                    trajectoryLines[0].GetPosition(0))<.001f;
            selected=-1;DrawSelectedTrajectory();
            valid&=!trajectoryLines[0].gameObject.activeSelf&&!trajectoryPastLines[0].gameObject.activeSelf&&
                !boundaryMarkers[0].gameObject.activeSelf;
            renderedFrame=previousFrame;
            shadow=before;
            return valid;
        }

        internal static (float Distance,float Fraction) ProjectedSegment(Vector2 pointer,Vector2 a,Vector2 b)
        {
            Vector2 delta=b-a;
            float fraction=delta.sqrMagnitude>.0001f?Mathf.Clamp01(Vector2.Dot(pointer-a,delta)/delta.sqrMagnitude):0;
            return (Vector2.Distance(pointer,a+delta*fraction),fraction);
        }

        private void UpdatePathProjection()
        {
            var world=orbitCamera.worldToCameraMatrix;var lens=orbitCamera.projectionMatrix;
            var viewport=orbitCamera.pixelRect;
            if(!projectionDirty&&world==projectedWorld&&lens==projectedLens&&viewport==projectedViewport)return;
            projectionDirty=false;projectedWorld=world;projectedLens=lens;projectedViewport=viewport;
            foreach(var branch in pathBranches)
                for(int i=0;i<branch.Points.Count;i++)branch.Screen[i]=orbitCamera.WorldToScreenPoint(Point(branch.Points[i].Position));
        }

        private bool TryPathPick(Vector2 pointer,float tolerance,out int tick,out int body,out Vector3 position)
        {
            tick=body=-1;position=Vector3.zero;
            if(pathTrace==null||orbitCamera==null||pathBranches.Count==0)return false;
            UpdatePathProjection();
            float best=tolerance,depth=float.PositiveInfinity;
            PathBranch selectedBranch=null;int segment=-1;
            foreach(var branch in pathBranches)
                for(int i=1;i<branch.Screen.Length;i++)
                {
                    Vector3 a=branch.Screen[i-1],b=branch.Screen[i];
                    if(a.z<=0||b.z<=0)continue;
                    var sample=ProjectedSegment(pointer,a,b);
                    float z=Mathf.Lerp(a.z,b.z,sample.Fraction);
                    if(sample.Distance<best-.25f||sample.Distance<=best+.25f&&sample.Distance<=tolerance&&z<depth)
                    {best=sample.Distance;depth=z;selectedBranch=branch;segment=i;}
                }
            if(selectedBranch==null)return false;
            var points=selectedBranch.Points;
            int begin=points[segment-1].Tick,end=points[segment].Tick;
            // Refine the visible sampled segment to an actual recorded point,
            // never invent a frame along its screen-space interpolation.
            float bestPoint=float.PositiveInfinity;
            for(int t=begin;t<=end&&t<pathTrace.Frames.Count;t++)
            {
                if(!FindRecordedBody(pathTrace.Frames[t],selectedBranch.Id,out var actor))continue;
                Vector3 world=Point(actor.Position);Vector2 screen=orbitCamera.WorldToScreenPoint(world);
                float d=Vector2.Distance(pointer,screen);
                if(d>bestPoint+.001f||Mathf.Abs(d-bestPoint)<.001f&&tick>=0&&Mathf.Abs(t-renderedFrame)>=Mathf.Abs(tick-renderedFrame))continue;
                bestPoint=d;tick=t;body=selectedBranch.Id;position=world;
            }
            return tick>=0;
        }

        private bool PathOccluded(Vector2 pointer,Vector3 position)
        {
            Ray ray=orbitCamera.ScreenPointToRay(pointer);
            float depth=Vector3.Dot(position-ray.origin,ray.direction);
            var table=new Bounds(Point(ArenaSimulation.FloorCenter),Point(ArenaSimulation.FloorSize));
            if(table.IntersectRay(ray,out float hit)&&hit+.04f<depth)return true;
            foreach(int id in visibleBodies)
                if(cubes.TryGetValue(id,out var model)&&model.activeSelf&&
                    model.GetComponent<Renderer>().bounds.IntersectRay(ray,out float distance)&&distance+.04f<depth)
                    return true;
            return false;
        }

        private void HidePathHoverRing()
        {
            hoveredPathTick=hoveredPathBody=-1;
            if(trajectoryHoverRing!=null&&trajectoryHoverRing.gameObject.activeSelf)trajectoryHoverRing.gameObject.SetActive(false);
        }
        private void ClearTrajectoryHover()
        {
            hoveredTimelineTick=-1;
            HidePathHoverRing();
            HideTrajectoryGhosts();
        }

        private void UpdateTrajectoryPointer()
        {
            if(TryTimelineGhostHover())return;
            if(hoveredTimelineTick>=0)ClearTrajectoryHover();
            if(!Application.isFocused||!SelectedCard||pathTrace==null||!ReferenceEquals(pathTrace,CurrentReplay)||
                linkPickMode||DraggingCard||gizmoDragging||gizmoPointerOwned||replayScrubbing||pauseTimelineDragging||loopDragBound!=0||mouseOrbit||orbitCamera==null)
            {ClearTrajectoryHover();return;}
            Vector2 point=Input.mousePosition;
            float scale=HudScale;
            if(scale<=0||!orbitCamera.pixelRect.Contains(point)||TryGizmoHit(point,out _,out _))
            {ClearTrajectoryHover();return;}
            Vector2 gui=new(point.x/scale,(Screen.height-point.y)/scale);
            float width=Screen.width/scale,height=Screen.height/scale;
            float left=(width-Mathf.Min(1150,width-52))*.5f,wide=width-2*left;
            if(OverCardUI(gui,width,left,wide,height)||OverAimControls(gui,left)||OverReplaySpeed(gui,left,wide)||
                OverHistoryControls(gui,left)||CameraControlsRect(left,wide).Contains(gui)||FlatToggleRect(left,wide).Contains(gui)||
                !TryPathPick(point,Mathf.Max(8,7*scale),out int tick,out int body,out Vector3 position)||
                PathOccluded(point,position))
            {ClearTrajectoryHover();return;}
            hoveredPathTick=tick;hoveredPathBody=body;hoveredPathPosition=position;
            RenderTrajectoryGhosts(pathTrace,tick);
            if(trajectoryHoverRing==null)
            {
                var pool=new List<LineRenderer>();
                trajectoryHoverRing=TrajectoryLine(pool,0,"Trajectory hover",.035f);
                if(trajectoryHoverRing==null)return;
                if(boundaryMaterial!=null)trajectoryHoverRing.sharedMaterial=boundaryMaterial;
                trajectoryHoverRing.loop=true;trajectoryHoverRing.positionCount=16;
                trajectoryHoverRing.startColor=trajectoryHoverRing.endColor=Color.white;
            }
            for(int i=0;i<16;i++)
            {
                float angle=2*Mathf.PI*i/16;
                trajectoryHoverRing.SetPosition(i,position+(orbitCamera.transform.right*Mathf.Cos(angle)+orbitCamera.transform.up*Mathf.Sin(angle))*.085f);
            }
            trajectoryHoverRing.gameObject.SetActive(true);
            if(Input.GetMouseButtonDown(0))
            {
                gizmoPointerOwned=true;bodyClickPending=false;mouseOrbit=false;
                SeekReplay(tick/(float)ArenaSimulation.TickRate);
            }
        }

        private void DrawTrajectoryTooltip()
        {
            int tick=hoveredTimelineTick>=0?hoveredTimelineTick:hoveredPathTick;
            if(tick<0||Event.current.type!=EventType.Repaint)return;
            var pointer=Event.current.mousePosition;
            RequestHudTooltip(new Rect(pointer.x-5,pointer.y-5,10,10),
                $"{tick/(float)ArenaSimulation.TickRate:0.000} с · кадр {tick}");
        }

        internal bool VerifyTrajectoryPointer(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            if(cards[0].Count==0)cards[0].Add(new Card(CardKind.CreateCube));
            lane=0;selected=0;
            int id=new SpellContext(laneSides[0]==0?-1:1,laneSlots[0]).ObjectId;
            var trace=new RoundTrace();
            for(int i=0;i<=12;i++)
            {
                var actor=new BodyState(i<7?id:id|(2<<22),new float3(-3+i*.3f,2f,i<7?0:1),float3.zero,quaternion.identity);
                trace.Add(new[]{actor});
            }
            trace.Finish(0);shadow=trace;cast=null;renderedFrame=0;DrawSelectedTrajectory();
            Vector2 p=orbitCamera.WorldToScreenPoint(new Vector3(-3+9*.3f,2,1));
            bool hit=TryPathPick(p,8,out int tick,out int body,out var pos);
            bool valid=hit&&tick==9&&body==(id|(2<<22))&&Vector3.Distance(pos,new Vector3(-.3f,2,1))<.001f&&
                !TryPathPick(p+new Vector2(0,150),8,out _,out _,out _);
            if(hit)SeekReplay(tick/(float)ArenaSimulation.TickRate);
            return valid&&!replayPlaying&&renderedFrame==9&&ReferenceEquals(trace,CurrentReplay);
        }

        private void DrawSelectedTrajectory()
        {
            var trace=CurrentReplay;
            // Old paths are no longer valid when a creator is being moved.
            // Until the exact matching draft has samples, show its configured
            // spawn ghost only, never present the old path as the new one.
            if(gizmoDragging&&Card.IsCreation(gizmoOriginal.Kind)&&!CurrentGizmoDraftCard().Equals(gizmoOriginal)&&
                !ReferenceEquals(trace,gizmoDraftVisible))
            {if(pathTrace!=null)HideTrajectory();return;}
            if(trace==null||selected<0||selected>=cards[lane].Count||
                !CanEditLane(lane)||(!SpellFunctions.ContainsCreator(cards[lane][selected])&&cards[lane][selected].Kind!=CardKind.Push&&cards[lane][selected].Kind!=CardKind.Function))
            { if(pathTrace!=null)HideTrajectory();return; }
            bool changed=!ReferenceEquals(pathTrace,trace)||pathLane!=lane||pathSelection!=selected;
            if(!changed&&(pathFrameCount==trace.Frames.Count||
                (!trace.Complete&&Time.unscaledTime<pathNextRefresh)))
            {
                UpdateTrajectoryBoundary(trace,Mathf.Max(0,renderedFrame));
                return;
            }
            pathNextRefresh=Time.unscaledTime+.065f;
            pathTrace=trace;pathLane=lane;pathSelection=selected;pathFrameCount=trace.Frames.Count;
            int side=laneSides[lane];
            int root=new SpellContext(side==0?-1:1,laneSlots[lane]).ObjectId;
            var card=cards[lane][selected];
            int launch=card.Kind==CardKind.Push?SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate).Start:-1;
            var sample=CollectTrajectory(trace,root,cards[lane],launch);
            Color tint=side==0?new Color(.44f,.83f,.99f,.72f):new Color(1f,.68f,.27f,.76f);
            pathBranches.Clear();projectionDirty=true;
            foreach(var segment in sample)
                pathBranches.Add(new PathBranch(segment.Key,segment.Value));
            pathTint=tint;
            pathRenderedTick=-1;
            UpdateTrajectoryBoundary(trace,Mathf.Max(0,renderedFrame));
            int markers=0;
            bool available=launch>=0&&launch<trace.Frames.Count&&
                (trace.DecisionTick<0||launch<trace.DecisionTick);
            if(available)
            {
                foreach(var body in trace.Frames[launch])
                {
                    if(body.Id<0||SpellModel.RootId(body.Id)!=root)continue;
                    var ring=TrajectoryLine(launchMarkers,markers++,"Selected push position",.042f);
                    if(ring==null)break;
                    const int sides=20;
                    var points=new Vector3[sides];
                    var p=Point(body.Position);
                    for(int j=0;j<sides;j++)
                    {
                        float angle=j*Mathf.PI*2/sides;
                        points[j]=p+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*.12f;
                    }
                    ring.loop=true;ring.positionCount=points.Length;
                    ring.SetPositions(points);
                    tint.a=1;
                    ring.startColor=ring.endColor=tint;
                    ring.gameObject.SetActive(true);
                }
            }
            for(int j=markers;j<launchMarkers.Count;j++)launchMarkers[j].gameObject.SetActive(false);
        }
    }
}
