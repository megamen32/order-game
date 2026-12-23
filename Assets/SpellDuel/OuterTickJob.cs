using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;

namespace SpellDuel
{
    internal struct OuterTickResult
    {
        public int Used,Required;
        public bool Saturated,Stop;
        public float MaxPredicted;
    }

    // The only dynamic dependency between internal steps is the prior completed
    // world and the next conservative displacement bound. For ordinary spells
    // no managed effect needs to run in this interval. Every context is reset
    // on the main thread before scheduling, as required by Unity Physics.
    internal struct OuterTickJob : IJob
    {
        public SimulationStepInput Input;
        public SimulationContext C0,C1,C2,C3,C4,C5,C6,C7;
        public NativeArray<float> Radii;
        public NativeArray<float3> Before;
        public NativeArray<OuterTickResult> Results;
        public NativeArray<MotionData> OutputMotion;
        public NativeArray<MotionVelocity> OutputVelocity;
        public int BatchIndex,Vial0,Vial1,ExistingBroken;
        public float Tolerance,Duration;
        public int Cap;
        public bool BuildStatic;
        private int Mask(int index)=>index==Vial0?1:index==Vial1?2:0;
        private void CheckBreak(CollisionEvents events,ref OuterTickResult result,int n)
        {
            int offset=(BatchIndex*8+result.Used)*n;
            foreach(var hit in events)
            {
                int a=hit.BodyIndexA,b=hit.BodyIndexB;
                int floor=a==n||a==n+1?b:b==n||b==n+1?a:-1;
                int mask=0;
                if(floor>=0&&floor<n&&Mask(floor)!=0&&Before[offset+floor].y<=-ArenaSimulation.BreakSpeed)
                    mask=Mask(floor);
                else if(a<n&&b<n&&ArenaSimulation.NormalClosingSpeed(Before[offset+a],Before[offset+b],hit.Normal)>=ArenaSimulation.DirectBreakSpeed)
                    mask=Mask(a)|Mask(b);
                result.Stop|=(mask&~ExistingBroken)!=0;
            }
        }
        public void Execute()
        {
            var world=Input.World;
            var rigid=world.Bodies;
            var motion=world.MotionDatas;
            var velocity=world.MotionVelocities;
            int n=world.NumDynamicBodies;
            float remaining=Duration;
            if(BatchIndex>0&&Results[BatchIndex-1].Stop)
            {Results[BatchIndex]=new OuterTickResult{Stop=true};return;}
            var result=new OuterTickResult{Required=1};

            while(remaining>0&&result.Used<Cap)
            {
                float first=0,second=0;
                for(int i=0;i<n;i++)
                {
                    var v=velocity[i];
                    var angular=math.rotate(motion[i].BodyFromMotion.rot,v.AngularVelocity);
                    float speed=math.length(v.LinearVelocity)+math.length(angular)*Radii[i];
                    if(speed>first){second=first;first=speed;}
                    else second=math.max(second,speed);
                }
                float relative=first+second+19.62f*remaining;
                int required=math.isfinite(relative)?math.max(1,(int)math.ceil(math.min(1000000f,relative*remaining/Tolerance))):1000000;
                int available=Cap-result.Used;
                int planned=math.min(required,available);
                float dt=remaining/planned;
                result.Required=math.max(result.Required,result.Used+required);
                result.Saturated|=required>available;
                result.MaxPredicted=math.max(result.MaxPredicted,relative*dt);
                Input.TimeStep=dt;
                for(int i=0;i<n;i++)
                {
                    Before[(BatchIndex*8+result.Used)*n+i]=velocity[i].LinearVelocity;
                    var body=rigid[i];
                    body.WorldFromBody=math.mul(motion[i].WorldFromMotion,math.inverse(motion[i].BodyFromMotion));
                    rigid[i]=body;
                }
                bool buildStatic=BuildStatic&&result.Used==0;
                Input.World=world;
                world.CollisionWorld.BuildBroadphase(ref world,dt,Input.Gravity,buildStatic);
                // Each preinitialized context is consumed once. Their event
                // streams remain available to the owner after job completion.
                switch(result.Used)
                {
                    case 0:Simulation.StepImmediate(Input,ref C0);CheckBreak(C0.CollisionEvents,ref result,n);break;
                    case 1:Simulation.StepImmediate(Input,ref C1);CheckBreak(C1.CollisionEvents,ref result,n);break;
                    case 2:Simulation.StepImmediate(Input,ref C2);CheckBreak(C2.CollisionEvents,ref result,n);break;
                    case 3:Simulation.StepImmediate(Input,ref C3);CheckBreak(C3.CollisionEvents,ref result,n);break;
                    case 4:Simulation.StepImmediate(Input,ref C4);CheckBreak(C4.CollisionEvents,ref result,n);break;
                    case 5:Simulation.StepImmediate(Input,ref C5);CheckBreak(C5.CollisionEvents,ref result,n);break;
                    case 6:Simulation.StepImmediate(Input,ref C6);CheckBreak(C6.CollisionEvents,ref result,n);break;
                    default:Simulation.StepImmediate(Input,ref C7);CheckBreak(C7.CollisionEvents,ref result,n);break;
                }
                result.Used++;
                remaining=planned==1?0:math.max(0,remaining-dt);
            }
            for(int i=0;i<n;i++)
            {
                OutputMotion[BatchIndex*n+i]=motion[i];
                OutputVelocity[BatchIndex*n+i]=velocity[i];
            }
            Results[BatchIndex]=result;
        }
    }
}
