using System.Collections.Generic;
using Unity.Mathematics;

namespace SpellDuel
{
    internal enum CardKind { CreateCube, Push, Shrink, Spin, CreateSphere, Grow, Compress, Heavier, Lighter, Split, Pause, Attract, Freeze, Link, RepulseArea, Anchor, Reflect, Repel, Function, Fire, Chill, CreateWater, CreateIce }
    internal enum Modifier { None, AimAtVial, AxisX, AxisY, AxisZ }
    internal readonly struct Card : System.IEquatable<Card>
    {
        public readonly CardKind Kind;
        public readonly Modifier Black;
        public readonly float3 AimOffset;
        public readonly float3 SpawnEuler;
        public readonly float Strength, Duration, Radius;
        public readonly int LinkSlot;
        public readonly bool HasLinkRestLength;
        public readonly float LinkRestLength;
        public readonly SpellFunction Function;
        public const float LinkRestLengthMax=10f;
        public readonly float3 Direction;
        public readonly bool HasDirection;
        public readonly bool HasWaveCenter;
        public readonly float3 WaveCenter;
        public const float DirectionLimit=10f;
        public Card(CardKind kind, Modifier black = Modifier.None, float3 aimOffset = default, float? strength = null,
            float? duration = null, float? radius = null, int linkSlot = -1,float3? direction = null,float? linkRestLength=null,SpellFunction function=null,float3? waveCenter=null,float3? spawnEuler=null)
        {
            Kind = kind; Black = black; Function=kind==CardKind.Function?function:null;
            SpawnEuler=IsCreation(kind)&&spawnEuler.HasValue&&math.all(math.isfinite(spawnEuler.Value))?math.clamp(spawnEuler.Value,-180f,180f):float3.zero;
            var bounds = OffsetLimits(kind);
            AimOffset = math.clamp(aimOffset, -bounds, bounds);
            var range = ParameterRange(kind);
            Strength = math.clamp(strength ?? DefaultParameter(kind), range.Min, range.Max);
            Duration=HasDuration(kind)?math.clamp(duration??1f,.1f,5f):0f;
            Radius=kind==CardKind.RepulseArea?math.clamp(radius??2f,.5f,5f):0f;
            LinkSlot=kind==CardKind.Link?math.clamp(linkSlot,-1,63):-1;
            HasLinkRestLength=kind==CardKind.Link&&linkRestLength.HasValue;
            LinkRestLength=HasLinkRestLength?math.clamp(linkRestLength.Value,0,LinkRestLengthMax):0;
            HasDirection=kind==CardKind.Push&&direction.HasValue;
            Direction=HasDirection?math.clamp(direction.Value,-DirectionLimit,DirectionLimit):float3.zero;
            HasWaveCenter=kind==CardKind.RepulseArea&&waveCenter.HasValue;
            WaveCenter=HasWaveCenter?waveCenter.Value:float3.zero;
        }
        private float3? StoredWaveCenter=>HasWaveCenter?WaveCenter:(float3?)null;
        private float3? StoredDirection=>HasDirection?Direction:(float3?)null;
        private float? StoredLinkRestLength=>HasLinkRestLength?LinkRestLength:(float?)null;
        public float3 DirectionForSide(int side)=>HasDirection?Direction:new float3(-side,0,0);
        public Card WithModifier(Modifier black) => new Card(Kind, black, AimOffset, Strength,Duration,Radius,LinkSlot,StoredDirection,StoredLinkRestLength,Function,StoredWaveCenter,SpawnEuler);
        public Card WithAim(float3 offset, float strength) => new Card(Kind, Black, offset, strength,Duration,Radius,LinkSlot,StoredDirection,StoredLinkRestLength,Function,StoredWaveCenter,SpawnEuler);
        public Card WithEffect(float? duration=null,float? radius=null,int? linkSlot=null) =>
            new Card(Kind,Black,AimOffset,Strength,duration??Duration,radius??Radius,linkSlot??LinkSlot,StoredDirection,StoredLinkRestLength,Function,StoredWaveCenter,SpawnEuler);
        public Card WithDirection(float3? direction)=>new Card(Kind,Black,AimOffset,Strength,Duration,Radius,LinkSlot,direction,StoredLinkRestLength,Function,StoredWaveCenter,SpawnEuler);
        public Card WithLinkRestLength(float? length)=>new Card(Kind,Black,AimOffset,Strength,Duration,Radius,LinkSlot,StoredDirection,length,Function,StoredWaveCenter,SpawnEuler);
        public Card WithWaveCenter(float3 center)=>new Card(Kind,Black,AimOffset,Strength,Duration,Radius,LinkSlot,StoredDirection,StoredLinkRestLength,Function,center,SpawnEuler);
        public Card WithSpawnEuler(float3 euler)=>new Card(Kind,Black,AimOffset,Strength,Duration,Radius,LinkSlot,StoredDirection,StoredLinkRestLength,Function,StoredWaveCenter,euler);
        public bool Equals(Card other)=>Kind==other.Kind&&Black==other.Black&&AimOffset.Equals(other.AimOffset)&&SpawnEuler.Equals(other.SpawnEuler)&&
            Strength==other.Strength&&Duration==other.Duration&&Radius==other.Radius&&LinkSlot==other.LinkSlot&&
            HasDirection==other.HasDirection&&Direction.Equals(other.Direction)&&HasLinkRestLength==other.HasLinkRestLength&&
            LinkRestLength==other.LinkRestLength&&HasWaveCenter==other.HasWaveCenter&&WaveCenter.Equals(other.WaveCenter)&&System.Object.Equals(Function,other.Function);
        public override bool Equals(object other)=>other is Card c&&Equals(c);
        public override int GetHashCode()=>unchecked(((int)Kind*397^(int)Black)*397^(Function?.GetHashCode()??AimOffset.GetHashCode()));
        public static bool IsEffect(CardKind kind) => ((int)kind>=(int)CardKind.Attract&&(int)kind<=(int)CardKind.Repel) || kind is CardKind.Fire or CardKind.Chill;
        public static bool IsPointForce(CardKind kind)=>kind is CardKind.Attract or CardKind.Repel;
        public static bool HasDuration(CardKind kind) => IsEffect(kind)&&kind!=CardKind.RepulseArea;
        public static int EffectTicks(Card card,int tickRate) => HasDuration(card.Kind)?math.max(1,(int)math.round(card.Duration*tickRate)):0;
        public static bool IsCreation(CardKind kind) => kind is CardKind.CreateCube or CardKind.CreateSphere or CardKind.CreateWater or CardKind.CreateIce;
        // Creator coordinates can extend past the table, but target offsets retain the
        // original smaller adjustment range. All points remain above the visible room floor.
        internal static float3 OffsetLimits(CardKind kind) =>
            IsCreation(kind) ? new float3(10f, 3f, 10f) : IsPointForce(kind)?new float3(10f,5f,10f):new float3(3f);
        internal static (float Min, float Max) OffsetRange(CardKind kind, int axis, bool input = false)
        {
            float max = OffsetLimits(kind)[axis];
            // Existing files may contain a negative Y offset; SpawnPoint safely clamps
            // actual height. New interactive creation-height editing still starts at zero.
            return (input && IsCreation(kind) && axis == 1 ? 0f : -max, max);
        }

        public static bool HasMagnitude(CardKind kind) => !IsCreation(kind) && kind is not (CardKind.Split or CardKind.Freeze or CardKind.Anchor or CardKind.Reflect or CardKind.Function);
        public static float DefaultParameter(CardKind kind) => kind switch
        {
            CardKind.Grow => 1.5f,
            CardKind.Shrink or CardKind.Compress or CardKind.Lighter => .5f,
            CardKind.Heavier => 2f,
            CardKind.Attract or CardKind.Repel => 8f,
            CardKind.Link => 12f,
            CardKind.RepulseArea => 5f,
            CardKind.Fire or CardKind.Chill => 2f,
            _ => 1f
        };
        public static (float Min, float Max, float Step) ParameterRange(CardKind kind) => kind switch
        {
            CardKind.Grow => (1f, 2f, .1f),
            CardKind.Shrink or CardKind.Compress => (.25f, 1f, .05f),
            CardKind.Heavier => (1f, 4f, .25f),
            CardKind.Lighter => (.125f, 1f, .125f),
            CardKind.Pause => (1f / ArenaSimulation.TickRate, 5f, .25f),
            CardKind.Spin => (.25f, 3f, .25f),
            CardKind.Push => (0f, 2f, .25f),
            CardKind.Attract or CardKind.Repel => (0f,30f,1f),
            CardKind.Link => (1f,40f,1f),
            CardKind.RepulseArea => (1f,15f,.5f),
            CardKind.Fire or CardKind.Chill => (.25f,4f,.25f),
            _ => (1f, 1f, 1f)
        };
    }

