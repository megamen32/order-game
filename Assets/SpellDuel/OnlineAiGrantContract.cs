using System;

namespace SpellDuel
{
    [Serializable] internal sealed class OnlineAiGrantIssue
    {
        public bool confirm;
        public int side;
        public string sessionChallenge;
    }

    [Serializable] internal sealed class OnlineAiGrantReply
    {
        public string roomCode,grant;
        public int side;
        public long serverTimeUnixMs,expiresUnixMs;
    }

    [Serializable] internal sealed class OnlineAiGrantRevokeReply
    {
        public bool revoked;
    }

    // These DTOs and checks deliberately do not take the room-host bearer.
    // Copy/share can only use the distinct, expiring guest grant envelope.
    internal static class OnlineAiGrantContract
    {
        internal const int ProofLength=43;
        internal const int MaxGrantSeconds=120;
        private const string Prefix="ORDER-AI-GRANT:";

        internal static bool ProofValid(string proof)
        {
            if(proof==null||proof.Length!=ProofLength)return false;
            foreach(char c in proof)
                if(!(c>='A'&&c<='Z'||c>='a'&&c<='z'||c>='0'&&c<='9'||c=='_'||c=='-'))return false;
            return true;
        }

        private static bool RoomValid(string room)
        {
            if(room==null||room.Length!=10)return false;
            foreach(char c in room)if(!(c>='0'&&c<='9'||c>='A'&&c<='F'))return false;
            return true;
        }

        internal static bool CanInvite(string status,int side,string room)=>status=="waiting"&&side==-1&&RoomValid(room);

        internal static bool TryApplyChallenge(string candidate,ref string current)
        {
            if(!ProofValid(candidate))return false;
            current=candidate;
            return true;
        }

        internal static bool TryIssue(string challenge,out OnlineAiGrantIssue issue)
        {
            issue=null;
            if(!ProofValid(challenge))return false;
            issue=new OnlineAiGrantIssue{confirm=true,side=1,sessionChallenge=challenge};
            return true;
        }

        internal static bool TryShare(OnlineAiGrantReply reply,string room,out string share,out double seconds)
        {
            share=null;seconds=0;
            if(reply==null||!RoomValid(room)||reply.roomCode!=room||reply.side!=1||!ProofValid(reply.grant)||
                reply.serverTimeUnixMs<=0||reply.expiresUnixMs<=reply.serverTimeUnixMs)return false;
            long delta=reply.expiresUnixMs-reply.serverTimeUnixMs;
            if(delta>MaxGrantSeconds*1000L)return false;
            share=Prefix+room+":"+reply.grant;
            seconds=delta/1000.0;
            return true;
        }

        internal static bool ShareValid(string share)=>
            share!=null&&share.Length==Prefix.Length+10+1+ProofLength&&share.StartsWith(Prefix,StringComparison.Ordinal)&&
            share[Prefix.Length+10]==':'&&RoomValid(share.Substring(Prefix.Length,10))&&
            ProofValid(share.Substring(Prefix.Length+11));
    }
}
