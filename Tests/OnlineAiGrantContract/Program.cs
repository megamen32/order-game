using System;
using System.Text.Json;
using SpellDuel;

internal static class Program
{
    private static void Require(bool condition,string note)
    { if(!condition)throw new Exception(note); }
    private static void Main()
    {
        string room="ABC123DEF0",proof=new string('A',43);
        Require(OnlineAiGrantContract.CanInvite("waiting",-1,room),"ordinary host can invite");
        Require(!OnlineAiGrantContract.CanInvite("waiting",1,room)&&!OnlineAiGrantContract.CanInvite("planning",-1,room)&&!OnlineAiGrantContract.CanInvite("waiting",-1,"BAD"),"guest, nonwaiting, wrong room cannot invite");
        Require(OnlineAiGrantContract.TryIssue(proof,out var req)&&req.confirm&&req.side==1&&req.sessionChallenge==proof,"explicit consent request contains guest scope");
        Require(!OnlineAiGrantContract.TryIssue("  "+proof,out _)&&!OnlineAiGrantContract.TryIssue(proof+"\n",out _)&&!OnlineAiGrantContract.TryIssue(new string('Я',43),out _),"reject malformed session challenges");
        string current="";
        Require(OnlineAiGrantContract.TryApplyChallenge(proof,ref current)&&current==proof,"browser-native input accepts only a valid challenge");
        Require(!OnlineAiGrantContract.TryApplyChallenge(null,ref current)&&current==proof&&!OnlineAiGrantContract.TryApplyChallenge(proof+"\n",ref current)&&current==proof,"cancelled or malformed browser input preserves the current challenge");
        var json=JsonSerializer.Serialize(req,new JsonSerializerOptions{IncludeFields=true});
        using var doc=JsonDocument.Parse(json);
        Require(doc.RootElement.GetProperty("confirm").GetBoolean()&&doc.RootElement.GetProperty("side").GetInt32()==1&&!doc.RootElement.TryGetProperty("token",out _),"serialized request has no bearer");
        var reply=new OnlineAiGrantReply{roomCode=room,grant=proof,side=1,serverTimeUnixMs=10000,expiresUnixMs=130000};
        Require(OnlineAiGrantContract.TryShare(reply,room,out var share,out var seconds)&&share=="ORDER-AI-GRANT:"+room+":"+proof&&seconds==120,"exact grant-only share envelope and server-relative expiry");
        Require(!OnlineAiGrantContract.TryShare(reply,"ABC123DEF1",out _,out _),"wrong room rejected");
        reply.side=-1;Require(!OnlineAiGrantContract.TryShare(reply,room,out _,out _),"wrong seat rejected");reply.side=1;
        reply.expiresUnixMs=10000;Require(!OnlineAiGrantContract.TryShare(reply,room,out _,out _),"expired rejected");
        reply.expiresUnixMs=130001;Require(!OnlineAiGrantContract.TryShare(reply,room,out _,out _),"overlong grant rejected");
        reply.expiresUnixMs=130000;reply.grant=proof+"\n";Require(!OnlineAiGrantContract.TryShare(reply,room,out _,out _),"malformed grant rejected");
        Require(!OnlineAiGrantContract.ShareValid(proof)&&!OnlineAiGrantContract.ShareValid(share+"\n")&&OnlineAiGrantContract.ShareValid(share),"clipboard only allows exact envelope");
        Console.WriteLine("ORDER_AI_GRANT_CONTRACT_OK 14 checks");
    }
}
