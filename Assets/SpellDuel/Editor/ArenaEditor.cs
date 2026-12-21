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
            VerifyGraphics();
            float fullscreenScale = DuelPrototype.ArenaRenderScale(2992, 1876);
            Require(Mathf.Approximately(DuelPrototype.ArenaRenderScale(1440, 900), 1f) &&
                    Mathf.Approximately(DuelPrototype.ArenaRenderScale(1440, 900, true), .80f) &&
                    fullscreenScale > .47f && fullscreenScale < .50f,
                "Retina fullscreen must use a bounded world render resolution.");

            var opening = ArenaSimulation.OpeningSnapshot();
            using var match = new DuelEcs(opening);
            var create = new Card(CardKind.CreateCube);
            var push = new Card(CardKind.Push);
            var aimed = new Card(CardKind.Push, Modifier.AimAtVial);
            SpellModelChecks.Run();
            Require(match.Evaluate(Array.Empty<Lane>()).BrokenVials == 0,
                "Without spells the vials must remain intact on their pedestals.");
            var attacking = new Lane(1, 0, new[] { create, aimed });
            var defending = new Lane(-1, 0, new[] { create });
            using var shieldFixture = new DuelEcs(new[]
            {
                opening[0], opening[1],
                new BodyState(0, new Unity.Mathematics.float3(-.2f, .84f, 0),
                    Unity.Mathematics.float3.zero, Unity.Mathematics.quaternion.identity, scale: 2f, mass: 8f)
            });
            var attack = match.Evaluate(new[] { attacking });
            Require(attack.BrokenVials == 1, "Right-side cube must break the exposed left vial.");
            VerifyManaResponse(attack);
            var lastFrame = attack.Frames[attack.Frames.Count - 1];
            int struck = lastFrame[0].Id == SpellModel.VialId(-1) ? 0 : 1;
            var landing = lastFrame[struck].Position;
            Require(Mathf.Abs(landing.x) < ArenaSimulation.FloorSize.x * .5f - .18f &&
                    Mathf.Abs(landing.z - ArenaSimulation.FloorCenter.z) < ArenaSimulation.FloorSize.z * .5f - .18f &&
                    landing.y > .05f, "The default attack must break the vial on the visible tabletop, not the lower floor.");
            Debug.Log($"ORDER_VIAL_LANDING x={landing.x:F2} y={landing.y:F2} z={landing.z:F2}");
            var shielded = shieldFixture.Evaluate(new[] { defending, attacking });
            Require(shielded.BrokenVials == 0, "A heavy cube in the path must prevent the same break.");
            var reverse = match.Evaluate(new[] { new Lane(1, 0, new[] { push, create }) });
            Require(reverse.BrokenVials == 0 && reverse.Frames[0][2].Velocity.Equals(Unity.Mathematics.float3.zero),
                "A push before creation must not launch the cube.");
            var flank = match.Evaluate(new[] { new Lane(1, 1, new[] { create, push }) });
            Require(flank.BrokenVials == 0, "An unaimed flank shot must miss.");
            var aimedFlank = match.Evaluate(new[] { new Lane(1, 1, new[] { create, aimed }) });
            Require(aimedFlank.BrokenVials == 1, "The modifier must steer the flank shot into the other vial.");
            var repeated = shieldFixture.Evaluate(new[] { attacking, defending });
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
            var sphere = new Card(CardKind.CreateSphere);
            var split = new Card(CardKind.Split);
            var spinCard = new Card(CardKind.Spin);
            foreach (var shape in new[] { create, sphere })
            {
                var standing = match.Evaluate(new[] { new Lane(-1, 0, new[] { shape }) });
                var spinning = match.Evaluate(new[] { new Lane(-1, 0, new[] { shape, spinCard }) });
                float peakAngle = 0;
                for (int i = 1; i < spinning.Frames.Count; i++)
                    peakAngle = Mathf.Max(peakAngle, QuaternionAngle(spinning.Frames[i][2].Rotation));
                Debug.Log($"ORDER_SPIN_MEASURE {shape.Kind} still={QuaternionAngle(standing.Frames[24][2].Rotation):F2}" +
                    $" spin24={QuaternionAngle(spinning.Frames[24][2].Rotation):F2} peak={peakAngle:F2}");
                Require(peakAngle > 35 && QuaternionAngle(standing.Frames[24][2].Rotation) < 3,
                    "Spin must visibly change the pose of a body, while the control barely rotates.");
            }
            var manyLanes = new Lane[9];
            for (int i = 0; i < manyLanes.Length; i++)
                manyLanes[i] = new Lane(-1, i, new[] { create });
            var fleet = match.Evaluate(manyLanes).Frames[0];
            var ids = new System.Collections.Generic.HashSet<int>();
            var positions = new System.Collections.Generic.HashSet<Unity.Mathematics.float3>();
            for (int i = 0; i < fleet.Count; i++)
                if (fleet[i].Id >= 0)
                {
                    ids.Add(fleet[i].Id);
                    positions.Add(fleet[i].Position);
                }
            Require(ids.Count == 9 && positions.Count == 9,
                "Nine spells from the same player must create nine distinct bodies, without colliding spawn IDs.");
            var geometry = match.Evaluate(new[]
            {
                new Lane(-1, 0, new[] { sphere, new Card(CardKind.Compress, Modifier.AxisZ), split }),
                new Lane(1, 0, new[] { sphere, new Card(CardKind.Compress, Modifier.AxisY) })
            });
            Require(geometry.Frames[0].Count == 5 && geometry.Frames[0][3].Shape == BodyShape.SphereSegment &&
                    geometry.Frames[geometry.Frames.Count - 1][3].Shape == BodyShape.SphereSegment,
                "Box, ellipsoid and hemisphere colliders must go through the same solver and preserve shape.");
            var quads = match.Evaluate(new[] { new Lane(-1, 0, new[] { create, split, new Card(CardKind.Split, Modifier.AxisY), push }) });
            Require(quads.Frames[0].Count == 6 && quads.Frames[5].Count == 6,
                "All four box parts and both vials must stay in the same simulation.");
            var roundPieces = match.Evaluate(new[]
            {
                new Lane(-1, 0, new[] { sphere, new Card(CardKind.Split, Modifier.AxisY),
                    new Card(CardKind.Split, Modifier.AxisZ), push })
            });
            Require(roundPieces.Frames[0].Count == 6 && roundPieces.Frames[4][2].CutAxes == 6,
                "Quarter-sphere shapes must be realized by the Unity solver and keep both cuts in the trace.");
            OpenArena();
            Debug.Log("SPELL_DUEL_SMOKE_OK");
        }

        private static void VerifyManaResponse(RoundTrace attack)
        {
            // Trace bodies are sorted by ID. Test the exposed left vial in the existing fixture.
            int vial = attack.Frames[0][0].Id == SpellModel.VialId(-1) ? 0 : 1;
            int hit = 0;
            var impulse = Vector2.zero;
            for (int i = 1; i < attack.Frames.Count; i++)
            {
                var d = attack.Frames[i][vial].Velocity - attack.Frames[i - 1][vial].Velocity;
                var lateral = new Vector2(d.x, d.z);
                if (lateral.sqrMagnitude > impulse.sqrMagnitude)
                {
                    impulse = lateral;
                    hit = i;
                }
            }
            var tilt = DuelPrototype.ManaTilt(attack, hit, vial, Quaternion.identity);
            Require(hit > 0 && tilt.magnitude > .16f && Vector2.Dot(tilt, impulse) < 0,
                "The visual mana surface must tilt visibly against a lateral impact.");
            Require(DuelPrototype.ManaDanger(0) == 0 && DuelPrototype.ManaDanger(2.4f) > 0 &&
                    DuelPrototype.ManaDanger(2.7f) == 1, "The mana speed tint must switch smoothly and fully.");
            Debug.Log($"ORDER_MANA_IMPACT_OK tick={hit}, tilt={tilt.magnitude:F2}");
        }

        private static float QuaternionAngle(Unity.Mathematics.quaternion q)
        {
            var v = q.value;
            return Quaternion.Angle(Quaternion.identity, new Quaternion(v.x, v.y, v.z, v.w));
        }

        private static void VerifyGraphics()
        {
            Require(UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline is
                UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset,
                "The default render pipeline must be URP.");
            foreach (string name in new[] { "OrderArena", "OrderGlass", "OrderMana", "OrderBackdrop", "OrderTableCard" })
                Require(Resources.Load<Shader>(name) != null, "Missing URP shader: " + name);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
