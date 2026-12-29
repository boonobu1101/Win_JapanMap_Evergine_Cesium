using System.Numerics;

namespace Win_JapanMap;

internal static partial class HanedaTerminalDetail
{
    private sealed partial class Model
    {
        private void GarageRoof(Garage g)
        {
            float roof = g.Roof;
            float left = g.West, right = g.East, front = g.North, back = g.South;
            float x = g.Center, y = g.RampY;
            const int concrete = 0x929a9b;
            const int ambient = 0x080708;
            void Patch(float l, float b, float r, float t, float z, int rgb, int emission = 0x12100d)
                => Face(new(l,b,z), new(r,b,z), new(r,t,z), new(l,t,z), rgb, emission);

            Face(new(left+4,back,roof), new(right-4,back,roof), new(right,back+4,roof), new(left,back+4,roof), concrete, ambient);
            Face(new(left,front-4,roof), new(right,front-4,roof), new(right-4,front,roof), new(left+4,front,roof), concrete, ambient);
            if (g.Annex)
            {
                Patch(left, back+4, right, front-4, roof, concrete, ambient);
            }
            else
            {
                // Open ramp well. Both lanes follow a 3.15 m rise over 34 m.
                Patch(left, back+4, right, y-17, roof, concrete, ambient);
                Patch(left, y+17, right, front-4, roof, concrete, ambient);
                Patch(left, y-17, x-7, y+17, roof, concrete, ambient);
                Patch(x+7, y-17, right, y+17, roof, concrete, ambient);
                float low = ParkingLevel(g.Floors-1);
                Patch(x-7, y-17, x+7, y+17, low, Ink, 0);
                int dir = g.Number is 2 or 4 ? -1 : 1;
                for (int k = -1; k <= 1; k += 2)
                {
                    var high = new Vector3(x+k*3.46f,y+dir*17,roof);
                    var bottom = new Vector3(high.X,y-dir*17,low);
                    Beam(bottom-Up*.19f, high-Up*.19f, 6.86f, .19f, 0x505965, 0x0c0b08);
                    var curb = new Vector3(k*3.17f,0,0);
                    Beam(bottom+curb, high+curb, .16f,.09f, Ochre);
                    Box(x+k*7,y,.34f,34,low,roof-low+.64f,Pearl);
                    Box(x+k*7,y,.45f,34.2f,roof+.64f,.13f,Steel);
                }
                Box(x,y-dir*17,14,.34f,low,roof-low+.86f,Pearl);
                Box(x,y-dir*4,.72f,26,low,roof-low+.88f,Silver);
                Box(x,y-dir*11,14.8f,12.6f,roof+.9f,.31f,Silver,roof:Panel.Roof);
                for (int k = -1; k <= 1; k += 2)
                {
                    Box(x+k*7,y-dir*5.4f,.2f,.24f,roof,.92f,Pearl);
                    Box(x+k*3.5f,y-dir*5.04f,5,.15f,roof+.74f,.13f,Pearl,Warm);
                }
            }

            // Cross rows flank an aisle. The two outer lines of stalls face
            // the parapets. Deliberately leave manoeuvring space around cores.
            int serial = g.Number * 407;
            float line = roof + .045f;
            int density = g.Annex ? 24 : g.Number switch { 4 => 26, 3 => 41, _ => 49 };
            for (int side = -1; side <= 1; side += 2)
            {
                // The 6F/7F plans for P2 and P3 show another row parallel
                // to each side of the ramp, perpendicular to the main bays.
                if (!g.Annex)
                {
                    float strip = x + side * 12.7f;
                    Patch(strip-2.54f,y-15.9f,strip+2.54f,y+15.9f,roof+.017f,0x838f91,0x060505);
                    for (int j = -6; j <= 6; j++)
                    {
                        float lineY = y + j * 2.65f;
                        Patch(strip-2.54f,lineY-.07f,strip+2.54f,lineY+.07f,line,Pearl);
                        if (j < 6) ParkingCar(new(strip,lineY+1.325f),side*X,roof,++serial,density);
                    }
                }
                float cx = side == -1 ? left+3.36f : right-3.36f;
                for (float cy = back+6; cy < front-5; cy += 2.65f)
                {
                    if (side == g.Side && Math.Abs(cy-g.LobbyY) < (g.Number >= 3 ? 19 : 12)) continue;
                    if (side != g.Side && (cy < back+18 || cy > front-18)) continue;
                    Patch(cx-2.5f,cy-1.38f,cx+2.5f,cy-1.25f,line,Pearl);
                    ParkingCar(new(cx,cy),side*X,roof,++serial,density);
                }
            }
            int stalls = (int)((right-left-22)/2.65f);
            for (float row = back+12; row < front-10; row += 16.6f)
            {
                if (!g.Annex && Math.Abs(row-y) < 23) continue;
                float x0 = x - stalls * 1.325f;
                Patch(x0,row-5.04f,2*x-x0,row+5.04f,roof+.017f,0x838f91,0x060505);
                Patch(x0,row-.08f,2*x-x0,row+.08f,line,Pearl);
                for (int j = 0; j <= stalls; ++j)
                {
                    float px = x0 + j * 2.65f;
                    Patch(px-.065f,row-5.04f,px+.065f,row+5.04f,line,Pearl);
                    if (j == stalls) continue;
                    ParkingCar(new(px+1.325f,row+2.56f), -Y, roof, ++serial, density);
                    ParkingCar(new(px+1.325f,row-2.56f), Y, roof, ++serial, density);
                }
            }

            for (int side = -1; side <= 1; side += 2)
            {
                float lane = side < 0 ? left+8.55f : right-8.55f;
                for (float v = back+11; v < front-8; v += 22)
                {
                    var p = new Vector2(lane, v);
                    Patch(lane-.13f,v-1.3f,lane+.13f,v+1.3f,line,0xf4deb2);
                    Face(new(p-.93f*X+.95f*side*Y,line),new(p+.93f*X+.95f*side*Y,line),
                        new(p+2.4f*side*Y,line),null,0xf4deb2,0x12100d);
                }
                for (float v = back+22; v < front-9; v += 32)
                {
                    if (side == g.Side && Math.Abs(v-g.LobbyY) < 18) continue;
                    float px = side < 0 ? left+.44f : right-.44f;
                    Box(px,v,.17f,.17f,roof+.02f,3.31f,Slate);
                    Box(px-side*.84f,v,1.87f,.22f,roof+3.33f,.16f,Steel);
                    Box(px-side*1.47f,v,.73f,.4f,roof+3.16f,.17f,Pearl,0xd6c197);
                    GarageLightPool(new(px-side*3.9f,v,roof+.022f),ambient);
                }
            }
        }

