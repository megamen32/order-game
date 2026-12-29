using System.Globalization;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private static readonly Color[] AxisColors =
            { new(.94f,.21f,.18f), new(.26f,.85f,.34f), new(.22f,.57f,1f) };
        private GameObject[] gizmo;
        private GameObject vectorArrow;
        private LineRenderer waveGuide,pointForceGuide,linkGuide;
        private GameObject linkEndpointA,linkEndpointB;
        private bool linkPickMode;
        private GameObject waveHandle;
        private Vector3 waveDragAxis;
        private float gizmoRadius;
        private const int RadiusHandleAxis=3;
        private Material[] gizmoShafts, gizmoHeads;
        private bool gizmoDragging, gizmoPointerOwned, parameterTextFocused, scalarDragging;
        private int gizmoAxis, gizmoLane = -1, gizmoIndex = -1, gizmoTick;
        private Vector2 gizmoStartPointer;
        private Vector3 gizmoOrigin,vectorDragAnchor;
        private Card gizmoOriginal;
        private float3 gizmoOffset;
        private int editorLane = -1, editorIndex = -1, activeText = -1, scalarIndex = -1;
        private Card editorCard;
        private readonly string[] parameterText = new string[10];
        private float scalarPreview, parameterErrorUntil;
        private GUIStyle parameterStyle;

        private bool SelectedCard => cast == null && CanEditLane(lane) && selected >= 0 && selected < cards[lane].Count;
        internal static float InspectorHeight(Card card,bool waveEmitter=false)
        {
            if(card.Kind==CardKind.Function)return 178;
            if(card.Kind==CardKind.Push)return 206;
            if(Card.IsCreation(card.Kind))return 232;
            if(card.Kind==CardKind.Split)return 100;
            if(card.Kind==CardKind.Compress)return 137;
            if(!Card.IsEffect(card.Kind))return 99;
            float y=Card.IsPointForce(card.Kind)||waveEmitter?105:29;
            if(Card.HasMagnitude(card.Kind))y+=25;
            if(Card.HasDuration(card.Kind))y+=25;
            if(card.Kind==CardKind.RepulseArea)y+=25;
            if(card.Kind==CardKind.Link)y+=81+(card.HasLinkRestLength?25:0);
            return y+(Card.IsPointForce(card.Kind)||card.Kind==CardKind.RepulseArea?43:23)+36;
        }
        private Rect AimControlsRect(float left)
        {
            float h=SelectedCard&&!advancedHud&&cards[lane][selected].Kind!=CardKind.Function?SimpleInspectorHeight(cards[lane][selected]):
                SelectedCard?InspectorHeight(cards[lane][selected],WaveIsEmitter(cards[lane][selected])):99;
            return InspectorPlacement(left,Screen.width/HudScale,Screen.height/HudScale,h,inspectorShift,functionRangeOpen);
        }
        private bool OverAimControls(Vector2 point, float left) => SelectedCard && AimControlsRect(left).Contains(point)||OverFunctionControls(point,left);
        private bool HasPosition(Card card) => Card.IsCreation(card.Kind) ||
            Card.IsPointForce(card.Kind)||card.Kind == CardKind.Push||WaveIsEmitter(card);
        private bool WaveIsEmitter(Card card)
        {
            if(card.Kind!=CardKind.RepulseArea||!SelectedCard)return false;
            for(int i=0;i<selected;i++)if(SpellFunctions.ContainsCreator(cards[lane][i]))
            {
                var trace=CurrentReplay;
                int tick=SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate).Start;
                return trace!=null&&tick<trace.Frames.Count&&!ArenaEffects.Group(trace.Frames[tick],SelectedContext().ObjectId,out _,out _,out _);
            }
            return true;
        }
        private static string MagnitudeLabel(CardKind kind) => kind switch
        {
            CardKind.Grow or CardKind.Shrink => "Размер ×",
            CardKind.Compress => "Размер оси ×",
            CardKind.Heavier or CardKind.Lighter => "Масса ×",
            CardKind.Pause => "Время, с",
            CardKind.Attract or CardKind.Repel => "Сила, Н",
            _ => "Сила ×"
        };

        internal static bool TryParameterNumber(string input, float min, float max, out float value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(input)) return false;
            string normalized = input.Trim().Replace(',', '.');
            if (!float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                float.IsNaN(value) || float.IsInfinity(value)) return false;
            value = Mathf.Clamp(value,min,max);
            return true;
        }

        private static string ParameterFormat(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        private static string FieldName(int index) => "OrderParameter" + index;
        private SpellContext SelectedContext() => new(laneSides[lane]==0?-1:1,laneSlots[lane]);
        private static bool IsVectorPush(Card card)=>card.Kind==CardKind.Push;
        private float3 EditablePosition(Card card)=>WaveIsEmitter(card)?SpellModel.WaveEmitterCenter(SelectedContext(),card):IsVectorPush(card)?card.DirectionForSide(SelectedContext().Side):card.AimOffset;
        private float3 DisplayPosition(Card card,float3 offset) => Card.IsCreation(card.Kind)?
            SpellModel.CreatorPoint(SelectedContext(),card,offset):offset;
        private Card WithPositionField(Card card,int axis,float value)
        {
            var coordinates=DisplayPosition(card,EditablePosition(card));
            coordinates[axis]=value;
            if(IsVectorPush(card))return card.WithModifier(Modifier.None).WithDirection(coordinates);
            if(WaveIsEmitter(card))return card.WithWaveCenter(SpellModel.SpawnPoint(SelectedContext(),SpellModel.CreatorWorldOffset(SelectedContext(),coordinates)));
            return card.WithAim(Card.IsCreation(card.Kind)?
                SpellModel.CreatorRotationWorldOffset(SelectedContext(),card,coordinates):coordinates,card.Strength);
        }

        private (float Min, float Max) FieldBounds(Card card, int index)
        {
            if (index < 3)
            {
                if(Card.IsCreation(card.Kind))return SpellModel.CreatorRotationWorldRange(SelectedContext(),card,index);
                if(WaveIsEmitter(card))return SpellModel.CreatorWorldRange(SelectedContext(),index);
                if(IsVectorPush(card))return (-Card.DirectionLimit,Card.DirectionLimit);
                return Card.OffsetRange(card.Kind, index, input: true);
            }
            if(index==4)return (.1f,5f);
            if(index==5)return (.5f,5f);
            if(index==6)return (0,Card.LinkRestLengthMax);
            if(index>=7)return (-180,180);
            var range = Card.ParameterRange(card.Kind);
            return (range.Min, range.Max);
        }

        private int CaptureParameterTick()
        {
            var trace = CurrentReplay;
            return trace == null ? 0 : ReplayStepIndex(DisplayedReplayTime(replaySeconds, trace), 0, trace.Frames.Count);
        }

        private void CommitParameterCard(Card replacement, int tick)
        {
            if (!SelectedCard || cards[lane][selected].Equals(replacement)) return;
            TrackLockedPushEdit(replacement);
            cards[lane][selected] = replacement;
            editorCard = replacement;
            Refresh();
            PreservePreviewTick(tick);
        }

        private void ResetParameterEditor()
        {
            editorLane = editorIndex = activeText = -1;
            parameterTextFocused = scalarDragging = false;
        }

        private void SyncParameterEditor(Card card)
        {
            if (editorLane == lane && editorIndex == selected &&
                (editorCard.Equals(card) || activeText >= 0 || scalarDragging || gizmoDragging)) return;
            GUI.FocusControl("");
            editorLane = lane; editorIndex = selected; editorCard = card;
            activeText = -1; scalarDragging = false; parameterTextFocused = false;
            var display=DisplayPosition(card,EditablePosition(card));
            for (int i = 0; i < 3; i++) parameterText[i] = ParameterFormat(display[i]);
            parameterText[3] = ParameterFormat(card.Strength);
            parameterText[4] = ParameterFormat(card.Duration);
            parameterText[5] = ParameterFormat(card.Radius);
            parameterText[6] = ParameterFormat(card.LinkRestLength);
            for(int i=0;i<3;i++)parameterText[7+i]=ParameterFormat(card.SpawnEuler[i]);
            scalarPreview = card.Strength;
        }

        private void CommitParameterText(int index, bool cancel = false)
        {
            if (!SelectedCard || editorLane != lane || editorIndex != selected || index < 0 || index >= parameterText.Length) return;
            var card = cards[lane][selected];
            if (index < 3 && SelectedPushLocked) return;
            float previous = index < 3 ? DisplayPosition(card,EditablePosition(card))[index] : index==4?card.Duration:index==5?card.Radius:index==6?card.LinkRestLength:index>=7?card.SpawnEuler[index-7]:card.Strength;
            var bounds = FieldBounds(card, index);
            if (!cancel && TryParameterNumber(parameterText[index], bounds.Min, bounds.Max, out float value))
            {
                var replacement=WithFieldValue(card,index,value);
                CommitParameterCard(replacement, CaptureParameterTick());
                parameterText[index] = ParameterFormat(value);
                if (index == 3) scalarPreview = value;
            }
            else
            {
                if (!cancel) parameterErrorUntil = Time.unscaledTime + 1.5f;
                parameterText[index] = ParameterFormat(previous);
            }
        }

        private Card WithFieldValue(Card card,int index,float value) =>
            index<3?WithPositionField(card,index,value):index==4?card.WithEffect(duration:value):
            index==5?card.WithEffect(radius:value):index==6?card.WithLinkRestLength(value):index>=7?WithEulerField(card,index-7,value):card.WithAim(card.AimOffset,value);

        private void CloseActiveParameterText(bool cancel = false)
        {
            if (activeText >= 0) CommitParameterText(activeText, cancel);
            activeText = -1;
            parameterTextFocused = false;
            GUI.FocusControl("");
        }

        internal static Card NudgedParameter(Card card,int index,int direction,(float Min,float Max) bounds)
        {
            var offset=card.AimOffset;float strength=card.Strength;
            if(index<3)offset[index]=Mathf.Clamp(Mathf.Clamp(offset[index],bounds.Min,bounds.Max)+direction*.1f,bounds.Min,bounds.Max);
            else if(card.Kind==CardKind.Pause)
            {
                int ticks=SpellModel.PauseTicks(card,ArenaSimulation.TickRate);
                strength=Mathf.Clamp(ticks+direction,1,(int)Mathf.Round(bounds.Max*ArenaSimulation.TickRate))/(float)ArenaSimulation.TickRate;
            }
            else
            {
                float step=Mathf.Min(.1f,Card.ParameterRange(card.Kind).Step);
                strength=Mathf.Clamp(strength+direction*step,bounds.Min,bounds.Max);
            }
            return card.WithAim(offset,strength);
        }

        private void NudgeParameter(int index,int direction)
        {
            if(!SelectedCard||gizmoDragging||scalarDragging)return;
            var current=cards[lane][selected];
            if(index<3&&(!HasPosition(current)||SelectedPushLocked))return;
            if(activeText>=0&&activeText<parameterText.Length)
            {
                var oldBounds=FieldBounds(current,activeText);
                if(TryParameterNumber(parameterText[activeText],oldBounds.Min,oldBounds.Max,out float edited))
                {
                    current=WithFieldValue(current,activeText,edited);
                }
            }
            int tick=CaptureParameterTick();
            activeText=-1;parameterTextFocused=false;
            GUI.FocusControl("");
            var bounds=FieldBounds(current,index);
            var nudged=index<3&&(Card.IsCreation(current.Kind)||IsVectorPush(current)||WaveIsEmitter(current))?
                WithPositionField(current,index,Mathf.Clamp(DisplayPosition(current,EditablePosition(current))[index]+direction*.1f,bounds.Min,bounds.Max)):
                index>=7?WithEulerField(current,index-7,Mathf.Clamp(current.SpawnEuler[index-7]+direction,bounds.Min,bounds.Max)):
                index>=4?WithFieldValue(current,index,Mathf.Clamp((index==4?current.Duration:index==5?current.Radius:current.LinkRestLength)+direction*.1f,bounds.Min,bounds.Max)):
                NudgedParameter(current,index,direction,bounds);
            CommitParameterCard(nudged,tick);
            ResetParameterEditor();
        }

        private void NudgeButton(Rect rect,int index,int direction,bool enabled)
        {
            Panel(rect,Tile,enabled?Muted*.6f:Muted*.3f);
            Label(rect,direction<0?"−":"+",12,enabled?Parchment:Muted*.6f,TextAnchor.MiddleCenter,true);
            var e=Event.current;
            if(enabled&&e.type==EventType.MouseDown&&e.button==0&&rect.Contains(e.mousePosition))
            {
                // Commit directly on pointer down so leaving a text field and nudging
                // combine into one immutable update, not two autosaves/recalculations.
                NudgeParameter(index,direction);
                e.Use();
            }
        }

        private static GUIStyle sliderRail,sliderBead;
        private static float BeadSlider(Rect slider,float value,float least,float most)
        {
            // The skin only handles the pointer; the groove and the bead are drawn over it.
            const float bead=14f;
            sliderRail??=new GUIStyle(GUI.skin.horizontalSlider){normal={background=null},hover={background=null},active={background=null},focused={background=null},padding=new RectOffset(0,0,0,0)};
            sliderBead??=new GUIStyle(GUI.skin.horizontalSliderThumb){normal={background=null},hover={background=null},active={background=null},focused={background=null},fixedWidth=bead,padding=new RectOffset(0,0,0,0)};
            float changed=GUI.HorizontalSlider(slider,value,least,most,sliderRail,sliderBead);
            if(Event.current.type!=EventType.Repaint)return changed;
            float x=Mathf.Lerp(slider.x+bead*.5f,slider.xMax-bead*.5f,Mathf.InverseLerp(least,most,value)),y=slider.center.y;
            var groove=new Rect(slider.x,y-4.5f,slider.width,9f);
            if(!DrawPlate(groove,Plate.Field,new Color(.045f,.040f,.041f,.95f),Steel))Fill(groove,new Color(.04f,.035f,.035f,.9f));
            if(x>slider.x+4f)Fill(new Rect(slider.x+2f,y-1.5f,x-slider.x-2f,3f),new Color(.62f,.15f,.075f));
            DrawBead(new Vector2(x,y),bead+3f,GUI.enabled);
            return changed;
        }

        private void DrawParameterSlider(Rect slider,int index,float value,bool enabled)
        {
            if(!SelectedCard)return;
            var card=cards[lane][selected];var bounds=FieldBounds(card,index);
            if(bounds.Max<=bounds.Min)return;
            var e=Event.current;
            if(enabled&&activeText>=0&&e.type==EventType.MouseDown&&slider.Contains(e.mousePosition))
                CloseActiveParameterText();
            EventType raw=e.type;
            float shown=Mathf.Clamp(scalarDragging&&scalarIndex==index?scalarPreview:value,bounds.Min,bounds.Max);
            bool oldEnabled=GUI.enabled;
            GUI.enabled=oldEnabled&&enabled&&(!scalarDragging||scalarIndex==index);
            float changed=BeadSlider(slider,shown,bounds.Min,bounds.Max);
            GUI.enabled=oldEnabled;
            if(enabled&&(!scalarDragging||scalarIndex==index)&&!Mathf.Approximately(changed,shown))
            {
                scalarDragging=true;scalarIndex=index;scalarPreview=changed;
                parameterText[index]=ParameterFormat(changed);
            }
            if(scalarDragging&&scalarIndex==index&&(raw==EventType.MouseUp||GUIUtility.hotControl==0))
            {
                if(SelectedCard)CommitParameterCard(WithFieldValue(cards[lane][selected],index,scalarPreview),CaptureParameterTick());
                scalarDragging=false;scalarIndex=-1;
            }
            RequestHudTooltip(slider,$"{bounds.Min:0.###} … {bounds.Max:0.###}");
        }

        private void ParameterField(Rect rect, int index, float value, bool enabled, bool inlineSlider=true)
        {
            if(inlineSlider&&rect.width>=110)
            {
                float width=rect.width>=140?44:32;
                DrawParameterSlider(new Rect(rect.x,rect.y+3,width,19),index,value,enabled);
                rect=new Rect(rect.x+width+4,rect.y,rect.width-width-4,rect.height);
            }
            if(scalarDragging&&scalarIndex==index)
            {
                Label(rect,ParameterFormat(scalarPreview),12,Parchment,TextAnchor.MiddleCenter);
                return;
            }
            float buttonWidth=rect.width>110?21:18;
            var minus=new Rect(rect.x,rect.y,buttonWidth,rect.height);
            var plus=new Rect(rect.xMax-buttonWidth,rect.y,buttonWidth,rect.height);
            var numeric=new Rect(minus.xMax+2,rect.y,rect.width-2*buttonWidth-4,rect.height);
            NudgeButton(minus,index,-1,enabled);
            NudgeButton(plus,index,1,enabled);
            if (!enabled)
            {
                Label(numeric, ParameterFormat(value), 12, Muted, TextAnchor.MiddleCenter);
                return;
            }
            parameterStyle ??= new GUIStyle(GUI.skin.textField)
                { alignment = TextAnchor.MiddleCenter, fontSize = 12 };
            GUI.SetNextControlName(FieldName(index));
            parameterText[index] = GUI.TextField(numeric, parameterText[index] ?? ParameterFormat(value), parameterStyle);
        }

        internal static Modifier AxisModifier(int axis) =>
            axis == 1 ? Modifier.AxisY : axis == 2 ? Modifier.AxisZ : Modifier.AxisX;

        private void ChooseParameterAxis(int axis)
        {
            if (!SelectedCard) return;
            var current = cards[lane][selected];
            var replacement = current;
            // Commit a valid outstanding coefficient and axis in ONE immutable update.
            if (activeText == 3 && current.Kind == CardKind.Compress)
            {
                var bounds = FieldBounds(current, 3);
                if (TryParameterNumber(parameterText[3], bounds.Min, bounds.Max, out float value))
                    replacement = replacement.WithAim(replacement.AimOffset, value);
                else parameterErrorUntil = Time.unscaledTime + 1.5f;
                parameterText[3] = ParameterFormat(replacement.Strength);
                scalarPreview = replacement.Strength;
            }
            activeText = -1;
            parameterTextFocused = false;
            GUI.FocusControl("");
            CommitParameterCard(replacement.WithModifier(AxisModifier(axis)), CaptureParameterTick());
        }

        private void DrawParameterAxes(Rect r, Card card)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                var modifier = AxisModifier(axis);
                bool chosen = DisplayModifier(card) == modifier;
                var button = new Rect(r.x + 7 + axis * 65, r.y + 29, 61, 27);
                if (Button(button, "XYZ"[axis].ToString(),
                    chosen ? Color.Lerp(Tile, AxisColors[axis], .26f) : Tile,
                    chosen ? AxisColors[axis] : Muted, !gizmoDragging && !scalarDragging))
                    ChooseParameterAxis(axis);
            }
        }

        internal static Card PushModeCard(Card card,bool aimed)=>card.WithModifier(aimed?Modifier.AimAtVial:Modifier.None);

        private static Rect PushAimButtonRect(Rect inspector, bool advanced) =>
            new(inspector.x + 7, inspector.y + (advanced ? 29f : 40f), 94, advanced ? 23f : 34f);

        private void DrawPushActions(Rect r, Card card, float y, float buttonHeight)
        {
            bool locked = SelectedPushLocked;
            bool free = !gizmoDragging && !scalarDragging;
            var target = PushAimButtonRect(r, advancedHud);
            var grip = new Rect(r.x + 104, y, 97, buttonHeight);
            RequestHudTooltip(target, "Установить XYZ-вектор к цели с текущей силой");
            RequestHudTooltip(grip, "Автоматически пересчитывать вектор до розыгрыша");
            if (Button(target, "В цель", Tile, Gold, free && !locked)) AimSelectedPush();
            if (Button(grip, locked ? "Снять замок" : "Привязать", locked ? Lively : Tile,
                locked ? Letter : Muted, free && (!pushLockActive || locked))) ToggleSelectedPushLock();
            string status = CurrentPushPlanningNotice;
            if (status.Length == 0 && card.Black == Modifier.AimAtVial) status = "Старый режим: редактирование задаёт вектор";
            Label(new Rect(r.x + 7, y + buttonHeight + 2, 194, 18), status, 10, Muted, TextAnchor.MiddleCenter);
        }

        private void DrawPushCoordinateFields(Rect r, Card card, float y)
        {
            var direction = gizmoDragging ? gizmoOffset : EditablePosition(card);
            for (int axis = 0; axis < 3; axis++)
            {
                float rowY = y + axis * 24f;
                Label(new Rect(r.x + 6, rowY, 34, 22), "XYZ"[axis].ToString(), 13,
                    AxisColors[axis], TextAnchor.MiddleCenter, true);
                if (gizmoDragging) Label(new Rect(r.x + 49, rowY, 148, 22), ParameterFormat(direction[axis]),
                    13, Parchment, TextAnchor.MiddleCenter);
                else ParameterField(new Rect(r.x + 49, rowY, 148, 22), axis, direction[axis], !SelectedPushLocked);
            }
        }

        private void DrawAimControls(float left)
        {
            if (!SelectedCard) { ResetParameterEditor(); return; }
            var card = cards[lane][selected];
            if(card.Kind==CardKind.Function){DrawFunctionInspector(AimControlsRect(left),card);return;}
            SyncParameterEditor(card);
            var r = AimControlsRect(left);
            bool position = HasPosition(card);
            bool push = card.Kind == CardKind.Push;
            bool xyz = position;
            bool axisParameter = card.Kind is CardKind.Compress or CardKind.Split;
            var e = Event.current;
            if (activeText >= 0 && e.type == EventType.KeyDown &&
                (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Escape))
            {
                CloseActiveParameterText(e.keyCode == KeyCode.Escape);
                e.Use();
                card = cards[lane][selected];
            }
            if (activeText >= 0 && e.type == EventType.MouseDown && !r.Contains(e.mousePosition))
            {
                CloseActiveParameterText();
                card = cards[lane][selected];
            }
            if (scalarDragging && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                scalarDragging = false;scalarIndex=-1;
                ResetParameterEditor();
                GUIUtility.hotControl = 0;
                e.Use();
            }

            if (!advancedHud)
            {
                DrawSimpleInspector(r, card);
                UpdateParameterFieldFocus();
                return;
            }
            Panel(r, new Color(.13f,.094f,.063f,.93f), new Color(.41f,.29f,.16f));
            DrawInspectorHandle(r);
            Label(new Rect(r.x + 26, r.y + 3, 157, 24), (CardLabel(card.Kind) + (Card.IsCreation(card.Kind) ? " · старт" : "")).ToUpperInvariant(),
                13, Parchment, TextAnchor.MiddleCenter, true);
            if (axisParameter) DrawParameterAxes(r, card);
            if (push) DrawPushActions(r, card, r.y + 29, 23);
            var displayCard=gizmoDragging&&Card.IsCreation(card.Kind)?CurrentGizmoDraftCard():card;
            var offset = DisplayPosition(displayCard,gizmoDragging?gizmoOffset:EditablePosition(card));
            if (push) DrawPushCoordinateFields(r, card, r.y + 76);
            else if (xyz)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    float y = r.y + (push?54:29) + axis * 24;
                    Label(new Rect(r.x + 6, y, 34, 22), "XYZ"[axis].ToString(), 13,
                        position ? AxisColors[axis] : Muted, TextAnchor.MiddleCenter, true);
                    if (gizmoDragging) Label(new Rect(r.x + 49, y, 148, 22), ParameterFormat(offset[axis]),
                        13, Parchment, TextAnchor.MiddleCenter);
                    else ParameterField(new Rect(r.x + 49, y, 148, 22), axis, offset[axis], position);
                    if (axis == 0 && (Card.IsCreation(card.Kind)||WaveIsEmitter(card)))
                    {
                        var bounds=FieldBounds(card,0);
                        RequestHudTooltip(new Rect(r.x+6,y,191,22),
                            $"Своя половина · X: {bounds.Min:0.##} … {bounds.Max:0.##}");
                    }
                }
            }

            if(Card.IsEffect(card.Kind))
            {
                DrawEffectParameters(r,card);
                UpdateParameterFieldFocus();
                return;
            }

            if (Card.IsCreation(card.Kind))
            {
                var limits=SpellModel.CreatorOffsetRange(SelectedContext(),0);
                bool legacy=card.AimOffset.x<limits.Min||card.AimOffset.x>limits.Max;
                Label(new Rect(r.x + 7, r.y + 101, 193, 21),
                    legacy?"X ограничен своей половиной":
                    FutureCreationTick(card) is int future&&future>=0?$"Появление {future/(float)ArenaSimulation.TickRate:0.00} с · контур":
                    selectedFromFragment?"Фрагмент → мировой центр":"Мировой центр · стол Y=0",
                    11,legacy?Gold:Muted,TextAnchor.MiddleCenter);
                RequestHudTooltip(new Rect(r.x+7,r.y+101,193,21),"Мировые координаты центра тела, в метрах. Стол: Y=0; куб/шар на столе: Y=0,42.");
                for(int axis=0;axis<3;axis++)
                {
                    float ry=r.y+124+axis*24;
                    Label(new Rect(r.x+6,ry,38,22),$"R{"XYZ"[axis]}°",12,AxisColors[axis],TextAnchor.MiddleCenter,true);
                    if(gizmoDragging)Label(new Rect(r.x+49,ry,148,22),ParameterFormat(displayCard.SpawnEuler[axis]),13,Parchment,TextAnchor.MiddleCenter);
                    else ParameterField(new Rect(r.x+49,ry,148,22),7+axis,card.SpawnEuler[axis],true);
                }
            }
            if (Card.HasMagnitude(card.Kind))
            {
                float y = r.y + (push?146:xyz?99:axisParameter?79:43);
                if (!xyz) Label(new Rect(r.x + 7, r.y + (axisParameter ? 59 : 24), 193, 18),
                    MagnitudeLabel(card.Kind), 12, Parchment, TextAnchor.MiddleCenter);
                else Label(new Rect(r.x + 6, y, 31, 22), "×", 12, Parchment, TextAnchor.MiddleCenter);
                float sliderX = r.x + (xyz ? 38 : 8);
                var slider = new Rect(sliderX, y + 3, xyz ? 74 : 104, 19);
                DrawParameterSlider(slider,3,card.Strength,!gizmoDragging);
                ParameterField(new Rect(r.x + 116, y, 83, 22),3,card.Strength,true,false);
            }
            else if (card.Kind == CardKind.Split)
            {
                Label(new Rect(r.x + 7, r.y + 65, 193, 30), "Разрез через центр",
                    12, Muted, TextAnchor.MiddleCenter);
                return;
            }

            if (Button(new Rect(r.x + 7, r.yMax - 31, 193, 28),
                Time.unscaledTime < parameterErrorUntil ? "Недопустимое число" : "Сбросить параметры",
                Tile, Time.unscaledTime < parameterErrorUntil ? DropDanger : Muted, !gizmoDragging && !SelectedPushLocked))
            {
                CloseActiveParameterText(true);
                var reset=IsVectorPush(card)?card.WithModifier(Modifier.None).WithDirection(null).WithAim(card.AimOffset,Card.DefaultParameter(card.Kind)):
                    card.WithAim(default,Card.DefaultParameter(card.Kind)).WithSpawnEuler(float3.zero);
                CommitParameterCard(reset,CaptureParameterTick());
                ResetParameterEditor();
            }

            UpdateParameterFieldFocus();
        }

        private void UpdateParameterFieldFocus()
        {
            int focused = -1;
            string name = GUI.GetNameOfFocusedControl();
            for (int i = 0; i < parameterText.Length; i++) if (name == FieldName(i)) focused = i;
            if (activeText >= 0 && activeText != focused) CommitParameterText(activeText);
            activeText = focused;
            parameterTextFocused = focused >= 0;
        }

        private void DrawEffectParameters(Rect r,Card card)
        {
            float y=r.y+(Card.IsPointForce(card.Kind)||WaveIsEmitter(card)?105:29);
            void Field(string title,int index,float value)
            {
                Label(new Rect(r.x+5,y,75,22),title,11,Parchment,TextAnchor.MiddleLeft);
                if(index==5&&gizmoDragging&&gizmoAxis==RadiusHandleAxis)
                    Label(new Rect(r.x+79,y,121,22),ParameterFormat(gizmoRadius),12,Parchment,TextAnchor.MiddleCenter);
                else ParameterField(new Rect(r.x+79,y,121,22),index,value,!gizmoDragging);
                y+=25;
            }
            if(Card.HasMagnitude(card.Kind))
                Field(card.Kind==CardKind.Link?"Жёсткость":Card.IsPointForce(card.Kind)?"Сила, Н":"Сила",3,card.Strength);
            if(Card.HasDuration(card.Kind))Field("Время, с",4,card.Duration);
            if(card.Kind==CardKind.RepulseArea)Field("Радиус, м",5,card.Radius);
            if(card.Kind==CardKind.Link)
            {
                int side=laneSides[lane];
                var candidates=new System.Collections.Generic.List<int>();
                foreach(int other in sideLanes[side])
                    if(other!=lane&&cards[other].Exists(c=>SpellFunctions.ContainsCreator(c)))candidates.Add(other);
                int index=candidates.FindIndex(target=>laneSlots[target]==card.LinkSlot);
                if(candidates.Count==0)
                    Label(new Rect(r.x+7,y,193,25),"Нужен другой свой объект",11,Muted,TextAnchor.MiddleCenter);
                else
                {
                    if(Button(new Rect(r.x+7,y,26,25),"◀",Tile,Parchment,true))
                        ChooseLinkSlot(laneSlots[candidates[(index<0?candidates.Count-1:(index+candidates.Count-1)%candidates.Count)]]);
                    if(Button(new Rect(r.x+174,y,26,25),"▶",Tile,Parchment,true))
                        ChooseLinkSlot(laneSlots[candidates[(index+1)%candidates.Count]]);
                    string label="Не выбрана цель";
                    if(index>=0)
                    {
                        var kind=FirstCreatorKind(cards[candidates[index]]);
                        int ordinal=0,number=0;
                        foreach(int other in candidates)
                            if(FirstCreatorKind(cards[other])==kind)
                            {number++;if(other==candidates[index])ordinal=number;}
                        label=CardLabel(kind)+(number>1?$" {ordinal}":"");
                    }
                    Label(new Rect(r.x+37,y,133,25),label,11,Parchment,TextAnchor.MiddleCenter);
                }
                y+=27;
                if(Button(new Rect(r.x+7,y,193,25),linkPickMode?"Отмена выбора · Esc":"Выбрать объект",
                    linkPickMode?new Color(.39f,.29f,.15f):Tile,linkPickMode?Gold:Parchment,candidates.Count>0))
                    linkPickMode=!linkPickMode;
                y+=27;
                if(Button(new Rect(r.x+7,y,91,25),"Длина авто",card.HasLinkRestLength?Tile:new Color(.35f,.25f,.12f),card.HasLinkRestLength?Muted:Gold,true))
                    ChooseLinkLengthMode(false);
                if(Button(new Rect(r.x+108,y,92,25),"Заданная",card.HasLinkRestLength?new Color(.35f,.25f,.12f):Tile,card.HasLinkRestLength?Gold:Muted,true))
                    ChooseLinkLengthMode(true);
                y+=27;
                if(card.HasLinkRestLength)Field("Длина, м",6,card.LinkRestLength);
            }
            string hint=card.Kind switch
            {
                CardKind.Attract=>"Этот объект → точка XYZ",
                CardKind.Repel=>"Этот объект ← от точки XYZ",
                CardKind.Freeze=>"Вернёт скорость после паузы",
                CardKind.Anchor=>"Отпустит без старой скорости",
                CardKind.Link=>linkPickMode?"Объект или его карта создания":TryLinkGeometry(card,out Vector3 from,out Vector3 to,out float length,out bool active)?
                    $"L {Vector3.Distance(from,to):0.00} / { (card.HasLinkRestLength?card.LinkRestLength:length):0.00} м"+(active?" · активна":""):card.LinkSlot>=0?"Цель ещё не появилась в кадре":"Выбери свою цель",
                CardKind.RepulseArea=>WaveIsEmitter(card)?"Пустая точка · своя половина":"Центр объекта · один раз",
                CardKind.Reflect=>"Один входящий контакт",
                _=>""
            };
            Label(new Rect(r.x+5,y,198,22),hint,10,Muted,TextAnchor.MiddleCenter);
            if(Card.IsPointForce(card.Kind))
                Label(new Rect(r.x+5,y+21,198,20),"Любая дальность · слабее рядом",10,Muted,TextAnchor.MiddleCenter);
            if(card.Kind==CardKind.RepulseArea)
                Label(new Rect(r.x+5,y+21,198,20),"Кольцо = радиус волны",10,Muted,TextAnchor.MiddleCenter);
            if(Button(new Rect(r.x+7,r.yMax-34,193,27),
                Time.unscaledTime<parameterErrorUntil?"Недопустимое число":"Сбросить параметры",
                Tile,Time.unscaledTime<parameterErrorUntil?DropDanger:Muted,!gizmoDragging))
            {
                CloseActiveParameterText(true);
                CommitParameterCard(new Card(card.Kind),CaptureParameterTick());
                ResetParameterEditor();
            }
        }

        private static CardKind FirstCreatorKind(IReadOnlyList<Card> row)
        {
            foreach(var item in SpellFunctions.Expand(row))if(Card.IsCreation(item.Kind))return item.Kind;
            return CardKind.CreateCube;
        }

        private void ChooseLinkLengthMode(bool manual)
        {
            if(!SelectedCard||cards[lane][selected].Kind!=CardKind.Link)return;
            var card=cards[lane][selected];
            if(card.HasLinkRestLength==manual)return;
            float length=TryLinkGeometry(card,out _,out _,out float automatic,out _)?automatic:1f;
            CommitParameterCard(card.WithLinkRestLength(manual?Mathf.Clamp(length,0,Card.LinkRestLengthMax):(float?)null),CaptureParameterTick());
            ResetParameterEditor();clearMenuFocus=true;
        }

        private void ChooseLinkSlot(int slot)
        {
            if(!SelectedCard||cards[lane][selected].Kind!=CardKind.Link)return;
            int candidate=sideLanes[laneSides[lane]].FindIndex(other=>other!=lane&&laneSlots[other]==slot&&cards[other].Exists(c=>SpellFunctions.ContainsCreator(c)));
            if(candidate<0)return;
            linkPickMode=false;
            int tick=CaptureParameterTick();
            var card=cards[lane][selected];
            if(activeText>=0&&activeText<parameterText.Length)
            {
                var bounds=FieldBounds(card,activeText);
                if(TryParameterNumber(parameterText[activeText],bounds.Min,bounds.Max,out float edited))
                    card=WithFieldValue(card,activeText,edited);
            }
            activeText=-1;parameterTextFocused=false;
            clearMenuFocus=true;
            CommitParameterCard(card.WithEffect(linkSlot:slot),tick);
            ResetParameterEditor();
        }

        private bool TryChooseLinkBody(int bodyId)
        {
            if(!SelectedCard||cards[lane][selected].Kind!=CardKind.Link||
                !TryCreatorForBody(bodyId,out int target,out _)||target==lane||
                laneSides[target]!=laneSides[lane]||!CanEditLane(target))return false;
            ChooseLinkSlot(laneSlots[target]);
            return true;
        }
        private bool TryChooseLinkCreatorCard(int target,int index)
        {
            if(!SelectedCard||cards[lane][selected].Kind!=CardKind.Link||target<0||target>=cards.Count||
                index<0||index>=cards[target].Count||!SpellFunctions.ContainsCreator(cards[target][index]))return false;
            return TryChooseLinkBody(new SpellContext(laneSides[target]==0?-1:1,laneSlots[target]).ObjectId);
        }
        private bool TryLinkGeometry(Card card,out Vector3 start,out Vector3 end,out float initialLength,out bool active)
        {
            start=end=Vector3.zero;initialLength=0;active=false;
            if(card.Kind!=CardKind.Link||card.LinkSlot<0||card.LinkSlot==laneSlots[lane])return false;
            var trace=CurrentReplay;if(trace==null)return false;
            var context=SelectedContext();
            int target=new SpellContext(context.Side,card.LinkSlot).ObjectId;
            int tick=SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate).Start;
            if(tick<0||tick>=trace.Frames.Count||
                !ArenaEffects.Group(trace.Frames[tick],context.ObjectId,out var source,out _,out _))return false;
            int endTick=math.min(trace.Frames.Count-1,tick+Card.EffectTicks(card,ArenaSimulation.TickRate)-1);
            float3 destination=float3.zero;bool pair=false;
            int first=tick;
            for(;first<=endTick;first++)
            {
                if(!ArenaEffects.Group(trace.Frames[first],context.ObjectId,out source,out _,out _))continue;
                bool linked=false;
                foreach(var actor in trace.Frames[first])
                    if(SpellModel.RootId(actor.Id)==context.ObjectId&&actor.Effects.LinkRoot==target&&actor.Effects.LinkUntil>first)
                    {linked=true;break;}
                if(linked&&ArenaEffects.Group(trace.Frames[first],target,out destination,out _,out _)){pair=true;break;}
            }
            if(!pair)return false;
            initialLength=math.distance(source,destination);
            int now=Mathf.Clamp(renderedFrame,0,trace.Frames.Count-1);
            active=now>=first&&now<=endTick;
            if(active&&ArenaEffects.Group(trace.Frames[now],context.ObjectId,out var currentSource,out _,out _)&&
                ArenaEffects.Group(trace.Frames[now],target,out var currentTarget,out _,out _))
            {source=currentSource;destination=currentTarget;}
            start=Point(source);end=Point(destination);
            return true;
        }

        private Vector3 ParameterTarget(Card card, float3 offset)
        {
            int side = laneSides[lane] == 0 ? -1 : 1;
            if(IsVectorPush(card))return VectorPushAnchor()+Point(offset);
            if(WaveIsEmitter(card))return Point(offset);
            return Point(Card.IsCreation(card.Kind) ? SpellModel.CreatorPoint(new SpellContext(side, laneSlots[lane]),card,offset) :
                Card.IsPointForce(card.Kind)?offset:SpellModel.Vial(-side) + offset);
        }

        private Vector3 VectorPushAnchor()
        {
            if(gizmoDragging&&IsVectorPush(gizmoOriginal))return vectorDragAnchor;
            var context=SelectedContext();var trace=CurrentReplay;
            if(trace!=null&&trace.Frames.Count>0)
            {
                int scheduled=SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate).Start;
                int tick=Mathf.Clamp(scheduled,0,trace.Frames.Count-1);
                if(ArenaEffects.Group(trace.Frames[tick],context.ObjectId,out var center,out _,out _))
                    return Point(center);
                int current=Mathf.Clamp(renderedFrame,0,trace.Frames.Count-1);
                if(ArenaEffects.Group(trace.Frames[current],context.ObjectId,out center,out _,out _))return Point(center);
            }
            foreach(var creator in SpellFunctions.Expand(cards[lane]))
                if(Card.IsCreation(creator.Kind))return Point(SpellModel.CreatorPoint(context,creator,creator.AimOffset));
            return Point(SpellModel.SpawnPoint(context));
        }

        private static Vector3 AxisVector(int axis) => axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
        private float BaseGizmoLength() => Mathf.Clamp(zoom * .24f, .52f, 1.8f);
        private float AxisGizmoLength(Vector3 origin, int axis) =>
            ArenaGizmoSizing.AxisLength(orbitCamera, origin, AxisVector(axis), BaseGizmoLength());
        private float WaveMarkerBaseline() => Mathf.Clamp(BaseGizmoLength()*.17f,.12f,.24f);

        private void SetAxisGizmoGeometry(int axis, Vector3 origin, float length)
        {
            var root = gizmo[axis].transform;
            root.position = origin;
            root.localScale = Vector3.one * length;
            if (length <= 0f) return;
            Vector3 direction = AxisVector(axis);
            float shaft = ArenaGizmoSizing.Diameter(orbitCamera, origin + direction * length * .45f,
                .045f * length, ArenaGizmoSizing.ShaftPixels, length * .25f) / length;
            float head = ArenaGizmoSizing.Diameter(orbitCamera, origin + direction * length * .81f,
                .22f * length, ArenaGizmoSizing.HeadPixels, length * .65f) / length;
            root.GetChild(0).localScale = new Vector3(shaft, .76f, shaft);
            root.GetChild(1).localScale = new Vector3(head, .19f, head);
        }

        private void SetDirectionArrowThickness(Vector3 anchor, Vector3 delta)
        {
            // The gold arrow still ends at the exact edited vector; only its
            // visual shaft and head width are adapted to the screen.
            float shaft = ArenaGizmoSizing.Diameter(orbitCamera, anchor + delta * .43f,
                .045f, ArenaGizmoSizing.ShaftPixels, .8f);
            float head = ArenaGizmoSizing.Diameter(orbitCamera, anchor + delta * .82f,
                .19f, ArenaGizmoSizing.HeadPixels, 1.2f);
            vectorArrow.transform.GetChild(0).localScale = new Vector3(shaft, .84f, shaft);
            vectorArrow.transform.GetChild(1).localScale = new Vector3(head, .18f, head);
        }

        private bool TryGizmoHit(Vector2 pointer, out int axis, out Vector3 origin)
        {
            axis = -1; origin = default;
            if (!SelectedCard || orbitCamera == null || parameterTextFocused || DraggingCard ||
                (!HasPosition(cards[lane][selected])&&cards[lane][selected].Kind!=CardKind.RepulseArea) || !orbitCamera.pixelRect.Contains(pointer)) return false;
            float scale = HudScale;
            if (scale <= 0) return false;
            Vector2 gui = new(pointer.x / scale, (Screen.height - pointer.y) / scale);
            float width = Screen.width / scale, height = Screen.height / scale;
            float left = HudHorizontalMargin(width), wide = width - 2 * left;
            if((cardLayoutGesture!=0||inspectorDragging)||OverCardUI(gui,width,left,wide,height)||OverAimControls(gui,left)||
                OverReplaySpeed(gui,left,wide,height)||OverHistoryControls(gui,left)||CameraControlsRect(left,wide).Contains(gui)||
                FlatToggleRect(left,wide).Contains(gui))return false;
            var card = cards[lane][selected];
            if(SelectedPushLocked)return false;
            if(card.Kind==CardKind.RepulseArea)
            {
                var center=WaveIsEmitter(card)?Point(EditablePosition(card)):VectorPushAnchor();
                origin=center+WaveHandleDirection(center)*card.Radius;
                if(TryWaveHandle(orbitCamera,pointer,origin,scale,WaveMarkerBaseline())){axis=RadiusHandleAxis;return true;}
                if(WaveIsEmitter(card)){origin=center;return TryGizmoGeometry(pointer,origin,scale,out axis);}
                return false; // Only the handle owns pointer input, never the circle itself.
            }
            origin = ParameterTarget(card, EditablePosition(card));
            if(TryGizmoGeometry(pointer, origin, scale, out axis))return true;
            return Card.IsCreation(card.Kind)&&TryRotationRing(pointer,origin,scale,out axis);
        }

        private Vector3 WaveHandleDirection(Vector3 center)
        {
            if(gizmoDragging&&gizmoAxis==RadiusHandleAxis)return waveDragAxis;
            if(orbitCamera==null)return Vector3.right;
            Vector2 c=orbitCamera.WorldToScreenPoint(center);
            Vector2 x=orbitCamera.WorldToScreenPoint(center+Vector3.right);
            Vector2 z=orbitCamera.WorldToScreenPoint(center+Vector3.forward);
            return (x-c).sqrMagnitude>=(z-c).sqrMagnitude?Vector3.right:Vector3.forward;
        }
        internal static bool TryWaveHandle(Camera camera,Vector2 pointer,Vector3 handle,float scale,float baseline=.16f)
        {
            if (!ArenaGizmoSizing.Project(camera, handle, out var screen, true) || !camera.pixelRect.Contains(pointer)) return false;
            float diameter = ArenaGizmoSizing.WaveDiameter(camera, handle, baseline);
            float units = ArenaGizmoSizing.WorldUnitsForPixels(camera, handle, 1f);
            float visibleRadius = units > 0f ? diameter / (2f * units) : 0f;
            return Vector2.Distance(pointer,screen)<=Mathf.Max(Mathf.Max(12,15*scale),visibleRadius + 2f);
        }

        // Test the same rendered arrow meshes before any world geometry. A perspective
        // shortened axis or the wide cone can be visible beyond a thin projected line.
        private bool TryGizmoGeometry(Vector2 pointer, Vector3 origin, float scale, out int axis)
        {
            axis = -1;
            if (!ArenaGizmoSizing.Project(orbitCamera, origin, out var start, true)) return false;
            float best = float.PositiveInfinity;
            if (gizmo != null)
            {
                Ray ray = orbitCamera.ScreenPointToRay(pointer);
                for (int i = 0; i < gizmo.Length; i++)
                {
                    float length = AxisGizmoLength(origin, i);
                    gizmo[i].SetActive(length > 0f);
                    if (length <= 0f) continue;
                    SetAxisGizmoGeometry(i, origin, length);
                    foreach (Transform piece in gizmo[i].transform)
                    {
                        if (TryMeshHit(ray, piece.gameObject, BodyShape.Box, out float hit) && hit < best)
                        {
                            best = hit;
                            axis = i;
                        }
                    }
                }
                if (axis >= 0) return true;
            }

            // A generous screen-space accessibility margin around the actual shaft.
            best = Mathf.Max(12f, 15f * scale);
            for (int i = 0; i < 3; i++)
            {
                float length = AxisGizmoLength(origin, i);
                if (length <= 0 || !ArenaGizmoSizing.Project(orbitCamera, origin + AxisVector(i) * length, out var end)) continue;
                Vector2 line = (Vector2)end - (Vector2)start;
                if (line.sqrMagnitude < .01f) continue;
                float t = Mathf.Clamp(Vector2.Dot(pointer - (Vector2)start, line) / line.sqrMagnitude, .07f, 1f);
                float distance = Vector2.Distance(pointer, (Vector2)start + t * line);
                if (distance < best) { best = distance; axis = i; }
            }
            return axis >= 0;
        }

        internal static bool AxisDragDisplacement(Camera camera, Vector3 origin, Vector3 axis,
            Vector2 start, Vector2 current, out float displacement)
        {
            displacement = 0f;
            axis.Normalize();
            Vector3 normal = Vector3.ProjectOnPlane(camera.transform.forward, axis);
            if (normal.sqrMagnitude < .0001f) return false;
            var plane = new Plane(normal.normalized, origin);
            Ray a = camera.ScreenPointToRay(start), b = camera.ScreenPointToRay(current);
            if (!plane.Raycast(a, out float first) || !plane.Raycast(b, out float second)) return false;
            displacement = Vector3.Dot(b.GetPoint(second) - a.GetPoint(first), axis);
            return !float.IsNaN(displacement) && !float.IsInfinity(displacement);
        }

        internal static float3 SpawnDraftDelta(SpellContext context, Card original, float3 draft) =>
            Card.IsCreation(original.Kind) ?
                SpellModel.CreatorPoint(context,original,draft) - SpellModel.CreatorPoint(context,original,original.AimOffset) : float3.zero;

        private void ApplyGizmoBodyPreview(bool draft = true)
        {
            if (!gizmoDragging || !Card.IsCreation(gizmoOriginal.Kind) || gizmoLane < 0 ||
                renderedTrace == null || renderedFrame < 0 || renderedFrame >= renderedTrace.Frames.Count) return;
            int side = laneSides[gizmoLane] == 0 ? -1 : 1;
            var context = new SpellContext(side, laneSlots[gizmoLane]);
            Card basis=ReferenceEquals(renderedTrace,gizmoDraftVisible)?gizmoDraftShown:gizmoOriginal;
            var candidate=CurrentGizmoDraftCard();
            Vector3 delta=draft?Point(SpellModel.CreatorPoint(context,candidate,candidate.AimOffset)-SpellModel.CreatorPoint(context,basis,basis.AimOffset)):Vector3.zero;
            Quaternion rotation=draft?QuaternionOf(SpellModel.CreatorRotation(candidate))*Quaternion.Inverse(QuaternionOf(SpellModel.CreatorRotation(basis))):Quaternion.identity;
            MovePreviewModels(renderedTrace.Frames[renderedFrame],context.ObjectId,delta,rotation);
        }

        // Visual transforms only. Source frame data is never changed, so cancellation restores
        // precisely the recorded poses and releasing starts just one real calculation.
        private void MovePreviewModels(System.Collections.Generic.IReadOnlyList<BodyState> frame, int root, Vector3 delta,Quaternion? rotation=null)
        {
            foreach (var actor in frame)
            {
                if (actor.Id < 0 || SpellModel.RootId(actor.Id) != root ||
                    !cubes.TryGetValue(actor.Id, out var model) || !model.activeSelf) continue;
                model.transform.position = Point(actor.Position) + delta;
                model.transform.rotation=(rotation??Quaternion.identity)*QuaternionOf(actor.Rotation);
            }
        }

        private void CancelParameterDrag()
        {
            ApplyGizmoBodyPreview(false);
            ClearGizmoDraft();
            gizmoDragging = false;
            gizmoLane = gizmoIndex = -1;
            scalarDragging = false;
        }

        private void UpdateParameterGizmo()
        {
            if (Input.GetMouseButtonDown(0) || (!Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)))
                gizmoPointerOwned = false;
            if (!Application.isFocused || cast != null)
            {
                CancelParameterDrag(); gizmoPointerOwned = false; return;
            }
            if (gizmoDragging)
            {
                if (Input.GetKeyDown(KeyCode.Escape) || !SelectedCard || lane != gizmoLane || selected != gizmoIndex ||
                    !cards[lane][selected].Equals(gizmoOriginal))
                {
                    CancelParameterDrag(); return;
                }
                if(gizmoAxis>=RotationHandleFirst)
                {
                    if(RotationDragAngle(orbitCamera,gizmoOrigin,AxisVector(gizmoAxis-RotationHandleFirst),gizmoStartPointer,Input.mousePosition,out float angle))
                        gizmoEuler=ApplyWorldRotation(gizmoOriginal,gizmoAxis-RotationHandleFirst,angle);
                }
                else if (AxisDragDisplacement(orbitCamera, gizmoOrigin, gizmoAxis==RadiusHandleAxis?waveDragAxis:AxisVector(gizmoAxis), gizmoStartPointer,
                    Input.mousePosition, out float displacement))
                {
                    if(gizmoAxis==RadiusHandleAxis)gizmoRadius=Mathf.Clamp(gizmoOriginal.Radius+displacement,.5f,5f);
                    else
                    {
                    var bounds = FieldBounds(gizmoOriginal, gizmoAxis);
                    var current=DisplayPosition(gizmoOriginal,EditablePosition(gizmoOriginal));
                    current[gizmoAxis]=Mathf.Clamp(current[gizmoAxis]+displacement,bounds.Min,bounds.Max);
                    gizmoOffset=Card.IsCreation(gizmoOriginal.Kind)?
                        SpellModel.CreatorRotationWorldOffset(SelectedContext(),gizmoOriginal,current):current;
                    }
                }
                if (Input.GetMouseButtonUp(0))
                {
                    var replacement=CurrentGizmoDraftCard();
                    int tick = gizmoTick;
                    if(!TryCommitGizmoDraft(replacement,tick))
                    {
                        CancelParameterDrag();
                        CommitParameterCard(replacement,tick);
                        ResetParameterEditor();
                    }
                }
                return;
            }
            if (Input.GetMouseButtonDown(0)) TryBeginGizmo(Input.mousePosition);
        }

        private bool TryBeginGizmo(Vector2 pointer)
        {
            if (!TryGizmoHit(pointer, out int axis, out Vector3 origin)) return false;
            var card=cards[lane][selected];
            vectorDragAnchor=IsVectorPush(card)?VectorPushAnchor():default;
            if(axis==RadiusHandleAxis){waveDragAxis=WaveHandleDirection(WaveIsEmitter(card)?Point(EditablePosition(card)):VectorPushAnchor());gizmoRadius=card.Radius;}
            gizmoDragging = true;
            gizmoPointerOwned = true;
            bodyClickPending = false;
            gizmoAxis = axis; gizmoOrigin = origin; gizmoStartPointer = pointer;
            gizmoLane = lane; gizmoIndex = selected;
            gizmoOriginal = cards[lane][selected]; gizmoOffset = EditablePosition(gizmoOriginal);gizmoEuler=gizmoOriginal.SpawnEuler;
            gizmoTick = CaptureParameterTick();
            SeekReplay(gizmoTick / (float)ArenaSimulation.TickRate);
            mouseOrbit = false;
            return true;
        }

        internal bool VerifyVectorPushFields(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            if(cards[0].Count==0)cards[0].Add(new Card(CardKind.CreateCube));
            var aimed=new Card(CardKind.Push,Modifier.AimAtVial,aimOffset:new float3(.4f,.7f,-.2f),strength:1.2f);
            cards[0].Add(aimed.WithModifier(Modifier.None));
            lane=0;selected=cards[0].Count-1;editorLane=lane;editorIndex=selected;
            if(!EditablePosition(cards[lane][selected]).Equals(new float3(1,0,0)))return false;
            var desired=new float3(2,-1,.5f);
            for(int axis=0;axis<3;axis++)
            {
                parameterText[axis]=ParameterFormat(desired[axis]);
                CommitParameterText(axis);
            }
            var card=cards[lane][selected];
            DrawParameterGizmo();
            var anchor=VectorPushAnchor();
            return card.HasDirection&&card.Direction.Equals(desired)&&card.AimOffset.Equals(aimed.AimOffset)&&
                vectorArrow!=null&&vectorArrow.activeSelf&&Vector3.Distance(vectorArrow.transform.position,anchor)<.001f&&
                Vector3.Distance(gizmo[0].transform.position,anchor+Point(desired))<.001f&&
                PushModeCard(PushModeCard(card,true),false).Equals(card);
        }

        internal bool VerifyWorldCoordinateFields(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            // Independent rows and both halves, entered through the same actual text commit.
            for(int side=0;side<2;side++)
            {
                int first=sideLanes[side][0],second=AddLane(side);
                float3 goal=new(side==0?-2f:2f,1.15f,-.5f);
                foreach(int target in new[]{first,second})
                {
                    cards[target].Clear();cards[target].Add(new Card(CardKind.CreateCube));
                    lane=target;selected=0;editorLane=lane;editorIndex=selected;
                    for(int axis=0;axis<3;axis++)
                    {
                        parameterText[axis]=ParameterFormat(goal[axis]);
                        CommitParameterText(axis);
                    }
                    var card=cards[lane][selected];
                    if(math.distance(DisplayPosition(card,EditablePosition(card)),goal)>.0001f||
                        Vector3.Distance(ParameterTarget(card,card.AimOffset),Point(goal))>.0001f)return false;
                    var changed=WithPositionField(card,0,goal.x+(side==0?-.1f:.1f));
                    if(math.abs(SpellModel.SpawnPoint(SelectedContext(),changed.AimOffset).x-(goal.x+(side==0?-.1f:.1f)))>.0001f)return false;
                }
                if(cards[first][0].AimOffset.Equals(cards[second][0].AimOffset)) return false;
            }
            return true;
        }

        internal bool VerifyGizmoPriority(Camera camera)
        {
            if (orbitCamera == null) PrepareArenaCamera(camera);
            if (cards[0].Count == 0) cards[0].Add(new Card(CardKind.CreateCube));
            if (cards[1].Count == 0) cards[1].Add(new Card(CardKind.CreateCube));
            lane = 0; selected = 0; showFlatCards = false;
            var center = ParameterTarget(cards[lane][selected], cards[lane][selected].AimOffset);
            DrawParameterGizmo();
            for (int i = 0; i < 3; i++)
            {
                var point3 = center + AxisVector(i) * AxisGizmoLength(center, i) * .88f;
                Vector2 pointer = camera.WorldToScreenPoint(point3);
                if (!TryGizmoHit(pointer, out _, out _)) continue;
                // Put another actual pickable cube directly in front of this visible handle.
                Vector3 blocker = point3 - camera.ScreenPointToRay(pointer).direction * .8f;
                RenderFrame(new RoundTrace(new[]{new[]{
                    new BodyState(1, new float3(blocker.x, blocker.y, blocker.z), float3.zero, quaternion.identity),
                    new BodyState(0, new float3(center.x, center.y, center.z), float3.zero, quaternion.identity)
                }},0),0,0);
                if (!TryRenderedBodyHit(camera.ScreenPointToRay(pointer),out int id) || id != 1) continue;
                if (TryBodyPointerHit(pointer,out _)) return false;
                bodyClickPending = true;
                if (!TryBeginGizmo(pointer) || !gizmoDragging || !gizmoPointerOwned ||
                    bodyClickPending || lane != 0 || selected != 0) return false;
                CancelParameterDrag();
                // Even after the drag ends, its release must still belong to the handle.
                bool released = gizmoPointerOwned && !TryBodyPointerHit(pointer,out _) &&
                    lane == 0 && selected == 0;
                gizmoPointerOwned = false;
                return released;
            }
            return false;
        }

        private void BuildGizmo()
        {
            gizmo = new GameObject[3];
            gizmoShafts = new Material[3];
            gizmoHeads = new Material[3];
            var cone = new Mesh { name = "Gizmo arrowhead" };
            var points = new Vector3[14];
            points[0] = Vector3.up;
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI * 2f / 12;
                points[i + 1] = new Vector3(Mathf.Cos(a) * .5f, 0, Mathf.Sin(a) * .5f);
            }
            var triangles = new int[72];
            for (int i = 0; i < 12; i++)
            {
                int next = (i + 1) % 12 + 1;
                triangles[6 * i] = 0; triangles[6 * i + 1] = next; triangles[6 * i + 2] = i + 1;
                triangles[6 * i + 3] = 13; triangles[6 * i + 4] = i + 1; triangles[6 * i + 5] = next;
            }
            cone.vertices = points; cone.triangles = triangles; cone.RecalculateNormals(); Keep(cone);
            vectorArrow=new GameObject("Push world direction arrow");
            vectorArrow.transform.SetParent(transform);
            var shaftVector=Visual("Direction shaft",float3.zero,new float3(1),new Color(.97f,.85f,.52f),shader:"OrderGizmo");
            shaftVector.transform.SetParent(vectorArrow.transform,false);
            shaftVector.transform.localPosition=Vector3.up*.43f;
            shaftVector.transform.localScale=new Vector3(.045f,.84f,.045f);
            var headVector=Visual("Direction head",float3.zero,new float3(1),new Color(.97f,.85f,.52f),shader:"OrderGizmo");
            headVector.GetComponent<MeshFilter>().sharedMesh=cone;
            headVector.transform.SetParent(vectorArrow.transform,false);
            headVector.transform.localPosition=Vector3.up*.82f;
            headVector.transform.localScale=new Vector3(.19f,.18f,.19f);
            vectorArrow.SetActive(false);
            waveGuide=BuildEffectGuide("Wave radius",new Color(.8f,.72f,.43f),64,true);
            waveGuide.useWorldSpace=false;
            waveHandle=Visual("Wave radius handle",float3.zero,new float3(.16f),new Color(1,.87f,.47f),PrimitiveType.Sphere,"OrderGizmo");
            waveHandle.SetActive(false);
            for(int i=0;i<64;i++)
            {float angle=2*Mathf.PI*i/64;waveGuide.SetPosition(i,new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle)));}
            pointForceGuide=BuildEffectGuide("Point force reference",new Color(.64f,.52f,.25f),2,false);
            pointForceGuide.useWorldSpace=true;
            linkGuide=BuildEffectGuide("Spring link",LinkMagic,2,false);
            linkGuide.useWorldSpace=true;
            linkEndpointA=Visual("Link source",float3.zero,new float3(.14f),LinkMagic,PrimitiveType.Sphere,"OrderGizmo");
            linkEndpointB=Visual("Link target",float3.zero,new float3(.14f),new Color(.95f,.78f,1f),PrimitiveType.Sphere,"OrderGizmo");
            linkEndpointA.SetActive(false);linkEndpointB.SetActive(false);
            for (int i = 0; i < 3; i++)
            {
                var root = gizmo[i] = new GameObject("Parameter gizmo " + "XYZ"[i]);
                root.transform.SetParent(transform);
                root.transform.rotation = Quaternion.FromToRotation(Vector3.up, AxisVector(i));
                var shaft = Visual("Axis shaft", float3.zero, new float3(1), AxisColors[i],shader:"OrderGizmo");
                shaft.transform.SetParent(root.transform, false);
                shaft.transform.localPosition = Vector3.up * .45f;
                shaft.transform.localScale = new Vector3(.045f, .76f, .045f);
                var head = Visual("Axis arrowhead", float3.zero, new float3(1), AxisColors[i],shader:"OrderGizmo");
                head.GetComponent<MeshFilter>().sharedMesh = cone;
                head.transform.SetParent(root.transform, false);
                head.transform.localPosition = Vector3.up * .81f;
                head.transform.localScale = new Vector3(.22f, .19f, .22f);
                gizmoShafts[i] = MaterialOf(shaft);
                gizmoHeads[i] = MaterialOf(head);
            }
        }

        private LineRenderer BuildEffectGuide(string name,Color color,int points,bool loop)
        {
            var obj=new GameObject(name);obj.transform.SetParent(transform,false);
            var line=obj.AddComponent<LineRenderer>();
            var material=new Material(Resources.Load<Shader>("OrderGizmo"));
            material.SetColor("_BaseColor",color);materials.Add(material);
            line.sharedMaterial=material;line.positionCount=points;line.loop=loop;
            line.widthMultiplier=.022f;obj.SetActive(false);
            return line;
        }
        internal static Vector3 PointForceArrow(CardKind kind,Vector3 source,Vector3 target)
        {
            Vector3 delta=target-source;
            return kind==CardKind.Repel?-delta.normalized*Mathf.Min(3f,delta.magnitude):delta;
        }

        internal bool VerifyLinkGuide(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            int source=sideLanes[0][0],target=sideLanes[0].Count>1?sideLanes[0][1]:AddLane(0),opponent=sideLanes[1][0];
            cards[source].Clear();cards[target].Clear();cards[opponent].Clear();
            foreach(int row in new[]{source,target,opponent})cards[row].Add(new Card(CardKind.CreateCube));
            cards[source].Add(new Card(CardKind.Link));
            lane=source;selected=1;Refresh();
            DrawParameterGizmo();
            bool valid=!linkGuide.gameObject.activeSelf&&
                !TryChooseLinkBody(new SpellContext(-1,laneSlots[source]).ObjectId)&&
                !TryChooseLinkBody(new SpellContext(1,laneSlots[opponent]).ObjectId)&&!TryChooseLinkBody(999999);
            int body=new SpellContext(-1,laneSlots[target]).ObjectId;
            valid &= !TryChooseLinkCreatorCard(opponent,0)&&!TryChooseLinkCreatorCard(source,0)&&
                TryChooseLinkCreatorCard(target,0)&&lane==source&&selected==1&&cards[source][1].LinkSlot==laneSlots[target];
            DrawParameterGizmo();
            valid &= TryLinkGeometry(cards[source][1],out Vector3 from,out Vector3 to,out float length,out _)&&
                length>0&&linkGuide.gameObject.activeSelf&&linkEndpointA.activeSelf&&linkEndpointB.activeSelf&&
                Vector3.Distance(linkGuide.GetPosition(0),from)<.001f&&Vector3.Distance(linkGuide.GetPosition(1),to)<.001f;
            selected=-1;DrawParameterGizmo();
            return valid&&!linkGuide.gameObject.activeSelf&&!linkEndpointA.activeSelf;
        }

        internal bool VerifyWaveGuide(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            int target=sideLanes[0][0];
            cards[target].Clear();cards[target].Add(new Card(CardKind.CreateCube,aimOffset:new float3(0,1,0)));
            cards[target].Add(new Card(CardKind.RepulseArea,radius:2.5f));
            lane=target;selected=1;Refresh();
            DrawParameterGizmo();
            var center=VectorPushAnchor();var handle=waveHandle.transform.position;
            Vector2 pointer=orbitCamera.WorldToScreenPoint(handle);
            bool valid=waveGuide.gameObject.activeSelf&&waveHandle.activeSelf&&
                Mathf.Abs(Vector3.Distance(center,handle)-2.5f)<.001f&&
                TryWaveHandle(orbitCamera,pointer,handle,1)&&
                !TryWaveHandle(orbitCamera,orbitCamera.WorldToScreenPoint(center),handle,1);
            var axis=WaveHandleDirection(center);
            Vector2 forward=orbitCamera.WorldToScreenPoint(handle+axis*.4f);
            valid &= AxisDragDisplacement(orbitCamera,handle,axis,pointer,forward,out float displacement)&&Mathf.Abs(displacement-.4f)<.03f;
            cards[target].Clear();cards[target].Add(new Card(CardKind.RepulseArea,radius:2.5f,waveCenter:new float3(-2,1,0)));
            lane=target;selected=0;Refresh();DrawParameterGizmo();
            valid &= WaveIsEmitter(cards[lane][selected])&&gizmo[0].activeSelf&&
                Vector3.Distance(waveGuide.transform.position,new Vector3(-2,1,0))<.001f&&
                Mathf.Abs(Vector3.Distance(waveGuide.transform.position,waveHandle.transform.position)-2.5f)<.001f&&
                math.distance(WithPositionField(cards[lane][selected],2,1).WaveCenter,new float3(-2,1,1))<.001f;
            selected=-1;DrawParameterGizmo();
            return valid&&!waveGuide.gameObject.activeSelf&&!waveHandle.activeSelf;
        }

        internal bool VerifyGizmoProjection(Camera camera)
        {
            if (orbitCamera == null) PrepareArenaCamera(camera);
            bool original = camera.orthographic;
            Vector3 origin = ArenaPivot;
            bool valid = true;
            for (int mode = 0; mode < 2; mode++)
            {
                if (camera.orthographic != (mode == 0)) ToggleProjection();
                for (int axis = 0; axis < 3; axis++)
                {
                    Vector3 direction = AxisVector(axis);
                    Vector2 a = camera.WorldToScreenPoint(origin + direction * .22f);
                    Vector2 b = camera.WorldToScreenPoint(origin + direction * .67f);
                    valid &= AxisDragDisplacement(camera, origin, direction, a, b, out float delta) &&
                        Mathf.Abs(delta - .45f) < .003f;
                }
            }
            if (camera.orthographic != original) ToggleProjection();
            // The editor fixture has a default aimed push in the second row.
            lane = 1; selected = 1;
            DrawParameterGizmo();
            return valid && gizmo != null && gizmo.Length == 3 && gizmo[0].activeSelf &&
                gizmoShafts[0].shader.name=="Order/Parameter Gizmo"&&gizmoShafts[0].renderQueue>=4000;
        }

        internal bool VerifyGizmoInsideBox(Camera camera)
        {
            if(orbitCamera==null)PrepareArenaCamera(camera);
            if(cards[0].Count==0)cards[0].Add(new Card(CardKind.CreateCube,aimOffset:new float3(0,.42f,0)));
            else cards[0][0]=new Card(CardKind.CreateCube,aimOffset:new float3(0,.42f,0));
            SelectLane(0);selected=0;
            var center=SpellModel.SpawnPoint(new SpellContext(-1,laneSlots[0]),cards[0][0].AimOffset);
            var box=new BodyState(0,center,float3.zero,quaternion.identity,scale:2f,aspect:new float3(.7f,1,1));
            RenderFrame(new RoundTrace(new[]{new[]{box}},0),0,0);
            DrawParameterGizmo();
            return gizmo!=null&&gizmo[0].activeSelf&&Vector3.Distance(gizmo[0].transform.position,Point(center))<.001f&&
                gizmoShafts[0].renderQueue>=4000&&gizmoShafts[0].shader.name=="Order/Parameter Gizmo";
        }

        private void DrawParameterGizmo()
        {
            bool visible = SelectedCard && HasPosition(cards[lane][selected]);
            bool wave=SelectedCard&&cards[lane][selected].Kind==CardKind.RepulseArea;
            bool link=SelectedCard&&cards[lane][selected].Kind==CardKind.Link;
            if ((visible||wave||link) && gizmo == null) BuildGizmo();
            if (gizmo == null){DrawFutureSpawnGhost(false,default,default);return;}
            var card=(visible||wave||link)?cards[lane][selected]:default;
            var draft=visible?(gizmoDragging?gizmoOffset:EditablePosition(card)):float3.zero;
            var displayCard=visible&&gizmoDragging&&Card.IsCreation(card.Kind)?CurrentGizmoDraftCard():card;
            Vector3 target=visible?ParameterTarget(displayCard,draft):default;
            DrawFutureSpawnGhost(visible&&Card.IsCreation(card.Kind),displayCard,target);
            DrawRotationRings(visible&&Card.IsCreation(card.Kind),target);
            bool force=visible&&Card.IsPointForce(card.Kind);
            Vector3 anchor=wave&&visible?target:(force||wave||visible&&IsVectorPush(card))?VectorPushAnchor():Vector3.zero;
            Vector3 delta=force?PointForceArrow(card.Kind,anchor,target):target-anchor;
            if(vectorArrow!=null)
            {
                bool show=visible&&(IsVectorPush(card)||force&&card.Strength>0)&&delta.sqrMagnitude>1e-8f &&
                    ArenaGizmoSizing.Project(orbitCamera, anchor, out _) &&
                    ArenaGizmoSizing.Project(orbitCamera, anchor + delta, out _);
                vectorArrow.SetActive(show);
                if(show)
                {
                    vectorArrow.transform.SetPositionAndRotation(anchor,Quaternion.FromToRotation(Vector3.up,delta));
                    vectorArrow.transform.localScale=new Vector3(1,delta.magnitude,1);
                    SetDirectionArrowThickness(anchor, delta);
                }
            }
            if(pointForceGuide!=null)
            {
                pointForceGuide.gameObject.SetActive(force);
                if(force){pointForceGuide.SetPosition(0,anchor);pointForceGuide.SetPosition(1,target);}
            }
            if(waveGuide!=null)
            {
                waveGuide.gameObject.SetActive(wave);
                if(wave)
                {
                    float radius=gizmoDragging&&gizmoAxis==RadiusHandleAxis?gizmoRadius:card.Radius;
                    waveGuide.transform.position=anchor;waveGuide.transform.localScale=Vector3.one*radius;
                    waveHandle.transform.position=anchor+WaveHandleDirection(anchor)*radius;
                    waveHandle.transform.localScale=Vector3.one*ArenaGizmoSizing.WaveDiameter(orbitCamera,waveHandle.transform.position,WaveMarkerBaseline());
                }
                waveHandle.SetActive(wave && ArenaGizmoSizing.Project(orbitCamera,waveHandle.transform.position,out _,true));
            }
            if(linkGuide!=null)
            {
                Vector3 from=Vector3.zero,to=Vector3.zero;
                bool show=link&&TryLinkGeometry(card,out from,out to,out _,out _);
                linkGuide.gameObject.SetActive(show);
                linkEndpointA.SetActive(show);linkEndpointB.SetActive(show);
                if(show)
                {
                    linkGuide.SetPosition(0,from);linkGuide.SetPosition(1,to);
                    linkEndpointA.transform.position=from;linkEndpointB.transform.position=to;
                }
            }
            for (int i = 0; i < gizmo.Length; i++)
            {
                float length = visible && !SelectedPushLocked ? AxisGizmoLength(target, i) : 0f;
                gizmo[i].SetActive(length > 0f);
                if (length <= 0f) continue;
                SetAxisGizmoGeometry(i, target, length);
                float glow = gizmoDragging && gizmoAxis == i ? .85f : .45f;
                gizmoShafts[i].SetFloat("_Glow", glow);
                gizmoHeads[i].SetFloat("_Glow", glow);
            }
        }
    }
}
