using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace SpellDuel
{
    // A compact, portable input history. Physics frames are deliberately never stored.
    internal static class MatchArchive
    {
        internal const int Version=1, MaxBytes=16*1024*1024, MaxSteps=4096;
        internal const int Blue=1, Amber=2, Both=3;
        [Serializable] internal sealed class Step
        {
            public int turn, revision, actor, visibleSides, readySides;
            public float remainingSeconds;
            public string phase, layout, result, resultState;
            public int[] blueHand, amberHand;
        }
        [Serializable] internal sealed class Document
        {
            public int version, tickRate, maxRecordedTick;
            public string kind, mode, engineVersion, physicsVersion;
            public bool hasSeed;
            public int seed;
            public Step[] history;
            public Step current;
        }
        internal sealed class Imported
        {
            internal readonly Document File;
            internal readonly SandboxPresets.Scenario[] Scenarios;
            internal Imported(Document file,SandboxPresets.Scenario[] scenarios){File=file;Scenarios=scenarios;}
            internal Step At(int index)=>index==File.history.Length?File.current:File.history[index];
        }

        internal static Step Snapshot(string phase,int turn,int revision,int actor,int visible,int ready,float remaining,
            Lane[] rows,int tick,int loopIn,int loopOut,int[] blueHand=null,int[] amberHand=null,
            string result="Pending",string resultState="")
        {
            // Never encode hidden opposing rows or hand contents, even if an old local
            // placeholder has cards. Empty placeholders remain valid sandbox lanes.
            Lane[] filtered=rows.Select(l=>(visible&(l.Side<0?Blue:Amber))!=0
                ?new Lane(l.Side,l.Slot,l.Whites.ToArray())
                :new Lane(l.Side,l.Slot,Array.Empty<Card>()))
                .Where(l=>(visible&(l.Side<0?Blue:Amber))!=0||l.Slot==0).ToArray();
            return new Step{phase=phase,turn=turn,revision=revision,actor=actor,visibleSides=visible,readySides=ready,
                remainingSeconds=remaining,layout=SandboxPresets.Encode(new SandboxPresets.Scenario("Матч",filtered,tick,
                    loopInTick:loopIn,loopOutTick:loopOut),prettyPrint:false),
                blueHand=(visible&Blue)!=0&&blueHand!=null?(int[])blueHand.Clone():null,
                amberHand=(visible&Amber)!=0&&amberHand!=null?(int[])amberHand.Clone():null,
                result=result,resultState=resultState};
        }

        internal static string Encode(Document file)
        {
            file.version=Version;file.kind="order-match";
            file.engineVersion=SandboxPresets.EngineVersion;file.physicsVersion=SandboxPresets.PhysicsVersion;
            file.tickRate=ArenaSimulation.TickRate;file.maxRecordedTick=ArenaSimulation.MaxRecordedTick;
            string json=JsonUtility.ToJson(file);
            if(!TryDecode(json,out _))throw new System.IO.InvalidDataException("Invalid match archive");
            return json;
        }

        private static bool ValidHand(int[] hand) => hand==null || hand.Length==0 ||
            hand.Length==Enum.GetValues(typeof(CardKind)).Length&&hand.All(v=>v>=0&&v<=MaxSteps+7);
        internal static bool TryDecode(string json,out Imported archive)
        {
            archive=null;
            if(string.IsNullOrEmpty(json)||json.Length>MaxBytes||Encoding.UTF8.GetByteCount(json)>MaxBytes)return false;
            Document doc;
            try{doc=JsonUtility.FromJson<Document>(json);}catch(Exception){return false;}
            if(doc==null||doc.version!=Version||doc.kind!="order-match"||
                doc.mode!="ai"&&doc.mode!="online"&&doc.mode!="local"||
                string.IsNullOrWhiteSpace(doc.engineVersion)||doc.engineVersion.Length>64||
                string.IsNullOrWhiteSpace(doc.physicsVersion)||doc.physicsVersion.Length>64||
                doc.tickRate!=ArenaSimulation.TickRate||doc.maxRecordedTick!=ArenaSimulation.MaxRecordedTick||
                doc.history==null||doc.history.Length>MaxSteps||doc.current==null)return false;
            var steps=doc.history.Concat(new[]{doc.current}).ToArray();
            var decoded=new SandboxPresets.Scenario[steps.Length];
            int previousTurn=0,previousRevision=0;
            for(int i=0;i<steps.Length;i++)
            {
                var s=steps[i];
                bool current=i==steps.Length-1;
                if(s==null||s.turn<1||s.turn<previousTurn||s.revision<0||s.revision<previousRevision||
                    (s.actor!=0&&s.actor!=-1&&s.actor!=1)||s.visibleSides<1||s.visibleSides>Both||
                    s.readySides<0||s.readySides>Both||float.IsNaN(s.remainingSeconds)||float.IsInfinity(s.remainingSeconds)||
                    s.remainingSeconds<0||s.remainingSeconds>LocalTurn.Duration||
                    s.phase!="start"&&s.phase!="committed"&&s.phase!="ready"&&s.phase!="waiting"&&s.phase!="revealed"&&s.phase!="draft"&&s.phase!="final"||
                    current&&s.phase!="draft"&&s.phase!="final"||!current&&s.phase=="draft"||
                    s.result!="Pending"&&s.result!="Draw"&&s.result!="LeftWins"&&s.result!="RightWins"||
                    s.phase=="final"&&s.result=="Pending"||s.phase!="final"&&s.result!="Pending"||
                    !string.IsNullOrEmpty(s.resultState)&&s.resultState!="pending"&&s.resultState!="agreed"&&s.resultState!="different"||
                    !ValidHand(s.blueHand)||!ValidHand(s.amberHand)||
                    (s.visibleSides&Blue)==0&&s.blueHand!=null&&s.blueHand.Length!=0||
                    (s.visibleSides&Amber)==0&&s.amberHand!=null&&s.amberHand.Length!=0||
                    doc.mode!="online"&&s.visibleSides!=Both||
                    !SandboxPresets.TryDecode(s.layout,out decoded[i])||
                    decoded[i].EngineVersion!=doc.engineVersion||decoded[i].PhysicsVersion!=doc.physicsVersion)return false;
                foreach(var row in decoded[i].Lanes)
                    if((s.visibleSides&(row.Side<0?Blue:Amber))==0&&(row.Slot!=0||row.Whites.Count!=0))return false;
                previousTurn=s.turn;previousRevision=s.revision;
            }
            archive=new Imported(doc,decoded);
            return true;
        }
    }
}