    internal readonly struct Lane
    {
        public readonly int Side, Slot;
        public readonly IReadOnlyList<Card> Whites;
        public Lane(int side, int slot, IReadOnlyList<Card> whites) { Side = side; Slot = slot; Whites = whites; }
    }

    internal enum BodyShape { Box, Sphere, SphereSegment, GlassShard, CorkFragment, WaterDroplet, IceDroplet }

    internal readonly struct BodyState
    {
        public readonly int Id;
        public readonly float3 Position, Velocity, AngularVelocity;
        public readonly quaternion Rotation;
        public readonly float Scale, Mass;
        public readonly float3 Aspect;
        public readonly BodyShape Shape;
        public readonly int CutAxes, PositiveCuts;
        public readonly BodyEffects Effects;
        public readonly MaterialCondition Condition;
        public BodyState(int id, float3 position, float3 velocity, quaternion rotation, float3 angularVelocity = default, float scale = 1f, float mass = 1f, float3? aspect = null, BodyShape shape = BodyShape.Box, int cutAxes = 0, int positiveCuts = 0, BodyEffects effects = default, MaterialCondition? condition = null)
        {
            Effects=effects; Condition=condition??MaterialCondition.Intact;
            Id = id; Position = position; Velocity = velocity; AngularVelocity = angularVelocity; Rotation = rotation; Scale = scale; Mass = mass; Aspect = aspect ?? new float3(1f); Shape = shape; CutAxes = cutAxes; PositiveCuts = positiveCuts;
        }

        public BodyState With(int? id = null, float3? position = null, float3? velocity = null,
            quaternion? rotation = null, float3? angular = null, float? scale = null, float? mass = null,
            float3? aspect = null, BodyShape? shape = null, int? cutAxes = null, int? positiveCuts = null, BodyEffects? effects = null, MaterialCondition? condition = null) => new BodyState(id ?? Id, position ?? Position,
                velocity ?? Velocity, rotation ?? Rotation, angular ?? AngularVelocity, scale ?? Scale,
                mass ?? Mass, aspect ?? Aspect, shape ?? Shape, cutAxes ?? CutAxes, positiveCuts ?? PositiveCuts,effects??Effects,condition??Condition);
    }


