using System;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace SpellDuel
{
    internal static class DuelHudBuild
    {
        public static void SmokeAndBuildMacPreview()
        {
            ArenaEditor.Smoke();
            BuildMacPreview();
        }

        public static void ReplayKeysAndBuildMacPreview()
        {
            ArenaEditor.ReplayKeysSmoke();
            BuildMacPreview();
        }

        public static void DragRemoveAndBuildMacPreview()
        {
            ArenaEditor.DragRemovalSmoke();
            BuildMacPreview();
        }

        public static void CreatorAndBuildMacPreview()
        {
            ArenaEditor.DragRemovalSmoke();
            ArenaEditor.CreatorPlacementSmoke();
            BuildMacPreview();
        }

        public static void TimedDemoAndBuildMacPreview()
        {
            ArenaEditor.TimedAppendSmoke();
            ArenaEditor.DemoSmoke();
            BuildMacPreview();
        }

        public static void GizmosAndBuildMacPreview()
        {
            ArenaEditor.ParameterInputSmoke();
            BuildMacPreview();
        }

        public static void BodyLayoutAndBuildMacPreview()
        {
            ArenaEditor.BodyLayoutSmoke();
            BuildMacPreview();
        }

        public static void LiveGizmoAndBuildMacPreview()
        {
            ArenaEditor.LiveGizmoPreviewSmoke();
            BuildMacPreview();
        }

        public static void CardTimingAndBuildMacPreview()
        {
            ArenaEditor.CardTimingSmoke();
            BuildMacPreview();
        }

        public static void LazyReplayAndBuildMacPreview()
        {
            ArenaEditor.LazyReplaySmoke();
            ArenaEditor.CardTimingSmoke();
            BuildMacPreview();
        }

        public static void CompactHudAndBuildMacPreview()
        {
            ArenaEditor.CompactHudSmoke();
            ArenaEditor.BodyLayoutSmoke();
            BuildMacPreview();
        }

        public static void CardIconsAndBuildMacPreview()
        {
            ArenaEditor.CardNamesSmoke();
            ArenaEditor.BodyLayoutSmoke();
            BuildMacPreview();
        }

        public static void SandboxPresetsAndBuildMacPreview()
        {
            ArenaEditor.SandboxPresetsSmoke();
            BuildMacPreview();
        }

        public static void SpawnSpaceAndBuildMacPreview()
        {
            ArenaEditor.SpawnSpaceSmoke();
            ArenaEditor.SandboxPresetsSmoke();
            BuildMacPreview();
        }

        public static void PauseMenuAndBuildMacPreview()
        {
            ArenaEditor.PauseMenuSmoke();
            ArenaEditor.SandboxPresetsSmoke();
            ArenaEditor.CardTimingSmoke();
            BuildMacPreview();
        }

        public static void DirectImpactAndBuildMacPreview()
        {
            ArenaEditor.Smoke();
            BuildMacPreview();
        }

        public static void HotseatAndBuildMacPreview()
        {
            ArenaEditor.LocalTurnSmoke();
            ArenaEditor.PauseMenuSmoke();
            ArenaEditor.SandboxPresetsSmoke();
            BuildMacPreview();
        }

        public static void AiTurnAndBuildMacPreview()
        {
            ArenaEditor.AiTurnSmoke();
            ArenaEditor.LocalTurnSmoke();
            ArenaEditor.ScenarioRunnerSmoke();
            BuildMacPreview();
        }

        public static void TrajectoryPerformanceAndBuildMacPreview()
        {
            ArenaEditor.TrajectorySmoke();
            ArenaEditor.CardTimingSmoke();
            ArenaEditor.CardNamesSmoke();
            BuildMacPreview();
        }

        public static void ScrollRowsAndBuildMacPreview()
        {
            ArenaEditor.ScrollRowsSmoke();
            ArenaEditor.CardNamesSmoke();
            ArenaEditor.LocalTurnSmoke();
            BuildMacPreview();
        }

        public static void GizmoWoodNudgeAndBuildMacPreview()
        {
            ArenaEditor.GizmoWoodNudgeSmoke();
            ArenaEditor.ParameterInputSmoke();
            ArenaEditor.TrajectorySmoke();
            BuildMacPreview();
        }

        public static void CameraPanAndBuildMacPreview()
        {
            ArenaEditor.CameraPanSmoke();
            ArenaEditor.GizmoWoodNudgeSmoke();
            BuildMacPreview();
        }

        public static void AdaptiveSubstepsAndBuildMacPreview()
        {
            ArenaEditor.AdaptiveSubstepsSmoke();
            ArenaEditor.ReplayInterpolationSmoke();
            ArenaEditor.LowPushSmoke();
            ArenaEditor.DirectImpactSmoke();
            ArenaEditor.PostRollSmoke();
            ArenaEditor.StableReplayViewportSmoke();
            BuildMacPreview();
        }

        public static void PhysicalGlassAndBuildMacPreview()
        {
            // Optional diagnostic of the still-running old build: until its first
            // break, use the identical upright opening and adaptive physics.
            string input=Environment.GetEnvironmentVariable("ORDER_LIVE_SNAPSHOT");
            if(!string.IsNullOrEmpty(input))
            {
                var opening=new[]{-1,1};
                var initial=Array.ConvertAll(opening,side=>new BodyState(SpellModel.VialId(side),SpellModel.Vial(side),
                    Unity.Mathematics.float3.zero,Unity.Mathematics.quaternion.identity,mass:.24f));
                ScenarioRunner.Export(input,Environment.GetEnvironmentVariable("ORDER_LIVE_TRACE"),openingOverride:initial);
            }
            ArenaEditor.PhysicalGlassSmoke();
            ArenaEditor.DirectImpactSmoke();
            ArenaEditor.PostRollSmoke();
            ArenaEditor.AdaptiveSubstepsSmoke();
            ArenaEditor.ReplayInterpolationSmoke();
            BuildMacPreview();
        }

        public static void FineScrubAndBuildMacPreview()
        {
            ArenaEditor.FineScrubbingSmoke();
            ArenaEditor.PhysicalGlassSmoke();
            ArenaEditor.ReplayInterpolationSmoke();
            BuildMacPreview();
        }

        public static void SpawnSmokeAndBuildMacPreview()
        {
            var root=new UnityEngine.GameObject("Spawn smoke check");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                if(!arena.VerifySpawnSmoke())throw new InvalidOperationException("Spawn smoke regression");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            UnityEngine.Debug.Log("ORDER_SPAWN_SMOKE_OK");
            TransformAndBuildMacPreview();
        }

        public static void TransformAndBuildMacPreview()
        {
            ArenaEditor.SpawnTransformSmoke();
            FutureSpawnAndBuildMacPreview();
        }

        public static void FutureSpawnAndBuildMacPreview()
        {
            if(!DuelPrototype.VerifyFutureSpawnPreview())throw new InvalidOperationException("Future spawn preview regression");
            UnityEngine.Debug.Log("ORDER_FUTURE_SPAWN_PREVIEW_OK");
            var root=new UnityEngine.GameObject("Held gizmo preview test");
            try
            {
                var arena=root.AddComponent<DuelPrototype>();arena.InitializeArena();
                if(!arena.VerifyHeldGizmoPreview())throw new InvalidOperationException("Held gizmo preview regression");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);}
            UnityEngine.Debug.Log("ORDER_HELD_GIZMO_PREVIEW_OK");
            IncrementalPrefixAndBuildMacPreview();
        }

        public static void IncrementalPrefixAndBuildMacPreview()
        {
            ArenaEditor.IncrementalPrefixSmoke();
            if(!DuelPrototype.VerifyInspectorLayout())throw new InvalidOperationException("Inspector layout regression");
            UnityEngine.Debug.Log("ORDER_INSPECTOR_LAYOUT_OK");
            EditHistoryAndBuildMacPreview();
        }

        public static void EditHistoryAndBuildMacPreview()
        {
            if(!DuelPrototype.VerifyEditHistory())throw new InvalidOperationException("Undo/redo history regression");
            UnityEngine.Debug.Log("ORDER_EDIT_HISTORY_OK");
            AllWorkerAndBuildMacPreview();
        }

        public static void AllWorkerAndBuildMacPreview()
        {
            ArenaEditor.AsyncPhysicsSmoke();
            ArenaEditor.ComplexWorkerSmoke();
            if(!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("ORDER_LEGACY_PRESET_FOLDER")))ArenaEditor.OldSaveCompatibilitySmoke();
            ArenaEditor.PhysicalGlassSmoke();
            CandlesRowsAndBuildMacPreview();
        }

        public static void CandlesRowsAndBuildMacPreview()
        {
            ArenaEditor.EmptyWaveSmoke();
            ArenaEditor.TimelineEditingSmoke();
            ArenaEditor.ManualInterpolationSmoke();
            ArenaEditor.GizmoDraftSmoke();
            ArenaEditor.LoopRegionSmoke();
            ArenaEditor.SignedAttractSmoke();
            ArenaEditor.FineScrubbingSmoke();
            ArenaEditor.CardPanelLayoutSmoke();
            ArenaEditor.KeyboardTrajectorySmoke();
            ArenaEditor.ActiveSpringSmoke();
            BuildMacPreview();
        }

        public static void ActiveMagicAndBuildMacPreview()
        {
            ArenaEditor.ActiveSpringSmoke();
            ArenaEditor.NamedFunctionSmoke();
            ArenaEditor.PedestalGeometrySmoke();
            ArenaEditor.LathedGlassSmoke();
            ArenaEditor.PhysicalGlassSmoke();
            BuildMacPreview();
        }

        public static void FunctionsGeometryAndBuildMacPreview()
        {
            ArenaEditor.PedestalGeometrySmoke();
            ArenaEditor.LathedGlassSmoke();
            ArenaEditor.PhysicalGlassSmoke();
            ArenaEditor.NamedFunctionSmoke();
            ArenaEditor.KeyboardTrajectorySmoke();
            ArenaEditor.LinkRestLengthSmoke();
            ArenaEditor.RecursiveCubeSplitSmoke();
            ArenaEditor.RandomHandSmoke();
            string input=Environment.GetEnvironmentVariable("ORDER_PEDESTAL_SNAPSHOT");
            if(!string.IsNullOrEmpty(input))ScenarioRunner.Export(input,Environment.GetEnvironmentVariable("ORDER_PEDESTAL_TRACE"));
            BuildMacPreview();
        }

        public static void KeyboardTrajectoryAndBuildMacPreview()
        {
            ArenaEditor.KeyboardTrajectorySmoke();
            ArenaEditor.LinkRestLengthSmoke();
            ArenaEditor.LinkGuideSmoke();
            ArenaEditor.FineScrubbingSmoke();
            BuildMacPreview();
        }

        public static void LinkGuideAndBuildMacPreview()
        {
            ArenaEditor.LinkRestLengthSmoke();
            ArenaEditor.LinkGuideSmoke();
            ArenaEditor.SignedAttractSmoke();
            ArenaEditor.RecursiveCubeSplitSmoke();
            BuildMacPreview();
        }

        public static void SignedAttractAndBuildMacPreview()
        {
            ArenaEditor.SignedAttractSmoke();
            ArenaEditor.RecursiveCubeSplitSmoke();
            ArenaEditor.EffectiveAxisSmoke();
            BuildMacPreview();
        }

        public static void RecursiveCubeAndBuildMacPreview()
        {
            ArenaEditor.RecursiveCubeSplitSmoke();
            ArenaEditor.SplitMomentumSmoke();
            ArenaEditor.EffectiveAxisSmoke();
            ArenaEditor.FineScrubbingSmoke();
            BuildMacPreview();
        }

        public static void AxisAndWorkerBuildMacPreview()
        {
            ArenaEditor.EffectiveAxisSmoke();
            ArenaEditor.HybridPhysicsSmoke();
            ArenaEditor.FineScrubbingSmoke();
            BuildMacPreview();
        }

        public static void HybridWorkerAndBuildMacPreview()
        {
            ArenaEditor.HybridPhysicsSmoke();
            ArenaEditor.ScheduledPhysicsSmoke();
            ArenaEditor.AsyncPhysicsSmoke();
            ArenaEditor.FineScrubbingSmoke();
            BuildMacPreview();
        }

        public static void ImmediateWorkerSmoke()
        {
            ArenaEditor.ScheduledPhysicsSmoke();
            ArenaEditor.AsyncPhysicsSmoke();
        }

        public static void AsyncPhysicsAndBuildMacPreview()
        {
            ArenaEditor.ScheduledPhysicsSmoke();
            ArenaEditor.AsyncPhysicsSmoke();
            ArenaEditor.StableReplayViewportSmoke();
            ArenaEditor.ReplayInterpolationSmoke();
            ArenaEditor.EffectsSmoke();
            BuildMacPreview();
        }

        public static void VectorPushAndBuildMacPreview()
        {
            ArenaEditor.VectorPushSmoke();
            ArenaEditor.StableReplayViewportSmoke();
            ArenaEditor.LowPushSmoke();
            ArenaEditor.CardPanelLayoutSmoke();
            ArenaEditor.GizmoPriorityAndManaSmoke();
            ArenaEditor.EffectPersistenceSmoke();
            BuildMacPreview();
        }

        public static void CardPanelLayoutAndBuildMacPreview()
        {
            ArenaEditor.CardPanelLayoutSmoke();
            ArenaEditor.ScrollRowsSmoke();
            ArenaEditor.GizmoPriorityAndManaSmoke();
            ArenaEditor.CompactHudSmoke();
            ArenaEditor.CardNamesSmoke();
            BuildMacPreview();
        }

        public static void CompactReplayAndBuildMacPreview()
        {
            ArenaEditor.PedestalFallSpeedSmoke();
            ArenaEditor.ReplayInterpolationSmoke();
            ArenaEditor.ReplaySpeedSmoke();
            ArenaEditor.TrajectorySmoke();
            ArenaEditor.ReplayKeysSmoke();
            BuildMacPreview();
        }

        public static void ReplaySpeedAndBuildMacPreview()
        {
            ArenaEditor.ReplaySpeedSmoke();
            ArenaEditor.ReplayKeysSmoke();
            ArenaEditor.LowPushSmoke();
            ArenaEditor.TrajectorySmoke();
            BuildMacPreview();
        }

        public static void LowPushAndBuildMacPreview()
        {
            ArenaEditor.LowPushSmoke();
            ArenaEditor.EffectsSmoke();
            ArenaEditor.TrajectorySmoke();
            BuildMacPreview();
        }

        public static void TrajectoryPhasesAndBuildMacPreview()
        {
            ArenaEditor.TrajectorySmoke();
            ArenaEditor.EffectsSmoke();
            BuildMacPreview();
        }

        public static void EffectsAndBuildMacPreview()
        {
            ArenaEditor.EffectsSmoke();
            ArenaEditor.EffectPersistenceSmoke();
            ArenaEditor.CardNamesSmoke();
            ArenaEditor.RandomHandSmoke();
            ArenaEditor.PostRollSmoke();
            ArenaEditor.WorldCoordinatesSmoke();
            ArenaEditor.LocalTurnSmoke();
            BuildMacPreview();
        }

        public static void HandTeamColorsAndBuildMacPreview()
        {
            ArenaEditor.HandTeamColorsSmoke();
            ArenaEditor.LocalTurnSmoke();
            ArenaEditor.RandomHandSmoke();
            BuildMacPreview();
        }

        public static void WorldCoordinatesAndBuildMacPreview()
        {
            ArenaEditor.WorldCoordinatesSmoke();
            ArenaEditor.GizmoPriorityAndManaSmoke();
            ArenaEditor.SpawnSpaceSmoke();
            BuildMacPreview();
        }

        public static void TurnBannerAndBuildMacPreview()
        {
            ArenaEditor.LocalTurnSmoke();
            ArenaEditor.RandomHandSmoke();
            ArenaEditor.PostRollSmoke();
            BuildMacPreview();
        }

        public static void PostRollAndBuildMacPreview()
        {
            ArenaEditor.PostRollSmoke();
            ArenaEditor.DirectImpactSmoke();
            ArenaEditor.RandomHandSmoke();
            BuildMacPreview();
        }

        public static void RandomHandAndBuildMacPreview()
        {
            ArenaEditor.RandomHandSmoke();
            ArenaEditor.LocalTurnSmoke();
            BuildMacPreview();
        }

        public static void GizmoPriorityAndBuildMacPreview()
        {
            ArenaEditor.GizmoPriorityAndManaSmoke();
            ArenaEditor.DirectImpactSmoke();
            BuildMacPreview();
        }

        public static void SplitMomentumAndBuildMacPreview()
        {
            ArenaEditor.SplitMomentumSmoke();
            ArenaEditor.SplitSnapshotSmoke();
            ArenaEditor.DirectImpactSmoke();
            ArenaEditor.SpawnSpaceSmoke();
            BuildMacPreview();
        }

        public static void ElementsAndBuildMacPreview()
        {
            ArenaEditor.MaterialDamageSmoke();
            ArenaEditor.WaterIceSmoke();
            BuildMacPreview();
        }

        public static void BuildMacPreview()
        {
            var output = Environment.GetEnvironmentVariable("ORDER_HUD_BUILD");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set ORDER_HUD_BUILD to a path for the macOS .app.");
            ArenaEditor.OpenArena();
            var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/SpellDuel/Arena.unity" },
                target = BuildTarget.StandaloneOSX,
                locationPathName = output,
                options = BuildOptions.None
            });
            if (result.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("HUD preview build failed: " + result.summary.result);
            UnityEngine.Debug.Log("ORDER_HUD_BUILD_OK");
        }
    }
}
