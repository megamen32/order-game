using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    internal sealed class EditHistory
    {
        private const int Limit = 80;
        private readonly List<Lane[]> undo = new(), redo = new();
        private Lane[] baseline;
        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;
        public void Reset(IReadOnlyList<Lane> rows)
        {
            undo.Clear(); redo.Clear(); baseline = Copy(rows);
        }
        internal static Lane[] Copy(IReadOnlyList<Lane> rows)
        {
            var copy=new Lane[rows.Count];
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i]; var cards=new Card[row.Whites.Count];
                for(int j=0;j<cards.Length;j++) cards[j]=row.Whites[j];
                copy[i]=new Lane(row.Side,row.Slot,cards);
            }
            return copy;
        }
        public void Record(IReadOnlyList<Lane> rows)
        {
            if(baseline==null){Reset(rows);return;}
            if(DuelPrototype.SameLanes(baseline,rows))return;
            undo.Add(baseline);
            if(undo.Count>Limit)undo.RemoveAt(0);
            baseline=Copy(rows);redo.Clear();
        }
        public bool TryRestore(bool forward,int protectedSide,IReadOnlyList<Lane> current,out Lane[] rows)
        {
            rows=null;
            var source=forward?redo:undo;var destination=forward?undo:redo;
            if(source.Count==0)return false;
            var candidate=source[source.Count-1];
            if(protectedSide!=0)
            {
                var existing=new List<Lane>();var next=new List<Lane>();
                foreach(var row in current)if(row.Side==protectedSide)existing.Add(row);
                foreach(var row in candidate)if(row.Side==protectedSide)next.Add(row);
                if(!DuelPrototype.SameLanes(existing,next))return false;
            }
            destination.Add(Copy(current));source.RemoveAt(source.Count-1);
            baseline=Copy(candidate);rows=Copy(candidate);return true;
        }
    }

    internal sealed partial class DuelPrototype
    {
        private readonly EditHistory editHistory=new();
        private bool restoringHistory;
        private void RecordEditHistory()
        {
            if(restoringHistory)return;
            if(loadingPreset)editHistory.Reset(Lanes());else editHistory.Record(Lanes());
        }
        private bool HistoryInputAllowed => (!onlineMode||OnlineOwnTurn)&&cast==null&&!MenuIsOpen&&!DraggingCard&&!gizmoDragging&&!scalarDragging&&
            !parameterTextFocused&&!presetTextFocused&&!functionTextFocused&&!functionRangeOpen&&!replaySpeedTextFocused&&
            !replayScrubbing&&!pauseTimelineDragging&&loopDragBound==0&&cardLayoutGesture==0&&!inspectorDragging&&!linkPickMode&&
            !(aiMode&&localTurn.Side==1)&&string.IsNullOrEmpty(Input.compositionString);
        private void RestoreEditHistory(bool forward)
        {
            if(!HistoryInputAllowed || !editHistory.TryRestore(forward,hotseatMode?(localTurn.Side==0?1:-1):0,Lanes(),out var rows))return;
            int side=laneSides[lane],slot=laneSlots[lane],index=selected,tick=CaptureParameterTick();
            int beforeIn=loopInTick,beforeOut=loopOutTick;
            restoringHistory=true;
            try
            {
                ApplySavedRows(rows);
                loopInTick=beforeIn;loopOutTick=beforeOut;
                int target=sideLanes[side].FindIndex(i=>laneSlots[i]==slot);
                target=target<0?-1:sideLanes[side][target];
                if(sideLanes[side].Contains(target)&&laneSlots[target]==slot)
                {SelectLane(target);if(index>=0&&index<cards[target].Count)selected=index;}
                Refresh();PreservePreviewTick(tick);UpdateReplayFrame();
                SaveLastSession(committedEdit:true);
            }
            finally{restoringHistory=false;}
        }
        private void UpdateHistoryKeys()
        {
            if(!Application.isFocused||!HistoryInputAllowed)return;
            bool ctrl=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl);
            bool cmd=Input.GetKey(KeyCode.LeftCommand)||Input.GetKey(KeyCode.RightCommand);
            if(!ctrl&&!cmd)return;
            if(Input.GetKeyDown(KeyCode.Z))
                RestoreEditHistory(Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift));
            else if(ctrl&&Input.GetKeyDown(KeyCode.Y))RestoreEditHistory(true);
        }
        internal static Rect PauseMenuButtonRect(float left)=>new(left,29,32,27);
        private static Rect HistoryControlsRect(float left)=>new(left+36,29,68,27);
        private static bool OverHistoryControls(Vector2 point,float left)=>PauseMenuButtonRect(left).Contains(point)||HistoryControlsRect(left).Contains(point)||MatchArchiveExportRect(left).Contains(point);
        private void DrawHistoryControls(float left)
        {
            var menu=PauseMenuButtonRect(left);
            if(Button(menu,"||",Tile,Parchment,!MenuIsOpen&&!DraggingCard&&!gizmoDragging&&!scalarDragging))OpenPauseMenu();
            RequestHudTooltip(menu,"Пауза · меню (Esc)");
            Rect r=HistoryControlsRect(left);
            var back=new Rect(r.x,r.y,32,r.height);var forward=new Rect(r.x+36,r.y,32,r.height);
            if(Button(back,"↶",Tile,editHistory.CanUndo?Parchment:Muted,HistoryInputAllowed&&editHistory.CanUndo))RestoreEditHistory(false);
            if(Button(forward,"↷",Tile,editHistory.CanRedo?Parchment:Muted,HistoryInputAllowed&&editHistory.CanRedo))RestoreEditHistory(true);
            RequestHudTooltip(back,"Отменить · Cmd/Ctrl+Z");
            RequestHudTooltip(forward,"Повторить · Cmd/Ctrl+Shift+Z");
            DrawMatchArchiveExport(left);
        }
        internal static bool VerifyEditHistory()
        {
            var h=new EditHistory();
            var mutable=new List<Card>{new(CardKind.CreateCube)};
            var rows=new[]{new Lane(-1,0,mutable),new Lane(1,0,new[]{new Card(CardKind.CreateSphere)})};
            h.Reset(rows);mutable.Add(new Card(CardKind.Push));h.Record(rows);h.Record(rows);
            if(!h.CanUndo||!h.TryRestore(false,1,rows,out var initial)||initial[0].Whites.Count!=1||h.CanUndo)return false;
            if(!h.TryRestore(true,1,initial,out var two)||two[0].Whites.Count!=2||h.CanRedo)return false;
            if(!h.TryRestore(false,1,two,out initial))return false;
            mutable[1]=new Card(CardKind.Grow);h.Record(rows);
            if(h.CanRedo||!h.CanUndo)return false;
            var opponentChanged=new[]{rows[0],new Lane(1,0,new[]{new Card(CardKind.CreateCube)})};
            if(h.TryRestore(false,1,opponentChanged,out _))return false;
            h.Reset(rows);return !h.CanUndo&&!h.CanRedo;
        }
    }
}
