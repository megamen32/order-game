using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private RoundTrace manualTransitionTrace;
        private int manualFrom=-1,manualTo=-1;
        private float manualTransitionStarted;
        internal const float ManualTransitionSeconds=.036f;
        internal static bool CanSmoothManualSeek(RoundTrace trace,int from,int to)
        {
            return trace!=null&&from>=0&&to>=0&&from<trace.Frames.Count&&to<trace.Frames.Count&&
                Mathf.Abs(to-from)==1&&trace.VisualBrokenMaskAt(from)==trace.VisualBrokenMaskAt(to);
        }
        internal static (int Low,float Fraction) ManualSeekSample(int from,int to,float elapsed)
        {
            float t=Mathf.Clamp01(elapsed/ManualTransitionSeconds);
            return (Mathf.Min(from,to),from<to?t:1-t);
        }
        private void CancelManualTransition(bool invalidate=true)
        {
            if(invalidate&&manualTransitionTrace!=null)renderedFrame=-1;
            manualTransitionTrace=null;manualFrom=manualTo=-1;
        }
        private void BeginManualTransition(RoundTrace trace,int from,int to,bool smooth)
        {
            CancelManualTransition();
            if(!smooth||!CanSmoothManualSeek(trace,from,to))return;
            manualTransitionTrace=trace;manualFrom=from;manualTo=to;manualTransitionStarted=Time.unscaledTime;
        }
        private bool TryManualTransitionVisual(RoundTrace trace,int frame,out int low,out float fraction)
        {
            low=frame;fraction=0;
            if(!ReferenceEquals(manualTransitionTrace,trace)||manualTo!=frame||replayPlaying)return false;
            float elapsed=Time.unscaledTime-manualTransitionStarted;
            if(elapsed>=ManualTransitionSeconds)return false;
            (low,fraction)=ManualSeekSample(manualFrom,manualTo,elapsed);
            return true;
        }
        private void ApplyManualTransition(RoundTrace trace,int frame)
        {
            if(manualTransitionTrace==null)return;
            if(TryManualTransitionVisual(trace,frame,out int low,out float fraction))
            {
                // Zero is normally a discrete sample; a tiny positive value
                // allows the existing boundary-safe interpolator to publish
                // the initial pose while preserving exact target geometry.
                RenderInterpolatedPoses(trace,low,Mathf.Max(.000001f,fraction));
                RenderManaVapor(trace,low,fraction);
            }
            else
            {
                CancelManualTransition(false);
                RenderFrame(trace,frame,trace.VisualBrokenMaskAt(frame));
            }
        }
    }
}
