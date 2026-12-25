using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace SpellDuel
{
    internal static class AiTurnExchange
    {
        internal const int Version=1, MaxRows=8, MaxCardsPerRow=32, MaxCards=128;
        internal const string RequestFile="request.json", ResponseFile="response.json", StatusFile="status.json";

        [Serializable] internal sealed class CardRule
        {
            public string kind;
            public string[] modifiers;
            public float strengthMin,strengthMax,durationMin,durationMax,radiusMin,radiusMax;
            public bool ownLinkSlot,waveWorldCenter;
            public float linkRestLengthMax;
            public float directionLimit,spawnEulerLimit;
            public int functionDepthMax,functionRepeatMax,functionNodesMax;
            public float[] offsetMin,offsetMax;
        }
        [Serializable] internal sealed class Request
        {
            public int version=Version,turnNumber,activeSide,maxRows=MaxRows,maxCardsPerRow=MaxCardsPerRow,maxCards=MaxCards;
            public float remainingSeconds;
            public string turnId,status,deadlineUtc,scenarioJson;
            public string engineVersion=SandboxPresets.EngineVersion,physicsVersion=SandboxPresets.PhysicsVersion;
            public CardRule[] allowedCards;
        }
        [Serializable] internal sealed class Response
        {
            public int version,side;
            public string turnId,ownScenarioJson;
        }
        [Serializable] internal sealed class Status
        {
            public int version=Version;
            public string turnId,status,message;
        }

        internal static Request MakeRequest(string token,int turn,int side,float remaining,string state,Lane[] lanes)
        {
            var request=new Request{turnId=token,turnNumber=turn,activeSide=side,remainingSeconds=remaining,
                deadlineUtc=DateTime.UtcNow.AddSeconds(Math.Max(0,remaining)).ToString("O"),status=state};
            if(state!="waiting")return request;
            request.scenarioJson=SandboxPresets.Encode(new SandboxPresets.Scenario("Видимая дуэль",lanes,0));
            request.allowedCards=Enum.GetValues(typeof(CardKind)).Cast<CardKind>().Select(kind=>
            {
                var range=Card.ParameterRange(kind);
                var limits=Card.OffsetLimits(kind);
                return new CardRule{kind=kind.ToString(),strengthMin=range.Min,strengthMax=range.Max,
                    durationMin=Card.HasDuration(kind)?.1f:0f,durationMax=Card.HasDuration(kind)?5f:0f,
                    radiusMin=kind==CardKind.RepulseArea?.5f:0f,radiusMax=kind==CardKind.RepulseArea?5f:0f,
                    functionDepthMax=kind==CardKind.Function?SpellFunctions.MaxDepth:0,functionRepeatMax=kind==CardKind.Function?SpellFunctions.MaxRepeat:0,
                    functionNodesMax=kind==CardKind.Function?SpellFunctions.MaxExpandedRow:0,ownLinkSlot=kind==CardKind.Link,waveWorldCenter=kind==CardKind.RepulseArea,linkRestLengthMax=kind==CardKind.Link?Card.LinkRestLengthMax:0,directionLimit=kind==CardKind.Push?Card.DirectionLimit:0f,spawnEulerLimit=Card.IsCreation(kind)?180f:0f,
                    offsetMin=new[]{-limits.x,Card.IsCreation(kind)?0f:-limits.y,-limits.z},
                    offsetMax=new[]{limits.x,limits.y,limits.z},
                    modifiers=kind==CardKind.Push?new[]{"None","AimAtVial"}:
                        kind is CardKind.Split or CardKind.Compress?new[]{"None","AxisX","AxisY","AxisZ"}:new[]{"None"}};
            }).ToArray();
            return request;
        }

        internal static bool TryApply(string json,string expectedTurn,int expectedSide,IReadOnlyList<Lane> visible,
            out Lane[] merged,out string reason)
        {
            merged=null;
            reason="Неверный ответ ИИ.";
            if(string.IsNullOrWhiteSpace(json)||json.Length>SandboxPresets.MaxBytes)return false;
            Response response;
            try{response=JsonUtility.FromJson<Response>(json);}catch(Exception){return false;}
            if(response==null||response.version!=Version||response.turnId!=expectedTurn||string.IsNullOrEmpty(expectedTurn)||
                response.side!=expectedSide||(expectedSide!=-1&&expectedSide!=1))
            {reason="Ответ относится к другому ходу или стороне.";return false;}
            if(!SandboxPresets.TryDecode(response.ownScenarioJson,out var own,requireBothSides:false)||
                own.Lanes.Length>MaxRows||own.Lanes.Sum(l=>SpellFunctions.Expand(l.Whites).Length)>MaxCards)
            {reason="Неверная или слишком большая раскладка.";return false;}
            foreach(var lane in own.Lanes)
            {
                if(lane.Side!=expectedSide||SpellFunctions.Expand(lane.Whites).Length>MaxCardsPerRow)
                {reason="Можно изменять только собственные ряды.";return false;}
                var context=new SpellContext(lane.Side,lane.Slot);
                foreach(var card in SpellFunctions.Expand(lane.Whites))
                {
                    if(!Card.IsCreation(card.Kind))continue;
                    for(int axis=0;axis<3;axis++)
                    {
                        var bounds=SpellModel.CreatorOffsetRange(context,axis);
                        if(card.AimOffset[axis]<bounds.Min-.0001f||card.AimOffset[axis]>bounds.Max+.0001f)
                        {reason="Создание вне собственной половины или допустимых координат.";return false;}
                    }
                }
            }
            // Only own rows come from the response; opponent rows are copied from the authoritative board.
            var result=new List<Lane>();
            for(int side=-1;side<=1;side+=2)
            {
                var source=side==expectedSide?own.Lanes:visible;
                foreach(var lane in source)
                    if(lane.Side==side)result.Add(new Lane(lane.Side,lane.Slot,lane.Whites.ToArray()));
            }
            if(!SpellFunctions.ValidLayout(result)){reason="Общий лимит развёрнутых карт.";return false;}
            merged=result.ToArray();
            reason="";
            return true;
        }

        internal static void WriteAtomic(string path,string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temp,json,new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }

    internal sealed partial class DuelPrototype
    {
        private bool aiMode;
        private float nextAiPoll;
        private DateTime lastResponseWrite;
        private string aiTestFolder;
        private string AiFolder=>aiTestFolder??Path.Combine(Application.persistentDataPath,"OrderSandbox","AITurn");

        private void PublishAiTurn(string state=null)
        {
            if(builtinAi){ResetBuiltinAi();return;}
            if(!aiMode && state!="inactive")return;
            try
            {
                var request=AiTurnExchange.MakeRequest(turnToken,localTurn.Number,
                    localTurn.Side==0?-1:1,localTurn.Remaining,state??(localTurn.Side==1?"waiting":"human_turn"),Lanes());
                AiTurnExchange.WriteAtomic(Path.Combine(AiFolder,AiTurnExchange.RequestFile),JsonUtility.ToJson(request,true));
                if(request.status=="waiting")
                {
                    nextAiPoll=0;
                    string oldResponse=Path.Combine(AiFolder,AiTurnExchange.ResponseFile);
                    lastResponseWrite=File.Exists(oldResponse)?File.GetLastWriteTimeUtc(oldResponse):DateTime.MinValue;
                    WriteAiStatus("waiting","Ожидание локального ИИ.");
                }
            }
            catch(Exception ex){Debug.LogWarning("Order AI exchange: "+ex.GetType().Name);}
        }

        private void WriteAiStatus(string status,string message)
        {
            try
            {
                AiTurnExchange.WriteAtomic(Path.Combine(AiFolder,AiTurnExchange.StatusFile),
                    JsonUtility.ToJson(new AiTurnExchange.Status{turnId=turnToken,status=status,message=message},true));
            }
            catch(Exception ex){Debug.LogWarning("Order AI status: "+ex.GetType().Name);}
        }

        private bool PollAiResponse()
        {
            if(!aiMode||localTurn.Side!=1||Time.unscaledTime<nextAiPoll)return false;
            nextAiPoll=Time.unscaledTime+.25f;
            string file=Path.Combine(AiFolder,AiTurnExchange.ResponseFile);
            try
            {
                if(!File.Exists(file))return false;
                DateTime written=File.GetLastWriteTimeUtc(file);
                if(written==lastResponseWrite)return false;
                lastResponseWrite=written;
                if(new FileInfo(file).Length>SandboxPresets.MaxBytes)
                {WriteAiStatus("rejected","Ответ слишком большой.");return false;}
                if(!AiTurnExchange.TryApply(File.ReadAllText(file),turnToken,1,Lanes(),out var merged,out var reason))
                {WriteAiStatus("rejected",reason);return false;}
                // Valid response has already been checked against the exact live turn.
                loadingPreset=true;
                try{ApplySavedRows(merged);Refresh();}
                finally{loadingPreset=false;}
                WriteAiStatus("accepted","Ход ИИ принят.");
                HandoffTurn(localTurn.Next());
                return true;
            }
            catch(Exception ex){Debug.LogWarning("Order AI response: "+ex.GetType().Name);return false;}
        }

        internal bool VerifyAiTurnContract(string testFolder)
        {
            aiTestFolder=testFolder;
            var original=Lanes();
            try
            {
                StartHotseat(artificial:true,externalAi:true);
                int human=sideLanes[0][0];
                if(!InsertAt(human,0,new Card(CardKind.CreateCube)))return false;
                EndLocalTurn();
                string requestPath=Path.Combine(AiFolder,AiTurnExchange.RequestFile);
                var request=JsonUtility.FromJson<AiTurnExchange.Request>(File.ReadAllText(requestPath));
                if(request.status!="waiting"||request.activeSide!=1||request.turnId!=turnToken||
                    !SandboxPresets.TryDecode(request.scenarioJson,out var visible)||visible.Lanes[0].Whites.Count!=1||
                    CanEditLane(sideLanes[1][0]))return false;
                var proposed=new[]{new Lane(1,0,new[]{new Card(CardKind.CreateSphere),new Card(CardKind.Push,Modifier.AimAtVial)})};
                string own=SandboxPresets.Encode(new SandboxPresets.Scenario("Opponent",proposed,0));
                var response=new AiTurnExchange.Response{version=1,side=1,turnId="wrong",ownScenarioJson=own};
                string file=Path.Combine(AiFolder,AiTurnExchange.ResponseFile);
                AiTurnExchange.WriteAtomic(file,JsonUtility.ToJson(response));
                if(PollAiResponse()||localTurn.Side!=1||cards[sideLanes[1][0]].Count!=0)return false;
                response.turnId=turnToken;
                // Both players' data in a response is rejected; it is not a full-board import.
                response.ownScenarioJson=request.scenarioJson;
                if(AiTurnExchange.TryApply(JsonUtility.ToJson(response),turnToken,1,Lanes(),out _,out _))return false;
                response.ownScenarioJson=SandboxPresets.Encode(new SandboxPresets.Scenario("Illegal",new[]{
                    new Lane(1,0,new[]{new Card(CardKind.CreateCube,aimOffset:new Unity.Mathematics.float3(-10,0,0))})},0));
                if(AiTurnExchange.TryApply(JsonUtility.ToJson(response),turnToken,1,Lanes(),out _,out _))return false;
                response.ownScenarioJson=own;
                AiTurnExchange.WriteAtomic(file,JsonUtility.ToJson(response));
                nextAiPoll=0;lastResponseWrite=DateTime.MinValue;
                if(!PollAiResponse()||localTurn.Side!=0||localTurn.Number!=3||
                    cards[sideLanes[0][0]].Count!=1||cards[sideLanes[0][0]][0].Kind!=CardKind.CreateCube||
                    cards[sideLanes[1][0]].Count!=2||PollAiResponse())return false;
                ReturnToSandbox();
                return SameLanes(original,Lanes());
            }
            finally
            {
                if(hotseatMode)ReturnToSandbox();
                aiTestFolder=null;
            }
        }

        private void EndAiExchange()
        {
            if(aiMode)PublishAiTurn("inactive");
            builtinAi=false;
            ResetBuiltinAi();
        }
    }
}