    internal enum RoundVerdict { Pending, LeftWins, RightWins }

    internal static class RoundPlayback
    {
        public static int Frame(int elapsedTicks, int frameCount, bool finalPass)
        {
            if (frameCount <= 1) return 0;
            int ticks = System.Math.Max(0, elapsedTicks);
            return finalPass ? System.Math.Min(ticks, frameCount - 1) : ticks % frameCount;
        }

        // Until a simultaneous-break rule is chosen, only a single broken vial settles the duel.
        public static RoundVerdict Verdict(int brokenVials) => brokenVials switch
        {
            1 => RoundVerdict.RightWins,
            2 => RoundVerdict.LeftWins,
            _ => RoundVerdict.Pending
        };
    }

    internal readonly struct SpellContext
    {
        public readonly int Side, Slot, ObjectId, MaxPieces;
        public readonly bool AimAtVial;
        public readonly int Axis;
        public readonly float3 AimOffset,Direction;
        public readonly float Strength;
        public SpellContext(int side, int slot, bool aimAtVial = false, int axis = 0,
            float3 aimOffset = default, float strength = 1f,float3? direction=null,int maxPieces=SpellModel.MaxRootFragments)
        {
            Side = side; Slot = slot; ObjectId = side < 0 ? 2 * slot : 2 * slot + 1; AimAtVial = aimAtVial; Axis = axis;
            AimOffset = aimOffset; Strength = strength;Direction=direction??new float3(-side,0,0);
            MaxPieces=maxPieces;
        }
        public SpellContext WithAim() => new SpellContext(Side, Slot, true, Axis, AimOffset, Strength,Direction,MaxPieces);
        public SpellContext WithAxis(int axis) => new SpellContext(Side, Slot, AimAtVial, axis, AimOffset, Strength,Direction,MaxPieces);
        public SpellContext WithPush(Card card) => new SpellContext(Side, Slot, AimAtVial, Axis, card.AimOffset, card.Strength,card.DirectionForSide(Side),MaxPieces);
    }

    // White cards are rules over a lane's object; a black card transforms a rule.
    internal delegate IReadOnlyList<BodyState> SpellRule(SpellContext context, IReadOnlyList<BodyState> current);

    internal static class SpellModel
    {
        public const int MaxRootFragments=128,MaxSideBodies=256,MaxSpellBodies=512;
        public const float MinimumSplitDimension=.05f;
        public static bool CanInsert(IReadOnlyList<Card> row, Card card, int ignoreIndex = -1)
        {
            var next=new List<Card>(row.Count+1);
            for(int i=0;i<row.Count;i++)if(i!=ignoreIndex)next.Add(row[i]);
            next.Add(card);
            return SpellFunctions.ValidRow(next);
        }

        private static void ValidateCreators(IReadOnlyList<Card> row)
        {
            if(!SpellFunctions.ValidRow(row))
                throw new System.ArgumentException("Invalid or excessive spell composition: one initial object per row.");
        }
        // An editable opening demonstration. Two lanes act independently while the
        // pauses split the nine-card attack into visible physical stages.
        public static Lane[] DemoLanes() => new[]
        {
            new Lane(-1, 0, new[]
            {
                new Card(CardKind.CreateCube, aimOffset: new float3(0, 0, .15f)),
                new Card(CardKind.Grow, strength: 1.3f),
                new Card(CardKind.Heavier, strength: 3f),
                new Card(CardKind.Pause, strength: .25f),
                new Card(CardKind.Spin, strength: .25f)
            }),
            new Lane(-1, 1, new[]
            {
                new Card(CardKind.CreateSphere, aimOffset: new float3(0, .35f, .60f)),
                new Card(CardKind.Grow, strength: 1.25f),
                new Card(CardKind.Pause, strength: .25f),
                new Card(CardKind.Spin, strength: .6f),
                new Card(CardKind.Compress, Modifier.AxisY, strength: .75f),
                new Card(CardKind.Pause, strength: .5f),
                new Card(CardKind.Spin, strength: .4f),
                new Card(CardKind.Push, Modifier.AimAtVial, aimOffset: new float3(0, .15f, .12f))
            }),
            new Lane(1, 0, new[]
            {
                new Card(CardKind.CreateCube, aimOffset: new float3(0, 0, -.35f)),
                new Card(CardKind.Grow, strength: 1.3f),
                new Card(CardKind.Heavier, strength: 3.5f)
            }),
            new Lane(1, 1, new[]
            {
                new Card(CardKind.CreateSphere, aimOffset: new float3(0, .35f, -.15f)),
                new Card(CardKind.Grow, strength: 1.25f),
                new Card(CardKind.Split, Modifier.AxisZ),
                new Card(CardKind.Pause, strength: .5f),
                new Card(CardKind.Spin, strength: .6f),
                new Card(CardKind.Compress, Modifier.AxisY, strength: .75f),
                new Card(CardKind.Pause, strength: .5f),
                new Card(CardKind.Heavier, strength: 2f),
                new Card(CardKind.Push, Modifier.AimAtVial, aimOffset: new float3(0, .15f, -.15f))
            })
        };

