using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Mathematics;
using UnityEngine;

namespace SpellDuel
{
    internal static class SandboxPresets
    {
        internal const int Version = 1, MaxBytes = 2 * 1024 * 1024;
        internal const string LastSession = "last-session.json";
        internal static string EngineVersion=>Application.unityVersion;
#if UNITY_7000_0_OR_NEWER
        internal const string PhysicsVersion="7.0.0";
#else
        internal const string PhysicsVersion="6.7.0";
#endif
        internal static bool IsDifferentPhysics(Scenario scenario)=>
            string.IsNullOrEmpty(scenario.EngineVersion)||scenario.EngineVersion!=EngineVersion||
            scenario.PhysicsVersion!=PhysicsVersion;
        [Serializable] private sealed class Document
        {
            public int version;
            public string title,engineVersion,physicsVersion;
            public int tick;
            public bool hasLoopRegion;
            public int loopInTick,loopOutTick;
            public Row[] rows;
        }
        [Serializable] private sealed class Row
        {
            public int[] identity;
            public Value[] cards;
        }
        [Serializable] private class CardValue
        {
            public string kind, modifier;
            public float[] parameters;
            public int pauseTicks;
            public float duration,radius;
            public int linkSlot;
            public bool hasLinkRestLength;
            public float linkRestLength;
            public float[] direction;
            public float[] spawnEuler;
            public bool hasWaveCenter;
            public float[] waveCenter;
            public string functionName;
            public int repeat;
        }
        [Serializable] private sealed class Value : CardValue
        {
            public FunctionNode[] functionNodes;
        }
        [Serializable] private sealed class FunctionNode : CardValue
        {
            public int parent;
        }
        internal sealed class Scenario
        {
            internal readonly string Title;
            internal readonly Lane[] Lanes;
            internal readonly int Tick;
            internal readonly string EngineVersion,PhysicsVersion;
            internal readonly int LoopInTick,LoopOutTick;
            internal Scenario(string title,Lane[] lanes,int tick,string engineVersion=null,string physicsVersion=null,int loopInTick=-1,int loopOutTick=-1)
            {Title=title;Lanes=lanes;Tick=tick;EngineVersion=engineVersion;PhysicsVersion=physicsVersion;LoopInTick=loopInTick;LoopOutTick=loopOutTick;}
        }

        internal static string Encode(Scenario scenario,bool prettyPrint=true)
        {
            var rows = new Row[scenario.Lanes.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                var lane = scenario.Lanes[i];
                rows[i] = new Row { identity = new[] { lane.Side, lane.Slot },
                    cards = lane.Whites.Select(EncodeCard).ToArray() };
            }
            return JsonUtility.ToJson(new Document
            {
                version = Version, title = scenario.Title, rows = rows, tick = scenario.Tick,
                engineVersion=EngineVersion,physicsVersion=PhysicsVersion,
                hasLoopRegion=scenario.LoopInTick>=0||scenario.LoopOutTick>=0,loopInTick=scenario.LoopInTick,loopOutTick=scenario.LoopOutTick
            }, prettyPrint);
        }

        private static void FillCard(CardValue value,Card card)
        {
            value.kind=card.Kind.ToString();value.modifier=card.Black.ToString();
            value.parameters=new[]{card.AimOffset.x,card.AimOffset.y,card.AimOffset.z,card.Strength};
            value.pauseTicks=SpellModel.PauseTicks(card,ArenaSimulation.TickRate);
            value.duration=card.Duration;value.radius=card.Radius;value.linkSlot=card.LinkSlot;
            value.hasLinkRestLength=card.HasLinkRestLength;value.linkRestLength=card.LinkRestLength;
            value.hasWaveCenter=card.HasWaveCenter;
            value.waveCenter=card.HasWaveCenter?new[]{card.WaveCenter.x,card.WaveCenter.y,card.WaveCenter.z}:Array.Empty<float>();
            value.spawnEuler=Card.IsCreation(card.Kind)&&math.any(card.SpawnEuler!=float3.zero)?new[]{card.SpawnEuler.x,card.SpawnEuler.y,card.SpawnEuler.z}:Array.Empty<float>();
            value.direction=card.HasDirection?new[]{card.Direction.x,card.Direction.y,card.Direction.z}:Array.Empty<float>();
            if(card.Function!=null){value.functionName=card.Function.Name;value.repeat=card.Function.Repeat;}
        }
        private static Value EncodeCard(Card card)
        {
            var value=new Value();FillCard(value,card);
            if(card.Function!=null)
            {
                var nodes=new List<FunctionNode>();
                void Visit(Card node,int parent)
                {
                    int index=nodes.Count;var row=new FunctionNode{parent=parent};FillCard(row,node);nodes.Add(row);
                    if(node.Function!=null)foreach(var child in node.Function.Body)Visit(child,index);
                }
                foreach(var item in card.Function.Body)Visit(item,-1);
                value.functionNodes=nodes.ToArray();
            }
            return value;
        }

