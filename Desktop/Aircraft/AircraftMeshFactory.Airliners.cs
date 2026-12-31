namespace Win_JapanMap.Aircraft;

public static partial class AircraftMeshFactory
{
    // Use independent nose and tail datums. The windshield, rudder and
    // stabilisers stay the same size on a stretched or shortened fuselage.
    private static FuselageSection[] AirlinerSections(AircraftShapeProfile p, float nose, float tail,
        float center, float scale)
    {
        float diameter = p.Diameter * scale, height = p.BodyHeight * scale;
        FuselageSection Front(float metres, float width, float top, float bottom) =>
            new(0, center + (top + bottom) * .5f * height, nose - metres * scale,
                width * diameter, (top - bottom) * height);
        var (cone, tip, end, upsweep) = p.Airliner switch
        {
            AirlinerFamily.B767 => (15.6f, .46f, .107f, .23f),
            AirlinerFamily.B757 => (12.8f, .36f, .13f, .29f),
            AirlinerFamily.A300 => (14.5f, .04f, .12f, .31f),
            AirlinerFamily.A330 => (16.0f, .04f, .10f, .31f),
            AirlinerFamily.EJet => (10.5f, .12f, .11f, .34f),
            AirlinerFamily.A320 => (11.0f, 0f, .10f, .25f),
            _ => (10.65f, .86f, .14f, .33f)
        };
        FuselageSection Rear(float t, float width, float top, float bottom) =>
            new(0, center + (top + bottom) * .5f * height, tail + Lerp(tip, cone, t) * scale,
                width * diameter, (top - bottom) * height);
        // The cockpit sits on the sloping crown, just aft of the radome.
        ReadOnlySpan<FuselageSection> fore = p.Airliner switch
        {
            AirlinerFamily.B737Classic or AirlinerFamily.B737NG or AirlinerFamily.B737Max => [
                Front(6.35f,1,.50f,-.50f), Front(4.92f,.981f,.492f,-.499f),
                Front(3.98f,.936f,.468f,-.492f), Front(3.25f,.865f,.435f,-.48f),
                Front(2.58f,.78f,.395f,-.456f), Front(2.05f,.685f,.34f,-.422f),
                Front(1.40f,.552f,.176f,-.378f), Front(.91f,.456f,.12f,-.34f),
                Front(.54f,.364f,.076f,-.304f), Front(.25f,.26f,.024f,-.257f),
                Front(.08f,.15f,-.039f,-.194f), Front(0,.031f,-.098f,-.134f)
            ],
            AirlinerFamily.B757 or AirlinerFamily.B767 => [
                Front(8.1f,1,.50f,-.50f), Front(6.1f,.977f,.49f,-.494f),
                Front(4.73f,.926f,.462f,-.483f), Front(3.56f,.832f,.414f,-.459f),
                Front(2.68f,.728f,.359f,-.433f), Front(2.06f,.64f,.304f,-.405f),
                Front(1.34f,.525f,.161f,-.364f), Front(.89f,.443f,.108f,-.328f),
                Front(.52f,.35f,.067f,-.29f), Front(.25f,.247f,.018f,-.245f),
                Front(.07f,.136f,-.045f,-.19f), Front(0,.022f,-.107f,-.129f)
            ],
            AirlinerFamily.EJet => [
                Front(6.11f,1,.50f,-.50f), Front(4.67f,.969f,.478f,-.497f),
                Front(3.5f,.884f,.429f,-.475f), Front(2.81f,.802f,.374f,-.454f),
                Front(2.18f,.708f,.293f,-.43f), Front(1.49f,.592f,.112f,-.402f),
                Front(.97f,.486f,.052f,-.37f), Front(.54f,.365f,-.011f,-.324f),
                Front(.23f,.251f,-.076f,-.278f), Front(.073f,.14f,-.116f,-.242f),
                Front(0,.025f,-.17f,-.20f)
            ],
            AirlinerFamily.A320 => [
                Front(6.18f,1,.50f,-.50f), Front(4.95f,.986f,.491f,-.50f),
                Front(3.88f,.938f,.464f,-.487f), Front(3.08f,.871f,.418f,-.473f),
                Front(2.37f,.786f,.348f,-.45f), Front(1.7f,.693f,.174f,-.416f),
                Front(1.23f,.605f,.153f,-.385f), Front(.79f,.503f,.12f,-.352f),
                Front(.41f,.382f,.068f,-.307f), Front(.16f,.25f,.001f,-.247f),
                Front(.035f,.126f,-.062f,-.19f), Front(0,.036f,-.105f,-.143f)
            ],
            _ => [
                Front(8.5f,1,.50f,-.50f), Front(6.67f,.98f,.488f,-.498f),
                Front(5.04f,.919f,.454f,-.484f), Front(3.86f,.846f,.417f,-.467f),
                Front(2.76f,.738f,.349f,-.442f), Front(1.88f,.617f,.19f,-.402f),
                Front(1.32f,.532f,.146f,-.365f), Front(.82f,.441f,.111f,-.331f),
                Front(.42f,.334f,.058f,-.287f), Front(.18f,.227f,.004f,-.229f),
                Front(.05f,.122f,-.05f,-.175f), Front(0,.027f,-.10f,-.126f)
            ]
        };
        return [
            Rear(0,end,upsweep+end*.51f,upsweep-end*.51f),
            Rear(.07f,end+.10f,upsweep+.093f,upsweep-.122f),
            Rear(.21f,.373f,.415f,.039f), Rear(.38f,.59f,.443f,-.129f),
            Rear(.56f,.782f,.475f,-.304f), Rear(.72f,.913f,.495f,-.426f),
            Rear(.87f,.983f,.50f,-.488f), Rear(1,1,.50f,-.50f), .. fore
        ];
    }

