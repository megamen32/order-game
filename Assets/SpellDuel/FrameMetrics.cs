using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private bool diagnosticsVisible;
        private bool? frameMetricsLogEnabled;
        private const int MetricCapacity=120;
        private readonly FrameMetric[] metricRing=new FrameMetric[MetricCapacity];
        private readonly float[] metricSort=new float[MetricCapacity];
        private int metricNext,metricCount,metricSinceLog,lastHudFrame=-1;
        private float nextMetricSummary;
        private double hudAccumulator;
        private float metricAverage,metricP95,metricMax,metricPhysics,metricReplay,metricHud,metricTicksPerSecond,metricMsPerTick;
        private float metricHeapMb;
        private int metricCollections;
        private struct FrameMetric
        {
            public float Delta,Physics,Replay,Hud;
            public int Ticks;
        }
        private bool FrameProfilingEnabled
        {
            get
            {
                frameMetricsLogEnabled??=Environment.GetEnvironmentVariable("ORDER_FRAME_METRICS")=="1";
                return diagnosticsVisible||frameMetricsLogEnabled.Value;
            }
        }

        internal static double ElapsedMilliseconds(long start)=>
            (System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;

        private void MeasureHud(long started)
        {
            int frame=Time.frameCount;
            if(lastHudFrame!=frame){lastHudFrame=frame;hudAccumulator=0;}
            hudAccumulator+=ElapsedMilliseconds(started);
        }

        private void ToggleDiagnostics()
        {
            diagnosticsVisible=!diagnosticsVisible;
            PlayerPrefs.SetInt(DisplayPrefix+"Diagnostics",diagnosticsVisible?1:0);
            PlayerPrefs.Save();
        }

        private void RecordFrameMetric(double physicsMs,double replayMs,int ticks)
        {
            metricRing[metricNext]=new FrameMetric{Delta=Time.unscaledDeltaTime*1000f,
                Physics=(float)physicsMs,Replay=(float)replayMs,Hud=(float)hudAccumulator,Ticks=ticks};
            metricNext=(metricNext+1)%MetricCapacity;
            metricCount=Mathf.Min(metricCount+1,MetricCapacity);
            metricSinceLog++;
            if(Time.unscaledTime<nextMetricSummary)return;
            nextMetricSummary=Time.unscaledTime+.25f;
            float total=0,physics=0,replay=0,hud=0;int generated=0;
            for(int i=0;i<metricCount;i++)
            {
                var m=metricRing[i];metricSort[i]=m.Delta;total+=m.Delta;physics+=m.Physics;
                replay+=m.Replay;hud+=m.Hud;generated+=m.Ticks;
            }
            if(metricCount==0)return;
            Array.Sort(metricSort,0,metricCount);
            metricAverage=total/metricCount;
            metricP95=metricSort[Mathf.Clamp(Mathf.CeilToInt(metricCount*.95f)-1,0,metricCount-1)];
            metricMax=metricSort[metricCount-1];
            metricPhysics=physics/metricCount;metricReplay=replay/metricCount;metricHud=hud/metricCount;
            metricTicksPerSecond=1000f*generated/Mathf.Max(.01f,total);
            metricMsPerTick=generated>0?physics/generated:0;
            metricHeapMb=GC.GetTotalMemory(false)/(1024f*1024f);
            metricCollections=GC.CollectionCount(0);
            if(frameMetricsLogEnabled==true&&metricSinceLog>=MetricCapacity)
            {
                Debug.Log($"ORDER_FRAME_METRICS mode={(CurrentReplay?.Complete==true?"recorded":"generating")} samples={metricCount} avg_ms={metricAverage:F2} p95_ms={metricP95:F2} fps={1000f/Mathf.Max(.01f,metricAverage):F1} physics_ms={metricPhysics:F2} ticks_s={metricTicksPerSecond:F1} replay_ms={metricReplay:F2} hud_ms={metricHud:F2}");
                metricSinceLog=0;
            }
        }

        private void DrawDiagnostics(float width,float height)
        {
            if(!diagnosticsVisible||Event.current.type!=EventType.Repaint)return;
            var trace=CurrentReplay;
            int count=trace?.Frames.Count??0;
            int cardCount=0;foreach(var row in cards)cardCount+=row.Count;
            int bodies=count==0?0:trace.Frames[Mathf.Clamp(renderedFrame,0,count-1)].Count;
            float scale=GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline?pipeline.renderScale:1;
            var panel=new Rect(width-338,145,312,185);
            Panel(panel,new Color(.06f,.045f,.03f,.89f),new Color(.38f,.29f,.19f));
            Label(new Rect(panel.x+8,panel.y+4,panel.width-16,20),"ДИАГНОСТИКА · F3",12,Parchment,TextAnchor.MiddleLeft,true);
            string state=trace?.Complete==true?"готовая запись":replayBuffering?$"буфер / worker×{preferredWorkerBatch}":replayPlaying?$"расчёт / worker×{preferredWorkerBatch}":BackgroundPreviewRunning?"фон / worker":"пауза";
            string[] lines={
                $"FPS {1000f/Mathf.Max(.01f,metricAverage):0.0} · кадр {metricAverage:0.0} мс · p95 {metricP95:0.0} / max {metricMax:0.0}",
                $"Физика UI {metricPhysics:0.00} мс/кадр · {metricTicksPerSecond:0.0} тиков/с",
                $"UI/тик {metricMsPerTick:0.00} мс · запись {count} · запас {Mathf.Max(0,count-1-renderedFrame)}",
                $"Повтор {metricReplay:0.00} мс · HUD {metricHud:0.00} мс · {state}",
                $"Unity {Application.unityVersion} · Physics {SandboxPresets.PhysicsVersion} · 3D ×{scale:0.00}",
                $"Тел {bodies} · корень {trace?.PeakRootFragments??0}/{SpellModel.MaxRootFragments} · сторона {trace?.PeakSideBodies??0}/{SpellModel.MaxSideBodies} · карт {cardCount} · 3D-карты {(showWorldCards?"вкл.":"выкл.")}",
                $"Подшаги {trace?.MaxSubstepsUsed??1}/{trace?.MaxSubstepsRequired??1} · cap {trace?.SaturatedTicks??0}"+(trace?.BodyBudgetSaturated==true?" · лимит тел":""),
                $"Managed {metricHeapMb:0.0} МБ · GC0 {metricCollections}"
            };
            for(int i=0;i<lines.Length;i++)
                Label(new Rect(panel.x+8,panel.y+25+i*19,panel.width-16,18),lines[i],10,Parchment);
        }
    }
}
