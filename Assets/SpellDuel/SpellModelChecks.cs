using System;
using Unity.Mathematics;

namespace SpellDuel
{
    internal static class SpellModelChecks
    {
        internal static void Run()
        {
            PlannedPushChecks();
            Require(RoundPlayback.Frame(7, 5, false) == 2 && RoundPlayback.Frame(7, 5, true) == 4,
                "An uncounted loop wraps; the final pass stops on the last frame of the same result.");
            Require(RoundPlayback.Verdict(1) == RoundVerdict.RightWins &&
                    RoundPlayback.Verdict(2) == RoundVerdict.LeftWins &&
                    RoundPlayback.Verdict(0) == RoundVerdict.Pending &&
                    RoundPlayback.Verdict(3) == RoundVerdict.Pending,
                "Only the final outcome matters. There is no score.");
            var create = new Card(CardKind.CreateCube);
            var push = new Card(CardKind.Push);
            var aimed = new Card(CardKind.Push, Modifier.AimAtVial);
            var context = new SpellContext(1, 1);
            var original = new BodyState(context.ObjectId, new Unity.Mathematics.float3(2f, .42f, 1.5f),
                Unity.Mathematics.float3.zero, Unity.Mathematics.quaternion.identity);
            var shelf = new[] { original };
            var plain = new Lane(1, 1, new[] { push });
            var after = SpellModel.Compose(shelf, new[] { plain });
            Require(shelf[0].Velocity.Equals(Unity.Mathematics.float3.zero),
                "A spell must not edit a saved arena snapshot.");
            Require(after[0].Velocity.x < 0 && after[0].Velocity.z == 0,
                "Plain push selects the lane's existing object and applies forward velocity.");

            var relaid = new[] { create, push };
            var savedSpell = SpellModel.Compile(relaid);
            relaid[1] = aimed;
            var saved = savedSpell(context, Array.Empty<BodyState>())[0];
            var modified = SpellModel.Compile(relaid)(context, Array.Empty<BodyState>())[0];
            Require(saved.Id == modified.Id && saved.Position.Equals(modified.Position),
                "A black card must not rebind the lane target.");
            Require(saved.Velocity.z == 0 && modified.Velocity.z < 0,
                "Saved spell is a reusable value; replacing a card produces a different rule.");

            var mixed = SpellModel.Compile(new[] { create, aimed, push })(context, Array.Empty<BodyState>())[0];
            Require(mixed.Velocity.z.Equals(modified.Velocity.z) && mixed.Velocity.x < modified.Velocity.x,
                "A black card changes only its own white card, not the next push.");
            var shrink = new Card(CardKind.Shrink);
            var spin = new Card(CardKind.Spin);
            var altered = SpellModel.Compile(new[] { create, shrink, spin })(context, Array.Empty<BodyState>())[0];
            Require(altered.Scale == .5f && altered.AngularVelocity.y != 0,
                "Size and spin must be explicit inputs to the same physics, not render-only effects.");
            var shifted = create.WithAim(new Unity.Mathematics.float3(.5f, 1f, -.75f), 1f);
            var spawned = SpellModel.Compile(new[] { shifted })(context, Array.Empty<BodyState>())[0];
            var at = SpellModel.SpawnPoint(context, shifted.AimOffset);
            Require(spawned.Position.Equals(at) && at.y > 1f &&
                SpellModel.SpawnPoint(context, new Unity.Mathematics.float3(0, -3f, 0)).y == .42f,
                "Creation offsets preserve positive altitude and never spawn below the tabletop.");
            var customSphere = new Card(CardKind.CreateSphere).WithAim(shifted.AimOffset, 1f);
            Require(SpellModel.Compile(new[] { customSphere })(context, Array.Empty<BodyState>())[0].Position.Equals(at),
                "Both shapes use the same immutable spawn offsets.");

            BodyState Apply(Card card) => SpellModel.Compile(new[] { create, card })(context, Array.Empty<BodyState>())[0];
            Require(Math.Abs(Apply(new Card(CardKind.Grow, strength: 1.8f)).Scale - 1.8f) < .001f &&
                    Math.Abs(Apply(new Card(CardKind.Shrink, strength: .75f)).Scale - .75f) < .001f &&
                    Math.Abs(Apply(new Card(CardKind.Compress, Modifier.AxisZ, strength: .75f)).Aspect.z - .75f) < .001f,
                "Geometry parameters change the specified size or axis multiplier.");
            Require(Apply(new Card(CardKind.Heavier, strength: 3f)).Mass == 3f &&
                    Apply(new Card(CardKind.Lighter, strength: .25f)).Mass == .25f,
                "Mass parameters preserve independent immutable mass multipliers.");
            var twiceSpin = Apply(new Card(CardKind.Spin, strength: 2f));
            var baseSpin = Apply(new Card(CardKind.Spin));
            Require(twiceSpin.AngularVelocity.Equals(baseSpin.AngularVelocity * 2f),
                "Spin's parameter scales its own initial angular impulse.");
            var variableWait = SpellModel.Schedule(new[]
            {
                new Lane(1, 0, new[] { create, new Card(CardKind.Pause, strength: .5f), push,
                    new Card(CardKind.Pause, strength: 1.5f), spin }),
                new Lane(-1, 0, new[] { create, push })
            }, 120);
            Require(variableWait.ContainsKey(0) && variableWait.ContainsKey(60) && variableWait.ContainsKey(240) &&
                    variableWait[0].Count == 2 && variableWait[60][0].Whites[0].Kind == CardKind.Push &&
                    variableWait[240][0].Whites[0].Kind == CardKind.Spin,
                "Configurable waits accumulate per lane, with no delay elsewhere.");
            Require(new Card(CardKind.Split, strength: 4f).Strength == 1f,
                "Split is a central cut and has no invented magnitude.");
            var otherLane = new Lane(-1, 0, new[] { create });
            var independent = SpellModel.Compose(shelf, new[] { plain, otherLane });
            Require(independent.Length == 2 && independent[0].Id != independent[1].Id,
                "Independent lanes must keep distinct object identities.");

            var splitX = new Card(CardKind.Split, Modifier.AxisX);
            var splitY = new Card(CardKind.Split, Modifier.AxisY);
            var splitZ = new Card(CardKind.Split, Modifier.AxisZ);
            var halves = SpellModel.Compile(new[] { create, splitX })(context, Array.Empty<BodyState>());
            Require(halves.Count == 2 && halves[0].Aspect.x == .5f && halves[0].Aspect.y == 1f,
                "One X cut creates two half-width boxes.");
            var split = SpellModel.Compile(new[] { create, splitX, splitY })(context, Array.Empty<BodyState>());
            Require(split.Count == 4, "An X cut followed by a Y cut must produce four pieces.");
            var seen = new System.Collections.Generic.HashSet<int>();
            int lower = 0;
            foreach (var part in split)
            {
                Require(seen.Add(part.Id) && part.Mass == .25f && part.Aspect.x == .5f &&
                        part.Aspect.y == .5f && part.Aspect.z == 1f,
                    "The four parts must have unique IDs, quarter mass and the correct box proportions.");
                if (part.Position.y < .42f) lower++;
            }
            Require(lower == 2, "The cross cut has two lower and two upper pieces.");
            var eight = SpellModel.Compile(new[] { create, splitX, splitY, splitZ })(context, Array.Empty<BodyState>());
            Require(eight.Count == 8 && eight[0].Mass == .125f && eight[0].Aspect.z == .5f,
                "Three perpendicular cuts on a cube create eight smaller cubes.");
            var sphere = new Card(CardKind.CreateSphere);
            var shaped = SpellModel.Compile(new[] { sphere, new Card(CardKind.Compress, Modifier.AxisZ), new Card(CardKind.Grow) })
                (context, Array.Empty<BodyState>())[0];
            Require(shaped.Shape == BodyShape.Sphere && shaped.Aspect.z == .5f && shaped.Aspect.y == 1f && shaped.Scale == 1.5f,
                "Axial compression and uniform scale are independent.");
            var heavy = SpellModel.Compile(new[] { create, new Card(CardKind.Heavier), push })(context, Array.Empty<BodyState>())[0];
            var light = SpellModel.Compile(new[] { create, new Card(CardKind.Lighter), push })(context, Array.Empty<BodyState>())[0];
            Require(heavy.Mass == 2f && light.Mass == .5f && Math.Abs(heavy.Velocity.x) < Math.Abs(light.Velocity.x),
                "Mass changes acceleration from the same push, not object size.");
            var hemispheres = SpellModel.Compile(new[] { sphere, splitZ })(context, Array.Empty<BodyState>());
            Require(hemispheres.Count == 2 && hemispheres[0].Shape == BodyShape.SphereSegment &&
                    hemispheres[0].CutAxes == 4 && hemispheres[1].PositiveCuts == 4,
                "The chosen axis defines the two halves of a sphere.");
            var quarters = SpellModel.Compile(new[] { sphere, splitX, splitY })(context, Array.Empty<BodyState>());
            Require(quarters.Count == 4 && quarters[0].CutAxes == 3 && quarters[3].PositiveCuts == 3,
                "A second orthogonal plane divides each sphere half.");
            var samePlane = SpellModel.Compile(new[] { sphere, splitY, splitY })(context, Array.Empty<BodyState>());
            Require(samePlane.Count == 2, "A plane that already bounds a section does not cut it again.");

        }

