using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private const int RotationHandleFirst=4,RotationSegments=64;
        private LineRenderer[] rotationRings;
        private float3 gizmoEuler;
        private static Card WithEulerField(Card card,int axis,float value)
        {var euler=card.SpawnEuler;euler[axis]=value;return card.WithSpawnEuler(euler);}
        private float RingRadius(Vector3 origin, int axis) =>
            ArenaGizmoSizing.RingRadius(orbitCamera, origin, AxisVector((axis+1)%3), AxisVector((axis+2)%3), BaseGizmoLength()*1.28f);
        internal static Vector3 RingPoint(int axis,float radians)
        {
            var u=AxisVector((axis+1)%3);
            var v=AxisVector((axis+2)%3);
            return Mathf.Cos(radians)*u+Mathf.Sin(radians)*v;
        }
        private void DrawRotationRings(bool visible,Vector3 origin)
        {
            if(rotationRings==null)
            {
                if(!visible)return;
                rotationRings=new LineRenderer[3];
                for(int i=0;i<3;i++)
                {
                    var ring=BuildEffectGuide("World rotation ring "+i,AxisColors[i],RotationSegments,true);
                    ring.useWorldSpace=false;
                    for(int j=0;j<RotationSegments;j++)ring.SetPosition(j,RingPoint(i,j*Mathf.PI*2/RotationSegments));
                    rotationRings[i]=ring;
                }
            }
            for(int i=0;i<3;i++)
            {
                var ring=rotationRings[i];
                float radius=visible?RingRadius(origin, i):0f;
                ring.gameObject.SetActive(radius>0f);
                if(radius<=0f)continue;
                ring.transform.position=origin;ring.transform.localScale=Vector3.one*radius;
                float baseWidth=Mathf.Max(.012f,BaseGizmoLength()*.018f);
                ring.widthMultiplier=ArenaGizmoSizing.Diameter(orbitCamera, origin, baseWidth,
                    ArenaGizmoSizing.RingStrokePixels, radius*.08f);
                ring.sharedMaterial.SetFloat("_Glow",gizmoDragging&&gizmoAxis==RotationHandleFirst+i?.9f:.35f);
            }
        }
        private bool TryRotationRing(Vector2 pointer,Vector3 origin,float scale,out int handle)
        {
            handle=-1;float best=Mathf.Max(12f,11f*scale);
            if(!ArenaGizmoSizing.Project(orbitCamera,origin,out _,true)||!orbitCamera.pixelRect.Contains(pointer))return false;
            for(int axis=0;axis<3;axis++)
            {
                float radius=RingRadius(origin, axis);
                if(radius<=0f)continue;
                bool lastValid=ArenaGizmoSizing.Project(orbitCamera,origin+RingPoint(axis,0)*radius,out Vector3 last);
                for(int j=1;j<=RotationSegments;j++)
                {
                    bool nextValid=ArenaGizmoSizing.Project(orbitCamera,origin+RingPoint(axis,j*Mathf.PI*2/RotationSegments)*radius,out Vector3 next);
                    if(lastValid&&nextValid)
                    {
                        var hit=ProjectedSegment(pointer,last,next);
                        if(hit.Distance<best){best=hit.Distance;handle=RotationHandleFirst+axis;}
                    }
                    last=next;lastValid=nextValid;
                }
            }
            return handle>=RotationHandleFirst;
        }
        internal static bool RotationDragAngle(Camera camera,Vector3 origin,Vector3 axis,Vector2 start,Vector2 end,out float degrees)
        {
            degrees=0;var plane=new Plane(axis,origin);
            var r1=camera.ScreenPointToRay(start);var r2=camera.ScreenPointToRay(end);
            if(plane.Raycast(r1,out float a)&&plane.Raycast(r2,out float b))
            {
                var u=r1.GetPoint(a)-origin;var v=r2.GetPoint(b)-origin;
                if(u.sqrMagnitude>1e-7f&&v.sqrMagnitude>1e-7f)
                {degrees=Vector3.SignedAngle(u,v,axis);return float.IsFinite(degrees);}
            }
            // A ring can be edge-on. Project its center and use the more
            // accessible screen-space direction rather than making it inert.
            var center=(Vector2)camera.WorldToScreenPoint(origin);
            var delta=start-center;var current=end-center;
            if(delta.sqrMagnitude<4||current.sqrMagnitude<4)return false;
            degrees=Vector2.SignedAngle(delta,current)*Mathf.Sign(Vector3.Dot(axis,camera.transform.forward));
            if(Mathf.Abs(degrees)<.001f)degrees=(end.x-start.x+end.y-start.y)*.4f;
            return float.IsFinite(degrees);
        }
        internal bool VerifyTransformGizmo(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            ApplySavedRows(new[]{
                new Lane(-1,0,new[]{new Card(CardKind.CreateCube)}),
                new Lane(1,0,new Card[0])});
            SelectLane(sideLanes[0][0]);selected=0;Refresh();DrawParameterGizmo();
            if(rotationRings==null||rotationRings.Length!=3)return false;
            var origin=ParameterTarget(cards[lane][selected],cards[lane][selected].AimOffset);
            for(int i=0;i<3;i++)
                if(!rotationRings[i].gameObject.activeSelf||!gizmo[i].activeSelf||rotationRings[i].positionCount!=RotationSegments||
                    rotationRings[i].transform.position!=origin)return false;
            bool hit=false;
            for(int a=0;a<3;a++)
                for(int j=0;j<RotationSegments;j++)
                {
                    var screen=orbitCamera.WorldToScreenPoint(origin+RingPoint(a,j*Mathf.PI*2/RotationSegments)*RingRadius(origin, a));
                    if(screen.z>0&&TryRotationRing(screen,origin,1,out int handle)&&handle>=RotationHandleFirst)hit=true;
                }
            selected=-1;DrawParameterGizmo();
            return hit&&!rotationRings[0].gameObject.activeSelf;
        }
        internal static float3 ApplyWorldRotation(Card card,int axis,float angle)
        {
            if(Mathf.Abs(angle)<.00001f)return card.SpawnEuler;
            var q=Quaternion.AngleAxis(angle,AxisVector(axis))*QuaternionOf(SpellModel.CreatorRotation(card));
            var e=q.eulerAngles;
            return new float3(Mathf.DeltaAngle(0,e.x),Mathf.DeltaAngle(0,e.y),Mathf.DeltaAngle(0,e.z));
        }
    }
}
