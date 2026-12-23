using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private Vector2 inspectorShift,inspectorStartShift,inspectorStartPointer,inspectorStartPosition;
        private bool inspectorDragging;
        internal static Rect InspectorPlacement(float left,float width,float height,float panelHeight,Vector2 shift,bool popup=false)
        {
            var pos=new Vector2(left,91)+Vector2.Scale(shift,new Vector2(width,height));
            // Keep the function strip available below the inspector. Very tall
            // ranges can extend up rather than obscure the fixed timeline.
            float reserve=popup?199:39;
            pos.x=Mathf.Clamp(pos.x,6,Mathf.Max(6,width-214));
            pos.y=Mathf.Clamp(pos.y,64,Mathf.Max(64,height-207-panelHeight-reserve));
            return new Rect(pos.x,pos.y,208,panelHeight);
        }
        private void LoadInspectorLayout()
        {
            float x=PlayerPrefs.GetFloat("Order.Inspector.X",0),y=PlayerPrefs.GetFloat("Order.Inspector.Y",0);
            inspectorShift=new Vector2(float.IsFinite(x)?Mathf.Clamp(x,-1,1):0,float.IsFinite(y)?Mathf.Clamp(y,-1,1):0);
        }
        private void SaveInspectorLayout()
        {
            if(!Application.isPlaying)return;
            PlayerPrefs.SetFloat("Order.Inspector.X",inspectorShift.x);PlayerPrefs.SetFloat("Order.Inspector.Y",inspectorShift.y);
            PlayerPrefs.Save();
        }
        private static Rect InspectorReset(Rect r)=>new(r.xMax-24,r.y+3,21,24);
        private static Rect InspectorGrip(Rect r)=>new(r.x+3,r.y+3,r.width-30,24);
        private void DrawInspectorHandle(Rect r)
        {
            Label(new Rect(r.x+4,r.y+3,21,24),"⠿",13,Muted,TextAnchor.MiddleCenter,true);
            var reset=InspectorReset(r);Panel(reset,Tile,Muted);Label(reset,"↺",13,Muted,TextAnchor.MiddleCenter);
            RequestHudTooltip(InspectorGrip(r),"Переместить инспектор");
            RequestHudTooltip(reset,"Сбросить положение");
        }
        private void HandleInspectorGesture(float left,float width,float height)
        {
            if(!SelectedCard){CancelInspectorGesture(true);return;}
            var e=Event.current;var r=AimControlsRect(left);
            if(inspectorDragging)
            {
                if(e.type==EventType.MouseDrag)
                {
                    var desired=inspectorStartPosition+e.mousePosition-inspectorStartPointer;
                    inspectorShift=new Vector2((desired.x-left)/width,(desired.y-91)/height);
                    var clamped=AimControlsRect(left);
                    inspectorShift=new Vector2((clamped.x-left)/width,(clamped.y-91)/height);
                    e.Use();return;
                }
                if(e.rawType==EventType.MouseUp){CancelInspectorGesture(false);SaveInspectorLayout();e.Use();return;}
            }
            if(e.type!=EventType.MouseDown||e.button!=0||DraggingCard||gizmoDragging||scalarDragging||cardLayoutGesture!=0)return;
            if(InspectorReset(r).Contains(e.mousePosition)){inspectorShift=Vector2.zero;SaveInspectorLayout();e.Use();}
            else if(InspectorGrip(r).Contains(e.mousePosition))
            {
                CloseActiveParameterText();clearMenuFocus=true;
                inspectorDragging=true;inspectorStartShift=inspectorShift;inspectorStartPointer=e.mousePosition;inspectorStartPosition=r.position;
                bodyClickPending=false;mouseOrbit=false;e.Use();
            }
        }
        private void CancelInspectorGesture(bool restore)
        {
            if(!inspectorDragging)return;
            if(restore)inspectorShift=inspectorStartShift;
            inspectorDragging=false;
        }
        internal static bool VerifyInspectorLayout()
        {
            float small=InspectorHeight(new Card(CardKind.Heavier)),link=InspectorHeight(new Card(CardKind.Link,linkRestLength:1));
            var a=InspectorPlacement(26,1120,730,small,default);
            var b=InspectorPlacement(26,1120,730,small,new Vector2(.9f,-.8f));
            var c=InspectorPlacement(26,1120,730,link,new Vector2(1,1));
            return small<120&&link>small*2&&a.height==small&&b.x>a.x&&b.y<a.y&&b.xMax<1120&&
                c.yMax+39<=730-207+.001f&&InspectorGrip(a).Contains(a.position+new Vector2(6,6));
        }
    }
}