        private static void PlannedPushChecks()
        {
            var card=new Card(CardKind.Push,strength:1.8f,direction:new float3(1,0,0));
            var before=new BodyState(0,new float3(-1.65f,.42f,0),new float3(0,0,8.8f),quaternion.identity);
            var target=new float3(4,1.7088412f,0);
            Require(SpellModel.TryResolvePushVector(card,before,target,out var corrected) &&
                corrected.Black==Modifier.None && corrected.HasDirection && corrected.Strength==card.Strength,
                "Target suggestion stores one explicit vector and retains existing power.");
            var result=SpellModel.Compose(new[]{before},new[]{new Lane(-1,0,new[]{corrected})})[0];
            Require(math.abs(result.Velocity.z)<1e-3f && result.Velocity.x>0 &&
                math.abs(math.length(result.Velocity-before.Velocity)-11*card.Strength)<1e-3f,
                "The explicit game push corrects lateral motion at the same fixed power.");
            var weak=card.WithAim(float3.zero,1f);
            Require(!SpellModel.TryResolvePushVector(weak,before,target,out var unchanged) && unchanged.Equals(weak),
                "Insufficient power must not silently change the vector or power.");
            var zero=card.WithAim(float3.zero,0f);
            Require(!SpellModel.TryResolvePushVector(zero,before,target,out unchanged) && unchanged.Equals(zero),
                "A zero-power card cannot gain power from its target button.");
            foreach(int side in new[]{-1,1})
            {
                var stationary=new BodyState(new SpellContext(side,0).ObjectId,new float3(side*1.65f,.42f,0),float3.zero,quaternion.identity);
                Require(SpellModel.TryResolvePushVector(card,stationary,new float3(-side*4,1.7088412f,0),out var aimed) &&
                    aimed.Direction.x*side<0 && math.abs(aimed.Direction.z)<1e-4f,
                    "Stationary target suggestion works on either game side.");
            }
            var opening=ArenaSimulation.OpeningSnapshot();
            var lateral=new Card(CardKind.Push,strength:.8f,direction:new float3(0,0,1));
            var row=new Lane(-1,0,new[]{new Card(CardKind.CreateSphere),lateral,card});
            var lanes=new[]{row};
            var trace=new RoundTrace{Opening=opening,Schedule=SpellModel.Schedule(lanes,ArenaSimulation.TickRate)};
            // Deliberately publish the actual post-action frame, not the pre-action piece.
            trace.Add(ArenaEffects.ApplyBatch(opening,trace.Schedule[0],0));
            Require(ArenaSimulation.TryResolvePlannedPush(trace,opening,lanes,-1,0,2,out var first) && first.Direction.z<0,
                "The selected action uses preceding same-tick cards, never its post-action frame.");
            var movedOpening=(BodyState[])opening.Clone();
            movedOpening[1]=movedOpening[1].With(position:movedOpening[1].Position+new float3(0,0,1));
            Require(!ArenaSimulation.TryResolvePlannedPush(trace,movedOpening,lanes,-1,0,2,out unchanged) && unchanged.Equals(card),
                "A changed opening with the same cards is not the previous planned trace.");
            var other=new Lane(1,0,new[]{new Card(CardKind.CreateSphere)});
            var canonical=new[]{row,other};
            var reordered=new RoundTrace{Opening=opening,Schedule=SpellModel.Schedule(canonical,ArenaSimulation.TickRate)};
            reordered.Add(ArenaEffects.ApplyBatch(opening,reordered.Schedule[0],0));
            Require(ArenaSimulation.TryResolvePlannedPush(reordered,opening,new[]{other,row},-1,0,2,out var reorderedCard) &&
                reorderedCard.Equals(first),"Presentation order cannot alter the canonical batch order.");
            var changed=new[]{new Lane(-1,0,new[]{row.Whites[0],lateral.WithDirection(new float3(0,0,-1)),card})};
            Require(!ArenaSimulation.TryResolvePlannedPush(trace,opening,changed,-1,0,2,out unchanged) && unchanged.Equals(card),
                "A stale planned trace cannot provide a target suggestion.");
            var refreshed=new RoundTrace{Opening=opening,Schedule=SpellModel.Schedule(changed,ArenaSimulation.TickRate)};
            refreshed.Add(ArenaEffects.ApplyBatch(opening,refreshed.Schedule[0],0));
            Require(ArenaSimulation.TryResolvePlannedPush(refreshed,opening,changed,-1,0,2,out var second) && second.Direction.z>0,
                "Recomputing a changed combination produces the changed explicit vector.");
            var split=new[]{new Lane(-1,0,new[]{row.Whites[0],new Card(CardKind.Split),card})};
            var fragments=new RoundTrace{Opening=opening,Schedule=SpellModel.Schedule(split,ArenaSimulation.TickRate)};
            fragments.Add(ArenaEffects.ApplyBatch(opening,fragments.Schedule[0],0));
            Require(!ArenaSimulation.TryResolvePlannedPush(fragments,opening,split,-1,0,2,out unchanged) && unchanged.Equals(card),
                "A fragment group does not get a misleading single-piece suggestion.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