        // Pause lengths are integer simulation ticks at the execution boundary.
        public static int PauseTicks(Card card, int ticksPerSecond) =>
            card.Kind == CardKind.Pause ? math.max(1, (int)math.round(ticksPerSecond * card.Strength)) :
            card.Kind==CardKind.Function?SpellFunctions.WaitTicks(card,ticksPerSecond):0;

        public enum CardPhase { Future, Executed, Action, Waiting }
        public readonly struct CardTiming
        {
            public readonly CardPhase Phase;
            public readonly float Progress;
            public CardTiming(CardPhase phase, float progress = 0f)
            {
                Phase = phase;
                Progress = progress;
            }
        }

        // Half-open wait intervals match the scheduler: the following batch acts
        // at the wait's end tick. A presentation flash is optional, never used by scrubbing.
        public static CardTiming TimingAt(Card card, int start, int tick, int ticksPerSecond,
            int actionFlashTicks = 0)
        {
            if (tick < start) return new CardTiming(CardPhase.Future);
            int wait = card.Kind==CardKind.Function?SpellFunctions.VisibleTicks(card,ticksPerSecond):math.max(PauseTicks(card, ticksPerSecond),Card.EffectTicks(card,ticksPerSecond));
            if (wait > 0)
                return tick < start + wait
                    ? new CardTiming(CardPhase.Waiting, (tick - start) / (float)wait)
                    : new CardTiming(CardPhase.Executed, 1f);
            return tick - start <= actionFlashTicks
                ? new CardTiming(CardPhase.Action, 1f)
                : new CardTiming(CardPhase.Executed, 1f);
        }

        public static (int Start, int End) ScheduledCardInterval(IReadOnlyList<Card> row, int index, int ticksPerSecond)
        {
            if (index < 0 || index >= row.Count) return (-1, -1);
            int start = 0;
            for (int i = 0; i < index; i++) start += PauseTicks(row[i], ticksPerSecond);
            return (start, start + (row[index].Kind==CardKind.Function?SpellFunctions.VisibleTicks(row[index],ticksPerSecond):math.max(PauseTicks(row[index], ticksPerSecond),Card.EffectTicks(row[index],ticksPerSecond))));
        }

        public static int ScheduledEndTick(IReadOnlyList<Card> row, int ticksPerSecond)
        {
            int end = 0;
            foreach (var card in row) end += PauseTicks(card, ticksPerSecond);
            return end;
        }

        public static Card[] WaitUntil(IReadOnlyList<Card> row, int targetTick, int ticksPerSecond)
        {
            int pending = math.max(0, targetTick - ScheduledEndTick(row, ticksPerSecond));
            var waits = new List<Card>();
            int maximum = math.max(1, (int)math.round(Card.ParameterRange(CardKind.Pause).Max * ticksPerSecond));
            while (pending > 0)
            {
                int ticks = math.min(maximum, pending);
                waits.Add(new Card(CardKind.Pause, strength: ticks / (float)ticksPerSecond));
                pending -= ticks;
            }
            return waits.ToArray();
        }

        public static int VialId(int side) => side < 0 ? -2 : -1;
        public const float PedestalHeight = 1.35f;
        public static float3 Vial(int side) => new float3(side * 4f, PedestalGeometry.SupportHeight + .34f, 0);
        public static bool IsLeftObject(int id) => (id & 1) == 0;

        public static SpellRule Then(SpellRule first, SpellRule second) =>
            (context, current) => second(context, first(context, current));


        public const float BaseSize = .84f;
        private const int FragmentBit = 1 << 22;
        internal static int RootId(int id) => id < 0 ? id : id & (FragmentBit - 1);

        private static SpellRule Map(System.Func<SpellContext, BodyState, BodyState> effect) =>
            (context, current) =>
            {
                var result = new BodyState[current.Count];
                for (int i = 0; i < result.Length; i++) result[i] = effect(context, current[i]);
                return result;
            };

        // A lane's placement is stable as more lanes are added. Fill the nearest columns,
        // then use higher rows rather than spawning many bodies at exactly the same point.
        internal static float3 SpawnPoint(SpellContext context, float3 offset = default)
        {
            int column = context.Slot / 4 % 5;
            float x = column switch { 0 => 1.65f, 1 => 2.8f, 2 => 5.2f, 3 => 6.35f, _ => 7.30f };
            float z = (context.Slot % 4) switch { 0 => 0f, 1 => 1.5f, 2 => -1.5f, _ => 2.85f };
            var result = new float3(context.Side * x, .42f + context.Slot / 20 * .94f, z) + offset;
            result.y = math.max(.42f, result.y);
            // Creating at the far edge of one's own half is legal, but neither a
            // legacy save nor a numeric offset can place a body on the opposing half.
            result.x = context.Side * math.max(BaseSize*.5f+.01f, context.Side*result.x);
            return result;
        }