    private static void AddAirlinerFairing(List<float> positions, List<ushort> indices, List<MeshPrimitive> primitives,
        AircraftShapeProfile p, float scale, AircraftMeshLevel level)
    {
        float h = p.BodyHeight * scale;
        FuselageSection Ring(float t, float width, float depth) =>
            new(0, h * .215f, Lerp(p.WingRootTrail,p.WingRootLead,t)*scale, p.Diameter * scale * width, h * depth);
        AddSectionedEllipticPrism(positions, indices, primitives, [
            Ring(-.77f,.45f,.24f), Ring(-.49f,.82f,.434f), Ring(-.17f,1.09f,.491f),
            Ring(.18f,1.19f,.517f), Ring(.60f,1.13f,.505f), Ring(1,.99f,.47f),
            Ring(1.20f,.77f,.39f), Ring(1.38f,.44f,.27f)
        ], 0, level == AircraftMeshLevel.HighPrecision ? 20 : 12);
    }

    private static (float Root, float Lead, float Trail, float Tailplane, float Tip, float Mount, float Rise)
        AirlinerTail(AirlinerFamily family) => family switch
    {
        AirlinerFamily.B737Classic => (6.45f, 2.06f, .39f, 6.02f, 1.43f, .79f, .65f),
        AirlinerFamily.B737NG or AirlinerFamily.B737Max => (7.38f, 2.22f, .42f, 7.04f, 1.51f, .78f, .85f),
        AirlinerFamily.B757 => (8.8f, 2.53f, .41f, 7.84f, 1.62f, .85f, 1.05f),
        AirlinerFamily.B767 => (10.1f, 3.34f, .55f, 9.50f, 1.94f, .98f, 1.19f),
        AirlinerFamily.A320 => (7.72f, 2.81f, .78f, 6.79f, 1.64f, .58f, .70f),
        AirlinerFamily.EJet => (6.70f, 2.64f, .72f, 5.87f, 1.34f, .63f, .61f),
        AirlinerFamily.A300 => (9.65f, 3.62f, .79f, 8.92f, 1.94f, .93f, .99f),
        _ => (10.92f, 3.82f, .84f, 10.21f, 1.99f, 1.09f, 1.21f)
    };
}
