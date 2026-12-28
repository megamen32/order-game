using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace SpellDuel
{
    internal static class MatchArchiveSmoke
    {
        private static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
        public static void Run()
        {
            var blue=new Lane(-1,0,new[]{new Card(CardKind.CreateCube),new Card(CardKind.Pause,strength:.5f),new Card(CardKind.Push,strength:1.75f)});
            var hidden=new Lane(1,0,new[]{new Card(CardKind.CreateIce),new Card(CardKind.Chill,duration:3.5f)});
            var rows=new[]{blue,hidden};
            var own=MatchArchive.Snapshot("committed",1,2,-1,MatchArchive.Blue,MatchArchive.Blue,20,rows,100,10,110);
            var final=MatchArchive.Snapshot("final",1,3,1,MatchArchive.Both,MatchArchive.Both,0,rows,220,-1,-1,result:"LeftWins");
            var document=new MatchArchive.Document{mode="online",history=new[]{own},current=final};
            string json=MatchArchive.Encode(document);
            Require(json.Length<8192,"Small two-step archive must not contain physics frames");
            Require(MatchArchive.TryDecode(json,out var imported)&&imported.Scenarios.Length==2&&
                imported.Scenarios[0].Lanes.Single(l=>l.Side==1).Whites.Count==0&&
                imported.Scenarios[0].Tick==100&&imported.Scenarios[0].LoopInTick==10&&imported.Scenarios[0].LoopOutTick==110&&
                DuelPrototype.SameLanes(imported.Scenarios[1].Lanes,rows)&&imported.File.current.result=="LeftWins",
                "Hidden cards absent until reveal; timing, cards and outcome round trip");
            Require(!MatchArchive.TryDecode("{",out _)&&!MatchArchive.TryDecode(json.Replace("\"version\":1","\"version\":99"),out _),
                "Malformed and unsupported files rejected");
            own.visibleSides=MatchArchive.Amber; // blue now marked hidden but encoded blue cards remain
            Require(!MatchArchive.TryDecode(JsonUtility.ToJson(document),out _),"Reject contradictory hidden-card payload");
            string folder=Path.Combine(Path.GetTempPath(),"order-match-smoke-"+Guid.NewGuid().ToString("N"));
            var root=new GameObject("Order archive smoke");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                Require(arena.VerifyMatchArchiveCapture(folder),"Live capture, chronology, export isolation, import backup and hidden PvP fixture");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                if(Directory.Exists(folder))Directory.Delete(folder,true);
            }
            Debug.Log("ORDER_MATCH_ARCHIVE_OK");
        }
    }
}