        internal static (float Min,float Max) CreatorOffsetRange(SpellContext context,int axis)
        {
            var bounds=Card.OffsetRange(CardKind.CreateCube,axis,input:true);
            if(axis!=0) return bounds;
            float baseX=SpawnPoint(context).x, boundary=context.Side*(BaseSize*.5f+.01f);
            return context.Side<0 ? (bounds.Min,math.min(bounds.Max,boundary-baseX)) :
                (math.max(bounds.Min,boundary-baseX),bounds.Max);
        }

        // Save format remains lane-relative. The inspector exposes the actual physical
        // centre in arena world coordinates, not the offset stored on the card.
        internal static (float Min,float Max) CreatorWorldRange(SpellContext context,int axis)
        {
            float anchor=SpawnPoint(context)[axis];
            var bounds=CreatorOffsetRange(context,axis);
            if(axis==1)
                return (math.max(.42f,anchor-Card.OffsetLimits(CardKind.CreateCube).y),anchor+bounds.Max);
            return (anchor+bounds.Min,anchor+bounds.Max);
        }

        internal static float3 CreatorWorldOffset(SpellContext context,float3 world)
        {
            var anchor=SpawnPoint(context);
            for(int axis=0;axis<3;axis++)
            {
                var bounds=CreatorWorldRange(context,axis);
                world[axis]=math.clamp(world[axis],bounds.Min,bounds.Max);
            }
            return world-anchor;
        }

        internal static float3 WaveEmitterCenter(SpellContext context,Card card)
        {
            var anchor=SpawnPoint(context);
            if(!card.HasWaveCenter||!math.all(math.isfinite(card.WaveCenter)))return anchor;
            return SpawnPoint(context,CreatorWorldOffset(context,card.WaveCenter));
        }
        internal static bool ValidWaveCenter(SpellContext context,Card card)
        {
            if(!card.HasWaveCenter)return true;
            return math.all(math.isfinite(card.WaveCenter))&&math.distance(card.WaveCenter,WaveEmitterCenter(context,card))<.0001f;
        }

        internal static quaternion CreatorRotation(Card card)=>math.all(card.SpawnEuler==float3.zero)?quaternion.identity:quaternion.EulerZXY(math.radians(card.SpawnEuler));
        private static float3 CreatorHalfExtents(Card card)
        {
            if(card.Kind is CardKind.CreateWater or CardKind.CreateIce)return new float3(WaterPhysics.InitialHalfExtent);
            if(card.Kind!=CardKind.CreateCube)return new float3(BaseSize*.5f);
            var r=new float3x3(CreatorRotation(card));
            return (math.abs(r.c0)+math.abs(r.c1)+math.abs(r.c2))*(BaseSize*.5f);
        }
        internal static float3 CreatorPoint(SpellContext context,Card card,float3 offset)
        {
            var point=SpawnPoint(context,offset);
            var half=CreatorHalfExtents(card);
            point.x=context.Side*math.max(half.x+.01f,context.Side*point.x);
            point.y=math.max(half.y,point.y);
            return point;
        }
        internal static (float Min,float Max) CreatorRotationWorldRange(SpellContext context,Card card,int axis)
        {
            var bounds=CreatorWorldRange(context,axis);var half=CreatorHalfExtents(card);
            if(axis==0)return context.Side<0?(bounds.Min,math.min(bounds.Max,-half.x-.01f)):(math.max(bounds.Min,half.x+.01f),bounds.Max);
            if(axis==1)return (math.max(bounds.Min,half.y),bounds.Max);
            return bounds;
        }
        internal static float3 CreatorRotationWorldOffset(SpellContext context,Card card,float3 point)
        {
            for(int axis=0;axis<3;axis++){var b=CreatorRotationWorldRange(context,card,axis);point[axis]=math.clamp(point[axis],b.Min,b.Max);}
            return point-SpawnPoint(context);
        }
        private static SpellRule Create(BodyShape shape, Card card) => (context, current) =>
            current.Count != 0 || context.MaxPieces<=0 ? current : new[]
            {
                new BodyState(context.ObjectId, CreatorPoint(context,card,card.AimOffset),
                    float3.zero, CreatorRotation(card), shape: shape)
            };

        private static SpellRule CreateFluid(BodyShape shape,Card card)=>(context,current)=>
        {
            if(current.Count!=0||context.MaxPieces<=0)return current;
            int count=context.MaxPieces>=WaterPhysics.InitialCount?WaterPhysics.InitialCount:1;
            var bodies=new BodyState[count];
            var center=CreatorPoint(context,card,card.AimOffset);
            var rotation=CreatorRotation(card);
            float scale=WaterPhysics.ScaleForCount(count);
            var condition=shape==BodyShape.IceDroplet?
                new MaterialCondition(-1.75f,1f):MaterialCondition.Intact;
            for(int i=0;i<count;i++)
            {
                int id=i==0?context.ObjectId:context.ObjectId|((i+1)*FragmentBit);
                bodies[i]=new BodyState(id,center+math.rotate(rotation,WaterPhysics.Offset(i,count)),
                    float3.zero,rotation,scale:scale,mass:math.rcp(count),shape:shape,condition:condition);
            }
            return bodies;
        };

