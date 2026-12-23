using System;
using System.Collections.Generic;
using System.Linq;

namespace SpellDuel
{
    // Named functions are immutable values. A copied function is a snapshot, not
    // a pointer to globally mutable code. A finite nested tree cannot self-reference.
    internal sealed class SpellFunction : IEquatable<SpellFunction>
    {
        public readonly string Name;
        public readonly IReadOnlyList<Card> Body;
        public readonly int Repeat;
        internal SpellFunction(string name,IReadOnlyList<Card> body,int repeat)
        {Name=name;Body=Array.AsReadOnly(body.ToArray());Repeat=repeat;}
        public bool Equals(SpellFunction other)=>other!=null&&Name==other.Name&&Repeat==other.Repeat&&Body.SequenceEqual(other.Body);
        public override bool Equals(object obj)=>obj is SpellFunction other&&Equals(other);
        public override int GetHashCode()=>unchecked(Name.GetHashCode()*397^Repeat);
    }

    internal static class SpellFunctions
    {
        public const int MaxRepeat=8,MaxDepth=3,MaxExpandedRow=128,MaxExpandedLayout=1024,MaxName=24;
        internal static bool TryMake(string name,IReadOnlyList<Card> body,int repeat,out Card card)
        {
            card=default;name=name?.Trim();
            if(string.IsNullOrEmpty(name)||name.Length>MaxName||name.Any(char.IsControl)||body==null||body.Count==0||
                body.Count>MaxExpandedRow||repeat<0||repeat>MaxRepeat)return false;
            if(LiteralCount(body)>MaxExpandedRow)return false;
            var candidate=new Card(CardKind.Function,function:new SpellFunction(name,body,repeat));
            if(!TryExpand(new[]{candidate},out _))return false;
            card=candidate;return true;
        }
        internal static Card Make(string name,IReadOnlyList<Card> body,int repeat=1)=>
            TryMake(name,body,repeat,out var value)?value:throw new ArgumentException("Invalid function definition.");

        private static int LiteralCount(IReadOnlyList<Card> body)
        {
            int total=0;
            foreach(var card in body)
            {
                total++;
                if(card.Function!=null)total+=LiteralCount(card.Function.Body);
                if(total>MaxExpandedRow)return total;
            }
            return total;
        }
        internal static bool TryExpand(IReadOnlyList<Card> row,out Card[] expanded)
        {
            var result=new List<Card>();
            expanded=null;
            if(row==null||row.Count>MaxExpandedRow)return false;
            foreach(var card in row)if(!Append(card,0,result))return false;
            expanded=result.ToArray();return true;
        }
        private static bool Append(Card card,int depth,List<Card> output)
        {
            if(card.Kind!=CardKind.Function)
            {
                if(card.Function!=null||output.Count>=MaxExpandedRow)return false;
                output.Add(card);return true;
            }
            var f=card.Function;
            if(f==null||depth>=MaxDepth||f.Repeat<0||f.Repeat>MaxRepeat||string.IsNullOrWhiteSpace(f.Name)||
                f.Name.Length>MaxName||f.Body.Count<1||f.Body.Count>MaxExpandedRow)return false;
            // Even repeat zero validates its function body, then returns identity.
            var one=new List<Card>();
            foreach(var child in f.Body)if(!Append(child,depth+1,one))return false;
            if(one.Count*f.Repeat>MaxExpandedRow-output.Count)return false;
            Repeat(one,f.Repeat,output);return true;
        }
        // repeat(0) = identity; repeat(n) = f composed with repeat(n-1).
        // Flattened values are passed to the one authoritative physical scheduler.
        private static void Repeat(IReadOnlyList<Card> one,int n,List<Card> output)
        {if(n==0)return;output.AddRange(one);Repeat(one,n-1,output);}
        internal static Card[] Expand(IReadOnlyList<Card> row)=>
            TryExpand(row,out var result)?result:throw new ArgumentException("Function depth or expanded-card budget exceeded.");
        internal static bool ValidRow(IReadOnlyList<Card> row)=>
            TryExpand(row,out var result)&&result.Count(c=>Card.IsCreation(c.Kind))<=1;
        internal static bool ValidLayout(IReadOnlyList<Lane> rows)
        {
            int total=0;
            foreach(var row in rows)
            {
                if(!TryExpand(row.Whites,out var leaves)||leaves.Count(c=>Card.IsCreation(c.Kind))>1||
                    (total+=leaves.Length)>MaxExpandedLayout)return false;
            }
            return true;
        }
        internal static bool ContainsCreator(Card card)=>TryExpand(new[]{card},out var leaves)&&leaves.Any(c=>Card.IsCreation(c.Kind));
        internal static int CountKind(Card card,CardKind kind)=>Expand(new[]{card}).Count(c=>c.Kind==kind);
        internal static int WaitTicks(Card card,int hz)
        {
            int ticks=0;
            foreach(var c in Expand(new[]{card}))ticks+=SpellModel.PauseTicks(c,hz);
            return ticks;
        }
        internal static int VisibleTicks(Card card,int hz)
        {
            int ticks=0,end=0;
            foreach(var c in Expand(new[]{card}))
            {
                end=Math.Max(end,ticks+Card.EffectTicks(c,hz));
                ticks+=SpellModel.PauseTicks(c,hz);
            }
            return Math.Max(end,ticks);
        }
    }
}
