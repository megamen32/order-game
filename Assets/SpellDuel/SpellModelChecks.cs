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
            var otherLane = new Lane(-1, 0, new[] { create });
            var independent = SpellModel.Compose(shelf, new[] { plain, otherLane });
            Require(independent.Length == 2 && independent[0].Id != independent[1].Id,
                "Independent lanes must keep distinct object identities.");

            var split = SpellModel.Compile(new[] { create, new Card(CardKind.Split) })(context, Array.Empty<BodyState>());
            Require(split.Count == 4, "A cross-cut cube must produce four pieces.");
            var seen = new System.Collections.Generic.HashSet<int>();
            foreach (var part in split)
                Require(seen.Add(part.Id) && part.Mass == .25f && part.Aspect.x == .5f &&
                        part.Aspect.y == .5f && part.Aspect.z == 1f,
                    "The four parts must have unique IDs, quarter mass and the correct box proportions.");
            Require(split[0].Position.y == split[1].Position.y && split[2].Position.y == split[3].Position.y &&
                    split[0].Position.y < split[2].Position.y && split[0].Position.z == split[2].Position.z,
                "One vertical and one horizontal cut must produce two physical tiers.");
            var sphere = new Card(CardKind.CreateSphere);
            var shaped = SpellModel.Compile(new[] { sphere, new Card(CardKind.Compress, Modifier.AxisZ), new Card(CardKind.Grow) })
                (context, Array.Empty<BodyState>())[0];
            Require(shaped.Shape == BodyShape.Sphere && shaped.Aspect.z == .5f && shaped.Aspect.y == 1f && shaped.Scale == 1.5f,
                "Axial compression and uniform scale are independent.");
            var heavy = SpellModel.Compile(new[] { create, new Card(CardKind.Heavier), push })(context, Array.Empty<BodyState>())[0];
            var light = SpellModel.Compile(new[] { create, new Card(CardKind.Lighter), push })(context, Array.Empty<BodyState>())[0];
            Require(heavy.Mass == 2f && light.Mass == .5f && Math.Abs(heavy.Velocity.x) < Math.Abs(light.Velocity.x),
                "Mass changes acceleration from the same push, not object size.");
            var hemispheres = SpellModel.Compile(new[] { sphere, new Card(CardKind.Split) })(context, Array.Empty<BodyState>());
            Require(hemispheres.Count == 2 && hemispheres[0].Shape == BodyShape.Hemisphere &&
                    hemispheres[1].Shape == BodyShape.Hemisphere, "A sphere splits into hemispheres, not smaller spheres.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