        // Editor-only suggestion for a single free-moving game piece. The existing
        // Push rules, power, and historical AimAtVial cards are never changed by it.
        internal static bool TryResolvePushVector(Card card, BodyState before, float3 target,
            out Card resolved, int maxTicks = ArenaSimulation.TickRate * ArenaSimulation.ReplaySeconds)
        {
            resolved=card;
            if(card.Kind!=CardKind.Push || card.Strength<=0f || before.Mass<=0f ||
                !math.isfinite(card.Strength) || !math.isfinite(before.Mass) ||
                !math.all(math.isfinite(before.Position)) || !math.all(math.isfinite(before.Velocity)) ||
                !math.all(math.isfinite(target)) || WaterPhysics.IsDroplet(before.Shape) || before.CutAxes!=0)
                return false;
            float3 delta=target-before.Position;
            float budget=11f*card.Strength;
            if(math.lengthsq(delta)<1e-8f || maxTicks<=0)return false;
            // Look for a free-motion suggestion at the same fixed game power. A
            // collision, other spell or later target motion can still change play.
            float3 Correction(float t)=>(delta/t+new float3(0,4.905f*t,0)-before.Velocity)*before.Mass;
            float Error(float t)=>math.length(Correction(t))-budget;
            float prevT=1f/ArenaSimulation.TickRate;
            float prev=Error(prevT);
            int limit=math.min(maxTicks,ArenaSimulation.TickRate*ArenaSimulation.ReplaySeconds);
            for(int i=1;i<=limit;i++)
            {
                float t=(float)i/ArenaSimulation.TickRate;
                float error=Error(t);
                if(!math.isfinite(error))return false;
                bool near=math.abs(error)<=1e-5f;
                if(near || (i>1 && (prev<0f)!=(error<0f)))
                {
                    float a=prevT,b=t;
                    if(!near)
                    {
                        for(int step=0;step<24;step++)
                        {
                            float mid=(a+b)*.5f;
                            if((Error(mid)<0f)==(prev<0f))a=mid;else b=mid;
                        }
                        t=(a+b)*.5f;
                    }
                    float3 direction=math.normalizesafe(Correction(t));
                    if(!math.all(math.isfinite(direction)) || math.lengthsq(direction)<.99f)return false;
                    resolved=card.WithModifier(Modifier.None).WithAim(float3.zero,card.Strength).WithDirection(direction);
                    return true;
                }
                prev=error;prevT=t;
            }
            return false;
        }

        private static BodyState Push(SpellContext context, BodyState cube)
        {
            if(context.Strength<=0f)return cube;
            // Keep the established aimed trajectory for ordinary strengths. Below
            // .25, scale a finite reference impulse instead of solving a ballistic
            // flight with a vanishing horizontal velocity.
            float reference=context.AimAtVial?math.max(.25f,context.Strength):context.Strength;
            float pushSpeed = 11f * reference;
            var direction = context.AimAtVial?new float3(-context.Side,0,0):math.normalizesafe(context.Direction);
            if(!context.AimAtVial&&math.lengthsq(direction)==0)return cube;
            var impulse = direction * pushSpeed;
            if (context.AimAtVial)
            {
                var delta = Vial(-context.Side) + context.AimOffset - cube.Position;
                var flat = new float3(delta.x, 0, delta.z);
                var travel = math.max(.12f, math.length(flat) / pushSpeed);
                impulse = math.normalizesafe(flat, direction) * pushSpeed;
                impulse.y = delta.y / travel + 4.905f * travel;
            }
            return cube.With(velocity: cube.Velocity + impulse * (context.Strength/reference) / cube.Mass);
        }

        private static SpellRule PushGroup(Card card)=>(context,current)=>
        {
            float totalFluidMass=0f;
            foreach(var body in current)if(WaterPhysics.IsDroplet(body.Shape))totalFluidMass+=body.Mass;
            if(totalFluidMass<=0f)return Map((ctx,body)=>Push(ctx.WithPush(card),body))(context,current);
            var result=new BodyState[current.Count];
            for(int i=0;i<current.Count;i++)
            {
                var body=current[i];
                result[i]=WaterPhysics.IsDroplet(body.Shape)?
                    Push(context.WithPush(card),body.With(mass:totalFluidMass)).With(mass:body.Mass):
                    Push(context.WithPush(card),body);
            }
            return result;
        };

        // A body on the arena needs enough initial angular speed to turn visibly
        // before friction arrests it. The card still acts once, not as a motor.
        private static BodyState Spin(SpellContext context, BodyState body) =>
            body.With(angular: body.AngularVelocity + new float3(4, context.Side * 18f, 0) * context.Strength);

        private static BodyState Compress(SpellContext context, BodyState body)
        {
            var aspect = body.Aspect;
            aspect[context.Axis] = math.max(.25f, aspect[context.Axis] * context.Strength);
            return Resize(body, body.With(aspect: aspect));
        }

