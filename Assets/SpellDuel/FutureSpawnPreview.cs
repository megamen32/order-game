using UnityEngine;

namespace SpellDuel
{
    internal sealed partial class DuelPrototype
    {
        private Ghost futureSpawnGhost;
        internal static int FutureCreationGoal(Card card,int scheduled,int playhead,int frameCount,bool complete)
        {
            if(!Card.IsCreation(card.Kind)||scheduled<=playhead||complete)return -1;
            int goal=Mathf.Min(ArenaSimulation.MaxRecordedTick,scheduled+ArenaSimulation.TickRate/2);
            return frameCount<=goal?goal:-1;
        }
        private int SelectedFutureCreationGoal(RoundTrace trace,int playhead)
        {
            if(!SelectedCard||trace==null)return -1;
            var card=cards[lane][selected];
            int scheduled=SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate).Start;
            return FutureCreationGoal(card,scheduled,playhead,trace.Frames.Count,trace.Complete);
        }
        private int FutureCreationTick(Card card)
        {
            if(!SelectedCard||!Card.IsCreation(card.Kind))return -1;
            int scheduled=SpellModel.ScheduledCardInterval(cards[lane],selected,ArenaSimulation.TickRate).Start;
            int playhead=gizmoDragging?gizmoTick:CaptureParameterTick();
            return scheduled>playhead?scheduled:-1;
        }
        private void DrawFutureSpawnGhost(bool selectedCreator,Card card,Vector3 target)
        {
            if(!selectedCreator||FutureCreationTick(card)<0||!PrepareGhostMaterials())
            {
                if(futureSpawnGhost!=null&&futureSpawnGhost.Model.activeSelf)futureSpawnGhost.Model.SetActive(false);
                return;
            }
            if(futureSpawnGhost==null)
            {
                futureSpawnGhost=new Ghost(transform);
                futureSpawnGhost.Model.name="Configured future spawn (editor preview, not recorded body)";
            }
            var mesh=card.Kind==CardKind.CreateCube?BeveledBlock():SectionMesh(0,0);
            if(futureSpawnGhost.Filter.sharedMesh!=mesh)futureSpawnGhost.Filter.sharedMesh=mesh;
            var material=ghostMaterials[laneSides[lane]];
            if(futureSpawnGhost.Renderer.sharedMaterial!=material)futureSpawnGhost.Renderer.sharedMaterial=material;
            futureSpawnGhost.Model.transform.SetPositionAndRotation(target,QuaternionOf(SpellModel.CreatorRotation(card)));
            futureSpawnGhost.Model.transform.localScale=Vector3.one*ArenaSimulation.CubeSize;
            if(!futureSpawnGhost.Model.activeSelf)futureSpawnGhost.Model.SetActive(true);
        }
        internal static bool VerifyFutureSpawnPreview()
        {
            var card=new Card(CardKind.CreateCube);
            int late=FutureCreationGoal(card,240,0,1,false);
            if(DraftPreviewGoal(card,0,0)!=60||DraftPreviewGoal(card,240,0)!=300||DraftPreviewGoal(card,0,20)!=80||
                !DraftStartAllowed(1.23f,1.22f,1.229f,false)||DraftStartAllowed(1.21f,1.22f,1.20f,false))return false;
            if(late!=300||FutureCreationGoal(card,240,0,301,false)!=-1||
                FutureCreationGoal(card,240,240,241,false)!=-1||FutureCreationGoal(card,240,0,10,true)!=-1)return false;
            var trace=new RoundTrace();
            for(int i=0;i<4;i++)trace.Add(System.Array.Empty<BodyState>());
            if(CollectTrajectory(trace,0,new[]{new Card(CardKind.Pause),card}).Count!=0)return false;
            trace.Add(new[]{new BodyState(0,new Unity.Mathematics.float3(-2,1,0),default,Unity.Mathematics.quaternion.identity)});
            trace.Add(new[]{new BodyState(0,new Unity.Mathematics.float3(-2,.9f,0),default,Unity.Mathematics.quaternion.identity)});
            var points=CollectTrajectory(trace,0,new[]{new Card(CardKind.Pause),card})[0];
            var split=PartitionPath(points,0,false,default,new Vector3[points.Count+1],new Vector3[points.Count+1]);
            return points.Count==2&&points[0].Tick==4&&split.Past==0&&split.Future==2;
        }
    }
}
