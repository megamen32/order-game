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
            var empty = Array.Empty<Cube>();
            using var match = new DuelEcs(empty);
            var create = new Card(CardKind.CreateCube);
            var push = new Card(CardKind.Push);
            var aimed = new Card(CardKind.Push, Modifier.AimAtVial);
            var attacking = new Lane(1, 0, new[] { create, push });
            var defending = new Lane(-1, 0, new[] { create });
            var attack = match.Evaluate(new[] { attacking });
            Require(attack.BrokenVials == 1, "Right-side cube must break the exposed left vial.");
            var shielded = match.Evaluate(new[] { defending, attacking });
            Require(shielded.BrokenVials == 0, "Spawned intercepting cube must prevent the same break.");
            var reverse = match.Evaluate(new[] { new Lane(1, 0, new[] { push, create }) });
            Require(reverse.BrokenVials == 0 && reverse.Frames[0][0].Velocity.Equals(Unity.Mathematics.float3.zero),
                "A push before creation must not launch the cube.");
            var flank = match.Evaluate(new[] { new Lane(1, 1, new[] { create, push }) });
            Require(flank.BrokenVials == 0, "An unaimed flank shot must miss.");
            var aimedFlank = match.Evaluate(new[] { new Lane(1, 1, new[] { create, aimed }) });
            Require(aimedFlank.BrokenVials == 1, "The modifier must steer the flank shot into the other vial.");
            var repeated = match.Evaluate(new[] { attacking, defending });
            Require(shielded.Frames.Length == repeated.Frames.Length && shielded.BrokenVials == repeated.BrokenVials,
                "Same complete input must replay the same result.");
            for (int i = 0; i < repeated.Frames.Length; i++)
            for (int j = 0; j < repeated.Frames[i].Length; j++)
            {
                var a = shielded.Frames[i][j];
                var b = repeated.Frames[i][j];
                Require(a.Id == b.Id && a.Position.Equals(b.Position) && a.Rotation.Equals(b.Rotation) &&
                    a.Velocity.Equals(b.Velocity) && a.AngularVelocity.Equals(b.AngularVelocity),
                    "The replay diverged at frame " + i);
            }
            Require(match.Evaluate(Array.Empty<Lane>()).Frames[0].Length == 0,
                "A deleted lane must not leave the old spell in the ECS world.");
            OpenArena();
            Debug.Log("SPELL_DUEL_SMOKE_OK");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