        // Change geometry without injecting an impulse from initial overlap with the tabletop.
        private static BodyState Resize(BodyState before, BodyState after)
        {
            float oldBottom = before.Position.y - LowerExtent(before);
            float newBottom = after.Position.y - LowerExtent(after);
            if (math.abs(before.Position.x) > ArenaSimulation.FloorSize.x * .5f ||
                math.abs(before.Position.z - ArenaSimulation.FloorCenter.z) > ArenaSimulation.FloorSize.z * .5f ||
                oldBottom < -.05f) return after;
            float correction = oldBottom <= .025f ? oldBottom - newBottom : math.max(0f, -newBottom);
            return after.With(position: after.Position + new float3(0, correction, 0));
        }

        private static float LowerExtent(BodyState body)
        {
            var half = body.Aspect * (BaseSize * body.Scale * .5f);
            var up = math.rotate(math.inverse(body.Rotation), new float3(0, 1, 0));
            if (body.Shape == BodyShape.Box) return math.dot(math.abs(up), half);
            if (body.Shape == BodyShape.Sphere || WaterPhysics.IsDroplet(body.Shape)) return math.length(up * half);
            float bottom = float.PositiveInfinity;
            var (vertices, _) = RoundGeometry.SphereSection(body.CutAxes, body.PositiveCuts, cap: false);
            foreach (var vertex in vertices) bottom = math.min(bottom, math.dot(up, vertex * half * 2f));
            return -bottom;
        }

        // Lanes advance independently. A pause schedules subsequent cards exactly one second later.
        // Each batch retains card order inside its lane.
        public static SortedDictionary<int, List<Lane>> Schedule(IReadOnlyList<Lane> lanes, int ticksPerSecond)
        {
            var schedule = new SortedDictionary<int, List<Lane>>();
            foreach (var lane in lanes)
            {
                ValidateCreators(lane.Whites);
                int tick = 0;
                var batch = new List<Card>();
                foreach (var card in SpellFunctions.Expand(lane.Whites))
                {
                    if (card.Kind != CardKind.Pause) { batch.Add(card); continue; }
                    Flush();
                    tick += PauseTicks(card, ticksPerSecond);
                }
                Flush();
                void Flush()
                {
                    if (batch.Count == 0) return;
                    if (!schedule.TryGetValue(tick, out var group)) schedule[tick] = group = new List<Lane>();
                    group.Add(new Lane(lane.Side, lane.Slot, batch.ToArray()));
                    batch.Clear();
                }
            }
            return schedule;
        }

        private static IReadOnlyList<BodyState> Split(SpellContext context, IReadOnlyList<BodyState> current)
        {
            int axis = context.Axis;
            int cut = 1 << axis;
            int capacity=math.max(0,context.MaxPieces-current.Count);
            var result = new List<BodyState>(current.Count + math.min(current.Count,capacity));
            foreach (var body in current)
            {
                int path = body.Id / FragmentBit;
                if (path == 0) path = 1;
                // Fluid particles already separate and regroup physically;
                // do not reinterpret a liquid particle as a stone sphere segment.
                if(WaterPhysics.IsDroplet(body.Shape)){result.Add(body);continue;}
                bool sphere = body.Shape != BodyShape.Box;
                // A cube's next piece is limited by physical dimensions and
                // body budgets, not by a three-cut rule. Sphere geometry still
                // supports only its three distinct centred orthogonal planes.
                // path<256 ensures both generated int IDs remain positive.
                float3 childSize=body.Aspect*(BaseSize*body.Scale);
                childSize[axis]*=.5f;
                if(capacity<=0||path>=256||(sphere?(body.CutAxes&cut)!=0:math.cmin(childSize)<MinimumSplitDimension))
                {
                    result.Add(body);
                    continue;
                }
                capacity--;
                var localOffset = float3.zero;
                float half = body.Mass * .5f;
                var aspect = body.Aspect;
                if (sphere)
                    localOffset[axis] = .004f;
                else
                {
                    localOffset[axis] = BaseSize * body.Scale * aspect[axis] * .25f + .004f;
                    aspect[axis] *= .5f;
                }
                var offset = math.rotate(body.Rotation, localOffset);
                int id = RootId(body.Id) | ((path * 2) * FragmentBit);
                var shape = sphere ? BodyShape.SphereSegment : body.Shape;
                int axes = sphere ? body.CutAxes | cut : 0;
                var negative=body.With(id: id, position: body.Position - offset, mass: half,
                    aspect: aspect, shape: shape, cutAxes: axes, positiveCuts: body.PositiveCuts & ~cut);
                var positive=body.With(id: id | FragmentBit, position: body.Position + offset, mass: half,
                    aspect: aspect, shape: shape, cutAxes: axes, positiveCuts: body.PositiveCuts | cut);
                // Velocity is the parent's world COM velocity, but angular velocity
                // is expressed in body coordinates. Children retain angular velocity
                // and inherit the parent's rigid-point velocity at each actual COM.
                // No separation impulse is introduced: the common correction only
                // cancels any tiny mass-centre discretization error in the convex hull.
                if(math.lengthsq(body.AngularVelocity)>1e-12f)
                {
                    float3 parentCenter=ArenaSimulation.WorldCenterOfMass(body);
                    float3 omega=math.rotate(body.Rotation,body.AngularVelocity);
                    float3 vn=body.Velocity+math.cross(omega,ArenaSimulation.WorldCenterOfMass(negative)-parentCenter);
                    float3 vp=body.Velocity+math.cross(omega,ArenaSimulation.WorldCenterOfMass(positive)-parentCenter);
                    float3 correction=body.Velocity-(vn+vp)*.5f;
                    negative=negative.With(velocity:vn+correction);
                    positive=positive.With(velocity:vp+correction);
                }
                if(body.Effects.HoldUntil>0&&body.Effects.RestoreMotion&&math.lengthsq(body.Effects.SavedAngular)>1e-12f)
                {
                    var effect=body.Effects;
                    float3 parent=ArenaSimulation.WorldCenterOfMass(body);
                    float3 omega=math.rotate(body.Rotation,effect.SavedAngular);
                    float3 vn=effect.SavedVelocity+math.cross(omega,ArenaSimulation.WorldCenterOfMass(negative)-parent);
                    float3 vp=effect.SavedVelocity+math.cross(omega,ArenaSimulation.WorldCenterOfMass(positive)-parent);
                    float3 correction=effect.SavedVelocity-(vn+vp)*.5f;
                    var en=effect;var ep=effect;en.SavedVelocity=vn+correction;ep.SavedVelocity=vp+correction;
                    negative=negative.With(effects:en);positive=positive.With(effects:ep);
                }
                result.Add(negative);
                result.Add(positive);
            }
            return result;
        }