        internal static bool TryDecode(string json, out Scenario scenario, bool requireBothSides = true)
        {
            scenario = null;
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxBytes) return false;
            Document doc;
            try { doc = JsonUtility.FromJson<Document>(json); }
            catch (Exception) { return false; }
            if (doc == null || doc.version != Version || string.IsNullOrWhiteSpace(doc.title) ||
                doc.title.Length > 80 || doc.tick < 0 || doc.tick > ArenaSimulation.MaxRecordedTick ||
                doc.rows == null || doc.rows.Length < (requireBothSides ? 2 : 1) || doc.rows.Length > 128) return false;
            var rows = new Lane[doc.rows.Length];
            var slots = new[] { new HashSet<int>(), new HashSet<int>() };
            int totalCards = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = doc.rows[i];
                if (row?.identity == null || row.identity.Length != 2 || row.cards == null ||
                    row.cards.Length > 128 || (totalCards += row.cards.Length) > 1024) return false;
                int side = row.identity[0], slot = row.identity[1];
                if (side != -1 && side != 1 || slot < 0 || slot >= 64 ||
                    !slots[side < 0 ? 0 : 1].Add(slot)) return false;
                var cards = new List<Card>(row.cards.Length);
                foreach(var value in row.cards)
                {
                    if(!DecodeCard(value,side,slot,out var card)||!SpellModel.CanInsert(cards,card))return false;
                    cards.Add(card);
                }
                rows[i] = new Lane(side, slot, cards.ToArray());
            }
            // Physical IDs remain stable while rows may appear in any display order.
            foreach (var side in slots)
            {
                if (requireBothSides && side.Count == 0) return false;
                for (int slot = 0; slot < side.Count; slot++) if (!side.Contains(slot)) return false;
            }
            if(!SpellFunctions.ValidLayout(rows))return false;
            if(doc.hasLoopRegion&&(doc.loopInTick< -1||doc.loopOutTick< -1||
                doc.loopInTick>ArenaSimulation.MaxRecordedTick||doc.loopOutTick>ArenaSimulation.MaxRecordedTick||
                doc.loopInTick>=0&&doc.loopOutTick>=0&&doc.loopOutTick<=doc.loopInTick))return false;
            scenario = new Scenario(doc.title,rows,doc.tick,doc.engineVersion,doc.physicsVersion,
                doc.hasLoopRegion?doc.loopInTick:-1,doc.hasLoopRegion?doc.loopOutTick:-1);
            return true;
        }

        private static bool DecodeCard(Value value,int side,int slot,out Card card)
        {
            card=default;
            if(value==null)return false;
            var nodes=value.functionNodes??Array.Empty<FunctionNode>();
            if(nodes.Length>SpellFunctions.MaxExpandedRow)return false;
            if(value.kind!="Function")return nodes.Length==0&&DecodeValue(value,side,slot,null,out card);
            if(nodes.Length==0)return false;
            var children=new List<int>[nodes.Length+1];
            for(int i=0;i<children.Length;i++)children[i]=new List<int>();
            for(int i=0;i<nodes.Length;i++)
            {
                var node=nodes[i];
                if(node==null||node.parent< -1||node.parent>=i||
                    node.parent>=0&&nodes[node.parent].kind!="Function")return false;
                children[node.parent+1].Add(i);
            }
            bool Build(int index,int depth,out Card result)
            {
                result=default;
                if(depth>SpellFunctions.MaxDepth)return false;
                var node=nodes[index];
                var direct=new List<Card>();
                foreach(int child in children[index+1])
                {if(!Build(child,depth+1,out var built))return false;direct.Add(built);}
                return DecodeValue(node,side,slot,direct,out result);
            }
            var body=new List<Card>();
            foreach(int i in children[0]){if(!Build(i,1,out var child))return false;body.Add(child);}
            return DecodeValue(value,side,slot,body,out card);
        }
        private static bool DecodeValue(CardValue value,int side,int slot,IReadOnlyList<Card> children,out Card card)
        {
            card=default;
            if(value?.parameters==null||value.parameters.Length!=4||
                !Enum.TryParse<CardKind>(value.kind,out var kind)||kind.ToString()!=value.kind||!Enum.IsDefined(typeof(CardKind),kind)||
                !Enum.TryParse<Modifier>(value.modifier,out var modifier)||modifier.ToString()!=value.modifier||
                !Enum.IsDefined(typeof(Modifier),modifier)||!ValidModifier(kind,modifier)||
                value.parameters.Any(p=>float.IsNaN(p)||float.IsInfinity(p)))return false;
            var p=value.parameters;
            if(kind==CardKind.Function)
            {
                if(modifier!=Modifier.None||p[0]!=0||p[1]!=0||p[2]!=0||p[3]!=1||
                    value.duration!=0||value.radius!=0||value.linkSlot!=-1||value.hasLinkRestLength||
                    (value.direction?.Length??0)!=0||(value.spawnEuler?.Length??0)!=0||value.hasWaveCenter||(value.waveCenter?.Length??0)!=0||!SpellFunctions.TryMake(value.functionName,children,value.repeat,out card))
                    return false;
                return SpellModel.PauseTicks(card,ArenaSimulation.TickRate)==value.pauseTicks;
            }
            if((children?.Count??0)!=0||!string.IsNullOrEmpty(value.functionName)||value.repeat!=0)return false;
            // Migrate the development-era signed force in memory only.
            if(kind==CardKind.Attract&&p[3]<0&&p[3]>=-30f)
            {kind=CardKind.Repel;p=(float[])p.Clone();p[3]=-p[3];}
            var range=Card.ParameterRange(kind);
            for(int axis=0;axis<3;axis++)
            {
                var bounds=Card.OffsetRange(kind,axis);
                if(p[axis]<bounds.Min||p[axis]>bounds.Max)return false;
            }
            if(p[3]<range.Min||p[3]>range.Max||
                float.IsNaN(value.duration)||float.IsInfinity(value.duration)||float.IsNaN(value.radius)||float.IsInfinity(value.radius))return false;
            if(Card.HasDuration(kind)&&(value.duration<.1f||value.duration>5f))return false;
            if(kind==CardKind.RepulseArea&&(value.radius<.5f||value.radius>5f))return false;
            if(kind==CardKind.Link&&(value.linkSlot< -1||value.linkSlot>=64||value.linkSlot==slot))return false;
            if(float.IsNaN(value.linkRestLength)||float.IsInfinity(value.linkRestLength)||
                value.hasLinkRestLength&&(kind!=CardKind.Link||value.linkRestLength<0||value.linkRestLength>Card.LinkRestLengthMax))return false;
            float3? direction=null;
            if(value.direction!=null&&value.direction.Length>0)
            {
                if(kind!=CardKind.Push||value.direction.Length!=3||value.direction.Any(v=>float.IsNaN(v)||float.IsInfinity(v)||
                    v< -Card.DirectionLimit||v>Card.DirectionLimit))return false;
                direction=new float3(value.direction[0],value.direction[1],value.direction[2]);
            }
            float3? waveCenter=null;
            if(value.hasWaveCenter)
            {
                if(kind!=CardKind.RepulseArea||value.waveCenter?.Length!=3||value.waveCenter.Any(v=>float.IsNaN(v)||float.IsInfinity(v)))return false;
                waveCenter=new float3(value.waveCenter[0],value.waveCenter[1],value.waveCenter[2]);
            }
            else if((value.waveCenter?.Length??0)!=0)return false;
            float3? euler=null;
            if((value.spawnEuler?.Length??0)!=0)
            {
                if(!Card.IsCreation(kind)||value.spawnEuler.Length!=3||value.spawnEuler.Any(v=>!float.IsFinite(v)||v < -180f||v>180f))return false;
                euler=new float3(value.spawnEuler[0],value.spawnEuler[1],value.spawnEuler[2]);
            }
            card=new Card(kind,modifier,new float3(p[0],p[1],p[2]),p[3],value.duration,value.radius,
                kind==CardKind.Link?value.linkSlot:-1,direction,value.hasLinkRestLength?value.linkRestLength:(float?)null,waveCenter:waveCenter,spawnEuler:euler);
            if(!SpellModel.ValidWaveCenter(new SpellContext(side,slot),card))return false;
            return SpellModel.PauseTicks(card,ArenaSimulation.TickRate)==value.pauseTicks;
        }

        private static bool ValidModifier(CardKind kind, Modifier modifier) =>
            modifier == Modifier.None || (kind == CardKind.Push && modifier == Modifier.AimAtVial) ||
            ((kind == CardKind.Compress || kind == CardKind.Split) &&
             modifier is Modifier.AxisX or Modifier.AxisY or Modifier.AxisZ);

        internal static bool TryRead(string file, out Scenario scenario)
        {
            scenario = null;
            try
            {
                if (!File.Exists(file) || new FileInfo(file).Length > MaxBytes) return false;
                return TryDecode(File.ReadAllText(file, Encoding.UTF8), out scenario);
            }
            catch (Exception) { return false; }
        }

        // Staging file is on the same filesystem; existing named scenarios are never replaced.
        internal static void Write(string file, Scenario scenario, bool replace)
        {
            string json = Encode(scenario);
            if (!TryDecode(json, out _)) throw new InvalidDataException("Invalid scenario.");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (replace && File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
