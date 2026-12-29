using System.IO;
using System.Numerics;
using System.Text.Json;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        // Use the displayed radius on both axes. Height scaling would
        // otherwise turn the small transverse wheels into tall ellipses.
        private void Wheel(Vector2 hub, Vector2 along, float radius, float width, int sides = 8)
        {
            var center = new Vector3(hub, radius / heightScale);
            var u = new Vector3(along * radius, 0);
            var v = Up * (radius / heightScale);
            var side = new Vector3(Left(along) * (width / 2), 0);
            uint start = (uint)vertices.Count / 2;
            for (int i = 0; i < sides; ++i)
            {
                var r = Polar(MathF.Tau * i / sides);
                var p = center + u * r.X + v * r.Y;
                int rubber = r.Y > .4f ? 0x353b3e : 0x202227;
                Vertex(p + side, rubber, 0, Panel.Plain, 0, 0);
                Vertex(p - side, rubber, 0, Panel.Plain, 0, 0);
                uint a = start + (uint)(2 * i), b = start + (uint)(2 * ((i + 1) % sides));
                indices.Add(a); indices.Add(a + 1); indices.Add(b + 1);
                indices.Add(a); indices.Add(b + 1); indices.Add(b);
            }
            Disc(center + side, u, v, sides, 0xffffff, 0, Panel.Tire);
            Disc(center - side, -u, v, sides, 0xffffff, 0, Panel.Tire);
        }

        // Keep the airside service bays clear of the aircraft lead-in lines.
        // Static scenery only: no parked aircraft are included in these models.
        internal void GroundEquipment()
        {
            var file=Path.Combine(AppContext.BaseDirectory,"JapanMap","scenery","haneda-detail","equipment.json");
            using var rows=JsonDocument.Parse(File.ReadAllBytes(file));
            foreach(var row in rows.RootElement.EnumerateArray())
            {
                float e=row[0].GetSingle(), n=row[1].GetSingle();
                var center=new Vector2(C*e+S*n,C*n-S*e);
                float azimuth=row[2].GetSingle()*MathF.PI/180+Angle;
                var forward=new Vector2(MathF.Sin(azimuth),MathF.Cos(azimuth));
                var along=Left(forward);
                int gate=row[3].GetInt32();
                int stripe=gate<40 ? 0xba3635 : gate<100 ? 0x1e71be : 0x298585;
                int variant=(gate*37+gate/5)%11;
                Vector2 P(float x,float y=0)=>center+along*x+forward*y;

                // Vehicle bodywork follows the tyre crowns. The taller apron
                // illumination masts keep the full terminal height scale.
                float scale=heightScale==2 ? .63f : 1;
                void Part(float x,float y,float length,float width,float z,float h,int color,int glow=0,
                    Panel walls=Panel.Plain,Panel roof=Panel.Plain)
                    =>Strip(P(x-length/2,y),P(x+length/2,y),width,z*scale,h*scale,color,glow,walls,roof);
                void Wheels(float x,float spacing,float width,float radius=.36f)
                {
                    foreach(int side in new[]{-1,1})
                    foreach(int axle in new[]{-1,1})
                        Wheel(P(x+axle*spacing,side*width),along,radius,.32f);
                }
                void Cab(float x)
                {
                    Part(x,0,1.6f,1.77f,.86f,.47f,Pearl);
                    Part(x,0,1.54f,1.7f,1.33f,.74f,0x476c7e,walls:Panel.Glass);
                    Part(x,0,1.73f,1.86f,2.07f,.12f,Pearl,roof:Panel.Roof);
                    Wall(P(x+.79f,-.8f),P(x+.79f,.8f),1.32f*scale,2.04f*scale,0x476577,0,Panel.Glass);
                    Wall(P(x+.82f,-.49f),P(x+.82f,.49f),.9f*scale,1.16f*scale,Silver,0,Panel.Vent);
                    foreach(int side in new[]{-1,1})
                    {
                        Part(x-.68f,.85f*side,.12f,.09f,1.32f,.75f,Silver);
                        Part(x+.72f,.85f*side,.1f,.1f,1.32f,.75f,Pearl);
                        Part(x+.81f,.64f*side,.07f,.28f,.92f,.18f,0xfdeed1,0x4a401e);
                        Part(x+.56f,.97f*side,.19f,.23f,1.6f,.22f,Ink);
                    }
                    Drum(P(x),.13f,2.19f*scale,.18f*scale,0xffae26,6,emission:0x85410c);
                }
                if(variant<5)
                {
                    // Low towing tractor, towbar and a train of container dollies.
                    Wheels(5,.97f,.88f);
                    Part(5,0,3.08f,1.68f,.35f,.57f,Pearl);
                    Part(5,0,3.1f,1.71f,.65f,.16f,stripe);
                    Cab(5.45f);
                    for(int k=0;k<2+variant%2;k++)
                    {
                        float x=1.68f-3.6f*k;
                        Part(x+1.71f,0,1,.13f,.48f,.12f,Steel);
                        Wheels(x,.83f,.84f);
                        Part(x,0,2.72f,1.78f,.53f,.25f,Steel,walls:Panel.Caution,roof:Panel.Steel);
                        if((k+gate)%5==0)continue;
                        // The sloping sill matches the lower corners of the
                        // container. The cart covers its entire bottom face.
                        Vector3 Sill(int sx,int sy,bool top)=>new(P(x+sx*(top ? 1.095f : .86f),sy*.81f),
                            (top ? 1.22f : .78f)*scale);
                        Part(x,0,2.19f,1.62f,1.22f,1.04f,Silver,walls:Panel.Steel);
                        Part(x,0,2.24f,1.69f,2.26f,.1f,Pearl,roof:Panel.Roof);
                        foreach(int side in new[]{-1,1})
                        {
                            Face(Sill(side,-1,false),Sill(side,1,false),Sill(side,1,true),Sill(side,-1,true),Silver);
                            Face(Sill(-1,side,false),Sill(1,side,false),Sill(1,side,true),Sill(-1,side,true),Steel);
                            Wall(P(x-.95f,side*.83f),P(x+.95f,side*.83f),1.23f*scale,2.24f*scale,
                                k%2==0 ? Silver : stripe,0,Panel.Cargo);
                            Wall(P(x+side*1.11f,-.72f),P(x+side*1.11f,.72f),1.24f*scale,2.21f*scale,Pearl,0,Panel.Shutter);
                        }
                    }
                }
                else if(variant<8)
                {
                    // Catering lift, parked with the box lowered.
                    Wheels(0,2.53f,1.04f,.48f);
                    Part(0,0,8.1f,2,.4f,.46f,Slate);
                    Cab(3.27f);
                    Part(-.86f,0,6.35f,2.28f,.86f,.27f,Slate);
                    for(int j=-1;j<=1;j+=2)
                    {
                        Beam(new(P(-3.9f,j*1.15f),.73f*scale),new(P(2,j*1.15f),1.12f*scale),.11f,.09f,Silver);
                        Beam(new(P(-3.9f,j*1.17f),1.12f*scale),new(P(2,j*1.17f),.73f*scale),.11f,.09f,Silver);
                    }
                    Part(-.86f,0,6.27f,2.24f,1.13f,2.19f,Pearl,walls:Panel.Steel,roof:Panel.Roof);
                    Part(-.86f,0,6.28f,2.26f,1.65f,.37f,stripe);
                    Wall(P(-4.02f,-1),P(-4.02f,1),1.14f*scale,3.26f*scale,Pearl,0,Panel.Shutter);
                    Wall(P(-4.07f,-1),P(-4.07f,1),.66f*scale,.92f*scale,Pearl,0,Panel.Caution);
                    Part(1.14f,0,1.56f,1.43f,3.32f,.21f,Silver,roof:Panel.Fan);
                }
                else if(variant is 8 or 9)
                {
                    // Parked ramp bus with two wide doorways. The body fits
                    // the service bay reserved by the pavement generator.
                    Wheels(0,3.31f,1.19f,.54f);
                    Part(0,0,11.5f,2.5f,.41f,.93f,Pearl);
                    Part(0,0,11.53f,2.53f,.88f,.36f,0xf37819);
                    Part(0,0,11.35f,2.48f,1.34f,1.38f,Ink);
                    Part(0,0,11.47f,2.54f,2.72f,.21f,Pearl,roof:Panel.Roof);
                    Part(-.26f,0,4.63f,1.81f,2.93f,.28f,Silver,walls:Panel.Vent);
                    for(int i=-1;i<=1;++i) Drum(P(-.26f+1.49f*i),.62f,3.21f*scale,.04f,Steel,10,cap:Panel.Fan);
                    for(int j=-1;j<=1;j+=2)
                    {
                        float y=j*1.265f;
                        for(int i=0;i<8;++i)
                        {
                            float x=-5.56f+i*1.39f;
                            bool door=j<0 && i is 4 or 7;
                            if(door)Part(x+.65f,y,1.38f,.08f,.48f,2.23f,Ink);
                            Wall(P(x,y*1.04f),P(x+1.29f,y*1.04f),(door ? .69f : 1.45f)*scale,2.55f*scale,
                                0x507287,door ? 0x150f09 : 0x201b12,Panel.Glass);
                        }
                        Wall(P(-5.6f,y*1.03f),P(-4.34f,y*1.03f),.52f*scale,1.21f*scale,Silver,0,Panel.Vent);
                        Part(5.81f,j*1.39f,.31f,.18f,1.78f,.48f,Ink);
                        Part(5.59f,j*1.25f,.62f,.36f,2.21f,.07f,Steel);
                        Part(5.77f,j*.96f,.11f,.37f,.65f,.21f,Pearl,0x564329);
                        Part(-5.76f,j*1.05f,.1f,.24f,.58f,.48f,0xbb3323);
                        Wall(P(j*5.72f,-1.14f),P(j*5.72f,1.14f),1.38f*scale,2.46f*scale,0x587789,0,Panel.Glass);
                    }
                    Wall(P(5.73f,-.72f),P(5.73f,.72f),2.51f*scale,2.65f*scale,Ochre,0x6a380a,Panel.Vent);
                    Drum(P(3.97f),.16f,2.93f*scale,.18f,Ochre,6,emission:0x733a08);
                }
                for(int j=0;j<3;j++)
                {
                    var cone=P(-6+j*1.2f,-2.2f);
                    Drum(cone,.29f,0,.08f*scale,Ink,6);
                    Drum(cone,.22f,.08f*scale,.68f*scale,0xf46623,6,.055f);
                    Drum(cone,.157f,.38f*scale,.13f*scale,Pearl,6,.128f);
                }
                if(variant is 2 or 6 or 9)
                {
                    var pole=P(0,5);
                    Drum(pole,.81f,-.3f,1.45f,Slate,8);
                    Drum(pole,.37f,1.15f,20.5f,Silver,8,.18f);
                    for(int j=0;j<2;j++)
                    {
                        float z=20.35f+j*1.15f;
                        Strip(pole-3*along,pole+3*along,.25f,z,.18f,Steel);
                        for(int k=-2;k<=2;k++)
                        {
                            float x=k*1.09f;
                            Strip(P(x-.47f,4.66f),P(x+.47f,4.66f),.58f,z,.77f,Slate);
                            Wall(P(x-.41f,4.34f),P(x+.41f,4.34f),z+.06f,z+.68f,Pearl,0xf4ddba);
                        }
                    }
                }
            }
        }
    }
}
