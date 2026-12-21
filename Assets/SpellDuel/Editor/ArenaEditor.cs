using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SpellDuel
{
    internal static class ArenaEditor
    {
        private const string ScenePath = "Assets/SpellDuel/Arena.unity";

        [MenuItem("Spell Duel/Open Arena")]
        public static void OpenArena()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            else
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        // Unity -batchmode -nographics -projectPath ... -executeMethod SpellDuel.ArenaEditor.Smoke -quit
        public static void Smoke()
        {
            var opening = ArenaSimulation.OpeningSnapshot();
            using var match = new DuelEcs(opening);
            var create = new Card(CardKind.CreateCube);
            var push = new Card(CardKind.Push);
            var aimed = new Card(CardKind.Push, Modifier.AimAtVial);
            VerifyComposition(create, push, aimed);
            Require(match.Evaluate(Array.Empty<Lane>()).BrokenVials == 0,
                "Without spells the vials must remain intact on their pedestals.");
            var attacking = new Lane(1, 0, new[] { create, push });
            var defending = new Lane(-1, 0, new[] { create });
            var attack = match.Evaluate(new[] { attacking });
            Require(attack.BrokenVials == 1, "Right-side cube must break the exposed left vial.");
            var shielded = match.Evaluate(new[] { defending, attacking });
            Require(shielded.BrokenVials == 0, "Spawned intercepting cube must prevent the same break.");
            var reverse = match.Evaluate(new[] { new Lane(1, 0, new[] { push, create }) });
            Require(reverse.BrokenVials == 0 && reverse.Frames[0][2].Velocity.Equals(Unity.Mathematics.float3.zero),
                "A push before creation must not launch the cube.");
            var flank = match.Evaluate(new[] { new Lane(1, 1, new[] { create, push }) });
            Require(flank.BrokenVials == 0, "An unaimed flank shot must miss.");
            var aimedFlank = match.Evaluate(new[] { new Lane(1, 1, new[] { create, aimed }) });
            Require(aimedFlank.BrokenVials == 1, "The modifier must steer the flank shot into the other vial.");
            var repeated = match.Evaluate(new[] { attacking, defending });
            Require(shielded.Frames.Count == repeated.Frames.Count && shielded.BrokenVials == repeated.BrokenVials,
                "Same complete input must replay the same result.");
            for (int i = 0; i < repeated.Frames.Count; i++)
            for (int j = 0; j < repeated.Frames[i].Count; j++)
            {
                var a = shielded.Frames[i][j];
                var b = repeated.Frames[i][j];
                Require(a.Id == b.Id && a.Position.Equals(b.Position) && a.Rotation.Equals(b.Rotation) &&
                    a.Velocity.Equals(b.Velocity) && a.AngularVelocity.Equals(b.AngularVelocity) && a.Scale.Equals(b.Scale),
                    "The replay diverged at frame " + i);
            }
            Require(match.Evaluate(Array.Empty<Lane>()).Frames[0].Count == 2,
                "A deleted lane must not leave the old spell in the ECS world.");
            OpenArena();
            Debug.Log("SPELL_DUEL_SMOKE_OK");
        }

        private static void VerifyComposition(Card create, Card push, Card aimed)
        {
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
            var saved = savedSpell(context, null).Value;
            var modified = SpellModel.Compile(relaid)(context, null).Value;
            Require(saved.Id == modified.Id && saved.Position.Equals(modified.Position),
                "A black card must not rebind the lane target.");
            Require(saved.Velocity.z == 0 && modified.Velocity.z < 0,
                "Saved spell is a reusable value; replacing a card produces a different rule.");

            var mixed = SpellModel.Compile(new[] { create, aimed, push })(context, null).Value;
            Require(mixed.Velocity.z.Equals(modified.Velocity.z) && mixed.Velocity.x < modified.Velocity.x,
                "A black card changes only its own white card, not the next push.");
            var shrink = new Card(CardKind.Shrink);
            var spin = new Card(CardKind.Spin);
            var altered = SpellModel.Compile(new[] { create, shrink, spin })(context, null).Value;
            Require(altered.Scale == .5f && altered.AngularVelocity.y != 0,
                "Size and spin must be explicit inputs to the same physics, not render-only effects.");
            var otherLane = new Lane(-1, 0, new[] { create });
            var independent = SpellModel.Compose(shelf, new[] { plain, otherLane });
            Require(independent.Length == 2 && independent[0].Id != independent[1].Id,
                "Independent lanes must keep distinct object identities.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