        public static SpellRule Compile(IReadOnlyList<Card> cards)
        {
            ValidateCreators(cards);
            SpellRule chain = (_, current) => current;
            foreach (var card in SpellFunctions.Expand(cards))
            {
                SpellRule action = card.Kind switch
                {
                    CardKind.CreateCube => Create(BodyShape.Box, card),
                    CardKind.CreateSphere => Create(BodyShape.Sphere, card),
                    CardKind.CreateWater => CreateFluid(BodyShape.WaterDroplet,card),
                    CardKind.CreateIce => CreateFluid(BodyShape.IceDroplet,card),
                    CardKind.Push => PushGroup(card),
                    CardKind.Shrink => Map((_, b) => Resize(b, b.With(scale: math.max(.25f, b.Scale * card.Strength)))),
                    CardKind.Grow => Map((_, b) => Resize(b, b.With(scale: math.min(2f, b.Scale * card.Strength)))),
                    CardKind.Heavier => Map((_, b) => b.With(mass: math.min(8f, b.Mass * card.Strength))),
                    CardKind.Lighter => Map((_, b) => b.With(mass: math.max(.125f, b.Mass * card.Strength))),
                    CardKind.Compress => Map((context, body) => Compress(context.WithPush(card), body)),
                    CardKind.Split => Split,
                    CardKind.Spin => Map((context, body) => Spin(context.WithPush(card), body)),
                    // Timed effects require the arena tick and cross-row state. Their
                    // activation is performed by ArenaEffects.ApplyBatch.
                    CardKind.Pause or CardKind.Attract or CardKind.Repel or CardKind.Freeze or CardKind.Link or CardKind.RepulseArea or CardKind.Anchor or CardKind.Reflect or CardKind.Fire or CardKind.Chill => (_,current)=>current,
                    _ => throw new System.ArgumentException("Unknown white card.")
                };
                var captured = action;
                action = card.Black switch
                {
                    Modifier.None => action,
                    Modifier.AimAtVial when card.Kind == CardKind.Push =>
                        (context, current) => captured(context.WithAim(), current),
                    Modifier.AxisX or Modifier.AxisY or Modifier.AxisZ when card.Kind is CardKind.Compress or CardKind.Split =>
                        (context, current) => captured(context.WithAxis((int)card.Black - (int)Modifier.AxisX), current),
                    _ => throw new System.ArgumentException("Modifier does not apply to this white card.")
                };
                chain = Then(chain, action);
            }
            return chain;
        }

        public static BodyState[] Compose(IReadOnlyList<BodyState> snapshot, IReadOnlyList<Lane> lanes)
        {
            var bodies = new SortedDictionary<int, BodyState>();
            foreach (var body in snapshot) bodies.Add(body.Id, body);
            foreach (var lane in lanes)
            {
                var key = new SpellContext(lane.Side, lane.Slot);
                var current = new List<BodyState>();
                int others=0,ownOthers=0;
                foreach (var body in bodies.Values)
                {
                    if (RootId(body.Id)==key.ObjectId) current.Add(body);
                    else if(body.Id>=0){others++;if(IsLeftObject(body.Id)==(lane.Side<0))ownOthers++;}
                }
                var context=new SpellContext(lane.Side,lane.Slot,maxPieces:math.clamp(math.min(MaxSpellBodies-others,MaxSideBodies-ownOthers),0,MaxRootFragments));
                var next = Compile(lane.Whites)(context, current);
                foreach (var body in current) bodies.Remove(body.Id);
                foreach (var body in next) bodies.Add(body.Id, body);
            }
            var result = new BodyState[bodies.Count];
            bodies.Values.CopyTo(result, 0);
            return result;
        }
    }
}
