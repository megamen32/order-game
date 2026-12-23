using Unity.Mathematics;

namespace SpellDuel
{
    // One immutable specification drives rendered stone boxes AND physical boxes.
    // All component positions are relative to the pedestal's fixed origin.
    internal static class PedestalGeometry
    {
        internal readonly struct Part
        {
            public readonly string Name;
            public readonly float3 Offset,Size;
            public readonly float Tint;
            public Part(string name,float centerY,float3 size,float tint)
            {Name=name;Offset=new float3(0,centerY-SpellModel.PedestalHeight*.5f,0);Size=size;Tint=tint;}
        }
        internal static readonly Part[] Parts=
        {
            new("Limestone large plinth",.06f,new float3(.69f,.12f,.69f),.74f),
            new("Limestone small plinth",.16f,new float3(.55f,.08f,.55f),.88f),
            new("Limestone square column",.7275f,new float3(.48f,1.055f,.48f),1f),
            new("Limestone capital",1.31f,new float3(.65f,.11f,.65f),1.14f)
        };
        internal const float SupportHeight=SpellModel.PedestalHeight+.015f;
        internal static float3 BoundsSize=>new(.69f,SupportHeight,.69f);
    }
}
