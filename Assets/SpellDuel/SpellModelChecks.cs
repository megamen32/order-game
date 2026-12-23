using System;

namespace SpellDuel
{
    internal static class SpellModelChecks
    {
        internal static void Run()
        {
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

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