        // Interpolate a warm reflection from the pole to a dimmer edge. The
        // plain colour matches the shaded roof, keeping the patch invisible by day.
        private void GarageLightPool(Vector3 center, int ambient)
        {
            const int sides = 12;
            const int concrete = 0x899091;
            uint first = (uint)vertices.Count / 2;
            Vertex(center,concrete,0x272116,Panel.Plain,0,0);
            for (int i = 0; i < sides; ++i)
            {
                var xy = Polar(i * MathF.Tau / sides) * new Vector2(3.9f,7.8f);
                Vertex(center+new Vector3(xy,0),concrete,ambient,Panel.Plain,0,0);
                indices.Add(first);
                indices.Add(first+1+(uint)i);
                indices.Add(first+1+(uint)((i+1)%sides));
            }
        }

        private void ParkingCar(Vector2 p, Vector2 direction, float z, int seed, int density)
        {
            // Deterministic static cars keep the same stalls through changes of
            // sun angle and district toggles. A clipped cabin costs five faces.
            uint hash = unchecked((uint)seed * 0x9e3779b9);
            hash ^= hash >> 16;
            if (hash % 100 >= density) return;
            ReadOnlySpan<int> paint = [0xe8e7dc,0x283744,0xd9dcda,0x7d8b98,0xb0babc,0x354860,
                0x242b34,0xedf0ef,0x646b71,0xd6d6ce,0x323b3d,0x9a3a36,0x56697c,0xd5dfde];
            int col = paint[(int)((hash >> 9) % paint.Length)];
            if ((hash & 256) != 0) direction = -direction;
            var across = Left(direction);
            bool van = (hash & 1024) != 0;
            float length = van ? 2.26f : 2.11f;
            float metric = 1 / heightScale;
            Vector3 P(float f, float s, float h) => new(p + direction*f + across*s, z + .08f + metric*h);
            void Layer(float back, float nose, float width, float h, float back2, float nose2, float w2, float h2, int rgb)
            {
                var a = P(back,-width,h); var b = P(nose,-width,h);
                var c = P(nose,width,h); var d = P(back,width,h);
                var e = P(back2,-w2,h2); var f = P(nose2,-w2,h2);
                var g = P(nose2,w2,h2); var i = P(back2,w2,h2);
                Face(a,b,f,e,rgb); Face(b,c,g,f,rgb); Face(c,d,i,g,rgb); Face(d,a,e,i,rgb);
                Face(e,f,g,i,col,(col >> 3) & 0x1f1f1f);
            }
            Face(P(-length-.13f,-.98f,0),P(length+.05f,-.98f,0),
                P(length+.05f,.95f,0),P(-length-.13f,.95f,0),0x303b42);
            Layer(-length,length,.84f,.04f,-length,length,.87f,.81f,col);
            Layer(van?-2:-1.63f,1.21f,.83f,.82f,van?-1.8f:-1.12f,.65f,.7f,van?1.74f:1.42f,0x344855);
        }
    }
}
